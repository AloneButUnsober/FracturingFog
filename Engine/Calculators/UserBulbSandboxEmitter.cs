// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserBulbSandboxEmitter.cs
//
// Walks a parsed Sandbox-Bulb AST (Sbx3Node) and emits an equivalent C#
// expression body that can be fed back through the Roslyn-based UserBulb
// compile pipeline. This is the foundation for ILGPU stage-2 — once the
// emitter is in place, Sandbox sources can ride the same JIT path that
// existing Roslyn sources use for the GPU backend.
//
// The emitter is type-aware: each sub-tree is tagged as Real / Vec / Quat
// at emit time so the produced C# uses the correct operator overloads
// (scalar broadcast, Vec3 Hadamard via Vec3.Mul, triplex via Vec3.Pow,
// Hamilton via Quat.operator*).
//
// The output references only: Vec3, Quat, Math, double literals, and the
// __p[] param array — the exact surface UserBulbCalculator.WrapUserSource
// already exposes. No additional helpers needed on the consumption side.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using FracturingFog.Models;

namespace FracturingFog.Calculators;

public enum SbxEmitKind { Real, Vec, Quat }

/// <summary>Emitter output. <see cref="Body"/> is the result expression; it may
/// reference the typed locals that <see cref="Statements"/> declares (#1111:
/// let bindings and multiply-used operands, each evaluated once), so a consumer
/// emits the statements first — <see cref="MethodBody"/> is the complete body.</summary>
public sealed record SbxEmitResult(bool Ok, string? Error, string? Body, SbxEmitKind ResultKind)
{
    /// <summary>Local declarations (<c>Vec3 __e0 = …;</c>), in evaluation order.</summary>
    public IReadOnlyList<string> Statements { get; init; } = Array.Empty<string>();

    /// <summary>The statements then <c>return Body;</c>, as one method body.</summary>
    public string MethodBody(string indent = "")
    {
        var sb = new StringBuilder();
        foreach (var st in Statements) sb.Append(indent).Append(st).Append('\n');
        return sb.Append(indent).Append("return ").Append(Body).Append(';').ToString();
    }
}

public static class UserBulbSandboxEmitter
{
    /// <summary>Emit a C# expression body from a Sandbox AST. <paramref name="paramNames"/>
    /// maps trailing scalar slots to <c>__p[i]</c> identifiers; <c>t</c>
    /// (animation time) is at <c>__p[Length - 1]</c>, matching
    /// <c>UserBulbCalculator.ParamLocals</c>.</summary>
    public static SbxEmitResult Emit(Sbx3Node? root, IReadOnlyList<string> paramNames, bool quatMode)
        => Emit(root, paramNames, quatMode, gpuTarget: false);

    /// <summary>GPU-targeted overload. When <paramref name="gpuTarget"/> is
    /// true, Vec3/Quat helper calls route through <c>Vec3GpuOps.*</c> /
    /// <c>QuatGpuOps.*</c> mirrors that avoid IL Throw opcodes (ILGPU JIT
    /// rejects exception flow). Stage 3B added Quat-mode support; Quat-mode
    /// constants and Hamilton multiply ride the inline operators directly,
    /// runtime-exponent <c>qpow</c> routes through <c>QuatGpuOps.Pow</c>.</summary>
    public static SbxEmitResult Emit(Sbx3Node? root, IReadOnlyList<string> paramNames, bool quatMode, bool gpuTarget)
        => Emit(root, paramNames, quatMode, gpuTarget, extraSlots: null);

    /// <summary>Chain-aware overload. <paramref name="extraSlots"/> maps
    /// prior-step output slot indices to a (local C# identifier, value kind)
    /// pair. Used by Sandbox-chain GPU compile: each step's emitted body
    /// references prior step outputs by the local name the kernel source
    /// declared for them. Slot kinds are seeded into the emitter scope so
    /// member access (.X/.Y/.Z) on a prior-step name infers correctly.</summary>
    public static SbxEmitResult Emit(
        Sbx3Node? root,
        IReadOnlyList<string> paramNames,
        bool quatMode,
        bool gpuTarget,
        IReadOnlyDictionary<int, (string Name, SbxEmitKind Kind)>? extraSlots)
        => Emit(root, paramNames, quatMode, gpuTarget, extraSlots, localPrefix: "__e");

    /// <summary>Full overload. <paramref name="localPrefix"/> names the emitted
    /// locals (<c>{prefix}0</c>, …); a chain gives each step its own prefix so
    /// the steps' locals can share one C# scope.</summary>
    public static SbxEmitResult Emit(
        Sbx3Node? root,
        IReadOnlyList<string> paramNames,
        bool quatMode,
        bool gpuTarget,
        IReadOnlyDictionary<int, (string Name, SbxEmitKind Kind)>? extraSlots,
        string localPrefix)
    {
        if (root == null) return new(false, "Empty AST.", null, SbxEmitKind.Real);
        try
        {
            var ctx = new EmitCtx(paramNames, quatMode, gpuTarget, extraSlots, localPrefix);
            var sb = new StringBuilder();
            var kind = ctx.Emit(root, sb);
            return new(true, null, sb.ToString(), kind) { Statements = ctx.Statements };
        }
        catch (NotSupportedException ex)
        {
            return new(false, ex.Message, null, SbxEmitKind.Real);
        }
    }

    private sealed class EmitCtx
    {
        private readonly IReadOnlyList<string> _paramNames;
        private readonly bool _quat;
        private readonly bool _gpu;
        /// <summary>Type prefix for Vec3 helper calls: "Vec3" on CPU,
        /// "Vec3GpuOps" on GPU. Pow/Rot/BoxFold/SphereFold/Mod/Normalized
        /// have device-safe mirrors in Vec3GpuOps that avoid Throw.</summary>
        private string V3 => _gpu ? "Vec3GpuOps" : "Vec3";
        private readonly Dictionary<int, SbxEmitKind> _slotKinds = new();
        /// <summary>Let-bound slot → the local its value was hoisted into.</summary>
        private readonly Dictionary<int, string> _letSubs = new();
        /// <summary>Prior-step output slot → (local C# identifier, value kind).
        /// Chain compile populates this so step bodies referencing prior step
        /// outputs by name resolve to the local declared in the emitted Step.</summary>
        private readonly IReadOnlyDictionary<int, (string Name, SbxEmitKind Kind)>? _extraSlots;

        // #1111 — hoisted locals. A let value, and any operand the emitted text
        // reads more than once (Hadamard / per-component forms, norm, the real
        // → vec broadcast, an unfolded qpow), is declared once as a typed local
        // instead of being pasted at every use: chained folds used to recompute
        // their inputs at every reference (Menger ran at 0.7× of the interpreter).
        // The DSL is pure, so hoisting a value out of a ternary branch or a
        // short-circuit operand only evaluates it unconditionally, never changes
        // a result.
        private readonly List<string> _stmts = new();
        private readonly string _prefix;
        private int _nextLocal;
        public IReadOnlyList<string> Statements => _stmts;

        public EmitCtx(
            IReadOnlyList<string> paramNames,
            bool quatMode,
            bool gpuTarget,
            IReadOnlyDictionary<int, (string Name, SbxEmitKind Kind)>? extraSlots,
            string localPrefix)
        {
            _paramNames = paramNames;
            _quat = quatMode;
            _gpu = gpuTarget;
            _extraSlots = extraSlots;
            _prefix = localPrefix;
            _slotKinds[SandboxBulbExpression.SlotZ] = quatMode ? SbxEmitKind.Quat : SbxEmitKind.Vec;
            _slotKinds[SandboxBulbExpression.SlotC] = quatMode ? SbxEmitKind.Quat : SbxEmitKind.Vec;
            _slotKinds[SandboxBulbExpression.SlotN] = SbxEmitKind.Real;
            // Extras follow N. Calculator's ParamLocals places named params in
            // local doubles 0..N-1, then `t` last. Slot index = ReservedSlots + i.
            for (int i = 0; i < paramNames.Count; i++)
                _slotKinds[SandboxBulbExpression.ReservedSlots + i] = SbxEmitKind.Real;
            // `t` is always last in the extras the parser receives.
            _slotKinds[SandboxBulbExpression.ReservedSlots + paramNames.Count] = SbxEmitKind.Real;
            // Seed prior-step output slot kinds so member access on a chain
            // output (foo.x) infers correctly.
            if (extraSlots != null)
                foreach (var kv in extraSlots) _slotKinds[kv.Key] = kv.Value.Kind;
        }

        /// <summary>Declare <paramref name="text"/> (of kind <paramref name="k"/>) as
        /// a local and return its name; an identifier or a literal is returned
        /// as is.</summary>
        private string Hoist(string text, SbxEmitKind k)
        {
            if (IsAtom(text)) return text;
            string name = _prefix + _nextLocal++.ToString(CultureInfo.InvariantCulture);
            _stmts.Add(TypeName(k) + " " + name + " = " + text + ";");
            return name;
        }

        private string Hoist(StringBuilder text, SbxEmitKind k) => Hoist(text.ToString(), k);

        private static bool IsAtom(string s)
        {
            if (s.Length == 0) return false;
            if (char.IsLetter(s[0]) || s[0] == '_')
            {
                foreach (char ch in s) if (!(char.IsLetterOrDigit(ch) || ch == '_')) return false;
                return true;
            }
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        }

        public SbxEmitKind Emit(Sbx3Node node, StringBuilder sb) => node switch
        {
            Sbx3Const  c => EmitConst(c, sb),
            Sbx3Slot   s => EmitSlot(s, sb),
            Sbx3Member m => EmitMember(m, sb),
            Sbx3Unary  u => EmitUnary(u, sb),
            Sbx3Binary b => EmitBinary(b, sb),
            Sbx3Ternary t => EmitTernary(t, sb),
            Sbx3Let    l => EmitLet(l, sb),
            Sbx3Call   call => EmitCall(call, sb),
            _ => throw new NotSupportedException($"Emit: unsupported node {node.GetType().Name}"),
        };

        private SbxEmitKind EmitConst(Sbx3Const c, StringBuilder sb)
        {
            if (c.V.IsQuat)
            {
                sb.Append("new Quat(")
                  .Append(Lit(c.V.W)).Append(", ")
                  .Append(Lit(c.V.X)).Append(", ")
                  .Append(Lit(c.V.Y)).Append(", ")
                  .Append(Lit(c.V.Z)).Append(')');
                return SbxEmitKind.Quat;
            }
            if (c.V.IsVec)
            {
                sb.Append("new Vec3(")
                  .Append(Lit(c.V.X)).Append(", ")
                  .Append(Lit(c.V.Y)).Append(", ")
                  .Append(Lit(c.V.Z)).Append(')');
                return SbxEmitKind.Vec;
            }
            sb.Append(Lit(c.V.X));
            return SbxEmitKind.Real;
        }

        private SbxEmitKind EmitSlot(Sbx3Slot s, StringBuilder sb)
        {
            // Let-bound slots read the local the value was hoisted into (#1111).
            if (_letSubs.TryGetValue(s.Slot, out var local))
            {
                sb.Append(local);
                return _slotKinds.TryGetValue(s.Slot, out var k) ? k : SbxEmitKind.Real;
            }
            if (s.Slot == SandboxBulbExpression.SlotZ) { sb.Append('z'); return _quat ? SbxEmitKind.Quat : SbxEmitKind.Vec; }
            if (s.Slot == SandboxBulbExpression.SlotC) { sb.Append('c'); return _quat ? SbxEmitKind.Quat : SbxEmitKind.Vec; }
            if (s.Slot == SandboxBulbExpression.SlotN) { sb.Append('n'); return SbxEmitKind.Real; }
            // Named param or `t` — emit the local that ParamLocals declares.
            int extraIdx = s.Slot - SandboxBulbExpression.ReservedSlots;
            if (extraIdx < 0) throw new NotSupportedException($"Emit: bad slot {s.Slot}");
            if (extraIdx < _paramNames.Count) { sb.Append(_paramNames[extraIdx]); return SbxEmitKind.Real; }
            // `t` slot — comes immediately after named params.
            if (extraIdx == _paramNames.Count) { sb.Append('t'); return SbxEmitKind.Real; }
            // Beyond t — chain prior-step outputs (only in chain compile).
            if (_extraSlots != null && _extraSlots.TryGetValue(s.Slot, out var es))
            {
                sb.Append(es.Name);
                return es.Kind;
            }
            throw new NotSupportedException($"Emit: unbound slot {s.Slot}");
        }

        private SbxEmitKind EmitMember(Sbx3Member m, StringBuilder sb)
        {
            sb.Append('(');
            var tk = Emit(m.Target, sb);
            sb.Append(").");
            switch (m.Axis)
            {
                case 'x': sb.Append('X'); return SbxEmitKind.Real;
                case 'y': sb.Append('Y'); return SbxEmitKind.Real;
                case 'z': sb.Append('Z'); return SbxEmitKind.Real;
                case 'w':
                    if (tk != SbxEmitKind.Quat) throw new NotSupportedException("Emit: .w requires Quat operand.");
                    sb.Append('W');
                    return SbxEmitKind.Real;
                default: throw new NotSupportedException($"Emit: bad axis '{m.Axis}'");
            }
        }

        // #1105 — every rule below mirrors the interpreter (SbxVal3 / SbxFuncEval)
        // exactly, so emitted C# and the interpreter agree bit for bit:
        //   truthiness / comparisons read AsReal (the magnitude of a vec/quat);
        //   + and - treat a real as (r, 0, 0) / quat (0, r, 0, 0) and a vec as
        //   the quat (0, x, y, z);  ^ and pow are the triplex power (vec), the
        //   quaternion power (quat) or Math.Pow (real), exponent AsReal.
        // Mixed vec/quat products and quotients have odd interpreter semantics
        // and stay NotSupported (the GPU path falls back to the CPU).

        /// <summary>Emit <paramref name="n"/> reduced to a real (AsReal).</summary>
        private string RealText(Sbx3Node n)
        {
            var sb = new StringBuilder();
            EmitAsReal(n, sb);
            return sb.ToString();
        }

                private SbxEmitKind EmitUnary(Sbx3Unary u, StringBuilder sb)
        {
            if (u.Op == '!')
            {
                sb.Append("((").Append(RealText(u.A)).Append(") == 0.0 ? 1.0 : 0.0)");
                return SbxEmitKind.Real;
            }
            sb.Append("-(");
            var k = Emit(u.A, sb);
            sb.Append(')');
            return k;
        }

        private SbxEmitKind EmitBinary(Sbx3Binary b, StringBuilder sb)
        {
            if (b.Op is "&&" or "||")
            {
                sb.Append("(((").Append(RealText(b.A)).Append(") != 0.0) ").Append(b.Op)
                  .Append(" ((").Append(RealText(b.B)).Append(") != 0.0) ? 1.0 : 0.0)");
                return SbxEmitKind.Real;
            }
            if (b.Op is "<" or ">" or "<=" or ">=" or "==" or "!=")
            {
                sb.Append("((").Append(RealText(b.A)).Append(") ").Append(b.Op)
                  .Append(" (").Append(RealText(b.B)).Append(") ? 1.0 : 0.0)");
                return SbxEmitKind.Real;
            }

            if (b.Op == "^")
                return EmitPow(b.A, b.B, sb);

            // Buffer each side so we can choose the operator form by inferred kind.
            var sbA = new StringBuilder();
            var ak = Emit(b.A, sbA);
            var sbB = new StringBuilder();
            var bk = Emit(b.B, sbB);

            if (b.Op == "*")
                return EmitMul(ak, bk, sbA, sbB, sb);
            if (b.Op == "/")
                return EmitDiv(ak, bk, sbA, sbB, sb);

            // + and -: promote both sides to the wider kind the way the
            // interpreter's Add/Sub read them, then use the overloaded operator.
            var rk = Widen(ak, bk);
            sb.Append('(').Append(Promote(sbA.ToString(), ak, rk)).Append(' ').Append(b.Op).Append(' ')
              .Append(Promote(sbB.ToString(), bk, rk)).Append(')');
            return rk;
        }

        /// <summary>A value of kind <paramref name="from"/> as the +/- operand of
        /// kind <paramref name="to"/> (SbxVal3.Add/Sub: a real is (r, 0, 0) or
        /// the quat (0, r, 0, 0); a vec is the quat (0, x, y, z)).</summary>
        private static string Promote(string text, SbxEmitKind from, SbxEmitKind to)
        {
            if (from == to) return text;
            if (to == SbxEmitKind.Vec)   // from Real
                return "new Vec3(" + text + ", 0.0, 0.0)";
            if (from == SbxEmitKind.Real)  // to Quat
                return "new Quat(0.0, " + text + ", 0.0, 0.0)";
            return "Quat.FromVec3(" + text + ")";   // Vec to Quat
        }

        // SbxVal3.Pow: quat base → Quat.Pow, vec base → triplex Vec3.Pow,
        // real base → Math.Pow; the exponent is read AsReal.
        private SbxEmitKind EmitPow(Sbx3Node a, Sbx3Node e, StringBuilder sb)
        {
            var sbA = new StringBuilder();
            var ak = Emit(a, sbA);
            string exp = RealText(e);
            switch (ak)
            {
                case SbxEmitKind.Vec:
                    sb.Append(V3).Append(".Pow(").Append(sbA).Append(", ").Append(exp).Append(')');
                    return SbxEmitKind.Vec;
                case SbxEmitKind.Quat:
                    sb.Append(_gpu ? "QuatGpuOps.Pow(" : "Quat.Pow(").Append(sbA).Append(", ").Append(exp).Append(')');
                    return SbxEmitKind.Quat;
                default:
                    sb.Append("Math.Pow(").Append(sbA).Append(", ").Append(exp).Append(')');
                    return SbxEmitKind.Real;
            }
        }

        // SbxVal3.Div. Quat/vec mixes (and quat/quat) take an odd branch in the
        // interpreter; they are left NotSupported so the GPU path falls back.
        private SbxEmitKind EmitDiv(SbxEmitKind ak, SbxEmitKind bk, StringBuilder a, StringBuilder b, StringBuilder sb)
        {
            // Most forms read an operand per component: hoist both (#1111).
            string A = Hoist(a, ak), B = Hoist(b, bk);
            if (ak == SbxEmitKind.Real && bk == SbxEmitKind.Real)
            {
                sb.Append('(').Append(A).Append(" / ").Append(B).Append(')');
                return SbxEmitKind.Real;
            }
            if (ak == SbxEmitKind.Quat && bk == SbxEmitKind.Real)
            {
                sb.Append("new Quat(").Append(A).Append(".W / ").Append(B).Append(", ")
                  .Append(A).Append(".X / ").Append(B).Append(", ")
                  .Append(A).Append(".Y / ").Append(B).Append(", ")
                  .Append(A).Append(".Z / ").Append(B).Append(')');
                return SbxEmitKind.Quat;
            }
            if (ak == SbxEmitKind.Vec && bk == SbxEmitKind.Vec)
            {
                sb.Append("new Vec3(").Append(A).Append(".X / ").Append(B).Append(".X, ")
                  .Append(A).Append(".Y / ").Append(B).Append(".Y, ")
                  .Append(A).Append(".Z / ").Append(B).Append(".Z)");
                return SbxEmitKind.Vec;
            }
            if (ak == SbxEmitKind.Vec && bk == SbxEmitKind.Real)
            {
                sb.Append('(').Append(A).Append(" / ").Append(B).Append(')');
                return SbxEmitKind.Vec;
            }
            if (ak == SbxEmitKind.Real && (bk == SbxEmitKind.Vec || bk == SbxEmitKind.Quat))
            {
                // Interpreter: (a / b.X, a / b.Y, a / b.Z) — a vec, even for a quat b.
                sb.Append("new Vec3(").Append(A).Append(" / ").Append(B).Append(".X, ")
                  .Append(A).Append(" / ").Append(B).Append(".Y, ")
                  .Append(A).Append(" / ").Append(B).Append(".Z)");
                return SbxEmitKind.Vec;
            }
            throw new NotSupportedException($"Emit: '/' between {ak} and {bk} is not supported.");
        }

        private SbxEmitKind EmitMul(SbxEmitKind ak, SbxEmitKind bk, StringBuilder sbA, StringBuilder sbB, StringBuilder sb)
        {
            // Vec3 has no `Vec3 * Vec3` — Hadamard written out, on hoisted operands.
            if (ak == SbxEmitKind.Vec && bk == SbxEmitKind.Vec)
            {
                string a = Hoist(sbA, ak), b = Hoist(sbB, bk);
                sb.Append("new Vec3(")
                  .Append(a).Append(".X * ").Append(b).Append(".X, ")
                  .Append(a).Append(".Y * ").Append(b).Append(".Y, ")
                  .Append(a).Append(".Z * ").Append(b).Append(".Z)");
                return SbxEmitKind.Vec;
            }
            if ((ak == SbxEmitKind.Vec && bk == SbxEmitKind.Quat) || (ak == SbxEmitKind.Quat && bk == SbxEmitKind.Vec))
                throw new NotSupportedException("Emit: '*' between a vec and a quat is not supported.");
            // Quat*Quat (Hamilton) and the real broadcasts are operator overloads.
            sb.Append('(').Append(sbA).Append(") * (").Append(sbB).Append(')');
            return Widen(ak, bk);
        }

        private SbxEmitKind EmitTernary(Sbx3Ternary t, StringBuilder sb)
        {
            var sbT = new StringBuilder(); var tk = Emit(t.Then, sbT);
            var sbE = new StringBuilder(); var ek = Emit(t.Else, sbE);
            if (tk != ek) throw new NotSupportedException("Emit: ternary branches must agree on kind.");
            sb.Append("((").Append(RealText(t.Cond)).Append(") != 0.0 ? ").Append(sbT).Append(" : ").Append(sbE).Append(')');
            return tk;
        }

        private SbxEmitKind EmitLet(Sbx3Let l, StringBuilder sb)
        {
            // #1111 — the value becomes a local, evaluated once; EmitSlot reads
            // it by name. (It used to paste the value's text at every use.)
            var sbVal = new StringBuilder();
            var vk = Emit(l.Value, sbVal);
            var prior = _slotKinds.TryGetValue(l.Slot, out var p) ? (SbxEmitKind?)p : null;
            _slotKinds[l.Slot] = vk;
            string? priorSub = _letSubs.TryGetValue(l.Slot, out var ps) ? ps : null;
            _letSubs[l.Slot] = Hoist(sbVal, vk);
            try
            {
                var bk = Emit(l.Body, sb);
                return bk;
            }
            finally
            {
                if (prior.HasValue) _slotKinds[l.Slot] = prior.Value; else _slotKinds.Remove(l.Slot);
                if (priorSub != null) _letSubs[l.Slot] = priorSub; else _letSubs.Remove(l.Slot);
            }
        }

        private SbxEmitKind EmitCall(Sbx3Call call, StringBuilder sb)
        {
            switch (call.Name)
            {
                case "vec":
                    sb.Append("new Vec3(");
                    EmitAsReal(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(", ");
                    EmitAsReal(call.Args[2], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "qvec":
                    sb.Append("new Quat(");
                    EmitAsReal(call.Args[3], sb); sb.Append(", ");   // W first
                    EmitAsReal(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(", ");
                    EmitAsReal(call.Args[2], sb); sb.Append(')');
                    return SbxEmitKind.Quat;
                case "triplex":
                    sb.Append(V3).Append(".Pow(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "length":
                    sb.Append('(');
                    EmitAsVec(call.Args[0], sb);
                    sb.Append(").Length");
                    return SbxEmitKind.Real;
                case "dot":
                    sb.Append("Vec3.Dot(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsVec(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Real;
                case "cross":
                    sb.Append("Vec3.Cross(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsVec(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "normalize":
                    if (_gpu)
                    {
                        sb.Append("Vec3GpuOps.Normalized(");
                        EmitAsVec(call.Args[0], sb); sb.Append(')');
                    }
                    else
                    {
                        sb.Append('(');
                        EmitAsVec(call.Args[0], sb);
                        sb.Append(").Normalized()");
                    }
                    return SbxEmitKind.Vec;
                case "rot":
                    sb.Append(V3).Append(".Rot(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsVec(call.Args[1], sb); sb.Append(", ");
                    EmitAsReal(call.Args[2], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "boxfold":
                    sb.Append(V3).Append(".BoxFold(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "spherefold":
                    sb.Append(V3).Append(".SphereFold(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(", ");
                    EmitAsReal(call.Args[2], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "absx": case "absy": case "absz":
                    // #1100 — Vec3.AbsX/AbsY/AbsZ (was "Absx": didn't compile, so the GPU path fell back).
                    sb.Append(V3).Append(".Abs").Append(char.ToUpperInvariant(call.Name[3])).Append('(');
                    EmitAsVec(call.Args[0], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "mod":
                    sb.Append(V3).Append(".Mod(");
                    EmitAsVec(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Vec;
                case "smin":
                    sb.Append(V3).Append(".SMin(");
                    EmitAsReal(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(", ");
                    EmitAsReal(call.Args[2], sb); sb.Append(')');
                    return SbxEmitKind.Real;
                case "pow":
                    // #1105 — pow is SbxVal3.Pow, the same as ^ (it was a real
                    // power of the length).
                    return EmitPow(call.Args[0], call.Args[1], sb);
                case "floor": return EmitMath1(call.Args[0], sb, "Floor");
                case "sign":  return EmitMath1(call.Args[0], sb, "Sign");
                case "min":   return EmitMath2(call.Args[0], call.Args[1], sb, "Min");
                case "max":   return EmitMath2(call.Args[0], call.Args[1], sb, "Max");
                case "atan2": return EmitMath2(call.Args[0], call.Args[1], sb, "Atan2");
                case "clamp":
                    // GPU mirror skips Math.Clamp's Throw branch for lo>hi.
                    sb.Append(_gpu ? "Vec3GpuOps.Clamp(" : "Math.Clamp(");
                    EmitAsReal(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(", ");
                    EmitAsReal(call.Args[2], sb); sb.Append(')');
                    return SbxEmitKind.Real;
                case "qmul":
                    sb.Append('(');
                    EmitAsQuat(call.Args[0], sb); sb.Append(") * (");
                    EmitAsQuat(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Quat;
                case "qconj":
                    sb.Append('(');
                    EmitAsQuat(call.Args[0], sb);
                    sb.Append(").Conjugate()");
                    return SbxEmitKind.Quat;
                case "qpow":
                {
                    // Literal int exponent → unfold to chained `*` (no loop, no
                    // helper call, no branch). Runtime exponent → Quat.Pow.
                    if (call.Args[1] is Sbx3Const c2 && !c2.V.IsVec && !c2.V.IsQuat)
                    {
                        double exp = c2.V.X;
                        int n = (int)Math.Round(exp);
                        if (Math.Abs(exp - n) < 1e-9 && n >= 0 && n <= 16)
                        {
                            if (n == 0) { sb.Append("Quat.Identity"); return SbxEmitKind.Quat; }
                            var sbBase = new StringBuilder();
                            EmitAsQuat(call.Args[0], sbBase);
                            string baseS = n == 1 ? sbBase.ToString() : Hoist(sbBase, SbxEmitKind.Quat);
                            sb.Append('(').Append(baseS).Append(')');
                            for (int i = 1; i < n; i++) sb.Append(" * (").Append(baseS).Append(')');
                            return SbxEmitKind.Quat;
                        }
                    }
                    sb.Append(_gpu ? "QuatGpuOps.Pow(" : "Quat.Pow(");
                    EmitAsQuat(call.Args[0], sb); sb.Append(", ");
                    EmitAsReal(call.Args[1], sb); sb.Append(')');
                    return SbxEmitKind.Quat;
                }
                case "qexp": case "qlog": case "qsqrt": case "qinv":
                case "qsin": case "qcos": case "qtan":
                case "qsinh": case "qcosh": case "qtanh":
                case "qasin": case "qacos": case "qatan":
                case "qasinh": case "qacosh": case "qatanh":
                case "qcsc": case "qsec": case "qcot":
                case "qcsch": case "qsech": case "qcoth":
                    // Quaternion-algebra transcendental. Emits Quat.* directly:
                    // those are throw-free and Clamp-free, hence device-safe on
                    // GPU with no QuatGpuOps mirror needed.
                    sb.Append("Quat.").Append(QuatFuncMethod(call.Name)).Append('(');
                    EmitAsQuat(call.Args[0], sb);
                    sb.Append(')');
                    return SbxEmitKind.Quat;
                case "sin": case "cos": case "tan":
                case "asin": case "acos": case "atan":
                case "sinh": case "cosh": case "tanh":
                case "exp": case "log": case "sqrt":
                    return EmitMathOrCompwise(call.Args[0], sb, ToProperCase(call.Name), allowQuat: false);
                case "abs":
                    return EmitMathOrCompwise(call.Args[0], sb, "Abs", allowQuat: true);
                case "norm":
                {
                    // #1100 — squared length, in the interpreter's operation order
                    // (x², dot(v, v), W²+X²+Y²+Z²). The argument text is reused,
                    // which is safe: emitted expressions have no side effects.
                    var arg = new StringBuilder();
                    var k = Emit(call.Args[0], arg);
                    string a0 = Hoist(arg, k);
                    if (k == SbxEmitKind.Quat)
                        sb.Append("(").Append(a0).Append(".W*").Append(a0).Append(".W + ")
                          .Append(a0).Append(".X*").Append(a0).Append(".X + ")
                          .Append(a0).Append(".Y*").Append(a0).Append(".Y + ")
                          .Append(a0).Append(".Z*").Append(a0).Append(".Z)");
                    else if (k == SbxEmitKind.Vec)
                        sb.Append("(").Append(a0).Append(".X*").Append(a0).Append(".X + ")
                          .Append(a0).Append(".Y*").Append(a0).Append(".Y + ")
                          .Append(a0).Append(".Z*").Append(a0).Append(".Z)");
                    else
                        sb.Append("(").Append(a0).Append('*').Append(a0).Append(')');
                    return SbxEmitKind.Real;
                }
                default:
                    throw new NotSupportedException($"Emit: unknown function '{call.Name}'");
            }
        }

        private SbxEmitKind EmitMath1(Sbx3Node arg, StringBuilder sb, string fn)
        {
            sb.Append("Math.").Append(fn).Append('(');
            EmitAsReal(arg, sb);
            sb.Append(')');
            return SbxEmitKind.Real;
        }

        private SbxEmitKind EmitMath2(Sbx3Node a, Sbx3Node b, StringBuilder sb, string fn)
        {
            sb.Append("Math.").Append(fn).Append('(');
            EmitAsReal(a, sb); sb.Append(", ");
            EmitAsReal(b, sb);
            sb.Append(')');
            return SbxEmitKind.Real;
        }

        private SbxEmitKind EmitMathOrCompwise(Sbx3Node arg, StringBuilder sb, string fn, bool allowQuat)
        {
            var sbArgRaw = new StringBuilder();
            var k = Emit(arg, sbArgRaw);
            // Read per component: hoisted (#1111). A real is read once.
            string sbArg = k == SbxEmitKind.Real ? sbArgRaw.ToString() : Hoist(sbArgRaw, k);
            if (k == SbxEmitKind.Vec)
            {
                sb.Append("new Vec3(Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").X), Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").Y), Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").Z))");
                return SbxEmitKind.Vec;
            }
            if (k == SbxEmitKind.Quat)
            {
                if (!allowQuat)
                    throw new NotSupportedException(
                        $"Emit: '{fn.ToLowerInvariant()}' is not defined componentwise on Quat. Project to a Vec3 component first.");
                sb.Append("new Quat(Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").W), Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").X), Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").Y), Math.").Append(fn).Append("((")
                  .Append(sbArg).Append(").Z))");
                return SbxEmitKind.Quat;
            }
            sb.Append("Math.").Append(fn).Append('(').Append(sbArg).Append(')');
            return SbxEmitKind.Real;
        }

        private void EmitAsReal(Sbx3Node n, StringBuilder sb)
        {
            var sbInner = new StringBuilder();
            var k = Emit(n, sbInner);
            switch (k)
            {
                case SbxEmitKind.Real: sb.Append(sbInner); break;
                case SbxEmitKind.Vec:  sb.Append('(').Append(sbInner).Append(").Length"); break;
                case SbxEmitKind.Quat: sb.Append('(').Append(sbInner).Append(").Length"); break;
            }
        }

        private void EmitAsVec(Sbx3Node n, StringBuilder sb)
        {
            var sbInner = new StringBuilder();
            var k = Emit(n, sbInner);
            switch (k)
            {
                case SbxEmitKind.Vec: sb.Append(sbInner); break;
                case SbxEmitKind.Real:
                {
                    string r = Hoist(sbInner, SbxEmitKind.Real);
                    sb.Append("new Vec3(").Append(r).Append(", ").Append(r).Append(", ").Append(r).Append(')');
                    break;
                }
                case SbxEmitKind.Quat:
                    sb.Append('(').Append(sbInner).Append(").ToVec3()");
                    break;
            }
        }

        private void EmitAsQuat(Sbx3Node n, StringBuilder sb)
        {
            var sbInner = new StringBuilder();
            var k = Emit(n, sbInner);
            switch (k)
            {
                case SbxEmitKind.Quat: sb.Append(sbInner); break;
                case SbxEmitKind.Vec:
                    sb.Append("Quat.FromVec3(").Append(sbInner).Append(')');
                    break;
                case SbxEmitKind.Real:
                    sb.Append("new Quat(").Append(sbInner).Append(", 0, 0, 0)");
                    break;
            }
        }

        private static SbxEmitKind Widen(SbxEmitKind a, SbxEmitKind b)
        {
            if (a == SbxEmitKind.Quat || b == SbxEmitKind.Quat) return SbxEmitKind.Quat;
            if (a == SbxEmitKind.Vec  || b == SbxEmitKind.Vec)  return SbxEmitKind.Vec;
            return SbxEmitKind.Real;
        }

        private static string TypeName(SbxEmitKind k) => k switch
        {
            SbxEmitKind.Vec  => "Vec3",
            SbxEmitKind.Quat => "Quat",
            _                => "double",
        };

        private static string ToProperCase(string s)
            => string.Create(s.Length, s, (span, src) =>
            {
                span[0] = char.ToUpper(src[0]);
                src.AsSpan(1).CopyTo(span[1..]);
            });

        private static string Lit(double d)
            => d.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>Maps a "q"-prefixed DSL transcendental name to its Quat.*
        /// method name (e.g. "qsin" → "Sin", "qinv" → "Inverse").</summary>
        private static string QuatFuncMethod(string name) => name switch
        {
            "qexp"   => "Exp",   "qlog"   => "Log",   "qsqrt"  => "Sqrt",  "qinv"   => "Inverse",
            "qsin"   => "Sin",   "qcos"   => "Cos",   "qtan"   => "Tan",
            "qsinh"  => "Sinh",  "qcosh"  => "Cosh",  "qtanh"  => "Tanh",
            "qasin"  => "Asin",  "qacos"  => "Acos",  "qatan"  => "Atan",
            "qasinh" => "Asinh", "qacosh" => "Acosh", "qatanh" => "Atanh",
            "qcsc"   => "Csc",   "qsec"   => "Sec",   "qcot"   => "Cot",
            "qcsch"  => "Csch",  "qsech"  => "Sech",  "qcoth"  => "Coth",
            _ => throw new NotSupportedException($"Emit: unknown quat function '{name}'"),
        };
    }
}
