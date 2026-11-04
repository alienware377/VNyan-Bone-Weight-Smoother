using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace VNyanBoneWeightSmoother
{
    [Serializable]
    public struct SmoothingConfig
    {
        // A vertex counts as a "hard boundary" for a bone when its weight is at
        // least this value while a neighbouring vertex has zero weight for the
        // same bone. Exposed as the Boundary threshold slider (default 0.03).
        public float boundaryThreshold;

        // How many edge-hops outward from a detected boundary we allow the
        // smoothing to touch. Larger = softer falloff across more vertices.
        public int smoothRadius;

        // Diffusion passes. Each pass blends a vertex toward its neighbours.
        public int iterations;

        // Blend strength per pass, 0..1.
        public float lambda;

        // Cap on bones per vertex after smoothing. Set >4 to allow the smooth
        // gradients to survive instead of being truncated back to 4.
        public int maxBonesPerVertex;

        // Weights below this are pruned and the vertex re-normalised.
        public float minWeight;

        // Vertices within this distance (metres) are treated as the same point
        // so seams (split verts) smooth together instead of tearing.
        public float weldEpsilon;

        // When true, vertices that sit on a non-manifold edge (an edge shared by
        // 3+ triangles in the source mesh) are frozen and never smoothed, so bad
        // topology can't bleed weights between the sheets that meet there.
        public bool protectNonManifold;

        public static SmoothingConfig Default => new SmoothingConfig
        {
            boundaryThreshold = 0.03f,
            smoothRadius = 3,
            iterations = 4,
            lambda = 0.5f,
            maxBonesPerVertex = 8,
            minWeight = 0.0005f,
            weldEpsilon = 1e-5f,
            protectNonManifold = true
        };
    }

    public struct SmoothingResult
    {
        public bool changed;
        public int vertexCount;
        public int boundaryVertices;   // seed verts that triggered smoothing
        public int affectedVertices;   // verts whose weights were rewritten
        public int nonManifoldVertices; // verts frozen for sitting on bad topology
        public int maxBonesObserved;   // max bones/vertex after smoothing
        public string message;
    }

    /// <summary>
    /// Pure-Unity weight smoother. No VNyan dependency, so it can be unit-tested
    /// or reused outside the plugin wrapper.
    /// </summary>
    public static class BoneWeightSmoother
    {
        public static SmoothingResult Smooth(SkinnedMeshRenderer smr, SmoothingConfig cfg)
        {
            var result = new SmoothingResult();

            if (smr == null || smr.sharedMesh == null)
            {
                result.message = "No mesh on renderer.";
                return result;
            }

            Mesh src = smr.sharedMesh;

            if (!src.isReadable)
            {
                result.message = $"Mesh '{src.name}' is not CPU-readable; cannot smooth.";
                return result;
            }

            int vertexCount = src.vertexCount;
            result.vertexCount = vertexCount;

            // GetBonesPerVertex / GetAllBoneWeights return NativeArray views into
            // internal mesh memory. Do not dispose them; copy out immediately.
            byte[] bonesPerVertex;
            BoneWeight1[] flatWeights;
            {
                var bpvView = src.GetBonesPerVertex();
                var bwView = src.GetAllBoneWeights();
                if (bpvView.Length == 0)
                {
                    result.message = "Mesh has no skin weights.";
                    return result;
                }
                bonesPerVertex = bpvView.ToArray();
                flatWeights = bwView.ToArray();
            }

            // Expand the flat (vertex -> N sorted weights) layout into a sparse
            // per-vertex map: boneIndex -> weight.
            var vertWeights = new Dictionary<int, float>[vertexCount];
            {
                int offset = 0;
                for (int v = 0; v < vertexCount; v++)
                {
                    int n = bonesPerVertex[v];
                    var d = new Dictionary<int, float>(n);
                    for (int k = 0; k < n; k++)
                    {
                        BoneWeight1 bw = flatWeights[offset + k];
                        if (bw.weight > 0f)
                            d[bw.boneIndex] = bw.weight;
                    }
                    vertWeights[v] = d;
                    offset += n;
                }
            }

            Vector3[] positions = src.vertices;

            // --- Weld duplicate positions (seam handling) -------------------
            int[] weldOf = new int[vertexCount];
            var weldLookup = new Dictionary<Vector3Int, int>(vertexCount);
            var weldMembers = new List<List<int>>();
            float invEps = 1f / Mathf.Max(cfg.weldEpsilon, 1e-7f);
            for (int v = 0; v < vertexCount; v++)
            {
                Vector3 p = positions[v];
                var key = new Vector3Int(
                    Mathf.RoundToInt(p.x * invEps),
                    Mathf.RoundToInt(p.y * invEps),
                    Mathf.RoundToInt(p.z * invEps));
                if (!weldLookup.TryGetValue(key, out int wid))
                {
                    wid = weldMembers.Count;
                    weldLookup[key] = wid;
                    weldMembers.Add(new List<int>());
                }
                weldOf[v] = wid;
                weldMembers[wid].Add(v);
            }
            int weldCount = weldMembers.Count;

            // --- Aggregate weights per welded vertex (average of members) ---
            var weldWeights = new Dictionary<int, float>[weldCount];
            for (int w = 0; w < weldCount; w++)
            {
                var members = weldMembers[w];
                var acc = new Dictionary<int, float>();
                foreach (int vi in members)
                    foreach (var kv in vertWeights[vi])
                        acc[kv.Key] = acc.TryGetValue(kv.Key, out float ex) ? ex + kv.Value : kv.Value;
                float inv = 1f / members.Count;
                var keys = new List<int>(acc.Keys);
                foreach (int b in keys) acc[b] *= inv;
                weldWeights[w] = acc;
            }

            // --- Build welded adjacency from triangles -----------------------
            var neighbors = new HashSet<int>[weldCount];
            for (int w = 0; w < weldCount; w++) neighbors[w] = new HashSet<int>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tris = src.GetTriangles(s);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = weldOf[tris[t]];
                    int b = weldOf[tris[t + 1]];
                    int c = weldOf[tris[t + 2]];
                    if (a != b) { neighbors[a].Add(b); neighbors[b].Add(a); }
                    if (b != c) { neighbors[b].Add(c); neighbors[c].Add(b); }
                    if (a != c) { neighbors[a].Add(c); neighbors[c].Add(a); }
                }
            }

            // --- Freeze vertices on non-manifold edges ----------------------
            // A non-manifold edge is shared by 3+ triangles. We count faces per
            // edge on the original (unwelded) topology so that ordinary UV/seam
            // splits (boundary edges, 1 face each side) are not mistaken for bad
            // topology. Any welded vertex containing such a raw vertex is frozen.
            var frozen = new bool[weldCount];
            int frozenCount = 0;
            if (cfg.protectNonManifold)
            {
                var edgeFaces = new Dictionary<long, int>();
                for (int s = 0; s < src.subMeshCount; s++)
                {
                    int[] tris = src.GetTriangles(s);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        CountEdge(edgeFaces, tris[t], tris[t + 1]);
                        CountEdge(edgeFaces, tris[t + 1], tris[t + 2]);
                        CountEdge(edgeFaces, tris[t], tris[t + 2]);
                    }
                }

                for (int s = 0; s < src.subMeshCount; s++)
                {
                    int[] tris = src.GetTriangles(s);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        FreezeIfNonManifold(edgeFaces, weldOf, frozen, tris[t], tris[t + 1]);
                        FreezeIfNonManifold(edgeFaces, weldOf, frozen, tris[t + 1], tris[t + 2]);
                        FreezeIfNonManifold(edgeFaces, weldOf, frozen, tris[t], tris[t + 2]);
                    }
                }
                for (int w = 0; w < weldCount; w++) if (frozen[w]) frozenCount++;
            }
            result.nonManifoldVertices = frozenCount;

            // --- Detect hard boundaries (weight >= threshold next to a zero weight) ---
            var active = new bool[weldCount];
            var frontier = new List<int>();
            for (int w = 0; w < weldCount; w++)
            {
                if (frozen[w]) continue;   // never seed on non-manifold topology
                bool isBoundary = false;
                foreach (var kv in weldWeights[w])
                {
                    if (kv.Value < cfg.boundaryThreshold) continue;
                    int bone = kv.Key;
                    foreach (int u in neighbors[w])
                    {
                        if (!weldWeights[u].TryGetValue(bone, out float uw) || uw <= 0f)
                        {
                            isBoundary = true;
                            break;
                        }
                    }
                    if (isBoundary) break;
                }
                if (isBoundary)
                {
                    active[w] = true;
                    frontier.Add(w);
                }
            }
            result.boundaryVertices = frontier.Count;

            if (frontier.Count == 0)
            {
                result.message = "No choppy boundaries found; nothing to smooth.";
                return result;
            }

            // Expand the active region outward so smoothing has room to blend.
            var current = frontier;
            for (int r = 0; r < cfg.smoothRadius; r++)
            {
                var next = new List<int>();
                foreach (int w in current)
                    foreach (int u in neighbors[w])
                        if (!active[u] && !frozen[u]) { active[u] = true; next.Add(u); }
                if (next.Count == 0) break;
                current = next;
            }

            // --- Iterative Laplacian diffusion over the active set ----------
            float lambda = Mathf.Clamp01(cfg.lambda);
            for (int iter = 0; iter < cfg.iterations; iter++)
            {
                var snapshot = weldWeights;
                var next = new Dictionary<int, float>[weldCount];
                for (int w = 0; w < weldCount; w++)
                {
                    if (!active[w]) { next[w] = snapshot[w]; continue; }

                    var nbrs = neighbors[w];
                    int nbrCount = nbrs.Count;

                    // Union of bones present on this vertex or any neighbour.
                    var bones = new HashSet<int>(snapshot[w].Keys);
                    foreach (int u in nbrs)
                        foreach (int b in snapshot[u].Keys) bones.Add(b);

                    var updated = new Dictionary<int, float>(bones.Count);
                    foreach (int b in bones)
                    {
                        float cur = snapshot[w].TryGetValue(b, out float cw) ? cw : 0f;
                        float sum = 0f;
                        if (nbrCount > 0)
                        {
                            foreach (int u in nbrs)
                                sum += snapshot[u].TryGetValue(b, out float uw) ? uw : 0f;
                            sum /= nbrCount;
                        }
                        float val = (1f - lambda) * cur + lambda * sum;
                        if (val > 0f) updated[b] = val;
                    }
                    Normalize(updated);
                    next[w] = updated;
                }
                weldWeights = next;
            }

            // --- Prune + cap + re-normalise the active vertices -------------
            int maxBonesObserved = 0;
            int affectedWelds = 0;
            for (int w = 0; w < weldCount; w++)
            {
                if (!active[w]) { maxBonesObserved = Math.Max(maxBonesObserved, weldWeights[w].Count); continue; }
                PruneAndCap(weldWeights[w], cfg.minWeight, cfg.maxBonesPerVertex);
                Normalize(weldWeights[w]);
                maxBonesObserved = Math.Max(maxBonesObserved, weldWeights[w].Count);
                affectedWelds++;
            }
            result.maxBonesObserved = maxBonesObserved;

            // --- Scatter welded results back to every original vertex -------
            int affectedVerts = 0;
            var outBpv = new NativeArray<byte>(vertexCount, Allocator.Temp);
            var flatOut = new List<BoneWeight1>(flatWeights.Length);
            var tmp = new List<KeyValuePair<int, float>>();
            for (int v = 0; v < vertexCount; v++)
            {
                int w = weldOf[v];
                if (active[w]) affectedVerts++;

                tmp.Clear();
                foreach (var kv in weldWeights[w]) tmp.Add(kv);
                // SetBoneWeights requires per-vertex weights sorted descending.
                tmp.Sort((x, y) => y.Value.CompareTo(x.Value));

                int n = tmp.Count;
                if (n == 0)
                {
                    // Degenerate fallback: bind fully to bone 0.
                    outBpv[v] = 1;
                    flatOut.Add(new BoneWeight1 { boneIndex = 0, weight = 1f });
                    continue;
                }
                outBpv[v] = (byte)Mathf.Min(n, 255);
                for (int k = 0; k < n; k++)
                    flatOut.Add(new BoneWeight1 { boneIndex = tmp[k].Key, weight = tmp[k].Value });
            }
            result.affectedVertices = affectedVerts;

            var outWeights = new NativeArray<BoneWeight1>(flatOut.Count, Allocator.Temp);
            for (int i = 0; i < flatOut.Count; i++) outWeights[i] = flatOut[i];

            // Clone before writing so we never mutate a shared/source asset.
            Mesh clone = UnityEngine.Object.Instantiate(src);
            clone.name = src.name + " (smoothed weights)";
            clone.SetBoneWeights(outBpv, outWeights);
            smr.sharedMesh = clone;

            outBpv.Dispose();
            outWeights.Dispose();

            // Let the renderer use more than 4 influences if we produced them.
            if (maxBonesObserved > 4)
            {
                if (QualitySettings.skinWeights != SkinWeights.Unlimited)
                    QualitySettings.skinWeights = SkinWeights.Unlimited;
                smr.quality = SkinQuality.Auto; // Auto follows the global setting
            }

            result.changed = true;
            result.message =
                $"Smoothed '{src.name}': {result.boundaryVertices} boundary verts, " +
                $"{affectedVerts} verts rewritten, up to {maxBonesObserved} bones/vertex" +
                (frozenCount > 0 ? $", {frozenCount} non-manifold verts protected." : ".");
            return result;
        }

        // Pack an undirected raw-vertex edge into a stable 64-bit key (min<<32|max).
        static long EdgeKey(int i, int j)
        {
            int lo = i < j ? i : j;
            int hi = i < j ? j : i;
            return ((long)lo << 32) | (uint)hi;
        }

        static void CountEdge(Dictionary<long, int> edgeFaces, int i, int j)
        {
            if (i == j) return;
            long k = EdgeKey(i, j);
            edgeFaces[k] = edgeFaces.TryGetValue(k, out int c) ? c + 1 : 1;
        }

        // If the raw edge is shared by 3+ faces, freeze the welds of both endpoints.
        static void FreezeIfNonManifold(Dictionary<long, int> edgeFaces, int[] weldOf, bool[] frozen, int i, int j)
        {
            if (i == j) return;
            if (edgeFaces.TryGetValue(EdgeKey(i, j), out int c) && c >= 3)
            {
                frozen[weldOf[i]] = true;
                frozen[weldOf[j]] = true;
            }
        }

        static void Normalize(Dictionary<int, float> w)
        {
            float sum = 0f;
            foreach (var kv in w) sum += kv.Value;
            if (sum <= 0f) return;
            float inv = 1f / sum;
            var keys = new List<int>(w.Keys);
            foreach (int b in keys) w[b] *= inv;
        }

        static void PruneAndCap(Dictionary<int, float> w, float minWeight, int maxBones)
        {
            // Drop near-zero influences.
            var small = new List<int>();
            foreach (var kv in w) if (kv.Value < minWeight) small.Add(kv.Key);
            foreach (int b in small) w.Remove(b);

            if (maxBones > 0 && w.Count > maxBones)
            {
                var ordered = new List<KeyValuePair<int, float>>(w);
                ordered.Sort((x, y) => y.Value.CompareTo(x.Value));
                w.Clear();
                for (int i = 0; i < maxBones; i++) w[ordered[i].Key] = ordered[i].Value;
            }
        }
    }
}
