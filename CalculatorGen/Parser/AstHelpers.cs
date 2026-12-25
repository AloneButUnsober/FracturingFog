// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// AstHelpers.cs
//
// Lightweight AST queries the generator uses to gate which output
// bodies it can emit. Examples:
//   • Equations containing Conj or Folded are non-holomorphic — the
//     dz/dc chain rule produces zero and the distance estimate
//     becomes meaningless. CalcGen emits SupportsDe = false so the
//     runtime can skip the DE call and the colour map gets the
//     smooth count only.
//   • Equations containing Div / Conj / Folded confuse the
//     perturbation Taylor expansion (Div produces 1/g terms the
//     distributive expander can't simplify; Conj/Folded aren't
//     analytic). CalcGen emits SupportsPerturbation = false and the
//     generated calculator falls back to the AVX2 / scalar z-update.

namespace FracturingFog.CalculatorGen.Parser;

public static class AstHelpers
{
    /// <summary>Recursive search for any node whose runtime type matches
    /// <typeparamref name="T"/>. Returns true on first hit.</summary>
    public static bool Contains<T>(AstNode node) where T : AstNode => Any(node, n => n is T);

    public static bool CondContains<T>(CondNode c) where T : AstNode => CondAny(c, n => n is T);

    /// <summary>#2128 — every hash in the tree, conditions included, inner ones before the ones around them.</summary>
    public static List<Hash> Hashes(AstNode root, CondNode? stop)
    {
        var found = new List<Hash>();
        bool Take(AstNode n) { if (n is Hash h) found.Add(h); return false; }
        Any(root, Take);
        if (stop != null) CondAny(stop, Take);
        found.Reverse();
        return found;
    }

    /// <summary>True when <paramref name="test"/> holds for a node of the tree; a node is asked before what is
    /// under it.</summary>
    private static bool Any(AstNode node, Func<AstNode, bool> test) => node switch
    {
        _ when test(node) => true,
        Neg n  => Any(n.Operand, test),
        Add a  => Any(a.Left, test)   || Any(a.Right, test),
        Sub s  => Any(s.Left, test)   || Any(s.Right, test),
        Mul m  => Any(m.Left, test)   || Any(m.Right, test),
        Pow p  => Any(p.Base, test),
        PowC pc => Any(pc.Base, test)  || Any(pc.Exp, test),
        Div d  => Any(d.Left, test)   || Any(d.Right, test),
        Conj c => Any(c.Operand, test),
        Folded f => Any(f.Operand, test),
        Floor fl => Any(fl.Operand, test),
        Round rd => Any(rd.Operand, test),
        Ceil ce  => Any(ce.Operand, test),
        Trunc tr => Any(tr.Operand, test),
        Fract fr => Any(fr.Operand, test),
        Sign sg  => Any(sg.Operand, test),
        Sin s  => Any(s.Operand, test),
        Cos co => Any(co.Operand, test),
        Exp e  => Any(e.Operand, test),
        Log lg => Any(lg.Operand, test),
        Sqrt sq => Any(sq.Operand, test),
        Arg ar => Any(ar.Operand, test),
        Atan2 at => Any(at.Y, test) || Any(at.X, test),
        Hash h => Any(h.X, test) || (h.Y != null && Any(h.Y, test)),
        Asin as1  => Any(as1.Operand, test),
        Acos ac1  => Any(ac1.Operand, test),
        Atan at1  => Any(at1.Operand, test),
        Asinh ah1 => Any(ah1.Operand, test),
        Acosh ch1 => Any(ch1.Operand, test),
        Atanh th1 => Any(th1.Operand, test),
        Min mn => Any(mn.Left, test) || Any(mn.Right, test),
        Max mx => Any(mx.Left, test) || Any(mx.Right, test),
        Mod md => Any(md.Left, test) || Any(md.Right, test),
        ReOp r3  => Any(r3.Operand, test),
        ImOp im3 => Any(im3.Operand, test),
        AbsOp ab => Any(ab.Operand, test),
        Clamp cl => Any(cl.X, test) || Any(cl.Lo, test) || Any(cl.Hi, test),
        // Piecewise — recurse into both branches and into any AstNodes
        // embedded inside the condition's CondTerms (re(...)/im(...)/abs(...)
        // each carry a complex sub-expression).
        If i   => Any(i.Then, test) || Any(i.Else, test) || CondAny(i.Cond, test),
        _ => false,
    };

    /// <summary>#1811 — the step is a polynomial in z and c (constants, +, −, ×, whole powers), hence so is
    /// every iterate in c: the pixels still bounded after n steps then have no holes (maximum modulus, see
    /// SolidRegionSubdivision.cs). Lists what is allowed, so a node added later is not taken for one.</summary>
    public static bool IsPolynomialInZAndC(AstNode node) => node switch
    {
        ZRef or CRef or RealConst or ImagUnit => true,
        Neg n => IsPolynomialInZAndC(n.Operand),
        Add a => IsPolynomialInZAndC(a.Left) && IsPolynomialInZAndC(a.Right),
        Sub s => IsPolynomialInZAndC(s.Left) && IsPolynomialInZAndC(s.Right),
        Mul m => IsPolynomialInZAndC(m.Left) && IsPolynomialInZAndC(m.Right),
        Pow p => p.Exponent >= 0 && IsPolynomialInZAndC(p.Base),
        _ => false,
    };

    /// <summary>#2128 — a hash of the step number and constants only: one number per step, for every pixel.</summary>
    public static bool IsStepHash(Hash h) =>
        !(Contains<ZRef>(h) || Contains<CRef>(h) || Contains<PrevRef>(h) || Contains<DRef>(h)
          || Contains<DeltaRef>(h) || Contains<EpsRef>(h));

    private static bool CondAny(CondNode c, Func<AstNode, bool> test) => c switch
    {
        Cmp cmp => CondTermAny(cmp.Left, test) || CondTermAny(cmp.Right, test),
        CondAnd a => CondAny(a.Left, test) || CondAny(a.Right, test),   // #1087
        CondOr o => CondAny(o.Left, test) || CondAny(o.Right, test),
        CondNot n => CondAny(n.Operand, test),
        _ => false,
    };

    private static bool CondTermAny(CondTerm t, Func<AstNode, bool> test) => t switch
    {
        CondRe r  => Any(r.Of, test),
        CondIm im => Any(im.Of, test),
        CondAbs2 a => Any(a.Of, test),
        CondArg ag => Any(ag.Of, test),
        _ => false,
    };
}
