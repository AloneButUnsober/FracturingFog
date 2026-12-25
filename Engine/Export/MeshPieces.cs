// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Export/MeshPieces.cs
//
// #274 — drops the loose pieces of an extracted surface. A numerical distance estimate is
// noisy, and the noise crosses the iso level in small shells away from the body. Pieces are the
// connected components of the triangle graph (triangles that share a vertex), found with a
// union-find over the vertices; the meshers share a vertex between all the cells that touch it,
// so no welding is needed. It has to run before crease splitting, which cuts the surface apart
// along its hard edges.

using System;
using System.Collections.Generic;

namespace FracturingFog.Export;

public static class MeshPieces
{
    /// <summary>Keep the pieces with at least <paramref name="minTriangles"/> triangles, or with
    /// <paramref name="largestOnly"/> the one with the most (the first of equals). The largest piece
    /// is always kept, so a threshold set too high does not write an empty file. Vertices no triangle
    /// uses any more are removed; the order of the rest is unchanged. Nothing to drop returns the
    /// lists given.</summary>
    public static (List<(double X, double Y, double Z)> Verts, List<(double X, double Y, double Z)> Norms,
                   List<(int A, int B, int C)> Tris, int DroppedPieces, int DroppedTriangles)
        Keep(List<(double X, double Y, double Z)> verts, List<(double X, double Y, double Z)> norms,
             List<(int A, int B, int C)> tris, int minTriangles, bool largestOnly)
    {
        if (tris.Count == 0 || (minTriangles <= 1 && !largestOnly)) return (verts, norms, tris, 0, 0);

        var parent = new int[verts.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Root(int v)
        {
            while (parent[v] != v) v = parent[v] = parent[parent[v]];
            return v;
        }
        // The lower index wins, so a root is its piece's first vertex.
        void Join(int a, int b)
        {
            a = Root(a); b = Root(b);
            if (a < b) parent[b] = a; else parent[a] = b;
        }
        foreach (var (a, b, c) in tris) { Join(a, b); Join(a, c); }

        var count = new int[verts.Count];   // triangles, by root
        foreach (var t in tris) count[Root(t.A)]++;
        int pieces = 0, best = -1;
        for (int i = 0; i < count.Length; i++)
        {
            if (count[i] == 0) continue;
            pieces++;
            if (best < 0 || count[i] > count[best]) best = i;
        }
        bool Kept(int root) => root == best || (!largestOnly && count[root] >= minTriangles);
        int keptPieces = 0;
        for (int i = 0; i < count.Length; i++) if (count[i] > 0 && Kept(i)) keptPieces++;
        if (keptPieces == pieces) return (verts, norms, tris, 0, 0);

        var used = new bool[verts.Count];
        var outT = new List<(int A, int B, int C)>();
        foreach (var t in tris)
            if (Kept(Root(t.A))) { outT.Add(t); used[t.A] = used[t.B] = used[t.C] = true; }
        var to = new int[verts.Count];
        var outV = new List<(double X, double Y, double Z)>();
        var outN = new List<(double X, double Y, double Z)>();
        for (int i = 0; i < verts.Count; i++)
        {
            if (!used[i]) continue;
            to[i] = outV.Count;
            outV.Add(verts[i]);
            outN.Add(norms[i]);
        }
        for (int i = 0; i < outT.Count; i++) outT[i] = (to[outT[i].A], to[outT[i].B], to[outT[i].C]);
        return (outV, outN, outT, pieces - keptPieces, tris.Count - outT.Count);
    }
}
