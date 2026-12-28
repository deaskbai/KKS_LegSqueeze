using System;
using System.Collections.Generic;
using UnityEngine;

namespace KKS.LegSqueeze
{
    /// <summary>
    /// Runtime mesh helpers: bake current blend shapes, then subdivide every
    /// triangle once (1 -> 4) while interpolating skin weights, UVs and normals.
    /// </summary>
    internal static class MeshSubdivider
    {
        public static void BakeBlendShapes(Mesh mesh, SkinnedMeshRenderer smr)
        {
            int shapeCount = mesh.blendShapeCount;
            if (shapeCount == 0 || smr == null)
                return;

            Vector3[] verts = mesh.vertices;
            if (verts == null || verts.Length == 0)
                return;

            for (int shape = 0; shape < shapeCount; shape++)
            {
                float weight = smr.GetBlendShapeWeight(shape);
                if (Mathf.Approximately(weight, 0f))
                    continue;

                int frameCount = mesh.GetBlendShapeFrameCount(shape);
                if (frameCount <= 0)
                    continue;

                // Body sliders are single-frame shapes; using frame 0 is enough.
                Vector3[] deltaVerts = new Vector3[verts.Length];
                Vector3[] deltaNormals = new Vector3[verts.Length];
                Vector3[] deltaTangents = new Vector3[verts.Length];
                mesh.GetBlendShapeFrameVertices(shape, 0, deltaVerts, deltaNormals, deltaTangents);

                float scale = weight / 100f;
                for (int i = 0; i < verts.Length; i++)
                    verts[i] += deltaVerts[i] * scale;
            }

            mesh.vertices = verts;
            mesh.ClearBlendShapes();
        }

        public static bool SubdivideThighs(Mesh mesh, Transform[] bones,
            Func<Vector3, Vector3, bool> intersects = null, LegSqueezeSettings active = null)
        {
            if (mesh == null || bones == null) return false;
            Vector3[] vertices = mesh.vertices;
            BoneWeight[] weights = mesh.boneWeights;
            if (weights == null || weights.Length != vertices.Length) return false;

            var thighs = new HashSet<int>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                string name = bones[i].name;
                if (name.IndexOf("thigh", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (active != null && ((!active.LeftLegEnabled && name.EndsWith("_L", StringComparison.OrdinalIgnoreCase)) ||
                    (!active.RightLegEnabled && name.EndsWith("_R", StringComparison.OrdinalIgnoreCase)))) continue;
                thighs.Add(i);
            }

            // Match duplicated vertices at UV seams and split shared boundary edges consistently.
            var region = new HashSet<Vector3>();
            for (int i = 0; i < weights.Length; i++)
            {
                BoneWeight w = weights[i];
                if ((w.weight0 > 0f && thighs.Contains(w.boneIndex0)) ||
                    (w.weight1 > 0f && thighs.Contains(w.boneIndex1)) ||
                    (w.weight2 > 0f && thighs.Contains(w.boneIndex2)) ||
                    (w.weight3 > 0f && thighs.Contains(w.boneIndex3)))
                    region.Add(vertices[i]);
            }
            return region.Count > 0 && Subdivide(mesh, (a, b) =>
                (region.Contains(a) || region.Contains(b)) && (intersects == null || intersects(a, b)));
        }

        public static bool SubdivideLongitudinal(Mesh mesh, Func<Vector3, Vector3, bool> edgeSplit)
        {
            return Subdivide(mesh, edgeSplit);
        }

        private static bool Subdivide(Mesh mesh, Func<Vector3, Vector3, bool> edgeSplit)
        {
            if (mesh == null)
                return false;

            Vector3[] verts = mesh.vertices;
            if (verts == null || verts.Length == 0)
                return false;

            int oldCount = verts.Length;
            Vector3[] normals = mesh.normals;
            Vector4[] tangents = mesh.tangents;
            Vector2[] uv = mesh.uv;
            Vector2[] uv2 = mesh.uv2;
            Vector2[] uv3 = mesh.uv3;
            Vector2[] uv4 = mesh.uv4;
            Color[] colors = mesh.colors;
            Color32[] colors32 = mesh.colors32;
            BoneWeight[] weights = mesh.boneWeights;
            Matrix4x4[] bindposes = mesh.bindposes;

            bool hasNormals = normals != null && normals.Length == oldCount;
            bool hasTangents = tangents != null && tangents.Length == oldCount;
            bool hasUv = uv != null && uv.Length == oldCount;
            bool hasUv2 = uv2 != null && uv2.Length == oldCount;
            bool hasUv3 = uv3 != null && uv3.Length == oldCount;
            bool hasUv4 = uv4 != null && uv4.Length == oldCount;
            bool hasColors = colors != null && colors.Length == oldCount;
            bool hasColors32 = colors32 != null && colors32.Length == oldCount;
            bool hasWeights = weights != null && weights.Length == oldCount;

            int subMeshCount = mesh.subMeshCount;
            int[][] oldTris = new int[subMeshCount][];
            for (int s = 0; s < subMeshCount; s++)
                oldTris[s] = mesh.GetTriangles(s);

            Dictionary<long, int> edgeMap = new Dictionary<long, int>();
            List<int> edgeA = new List<int>();
            List<int> edgeB = new List<int>();

            for (int s = 0; s < subMeshCount; s++)
            {
                int[] tris = oldTris[s];
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    AddEdge(tris[i], tris[i + 1], verts, edgeSplit, edgeMap, edgeA, edgeB, oldCount);
                    AddEdge(tris[i + 1], tris[i + 2], verts, edgeSplit, edgeMap, edgeA, edgeB, oldCount);
                    AddEdge(tris[i + 2], tris[i], verts, edgeSplit, edgeMap, edgeA, edgeB, oldCount);
                }
            }

            if (edgeA.Count == 0) return false;
            int newCount = oldCount + edgeA.Count;
            Vector3[] newVerts = new Vector3[newCount];
            Array.Copy(verts, newVerts, oldCount);
            Vector3[] newNormals = hasNormals ? new Vector3[newCount] : null;
            Vector4[] newTangents = hasTangents ? new Vector4[newCount] : null;
            Vector2[] newUv = hasUv ? new Vector2[newCount] : null;
            Vector2[] newUv2 = hasUv2 ? new Vector2[newCount] : null;
            Vector2[] newUv3 = hasUv3 ? new Vector2[newCount] : null;
            Vector2[] newUv4 = hasUv4 ? new Vector2[newCount] : null;
            Color[] newColors = hasColors ? new Color[newCount] : null;
            Color32[] newColors32 = hasColors32 ? new Color32[newCount] : null;
            BoneWeight[] newWeights = hasWeights ? new BoneWeight[newCount] : null;

            if (hasNormals) Array.Copy(normals, newNormals, oldCount);
            if (hasTangents) Array.Copy(tangents, newTangents, oldCount);
            if (hasUv) Array.Copy(uv, newUv, oldCount);
            if (hasUv2) Array.Copy(uv2, newUv2, oldCount);
            if (hasUv3) Array.Copy(uv3, newUv3, oldCount);
            if (hasUv4) Array.Copy(uv4, newUv4, oldCount);
            if (hasColors) Array.Copy(colors, newColors, oldCount);
            if (hasColors32) Array.Copy(colors32, newColors32, oldCount);
            if (hasWeights) Array.Copy(weights, newWeights, oldCount);

            for (int e = 0; e < edgeA.Count; e++)
            {
                int a = edgeA[e];
                int b = edgeB[e];
                int idx = oldCount + e;

                newVerts[idx] = (verts[a] + verts[b]) * 0.5f;

                if (hasNormals)
                    newNormals[idx] = (normals[a] + normals[b]).normalized;

                if (hasTangents)
                {
                    Vector3 xyz = new Vector3(
                        tangents[a].x + tangents[b].x,
                        tangents[a].y + tangents[b].y,
                        tangents[a].z + tangents[b].z).normalized;
                    float w = tangents[a].w;
                    newTangents[idx] = new Vector4(xyz.x, xyz.y, xyz.z, w);
                }

                if (hasUv) newUv[idx] = (uv[a] + uv[b]) * 0.5f;
                if (hasUv2) newUv2[idx] = (uv2[a] + uv2[b]) * 0.5f;
                if (hasUv3) newUv3[idx] = (uv3[a] + uv3[b]) * 0.5f;
                if (hasUv4) newUv4[idx] = (uv4[a] + uv4[b]) * 0.5f;
                if (hasColors) newColors[idx] = (colors[a] + colors[b]) * 0.5f;
                if (hasColors32) newColors32[idx] = AverageColor32(colors32[a], colors32[b]);
                if (hasWeights) newWeights[idx] = MergeWeights(weights[a], weights[b]);
            }

            int[][] newTris = new int[subMeshCount][];
            for (int s = 0; s < subMeshCount; s++)
            {
                int[] tris = oldTris[s];
                List<int> result = new List<int>(tris.Length * 4);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int a = tris[i];
                    int b = tris[i + 1];
                    int c = tris[i + 2];

                    int ab, bc, ca;
                    bool hasAb = TryGetMidpoint(a, b, edgeMap, out ab);
                    bool hasBc = TryGetMidpoint(b, c, edgeMap, out bc);
                    bool hasCa = TryGetMidpoint(c, a, edgeMap, out ca);

                    if (!hasAb && !hasBc && !hasCa)
                    {
                        result.Add(a); result.Add(b); result.Add(c);
                    }
                    else if (hasAb && !hasBc && !hasCa)
                    {
                        result.Add(a); result.Add(ab); result.Add(c);
                        result.Add(ab); result.Add(b); result.Add(c);
                    }
                    else if (!hasAb && hasBc && !hasCa)
                    {
                        result.Add(a); result.Add(b); result.Add(bc);
                        result.Add(a); result.Add(bc); result.Add(c);
                    }
                    else if (!hasAb && !hasBc && hasCa)
                    {
                        result.Add(a); result.Add(b); result.Add(ca);
                        result.Add(ca); result.Add(b); result.Add(c);
                    }
                    else if (hasAb && hasBc && !hasCa)
                    {
                        result.Add(a); result.Add(ab); result.Add(c);
                        result.Add(ab); result.Add(b); result.Add(bc);
                        result.Add(ab); result.Add(bc); result.Add(c);
                    }
                    else if (!hasAb && hasBc && hasCa)
                    {
                        result.Add(a); result.Add(b); result.Add(bc);
                        result.Add(a); result.Add(bc); result.Add(ca);
                        result.Add(ca); result.Add(bc); result.Add(c);
                    }
                    else if (hasAb && !hasBc && hasCa)
                    {
                        result.Add(a); result.Add(ab); result.Add(ca);
                        result.Add(ab); result.Add(b); result.Add(c);
                        result.Add(ab); result.Add(c); result.Add(ca);
                    }
                    else
                    {
                        result.Add(a); result.Add(ab); result.Add(ca);
                        result.Add(ab); result.Add(b); result.Add(bc);
                        result.Add(ca); result.Add(bc); result.Add(c);
                        result.Add(ab); result.Add(bc); result.Add(ca);
                    }
                }
                newTris[s] = result.ToArray();
            }

            mesh.Clear();
            mesh.indexFormat = newCount > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.vertices = newVerts;
            if (hasNormals) mesh.normals = newNormals;
            if (hasTangents) mesh.tangents = newTangents;
            if (hasUv) mesh.uv = newUv;
            if (hasUv2) mesh.uv2 = newUv2;
            if (hasUv3) mesh.uv3 = newUv3;
            if (hasUv4) mesh.uv4 = newUv4;
            if (hasColors) mesh.colors = newColors;
            if (hasColors32) mesh.colors32 = newColors32;
            if (hasWeights) mesh.boneWeights = newWeights;
            mesh.bindposes = bindposes;

            mesh.subMeshCount = subMeshCount;
            for (int s = 0; s < subMeshCount; s++)
                mesh.SetTriangles(newTris[s], s, false);

            if (!hasNormals)
                mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return true;
        }

        private static Color32 AverageColor32(Color32 a, Color32 b)
        {
            return new Color32(
                (byte)((a.r + b.r) / 2),
                (byte)((a.g + b.g) / 2),
                (byte)((a.b + b.b) / 2),
                (byte)((a.a + b.a) / 2));
        }

        private static void AddEdge(int a, int b, Vector3[] verts,
            Func<Vector3, Vector3, bool> edgeSplit,
            Dictionary<long, int> map, List<int> edgeA, List<int> edgeB, int oldCount)
        {
            int min = Mathf.Min(a, b);
            int max = Mathf.Max(a, b);
            long key = ((long)min << 32) | (uint)max;
            if (map.ContainsKey(key))
                return;

            if (edgeSplit != null && !edgeSplit(verts[a], verts[b]))
                return;

            map[key] = oldCount + edgeA.Count;
            edgeA.Add(min);
            edgeB.Add(max);
        }

        private static bool TryGetMidpoint(int a, int b, Dictionary<long, int> map, out int index)
        {
            int min = Mathf.Min(a, b);
            int max = Mathf.Max(a, b);
            long key = ((long)min << 32) | (uint)max;
            return map.TryGetValue(key, out index);
        }

        private static BoneWeight MergeWeights(BoneWeight a, BoneWeight b)
        {
            int[] indices = new int[8];
            float[] values = new float[8];
            int count = 0;

            AddWeight(indices, values, ref count, a.boneIndex0, a.weight0 * 0.5f);
            AddWeight(indices, values, ref count, a.boneIndex1, a.weight1 * 0.5f);
            AddWeight(indices, values, ref count, a.boneIndex2, a.weight2 * 0.5f);
            AddWeight(indices, values, ref count, a.boneIndex3, a.weight3 * 0.5f);
            AddWeight(indices, values, ref count, b.boneIndex0, b.weight0 * 0.5f);
            AddWeight(indices, values, ref count, b.boneIndex1, b.weight1 * 0.5f);
            AddWeight(indices, values, ref count, b.boneIndex2, b.weight2 * 0.5f);
            AddWeight(indices, values, ref count, b.boneIndex3, b.weight3 * 0.5f);

            // Keep the four largest influences.
            for (int i = 0; i < count - 1; i++)
            {
                for (int j = i + 1; j < count; j++)
                {
                    if (values[j] > values[i])
                    {
                        float tv = values[i]; values[i] = values[j]; values[j] = tv;
                        int ti = indices[i]; indices[i] = indices[j]; indices[j] = ti;
                    }
                }
            }

            float sum = 0f;
            int keep = Mathf.Min(4, count);
            for (int i = 0; i < keep; i++)
                sum += values[i];

            BoneWeight result = new BoneWeight();
            if (sum <= 1e-6f)
                return a;

            result.boneIndex0 = indices[0]; result.weight0 = values[0] / sum;
            result.boneIndex1 = keep > 1 ? indices[1] : 0; result.weight1 = keep > 1 ? values[1] / sum : 0f;
            result.boneIndex2 = keep > 2 ? indices[2] : 0; result.weight2 = keep > 2 ? values[2] / sum : 0f;
            result.boneIndex3 = keep > 3 ? indices[3] : 0; result.weight3 = keep > 3 ? values[3] / sum : 0f;
            return result;
        }

        private static void AddWeight(int[] indices, float[] values, ref int count, int index, float weight)
        {
            if (weight <= 0f || index < 0)
                return;

            for (int i = 0; i < count; i++)
            {
                if (indices[i] == index)
                {
                    values[i] += weight;
                    return;
                }
            }

            if (count >= indices.Length)
                return;

            indices[count] = index;
            values[count] = weight;
            count++;
        }
    }
}
