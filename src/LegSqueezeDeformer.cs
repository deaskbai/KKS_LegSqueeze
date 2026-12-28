using System;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;

namespace KKS.LegSqueeze
{
    /// <summary>
    /// 负责找到身体网格、缓存原始顶点、按腿骨局部坐标施加径向位移。
    /// v0.1 只处理两条大腿的身体网格；丝袜/衣服网格留到后续。
    /// </summary>
    public sealed class LegSqueezeDeformer : IDisposable
    {
        private const float ThighWeightThreshold = 0.25f;
        private const int SmoothPasses = 3;

        private struct LegFrame
        {
            public Vector3 Origin;
            public Vector3 Axis;
            public float Length;
        }

        private sealed class LegData
        {
            public int Side;
            public int[] ThighBones;
            public Vector3 OriginMesh;
            public Vector3 AxisMesh;
            public float BoneLength;
            public readonly float[] Radii = new float[LegSqueezeProfile.ProfileBins];
            public readonly LegSqueezeProfile Profile = new LegSqueezeProfile();
        }

        private struct VertexBinding
        {
            public int Leg;
            public Vector3 DirMesh;
            public float S;
        }

        private readonly ChaControl _cha;
        private readonly ManualLogSource _log;

        private SkinnedMeshRenderer _smr;
        private Mesh _mesh;
        private Mesh _originalSharedMesh;
        private Vector3[] _positions, _scratch;
        private Vector3[] _origVerts;
        private Vector3[] _origNormals;
        private BoneWeight[] _weights;
        private Matrix4x4[] _bindposes;
        private Transform[] _bones;
        private LegData[] _legs;
        private VertexBinding[] _bindings;
        private int[][] _neighbors;
        private List<int>[] _weldGroups;
        private readonly List<ClothingMesh> _clothing = new List<ClothingMesh>();
        private bool _subdivided;
        private bool _valid;

        public bool IsValid => _valid;
        public bool Subdivided => _subdivided;
        public int SubdivisionLevel { get; private set; }
        public SkinnedMeshRenderer BodyRenderer => _smr;
        public Mesh CurrentMesh => _mesh;
        public long ClothingSignature { get; private set; }
        public float ThighLength
        {
            get
            {
                if (_legs == null) return 0f;
                if (_legs[0] != null) return _legs[0].BoneLength;
                if (_legs[1] != null) return _legs[1].BoneLength;
                return 0f;
            }
        }

        public int LegCount => _legs != null ? _legs.Length : 0;

        public Vector3 GetLegOrigin(int leg)
        {
            return _legs != null && leg >= 0 && leg < _legs.Length && _legs[leg] != null
                ? _legs[leg].OriginMesh
                : Vector3.zero;
        }

        public Vector3 GetLegAxis(int leg)
        {
            return _legs != null && leg >= 0 && leg < _legs.Length && _legs[leg] != null
                ? _legs[leg].AxisMesh
                : Vector3.up;
        }

        public float GetLegLength(int leg)
        {
            return _legs != null && leg >= 0 && leg < _legs.Length && _legs[leg] != null
                ? _legs[leg].BoneLength
                : 0f;
        }

        public float GetLegRadius(int leg, float s)
        {
            return _legs != null && leg >= 0 && leg < _legs.Length && _legs[leg] != null
                ? _legs[leg].Profile.Radius(s)
                : 0f;
        }

        public float EvaluateDisp(int leg, float s)
        {
            return _legs != null && leg >= 0 && leg < _legs.Length && _legs[leg] != null
                ? _legs[leg].Profile.AxialDisp(s)
                : 0f;
        }

        private readonly LegSqueezeSettings _settings;
        internal readonly HashSet<SkinnedMeshRenderer> Following = new HashSet<SkinnedMeshRenderer>();
        private readonly List<SkinnedMeshRenderer> _forcedSources = new List<SkinnedMeshRenderer>();
        private int _stockingSlots;
        private bool _visibleAtApply;

        private bool ClothingVisible()
        {
            var states = _cha.fileStatus?.clothesState;
            // Maker presets update the nine clothing slots but can leave accessories enabled.
            if (states != null && states.Length >= 9)
            {
                bool naked = true;
                for (int i = 0; i < 9; i++)
                    if (states[i] != 3) { naked = false; break; }
                if (naked) return false;
            }
            foreach (var r in _forcedSources)
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) return true;

            var clothes = _cha.objClothes;
            for (int slot = 5; slot <= 6; slot++)
            {
                if ((_stockingSlots & (1 << slot)) == 0) continue;
                if (states != null && slot < states.Length && states[slot] == 3) continue;
                var root = clothes != null && slot < clothes.Length ? clothes[slot] : null;
                if (root != null && root.activeInHierarchy) return true;
            }
            // Keep standalone deformation available on outfits without stockings.
            return _stockingSlots == 0 && _forcedSources.Count == 0;
        }

        internal void UpdateVisibility(LegSqueezeSettings settings)
        {
            if (_valid && settings.Enabled && _subdivided && _visibleAtApply != ClothingVisible())
                Apply(settings);
        }

        public LegSqueezeDeformer(ChaControl cha, ManualLogSource log, LegSqueezeSettings settings)
        {
            _settings = settings;
            _cha = cha;
            _log = log;
        }

        private bool _dynamic;
        private float _start, _end;

        private void SetWindow(float length)
        {
            // ApplyLocalAnchors runs after Refresh. Resolve the same saved distances here.
            var s = _settings.Clone();
            s.Clamp();
            float center = s.BandCenterLocal > 0f ? Mathf.Clamp(s.BandCenterLocal / length, 0.01f, 0.99f) : s.BandCenter;
            float width = s.BandWidthLocal > 0f ? Mathf.Clamp(s.BandWidthLocal / length, 0.02f, 0.25f) : s.BandWidth;
            s.BandCenter = center;
            s.BandWidth = width;
            s = CurveShape.Resolve(s);
            float topPeak = s.PeakDist, botPeak = s.LowerPeakDist;
            float topReach = Mathf.Max(topPeak + 0.0001f, s.Reach);
            float botReach = Mathf.Max(botPeak + 0.0001f, s.LowerReach);
            // Even a disabled bulge can have a negative shoulder up to the peak.
            _start = center - width * 0.5f - (s.UpperBulgeEnabled ? topReach : topPeak);
            _end = center + width * 0.5f + (s.LowerBulgeEnabled ? botReach : botPeak);
        }

        private bool Intersects(LegFrame[] frames, Vector3 a, Vector3 b, float pad)
        {
            for (int i = 0; i < frames.Length; i++)
            {
                var f = frames[i];
                if (!_settings.IsLegEnabled(i) || f.Length <= 0f) continue;
                float u = Vector3.Dot(a - f.Origin, f.Axis) / f.Length;
                float v = Vector3.Dot(b - f.Origin, f.Axis) / f.Length;
                if (Mathf.Max(u, v) >= _start - pad && Mathf.Min(u, v) <= _end + pad) return true;
            }
            return false;
        }

        private void Refine(Mesh mesh, Transform[] bones, int levels, LegFrame[] body,
            LegFrame[] local, Matrix4x4 toBody)
        {
            levels = Mathf.Min(levels, 3);
            if (_dynamic && !_settings.LeftLegEnabled && !_settings.RightLegEnabled) return;
            for (int level = 0; level < levels; level++)
            {
                if (!_dynamic)
                {
                    if (!MeshSubdivider.SubdivideThighs(mesh, bones)) break;
                    continue;
                }
                // Leave room for radius sampling and normal smoothing. Coarser passes
                // extend farther so that density drops gradually outside the band.
                float pad = 4f / (LegSqueezeProfile.ProfileBins - 1) + 0.045f * (levels - level - 1);
                bool InRange(Vector3 a, Vector3 b)
                {
                    if (local == null) return Intersects(body, a, b, pad);
                    // Binding selects the space after subdivision. Cover both possibilities.
                    return Intersects(local, a, b, pad) ||
                        Intersects(body, toBody.MultiplyPoint3x4(a), toBody.MultiplyPoint3x4(b), pad);
                }
                if (!MeshSubdivider.SubdivideThighs(mesh, bones, InRange, _settings)) break;
            }
        }

        private AdaptiveProfile[] _adaptive;

        private void PrepareAdaptive()
        {
            var s = _settings.Clone();
            float length = ThighLength;
            if (s.BandCenterLocal > 0f) s.BandCenter = s.BandCenterLocal / length;
            if (s.BandWidthLocal > 0f) s.BandWidth = s.BandWidthLocal / length;
            _adaptive = new AdaptiveProfile[2];
            for (int i = 0; i < 2; i++)
            {
                if (_legs[i] == null || !s.IsLegEnabled(i)) continue;
                var profile = _legs[i].Profile;
                profile.Prepare(s);
                _adaptive[i] = new AdaptiveProfile(profile);
            }
        }

        private bool RefineCurves(Mesh mesh, Transform[] bones, LegFrame[] frames,
            Matrix4x4 toFrame, bool transform, string label)
        {
            int before = mesh.vertexCount;
            for (int level = 4; level <= SubdivisionLevel; level++)
            {
                bool Split(Vector3 a, Vector3 b)
                {
                    if (transform)
                    {
                        a = toFrame.MultiplyPoint3x4(a);
                        b = toFrame.MultiplyPoint3x4(b);
                    }
                    Vector3 mid = (a + b) * 0.5f;
                    int nearest = -1;
                    float distance = float.MaxValue;
                    for (int i = 0; i < frames.Length; i++)
                    {
                        var f = frames[i];
                        if (f.Length <= 0f) continue;
                        Vector3 rel = mid - f.Origin;
                        float along = Vector3.Dot(rel, f.Axis);
                        float d = (rel - f.Axis * Mathf.Clamp(along, 0f, f.Length)).sqrMagnitude;
                        if (d < distance) { distance = d; nearest = i; }
                    }
                    if (nearest < 0 || _adaptive[nearest] == null) return false;
                    var leg = frames[nearest];
                    float u = Vector3.Dot(a - leg.Origin, leg.Axis) / leg.Length;
                    float v = Vector3.Dot(b - leg.Origin, leg.Axis) / leg.Length;
                    return _adaptive[nearest].NeedsSplit(u, v, level);
                }
                int previous = mesh.vertexCount;
                MeshSubdivider.SubdivideThighs(mesh, bones, Split, _settings);
                _log?.LogInfo($"[LegSqueeze] adaptive '{label}' level={level} verts={previous}->{mesh.vertexCount}");
            }
            return mesh.vertexCount != before;
        }

        public bool Refresh(int subdivisionLevel, bool subdivide)
        {
            DisposeMeshOnly();
            _valid = false;
            _subdivided = false;
            SubdivisionLevel = Mathf.Clamp(subdivisionLevel, 1, LegSqueezeSettings.MaxSubdivisionLevel);

            Transform leftThigh, leftKnee, rightThigh, rightKnee;
            if (!TryFindLegBones(out leftThigh, out leftKnee, out rightThigh, out rightKnee))
            {
                _log?.LogWarning("[LegSqueeze] could not find thigh/knee bones on " + _cha.name);
                LogLegBoneCandidates();
                return false;
            }

            _smr = FindBodyRenderer(leftThigh, rightThigh);
            if (_smr == null)
            {
                LogRenderers();
                _log?.LogWarning("[LegSqueeze] no body SkinnedMeshRenderer on " + _cha.name);
                return false;
            }

            _mesh = null;
            _originalSharedMesh = null;

            _mesh = _smr.sharedMesh;
            if (_mesh == null)
            {
                _log?.LogWarning("[LegSqueeze] body mesh is null on " + _cha.name);
                return false;
            }

            _originalSharedMesh = _mesh;
            _mesh = UnityEngine.Object.Instantiate(_originalSharedMesh);
            _smr.sharedMesh = _mesh;

            if (!_mesh.isReadable)
            {
                _log?.LogWarning("[LegSqueeze] body mesh is not readable on " + _cha.name);
                return false;
            }

            _log?.LogDebug("[LegSqueeze] pre-subdivide: verts=" + _mesh.vertexCount +
                          " subMeshes=" + _mesh.subMeshCount +
                          " blendShapes=" + _mesh.blendShapeCount);

            // Must be available before longitudinal subdivision classifies edges.
            _bindposes = _mesh.bindposes;
            _bones = _smr.bones;

            if (subdivide)
            {
                MeshSubdivider.BakeBlendShapes(_mesh, _smr);
                int levels = SubdivisionLevel;
                _dynamic = !KKAPI.Maker.MakerAPI.InsideMaker && _bindposes != null && _bones != null;
                var frames = _dynamic ? ComputeLegFrames() : null;
                if (_dynamic)
                {
                    float length = frames[0].Length > 0f ? frames[0].Length : frames[1].Length;
                    if (length > 0f) SetWindow(length);
                    else _dynamic = false;
                }
                Refine(_mesh, _bones, levels, frames, null, Matrix4x4.identity);
                _subdivided = true;
                _log?.LogInfo($"[LegSqueeze] subdivision dynamic={_dynamic} levels={Mathf.Min(levels, 3)} verts={_mesh.vertexCount} range=[{_start:F3},{_end:F3}]");
            }
            else
            {
                _log?.LogDebug("[LegSqueeze] not subdivided (effect disabled)");
            }

            _origVerts = _mesh.vertices;
            _origNormals = _mesh.normals;
            _weights = _mesh.boneWeights;

            _log?.LogDebug("[LegSqueeze] body mesh: smr='" + _smr.name + "' verts=" + _origVerts.Length +
                          " bones=" + (_bones != null ? _bones.Length : -1) +
                          " weights=" + (_weights != null ? _weights.Length : -1) +
                          " bindposes=" + (_bindposes != null ? _bindposes.Length : -1));

            // KKS body SMR is bound to cf_s_* skin bones, not the cf_j_* joint bones
            // found in the character hierarchy. Build the leg frames from the actual
            // skin bones' bindposes, in mesh space.

            if (_origVerts == null || _origVerts.Length == 0 ||
                _weights == null || _weights.Length != _origVerts.Length ||
                _bindposes == null || _bindposes.Length == 0 ||
                _bones == null || _bones.Length == 0)
            {
                _log?.LogWarning("[LegSqueeze] body mesh has no usable skin data on " + _cha.name);
                return false;
            }

            _legs = new LegData[2];
            _legs[0] = BuildLegData(0, "L");
            _legs[1] = BuildLegData(1, "R");

            if (_legs[0] == null && _legs[1] == null)
            {
                _log?.LogWarning("[LegSqueeze] no thigh bones matched body mesh on " + _cha.name);
                return false;
            }

            BuildBindingsAndProfiles();
            if (subdivide && SubdivisionLevel > 3)
            {
                PrepareAdaptive();
                if (RefineCurves(_mesh, _bones, GetLegFrames(), Matrix4x4.identity, false, _smr.name))
                {
                    _origVerts = _mesh.vertices;
                    _origNormals = _mesh.normals;
                    _weights = _mesh.boneWeights;
                    // Preserve the level-3 radius profile despite nonuniform sampling.
                    BuildBindingsAndProfiles(false);
                }
            }
            BuildClothingMeshes(SubdivisionLevel, subdivide);
            _adaptive = null;
            _neighbors = BuildNeighbors(_mesh);
            _weldGroups = BuildWeldGroups(_origVerts);
            _valid = true;

            float leftLength = _legs[0] != null ? _legs[0].BoneLength : 0f;
            float rightLength = _legs[1] != null ? _legs[1].BoneLength : 0f;
            _log?.LogDebug("[LegSqueeze] ready: smr='" + _smr.name + "' verts=" + _origVerts.Length +
                          " thighL=" + leftLength.ToString("F3") + " thighR=" + rightLength.ToString("F3"));
            return true;
        }

        private bool TryFindLegBones(out Transform leftThigh, out Transform leftKnee,
            out Transform rightThigh, out Transform rightKnee)
        {
            leftThigh = null;
            leftKnee = null;
            rightThigh = null;
            rightKnee = null;

            Animator animator = _cha.animBody;
            if (animator != null && animator.isHuman)
            {
                leftThigh = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                rightThigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                rightKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);

                if (leftThigh != null && leftKnee != null && rightThigh != null && rightKnee != null)
                    return true;
            }

            Transform root = _cha.objBodyBone != null
                ? _cha.objBodyBone.transform
                : (_cha.objBody != null ? _cha.objBody.transform : _cha.transform);

            leftThigh = FindBone(root, "cf_j_thigh00_L");
            leftKnee = FindBone(root, "cf_j_leg01_L");
            rightThigh = FindBone(root, "cf_j_thigh00_R");
            rightKnee = FindBone(root, "cf_j_leg01_R");

            if (leftKnee == null) leftKnee = FindBone(root, "cf_j_leg00_L");
            if (rightKnee == null) rightKnee = FindBone(root, "cf_j_leg00_R");

            if (leftThigh == null || leftKnee == null || rightThigh == null || rightKnee == null)
            {
                root = _cha.transform;
                if (leftThigh == null) leftThigh = FindBone(root, "cf_j_thigh00_L");
                if (leftKnee == null) leftKnee = FindBone(root, "cf_j_leg01_L");
                if (rightThigh == null) rightThigh = FindBone(root, "cf_j_thigh00_R");
                if (rightKnee == null) rightKnee = FindBone(root, "cf_j_leg01_R");
            }

            bool ok = leftThigh != null && leftKnee != null && rightThigh != null && rightKnee != null;
            if (ok)
            {
                _log?.LogDebug("[LegSqueeze] bones: L thigh='" + leftThigh.name + "' knee='" + leftKnee.name +
                              "' R thigh='" + rightThigh.name + "' knee='" + rightKnee.name + "'");
            }
            return ok;
        }

        private static Transform FindBone(Transform root, string name)
        {
            if (root == null)
                return null;
            if (root.name == name)
                return root;

            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindBone(root.GetChild(i), name);
                if (found != null)
                    return found;
            }
            return null;
        }

        private void LogLegBoneCandidates()
        {
            Transform root = _cha.objBodyBone != null
                ? _cha.objBodyBone.transform
                : _cha.transform;

            int count = 0;
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length && count < 40; i++)
            {
                string n = all[i].name.ToLowerInvariant();
                if (n.Contains("thigh") || n.Contains("leg") || n.Contains("knee"))
                {
                    _log?.LogDebug("[LegSqueeze] bone candidate: " + all[i].name);
                    count++;
                }
            }
        }

        private LegFrame[] ComputeLegFrames()
        {
            LegFrame[] frames = new LegFrame[2];
            string[] suffixes = { "L", "R" };

            for (int side = 0; side < 2; side++)
            {
                int thighIndex = FindBoneNameIndex("cf_s_thigh01_" + suffixes[side]);
                int kneeIndex = FindBoneNameIndex("cf_s_leg01_" + suffixes[side]);
                if (thighIndex < 0 || kneeIndex < 0 ||
                    thighIndex >= _bindposes.Length || kneeIndex >= _bindposes.Length)
                    continue;

                Vector3 origin = _bindposes[thighIndex].inverse.MultiplyPoint3x4(Vector3.zero);
                Vector3 knee = _bindposes[kneeIndex].inverse.MultiplyPoint3x4(Vector3.zero);
                Vector3 axis = knee - origin;
                float length = axis.magnitude;
                if (length < 1e-4f)
                    continue;

                frames[side].Origin = origin;
                frames[side].Axis = axis / length;
                frames[side].Length = length;
            }
            return frames;
        }

        private LegFrame[] GetLegFrames()
        {
            LegFrame[] frames = new LegFrame[2];
            if (_legs == null)
                return frames;

            for (int leg = 0; leg < 2 && leg < _legs.Length; leg++)
            {
                if (_legs[leg] == null) continue;
                frames[leg].Origin = _legs[leg].OriginMesh;
                frames[leg].Axis = _legs[leg].AxisMesh;
                frames[leg].Length = _legs[leg].BoneLength;
            }
            return frames;
        }

        private static bool IsLongitudinalEdge(LegFrame[] frames, Vector3 a, Vector3 b)
        {
            Vector3 edge = b - a;
            if (edge.sqrMagnitude < 1e-10f)
                return false;
            edge.Normalize();

            Vector3 mid = (a + b) * 0.5f;
            for (int leg = 0; leg < frames.Length; leg++)
            {
                if (frames[leg].Length <= 0f) continue;

                Vector3 rel = mid - frames[leg].Origin;
                float along = Vector3.Dot(rel, frames[leg].Axis);
                float s = along / frames[leg].Length;
                if (s < 0.05f || s > 0.95f) continue;

                Vector3 radial = rel - frames[leg].Axis * along;
                if (radial.magnitude > frames[leg].Length * 0.35f) continue;

                if (Mathf.Abs(Vector3.Dot(edge, frames[leg].Axis)) > 0.7f)
                    return true;
            }
            return false;
        }

        private static bool IsLongitudinalClothing(LegFrame[] frames, Matrix4x4 toBody, Vector3 a, Vector3 b)
        {
            Vector3 bodyA = toBody.MultiplyPoint3x4(a);
            Vector3 bodyB = toBody.MultiplyPoint3x4(b);
            return IsLongitudinalEdge(frames, bodyA, bodyB);
        }

        private LegData BuildLegData(int side, string suffix)
        {
            int thighIndex = FindBoneNameIndex("cf_s_thigh01_" + suffix);
            int kneeIndex = FindBoneNameIndex("cf_s_leg01_" + suffix);

            if (thighIndex < 0 || kneeIndex < 0)
            {
                _log?.LogWarning("[LegSqueeze] skin bone index missing: thigh='cf_s_thigh01_" + suffix +
                                 "'=" + thighIndex + " knee='cf_s_leg01_" + suffix + "'=" + kneeIndex +
                                 " smrBones=" + (_bones != null ? _bones.Length : -1));
                LogSkeletonBones();
                return null;
            }
            if (thighIndex >= _bindposes.Length || kneeIndex >= _bindposes.Length)
                return null;

            // Bone origins in mesh space, from the bindpose.
            Vector3 thighOrigin = _bindposes[thighIndex].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 kneeOrigin = _bindposes[kneeIndex].inverse.MultiplyPoint3x4(Vector3.zero);
            Vector3 axis = kneeOrigin - thighOrigin;
            float length = axis.magnitude;
            if (length < 1e-4f)
            {
                _log?.LogWarning("[LegSqueeze] thigh bone length is zero for " + suffix);
                return null;
            }
            axis /= length;

            List<int> thighBones = new List<int>();
            for (int n = 1; n <= 3; n++)
            {
                int idx = FindBoneNameIndex("cf_s_thigh0" + n + "_" + suffix);
                if (idx >= 0 && !thighBones.Contains(idx))
                    thighBones.Add(idx);
            }
            if (thighBones.Count == 0)
                thighBones.Add(thighIndex);

            LegData data = new LegData();
            data.Side = side;
            data.ThighBones = thighBones.ToArray();
            data.OriginMesh = thighOrigin;
            data.AxisMesh = axis;
            data.BoneLength = length;

            _log?.LogDebug("[LegSqueeze] leg " + suffix + ": thigh='" + _bones[thighIndex].name +
                          "' knee='" + _bones[kneeIndex].name + "' length=" + length.ToString("F3") +
                          " weightBones=" + thighBones.Count);
            return data;
        }

        private int FindBoneNameIndex(string name)
        {
            if (_bones == null) return -1;
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] != null && _bones[i].name == name)
                    return i;
            }
            return -1;
        }

        private void BuildBindingsAndProfiles(bool sampleProfile = true)
        {
            int vertexCount = _origVerts.Length;
            _bindings = new VertexBinding[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                _bindings[i].Leg = -1;

            float[][] sums = new float[2][];
            int[][] counts = new int[2][];
            for (int l = 0; l < 2; l++)
            {
                sums[l] = new float[LegSqueezeProfile.ProfileBins];
                counts[l] = new int[LegSqueezeProfile.ProfileBins];
            }

            for (int i = 0; i < vertexCount; i++)
            {
                BoneWeight bw = _weights[i];
                int legIndex = -1;
                float legWeight = 0f;

                for (int l = 0; l < 2; l++)
                {
                    LegData leg = _legs[l];
                    if (leg == null) continue;

                    float w = 0f;
                    for (int b = 0; b < leg.ThighBones.Length; b++)
                    {
                        float bwWeight = WeightFor(bw, leg.ThighBones[b]);
                        if (bwWeight > w) w = bwWeight;
                    }

                    if (w > legWeight)
                    {
                        legWeight = w;
                        legIndex = l;
                    }
                }

                if (legIndex < 0 || legWeight < ThighWeightThreshold)
                    continue;

                LegData data = _legs[legIndex];
                Vector3 vMesh = _origVerts[i];
                Vector3 rel = vMesh - data.OriginMesh;
                float along = Vector3.Dot(rel, data.AxisMesh);
                float s = along / data.BoneLength;
                if (s < 0f || s > 1f)
                    continue;

                Vector3 radial = rel - data.AxisMesh * along;
                float radius = radial.magnitude;
                if (radius < 1e-5f)
                    continue;

                VertexBinding binding = new VertexBinding();
                binding.Leg = legIndex;
                binding.DirMesh = radial / radius;
                binding.S = s;
                _bindings[i] = binding;

                if (!sampleProfile) continue;
                int bin = Mathf.Clamp((int)(s * (LegSqueezeProfile.ProfileBins - 1)), 0, LegSqueezeProfile.ProfileBins - 1);
                sums[legIndex][bin] += radius;
                counts[legIndex][bin]++;
            }

            if (!sampleProfile) return;
            for (int l = 0; l < 2; l++)
            {
                LegData leg = _legs[l];
                if (leg == null) continue;

                for (int b = 0; b < LegSqueezeProfile.ProfileBins; b++)
                    leg.Radii[b] = counts[l][b] > 0 ? sums[l][b] / counts[l][b] : 0f;

                FillEmptyBins(leg.Radii);
                for (int pass = 0; pass < SmoothPasses; pass++)
                    Smooth(leg.Radii);

                leg.Profile.SetRadii(leg.Radii, leg.BoneLength);
            }
        }

        private void BuildClothingMeshes(int subdivisionLevel, bool subdivide)
        {
            DisposeClothing();
            if (!subdivide || _smr == null)
            {
                ClothingSignature = ComputeClothingSignature(_cha);
                return;
            }

            var slots = string.IsNullOrEmpty(_settings.FollowRules) ? null : FollowItem.Collect(_cha);
            var clothes = _cha.objClothes;
            for (int slot = 5; clothes != null && slot <= 6 && slot < clothes.Length; slot++)
                if (clothes[slot] != null) _stockingSlots |= 1 << slot;

            int levels = subdivisionLevel;
            SkinnedMeshRenderer[] smrs = _cha.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                SkinnedMeshRenderer smr = smrs[i];
                FollowItem item;
                int mode = slots != null && smr != null && slots.TryGetValue(smr, out item)
                    ? _settings.FollowMode(item.Key) : 0;
                if (mode == 1 && HasLegWeights(smr)) _forcedSources.Add(smr);
                if (mode != 0)
                    _log?.LogDebug($"[LegSqueeze] follow override '{smr.name}' mode={mode}");
                if (mode == 2 || !IsClothingCandidate(smr, _smr, mode == 1))
                    continue;
                if (!HasLegWeights(smr))
                    continue;

                ClothingMesh cloth = new ClothingMesh(smr);
                if (cloth.Build(this, levels))
                {
                    _clothing.Add(cloth);
                    Following.Add(smr);
                    _log?.LogDebug("[LegSqueeze] clothing mesh '" + smr.name + "' verts=" + cloth.VertexCount);
                }
                else
                {
                    cloth.Dispose();
                }
            }

            ClothingSignature = ComputeClothingSignature(_cha);
        }

        private void LogClothingDiagnostics()
        {
            Renderer[] renderers = _cha.GetComponentsInChildren<Renderer>(true);
            _log?.LogDebug("[LegSqueeze] clothing diagnostics: renderers=" + renderers.Length);

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                string path = RendererPath(renderer.transform);
                _log?.LogDebug("[LegSqueeze] renderer type=" + renderer.GetType().Name +
                              " name='" + renderer.name + "' path='" + path +
                              "' active=" + renderer.gameObject.activeInHierarchy +
                              " enabled=" + renderer.enabled);

                SkinnedMeshRenderer smr = renderer as SkinnedMeshRenderer;
                if (smr == null)
                    continue;

                Mesh mesh = smr.sharedMesh;
                Transform[] bones = smr.bones;
                int boneCount = bones != null ? bones.Length : 0;
                int legBoneNames = 0;
                List<string> sampleBones = new List<string>();
                for (int b = 0; b < boneCount; b++)
                {
                    if (bones[b] == null)
                        continue;

                    string boneName = bones[b].name;
                    if (sampleBones.Count < 8)
                        sampleBones.Add(boneName);

                    string lower = boneName.ToLowerInvariant();
                    if (lower.Contains("thigh") || lower.Contains("leg") || lower.Contains("knee"))
                        legBoneNames++;
                }

                bool candidate = IsClothingCandidate(smr, _smr);
                bool legWeights = HasLegWeights(smr);

                _log?.LogDebug("[LegSqueeze]   smr mesh='" + (mesh != null ? mesh.name : "<null>") +
                              "' readable=" + (mesh != null && mesh.isReadable) +
                              " verts=" + (mesh != null ? mesh.vertexCount : 0) +
                              " bones=" + boneCount +
                              " legBoneNames=" + legBoneNames +
                              " sampleBones=" + string.Join(",", sampleBones.ToArray()) +
                              " candidate=" + candidate +
                              " candidateReason=" + CandidateSkipReason(smr) +
                              " legWeights=" + legWeights +
                              " legWeightReason=" + LegWeightReason(smr));
            }
        }

        private static string RendererPath(Transform transform)
        {
            List<string> parts = new List<string>();
            Transform current = transform;
            while (current != null)
            {
                parts.Add(current.name);
                current = current.parent;
            }

            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private string CandidateSkipReason(SkinnedMeshRenderer smr)
        {
            if (smr == null)
                return "null";
            if (smr == _smr)
                return "body";
            if (!smr.gameObject.activeInHierarchy)
                return "inactive";
            if (!smr.enabled)
                return "disabled";

            string name = smr.name.ToLowerInvariant();
            if (name.Contains("shadow") || name.Contains("highlight") ||
                name.Contains("collider") || name.Contains("hit") || name.Contains("dummy"))
                return "name-filter";

            if (name.Contains("bot") || name.Contains("pants") ||
                name.Contains("skirt") || name.Contains("spats"))
                return "name-pants-bot-skirt-spats";

            Mesh mesh = smr.sharedMesh;
            if (mesh == null)
                return "mesh-null";
            if (!mesh.isReadable)
                return "unreadable";
            if (mesh.vertexCount == 0)
                return "empty-mesh";

            return "ok";
        }

        private static string LegWeightReason(SkinnedMeshRenderer smr)
        {
            Mesh mesh = smr.sharedMesh;
            Transform[] bones = smr.bones;
            if (mesh == null)
                return "mesh-null";
            if (bones == null || bones.Length == 0)
                return "bones-null";

            int legBoneNames = 0;
            List<int> legIndices = new List<int>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null)
                    continue;

                string n = bones[i].name.ToLowerInvariant();
                if (n.Contains("thigh") || n.Contains("leg") || n.Contains("knee"))
                {
                    legBoneNames++;
                    legIndices.Add(i);
                }
            }

            if (legBoneNames == 0)
                return "no-leg-bone-name";

            BoneWeight[] weights;
            try
            {
                weights = mesh.boneWeights;
            }
            catch (Exception ex)
            {
                return "weights-exception:" + ex.GetType().Name;
            }

            if (weights == null || weights.Length == 0)
                return "weights-empty";

            float max = 0f;
            for (int v = 0; v < weights.Length; v++)
            {
                BoneWeight bw = weights[v];
                for (int b = 0; b < legIndices.Count; b++)
                    max = Mathf.Max(max, WeightFor(bw, legIndices[b]));
            }

            return max > 0.05f
                ? "weight-ok:max=" + max.ToString("F3")
                : "no-leg-weight:max=" + max.ToString("F3");
        }

        private void DisposeClothing()
        {
            for (int i = 0; i < _clothing.Count; i++)
                _clothing[i].Dispose();
            _clothing.Clear();
            Following.Clear();
            _forcedSources.Clear();
            _stockingSlots = 0;
        }

        internal static bool IsClothingCandidate(SkinnedMeshRenderer smr, SkinnedMeshRenderer body, bool force = false)
        {
            if (smr == null || smr == body)
                return false;
            if (!smr.gameObject.activeInHierarchy || !smr.enabled)
                return false;

            string name = smr.name.ToLowerInvariant();
            if (name.Contains("shadow") || name.Contains("highlight") ||
                name.Contains("collider") || name.Contains("hit") || name.Contains("dummy"))
                return false;

            // Forced items still require a readable, active, non-helper mesh.
            if (!force && (name.Contains("bot") || name.Contains("pants") ||
                name.Contains("skirt") || name.Contains("spats")))
                return false;

            Mesh mesh = smr.sharedMesh;
            return mesh != null && mesh.isReadable && mesh.vertexCount > 0;
        }

        internal static bool HasLegWeights(SkinnedMeshRenderer smr, bool thighOnly = false)
        {
            Mesh mesh = smr.sharedMesh;
            Transform[] bones = smr.bones;
            if (mesh == null || bones == null || bones.Length == 0)
                return false;

            List<int> legBones = new List<int>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                string n = bones[i].name.ToLowerInvariant();
                if (n.Contains("thigh") || (!thighOnly && (n.Contains("leg") || n.Contains("knee"))))
                    legBones.Add(i);
            }
            if (legBones.Count == 0)
                return false;

            BoneWeight[] weights;
            try
            {
                weights = mesh.boneWeights;
            }
            catch
            {
                return false;
            }
            if (weights == null || weights.Length == 0)
                return false;

            for (int v = 0; v < weights.Length; v++)
            {
                BoneWeight bw = weights[v];
                for (int b = 0; b < legBones.Count; b++)
                {
                    if (WeightFor(bw, legBones[b]) > 0.05f)
                        return true;
                }
            }
            return false;
        }

        public static long ComputeClothingSignature(ChaControl cha)
        {
            long hash = 17;
            if (cha == null)
                return hash;

            SkinnedMeshRenderer body = cha.rendBody as SkinnedMeshRenderer;
            SkinnedMeshRenderer[] smrs = cha.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                SkinnedMeshRenderer smr = smrs[i];
                // Watch category-filtered meshes too, since they may be forced.
                if (!IsClothingCandidate(smr, body, true))
                    continue;

                hash = hash * 31 + smr.GetInstanceID();
                Mesh mesh = smr.sharedMesh;
                if (mesh != null)
                    hash = hash * 31 + mesh.GetInstanceID();
            }
            return hash;
        }

        private static void FillEmptyBins(float[] radii)
        {
            int n = radii.Length;
            int first = -1, last = -1;
            for (int i = 0; i < n; i++)
            {
                if (radii[i] > 0f)
                {
                    if (first < 0) first = i;
                    last = i;
                }
            }

            if (first < 0)
            {
                for (int i = 0; i < n; i++) radii[i] = 1f;
                return;
            }

            for (int i = 0; i < first; i++) radii[i] = radii[first];
            for (int i = last + 1; i < n; i++) radii[i] = radii[last];

            int prev = first;
            for (int i = first + 1; i <= last; i++)
            {
                if (radii[i] > 0f)
                {
                    if (i - prev > 1)
                    {
                        for (int k = prev + 1; k < i; k++)
                        {
                            float t = (k - prev) / (float)(i - prev);
                            radii[k] = Mathf.Lerp(radii[prev], radii[i], t);
                        }
                    }
                    prev = i;
                }
            }
        }

        private static void Smooth(float[] radii)
        {
            int n = radii.Length;
            float prev = radii[0];
            for (int i = 0; i < n; i++)
            {
                float cur = radii[i];
                float next = radii[Mathf.Min(i + 1, n - 1)];
                radii[i] = (prev + cur * 2f + next) * 0.25f;
                prev = cur;
            }
        }

        public void Apply(LegSqueezeSettings settings)
        {
            if (!_valid || settings == null || _mesh == null || _origVerts == null ||
                _mesh.vertexCount != _origVerts.Length)
            {
                _valid = false;
                return;
            }

            _visibleAtApply = ClothingVisible();
            if (!settings.Enabled || !_visibleAtApply)
            {
                Restore();
                return;
            }

            settings.Clamp();
            for (int l = 0; l < 2; l++)
            {
                if (_legs[l] != null)
                    _legs[l].Profile.Prepare(settings);
            }

            if (_positions == null || _positions.Length != _origVerts.Length)
            {
                _positions = new Vector3[_origVerts.Length];
                _scratch = new Vector3[_origVerts.Length];
            }
            Vector3[] outVerts = _positions;
            Array.Copy(_origVerts, outVerts, outVerts.Length);
            for (int i = 0; i < _bindings.Length; i++)
            {
                VertexBinding b = _bindings[i];
                if (!settings.IsLegEnabled(b.Leg))
                    continue;

                float disp = _legs[b.Leg].Profile.AxialDisp(b.S);
                if (Mathf.Abs(disp) < 1e-6f)
                    continue;

                Vector3 vBone = _origVerts[i];
                outVerts[i] = vBone + b.DirMesh * disp;
            }

            // Keep duplicated seam vertices together.
            WeldGroupPositions(_weldGroups, outVerts);

            float smooth = Mathf.Clamp01(settings.Smooth);
            if (smooth > 0.001f && _neighbors != null)
            {
                Vector3[] smoothed = _scratch;
                Array.Copy(outVerts, smoothed, outVerts.Length);
                float blend = smooth * 0.6f;
                for (int i = 0; i < outVerts.Length; i++)
                {
                    if (!settings.IsLegEnabled(_bindings[i].Leg))
                        continue;

                    int[] nb = _neighbors[i];
                    if (nb == null || nb.Length == 0)
                        continue;

                    Vector3 sum = Vector3.zero;
                    int count = 0;
                    for (int k = 0; k < nb.Length; k++)
                    {
                        int j = nb[k];
                        if (j >= 0 && j < outVerts.Length)
                        {
                            sum += outVerts[j] - _origVerts[j];
                            count++;
                        }
                    }

                    if (count == 0)
                        continue;

                    smoothed[i] = Vector3.Lerp(outVerts[i], _origVerts[i] + sum / count, blend);
                }
                outVerts = smoothed;
                WeldGroupPositions(_weldGroups, outVerts);
            }

            _mesh.vertices = outVerts;
            _mesh.RecalculateNormals();

            // Low-poly maker body + RecalculateNormals gives hard facets at split
            // vertices. Blend back toward the original smooth normals.
            if (_origNormals != null && _origNormals.Length == outVerts.Length)
            {
                Vector3[] normals = _mesh.normals;
                for (int i = 0; i < normals.Length; i++)
                {
                    Vector3 smoothed = Vector3.Lerp(normals[i], _origNormals[i], 0.65f);
                    if (smoothed.sqrMagnitude > 1e-8f)
                        normals[i] = smoothed.normalized;
                }
                // Normal welding across UV seams was causing visible seam highlights.
                // Positions are still welded for smoothing; keep the original split normals.
                WeldGroupNormals(_weldGroups, normals);
                SmoothNormals(normals, _neighbors, _weldGroups, settings.NormalSmooth, 2, outVerts == _positions ? _scratch : _positions);
                PreserveRestNormals(normals, _origNormals, outVerts, _origVerts, _neighbors);
                _mesh.normals = normals;
            }

            _mesh.RecalculateBounds();

            for (int i = 0; i < _clothing.Count; i++)
                _clothing[i].Apply(this, settings);
        }

        public void Restore()
        {
            if (!_valid || _mesh == null || _origVerts == null)
                return;
            if (_mesh.vertexCount != _origVerts.Length)
            {
                _valid = false;
                return;
            }

            _mesh.vertices = _origVerts;
            if (_origNormals != null && _origNormals.Length == _mesh.vertexCount)
                _mesh.normals = _origNormals;
            else
                _mesh.RecalculateNormals();
            _mesh.RecalculateBounds();

            for (int i = 0; i < _clothing.Count; i++)
                _clothing[i].Restore();
        }

        private SkinnedMeshRenderer FindBodyRenderer(Transform leftThigh, Transform rightThigh)
        {
            SkinnedMeshRenderer bodyAsSkinned = _cha.rendBody as SkinnedMeshRenderer;
            if (bodyAsSkinned != null && bodyAsSkinned.sharedMesh != null)
            {
                _log?.LogDebug("[LegSqueeze] using rendBody SMR '" + bodyAsSkinned.name + "'");
                return bodyAsSkinned;
            }

            SkinnedMeshRenderer best = null;
            int bestScore = -1;

            SkinnedMeshRenderer[] smrs = null;
            if (_cha.objBody != null)
                smrs = _cha.objBody.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (smrs == null || smrs.Length == 0)
                smrs = _cha.GetComponentsInChildren<SkinnedMeshRenderer>(true);

            for (int i = 0; i < smrs.Length; i++)
            {
                SkinnedMeshRenderer smr = smrs[i];
                if (smr == null) continue;

                Mesh mesh = smr.sharedMesh;
                if (mesh == null) continue;

                Transform[] bones = smr.bones;
                if (bones == null || bones.Length == 0) continue;

                int li = FindBoneIndex(bones, leftThigh);
                int ri = FindBoneIndex(bones, rightThigh);
                if (li < 0 && ri < 0) continue;

                BoneWeight[] weights;
                try
                {
                    weights = mesh.boneWeights;
                }
                catch
                {
                    continue;
                }
                if (weights == null || weights.Length == 0) continue;

                int count = 0;
                for (int v = 0; v < weights.Length; v++)
                {
                    if (WeightFor(weights[v], li) >= ThighWeightThreshold ||
                        WeightFor(weights[v], ri) >= ThighWeightThreshold)
                        count++;
                }

                if (count == 0) continue;

                int score = count;
                if (smr.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                    score += 1000000;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = smr;
                }
            }

            return best;
        }

        private void LogSkeletonBones()
        {
            if (_bones == null)
            {
                _log?.LogWarning("[LegSqueeze] SMR bones array is null");
                return;
            }

            int printed = 0;
            for (int i = 0; i < _bones.Length && printed < 40; i++)
            {
                Transform b = _bones[i];
                if (b == null) continue;
                string n = b.name.ToLowerInvariant();
                if (n.Contains("thigh") || n.Contains("leg") || n.Contains("knee"))
                {
                    _log?.LogDebug("[LegSqueeze] smr bone[" + i + "]: " + b.name);
                    printed++;
                }
            }

            if (printed == 0)
            {
                _log?.LogWarning("[LegSqueeze] no thigh/leg names in SMR bones; first names:");
                for (int i = 0; i < _bones.Length && i < 10; i++)
                {
                    if (_bones[i] != null)
                        _log?.LogDebug("[LegSqueeze] smr bone[" + i + "]: " + _bones[i].name);
                }
            }
        }

        private struct ClothingBinding
        {
            public int Leg;
            public float S;
            public Vector3 Direction;
        }

        private sealed class ClothingMesh : IDisposable
        {
            private readonly SkinnedMeshRenderer _smr;
            private Mesh _originalShared;
            private Mesh _mesh;
            private Vector3[] _positions, _scratch;
            private Vector3[] _origVerts;
            private Vector3[] _origNormals;
            private Matrix4x4 _toBody;
            private Matrix4x4 _fromBody;
            private float[] _localScales;
            private ClothingBinding[] _bindings;
            private int[][] _neighbors;
            private List<int>[] _weldGroups;
            private bool _valid;

            public int VertexCount => _origVerts != null ? _origVerts.Length : 0;
            public Mesh CurrentMesh => _mesh;

            public ClothingMesh(SkinnedMeshRenderer smr)
            {
                _smr = smr;
            }

            public bool Build(LegSqueezeDeformer owner, int levels)
            {
                if (_smr == null || owner == null || owner._smr == null)
                    return false;

                _originalShared = _smr.sharedMesh;
                if (_originalShared == null || !_originalShared.isReadable)
                {
                    owner._log?.LogWarning("[LegSqueeze] clothing build skip '" + _smr.name +
                                           "': original mesh null or unreadable");
                    return false;
                }

                owner._log?.LogDebug("[LegSqueeze] clothing build start '" + _smr.name + "'");
                _mesh = UnityEngine.Object.Instantiate(_originalShared);
                _smr.sharedMesh = _mesh;
                MeshSubdivider.BakeBlendShapes(_mesh, _smr);

                _toBody = owner._smr.transform.worldToLocalMatrix * _smr.transform.localToWorldMatrix;
                _fromBody = _toBody.inverse;
                var frames = owner.GetLegFrames();
                var localFrames = owner._dynamic ? ClothingFrames(owner) : null;
                var scales = _localScales;
                owner.Refine(_mesh, _smr.bones, levels, frames, localFrames, _toBody);

                _origVerts = _mesh.vertices;
                _origNormals = _mesh.normals;
                if (_origVerts == null || _origVerts.Length == 0)
                {
                    owner._log?.LogWarning("[LegSqueeze] clothing build skip '" + _smr.name +
                                           "': no vertices");
                    return false;
                }

                _bindings = new ClothingBinding[_origVerts.Length];
                for (int i = 0; i < _bindings.Length; i++)
                    _bindings[i].Leg = -1;

                _localScales = null;
                if (BindVertices(owner, frames) == 0)
                {
                    _localScales = scales;
                    frames = localFrames ?? ClothingFrames(owner);
                    if (BindVertices(owner, frames) == 0)
                        return false;
                }

                // Use the space that actually produced valid level-3 bindings.
                if (levels > 3 && owner.RefineCurves(_mesh, _smr.bones, frames, _toBody,
                    _localScales == null, _smr.name))
                {
                    _origVerts = _mesh.vertices;
                    _origNormals = _mesh.normals;
                    _bindings = new ClothingBinding[_origVerts.Length];
                    for (int i = 0; i < _bindings.Length; i++) _bindings[i].Leg = -1;
                    if (BindVertices(owner, frames) == 0) return false;
                }

                _neighbors = LegSqueezeDeformer.BuildNeighbors(_mesh);
                _weldGroups = LegSqueezeDeformer.BuildWeldGroups(_origVerts);
                _valid = true;
                return true;
            }

            private LegFrame[] ClothingFrames(LegSqueezeDeformer owner)
            {
                var frames = new LegFrame[owner.LegCount];
                _localScales = new float[frames.Length];
                Transform[] bones = _smr.bones;
                Matrix4x4[] poses = _mesh.bindposes;
                for (int leg = 0; leg < frames.Length; leg++)
                {
                    float bodyLength = owner.GetLegLength(leg);
                    if (bodyLength <= 0f) continue;
                    string side = leg == 0 ? "L" : "R";
                    int thigh = FindBoneIndex(bones, FindBoneInArray(bones, "cf_s_thigh01_" + side));
                    int knee = FindBoneIndex(bones, FindBoneInArray(bones, "cf_s_leg01_" + side));
                    if (poses == null || thigh < 0 || knee < 0 ||
                        thigh >= poses.Length || knee >= poses.Length ||
                        poses[thigh].determinant == 0f || poses[knee].determinant == 0f)
                    {
                        owner._log?.LogDebug($"[LegSqueeze] '{_smr.name}' missing bindpose {side} thigh={thigh} knee={knee}");
                        continue;
                    }
                    Vector3 origin = poses[thigh].inverse.MultiplyPoint3x4(Vector3.zero);
                    Vector3 delta = poses[knee].inverse.MultiplyPoint3x4(Vector3.zero) - origin;
                    float length = delta.magnitude;
                    if (!(length >= 1e-4f) || float.IsInfinity(length)) continue;
                    frames[leg] = new LegFrame { Origin = origin, Axis = delta / length, Length = length };
                    _localScales[leg] = length / bodyLength;
                    owner._log?.LogDebug($"[LegSqueeze] '{_smr.name}' bindpose {side} origin={origin} scale={_localScales[leg]:F4}");
                }
                return frames;
            }

            private int BindVertices(LegSqueezeDeformer owner, LegFrame[] frames)
            {
                bool local = _localScales != null;
                int bound = 0;
                int sInRange = 0;
                float minS = 1f;
                float maxS = 0f;
                float minR = float.MaxValue;
                float maxR = 0f;
                for (int i = 0; i < _origVerts.Length; i++)
                {
                    Vector3 point = local ? _origVerts[i] : _toBody.MultiplyPoint3x4(_origVerts[i]);
                    int bestLeg = -1;
                    float bestRadius = float.MaxValue;
                    float bestS = 0f;
                    Vector3 bestDir = Vector3.zero;

                    for (int leg = 0; leg < owner.LegCount; leg++)
                    {
                        float length = frames[leg].Length;
                        if (length <= 0f) continue;

                        Vector3 rel = point - frames[leg].Origin;
                        float along = Vector3.Dot(rel, frames[leg].Axis);
                        float s = along / length;
                        if (s < 0f || s > 1f) continue;

                        Vector3 radial = rel - frames[leg].Axis * along;
                        float r = radial.magnitude;
                        if (r < 1e-5f) continue;

                        sInRange++;
                        minS = Mathf.Min(minS, s);
                        maxS = Mathf.Max(maxS, s);
                        minR = Mathf.Min(minR, r);
                        maxR = Mathf.Max(maxR, r);

                        float limit = owner.GetLegRadius(leg, s) * 2.0f + 0.01f;
                        if (local) limit *= _localScales[leg];
                        if (r > limit) continue;

                        if (r < bestRadius)
                        {
                            bestRadius = r;
                            bestLeg = leg;
                            bestS = s;
                            bestDir = radial / r;
                        }
                    }

                    if (bestLeg < 0)
                        continue;

                    ClothingBinding binding = new ClothingBinding();
                    binding.Leg = bestLeg;
                    binding.S = bestS;
                    binding.Direction = bestDir;
                    _bindings[i] = binding;
                    bound++;
                }

                owner._log?.LogDebug("[LegSqueeze] clothing build '" + _smr.name +
                                    "' verts=" + _origVerts.Length +
                                    " bound=" + bound +
                                    " sInRange=" + sInRange +
                                    " s=[" + minS.ToString("F3") + "," + maxS.ToString("F3") + "]" +
                                    " r=[" + (minR == float.MaxValue ? 0f : minR).ToString("F3") + "," +
                                    maxR.ToString("F3") + "]" +
                                    " toBodyScale=" + _toBody.lossyScale.ToString() +
                                    " space=" + (local ? "bindpose" : "body"));
                return bound;
            }

            private static float SumWeight(BoneWeight weight, List<int> boneIndices)
            {
                float sum = 0f;
                for (int i = 0; i < boneIndices.Count; i++)
                    sum += LegSqueezeDeformer.WeightFor(weight, boneIndices[i]);
                return sum;
            }

            private static bool TryBindLeg(LegSqueezeDeformer owner, int leg, Vector3 vBody,
                out float s, out Vector3 dir)
            {
                s = 0f;
                dir = Vector3.zero;

                float length = owner.GetLegLength(leg);
                if (length <= 0f)
                    return false;

                Vector3 rel = vBody - owner.GetLegOrigin(leg);
                float along = Vector3.Dot(rel, owner.GetLegAxis(leg));
                s = along / length;
                if (s < 0f || s > 1f)
                    return false;

                Vector3 radial = rel - owner.GetLegAxis(leg) * along;
                float r = radial.magnitude;
                if (r < 1e-5f)
                    return false;

                float limit = owner.GetLegRadius(leg, s) * 2.0f + 0.01f;
                if (r > limit)
                    return false;

                dir = radial / r;
                return true;
            }

            public void Apply(LegSqueezeDeformer owner, LegSqueezeSettings settings)
            {
                if (!_valid || _mesh == null || _origVerts == null ||
                    _mesh.vertexCount != _origVerts.Length)
                    return;

                if (!settings.Enabled)
                {
                    Restore();
                    return;
                }

                if (_positions == null || _positions.Length != _origVerts.Length)
                {
                    _positions = new Vector3[_origVerts.Length];
                    _scratch = new Vector3[_origVerts.Length];
                }
                Vector3[] outVerts = _positions;
                Array.Copy(_origVerts, outVerts, outVerts.Length);
                for (int i = 0; i < _bindings.Length; i++)
                {
                    ClothingBinding b = _bindings[i];
                    if (!settings.IsLegEnabled(b.Leg))
                        continue;

                    float disp = owner.EvaluateDisp(b.Leg, b.S);
                    if (Mathf.Abs(disp) < 1e-6f)
                        continue;

                    if (_localScales != null)
                    {
                        outVerts[i] += b.Direction * (disp * _localScales[b.Leg]);
                        continue;
                    }
                    Vector3 vBody = _toBody.MultiplyPoint3x4(_origVerts[i]);
                    vBody += b.Direction * disp;
                    outVerts[i] = _fromBody.MultiplyPoint3x4(vBody);
                }

                LegSqueezeDeformer.WeldGroupPositions(_weldGroups, outVerts);

                float smooth = Mathf.Clamp01(settings.Smooth);
                if (smooth > 0.001f && _neighbors != null)
                {
                    Vector3[] smoothed = _scratch;
                    Array.Copy(outVerts, smoothed, outVerts.Length);
                    float blend = smooth * 0.6f;
                    for (int i = 0; i < outVerts.Length; i++)
                    {
                        if (!settings.IsLegEnabled(_bindings[i].Leg))
                            continue;

                        int[] nb = _neighbors[i];
                        if (nb == null || nb.Length == 0)
                            continue;

                        Vector3 sum = Vector3.zero;
                        int count = 0;
                        for (int k = 0; k < nb.Length; k++)
                        {
                            int j = nb[k];
                            if (j >= 0 && j < outVerts.Length)
                            {
                                sum += outVerts[j] - _origVerts[j];
                                count++;
                            }
                        }
                        if (count > 0)
                            smoothed[i] = Vector3.Lerp(outVerts[i], _origVerts[i] + sum / count, blend);
                    }
                    outVerts = smoothed;
                    LegSqueezeDeformer.WeldGroupPositions(_weldGroups, outVerts);
                }

                _mesh.vertices = outVerts;
                _mesh.RecalculateNormals();

                if (_origNormals != null && _origNormals.Length == outVerts.Length)
                {
                    Vector3[] normals = _mesh.normals;
                    for (int i = 0; i < normals.Length; i++)
                    {
                        Vector3 smoothed = Vector3.Lerp(normals[i], _origNormals[i], 0.65f);
                        if (smoothed.sqrMagnitude > 1e-8f)
                            normals[i] = smoothed.normalized;
                    }
                    // Keep split normals at UV seams; only positions are welded.
                    LegSqueezeDeformer.WeldGroupNormals(_weldGroups, normals);
                    LegSqueezeDeformer.SmoothNormals(normals, _neighbors, _weldGroups, settings.NormalSmooth, 2, outVerts == _positions ? _scratch : _positions);
                    PreserveRestNormals(normals, _origNormals, outVerts, _origVerts, _neighbors);
                    _mesh.normals = normals;
                }

                _mesh.RecalculateBounds();
            }

            public void Restore()
            {
                if (_mesh == null || _origVerts == null || _mesh.vertexCount != _origVerts.Length)
                    return;

                _mesh.vertices = _origVerts;
                if (_origNormals != null && _origNormals.Length == _mesh.vertexCount)
                    _mesh.normals = _origNormals;
                else
                    _mesh.RecalculateNormals();
                _mesh.RecalculateBounds();
            }

            public void Dispose()
            {
                try
                {
                    Restore();
                }
                catch
                {
                    // ignored
                }

                if (_smr != null && _mesh != null)
                {
                    if (_smr.sharedMesh == _mesh && _originalShared != null)
                        _smr.sharedMesh = _originalShared;
                    UnityEngine.Object.Destroy(_mesh);
                }

                _mesh = null;
                _originalShared = null;
                _positions = _scratch = null;
                _origVerts = null;
                _origNormals = null;
                _bindings = null;
                _neighbors = null;
                _weldGroups = null;
                _valid = false;
            }
        }

        private void LogRenderers()
        {
            Renderer body = _cha.rendBody;
            _log?.LogDebug("[LegSqueeze] rendBody=" +
                          (body == null ? "null" : body.GetType().Name + " '" + body.name + "'"));

            Renderer[] renderers = _cha.GetComponentsInChildren<Renderer>(true);
            int printed = 0;
            for (int i = 0; i < renderers.Length && printed < 30; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (r is SkinnedMeshRenderer || r.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _log?.LogDebug("[LegSqueeze] renderer: " + r.GetType().Name + " '" + r.name + "'");
                    printed++;
                }
            }
        }

        // Only changed edges need new shading. Fade by relative edge deformation
        // so the transition is independent of mesh scale and subdivision density.
        private static void PreserveRestNormals(Vector3[] normals, Vector3[] restNormals,
            Vector3[] vertices, Vector3[] rest, int[][] neighbors)
        {
            if (neighbors == null) return;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 delta = vertices[i] - rest[i];
                float change = 0f;
                int[] adjacent = neighbors[i];
                if (adjacent != null)
                {
                    foreach (int j in adjacent)
                    {
                        float edgeSq = (rest[j] - rest[i]).sqrMagnitude;
                        if (edgeSq < 1e-12f) continue;
                        float diffSq = (vertices[j] - rest[j] - delta).sqrMagnitude;
                        change = Mathf.Max(change, diffSq / edgeSq);
                        if (change >= 0.0025f) break;
                    }
                }
                if (change <= 1e-10f)
                    normals[i] = restNormals[i];
                else if (change < 0.0025f)
                    normals[i] = Vector3.Lerp(restNormals[i], normals[i], Mathf.Sqrt(change) / 0.05f).normalized;
            }
        }

        private static List<int>[] BuildWeldGroups(Vector3[] verts)
        {
            Dictionary<Vector3Int, List<int>> map = new Dictionary<Vector3Int, List<int>>();
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3Int key = new Vector3Int(
                    Mathf.RoundToInt(verts[i].x * 10000f),
                    Mathf.RoundToInt(verts[i].y * 10000f),
                    Mathf.RoundToInt(verts[i].z * 10000f));

                List<int> list;
                if (!map.TryGetValue(key, out list))
                {
                    list = new List<int>();
                    map[key] = list;
                }
                list.Add(i);
            }

            List<List<int>> groups = new List<List<int>>();
            foreach (KeyValuePair<Vector3Int, List<int>> pair in map)
            {
                if (pair.Value.Count > 1)
                    groups.Add(pair.Value);
            }
            return groups.ToArray();
        }

        private static void SmoothNormals(Vector3[] normals, int[][] neighbors,
            List<int>[] weldGroups, float strength, int iterations, Vector3[] scratch)
        {
            if (normals == null || neighbors == null || normals.Length == 0)
                return;

            float blend = Mathf.Clamp01(strength) * 0.5f;
            if (blend <= 0.0001f)
                return;

            int count = normals.Length;
            Vector3[] src = normals;
            Vector3[] dst = scratch;

            for (int iteration = 0; iteration < iterations; iteration++)
            {
                for (int i = 0; i < count; i++)
                {
                    int[] nb = neighbors[i];
                    if (nb == null || nb.Length == 0)
                    {
                        dst[i] = src[i];
                        continue;
                    }

                    Vector3 sum = Vector3.zero;
                    int valid = 0;
                    for (int k = 0; k < nb.Length; k++)
                    {
                        int j = nb[k];
                        if (j >= 0 && j < count)
                        {
                            sum += src[j];
                            valid++;
                        }
                    }

                    if (valid == 0)
                    {
                        dst[i] = src[i];
                        continue;
                    }

                    Vector3 avg = sum / valid;
                    Vector3 v = Vector3.Lerp(src[i], avg, blend);
                    dst[i] = v.sqrMagnitude > 1e-8f ? v.normalized : src[i];
                }

                // Keep normals continuous across UV seams, otherwise each UV
                // island is smoothed separately and the thigh shows four patches.
                if (weldGroups != null)
                {
                    for (int g = 0; g < weldGroups.Length; g++)
                    {
                        List<int> group = weldGroups[g];
                        if (group == null || group.Count < 2)
                            continue;

                        Vector3 sum = Vector3.zero;
                        for (int i = 0; i < group.Count; i++)
                        {
                            int idx = group[i];
                            if (idx >= 0 && idx < count)
                                sum += dst[idx];
                        }

                        if (sum.sqrMagnitude < 1e-8f)
                            continue;

                        Vector3 avg = sum.normalized;
                        for (int i = 0; i < group.Count; i++)
                        {
                            int idx = group[i];
                            if (idx >= 0 && idx < count)
                                dst[idx] = avg;
                        }
                    }
                }

                Vector3[] swap = src;
                src = dst;
                dst = swap;
            }

            if (src != normals) Array.Copy(src, normals, count);
        }

        private static void WeldGroupPositions(List<int>[] groups, Vector3[] verts)
        {
            if (groups == null)
                return;

            for (int g = 0; g < groups.Length; g++)
            {
                List<int> group = groups[g];
                if (group == null || group.Count < 2)
                    continue;

                Vector3 sum = Vector3.zero;
                for (int i = 0; i < group.Count; i++)
                    sum += verts[group[i]];

                Vector3 avg = sum / group.Count;
                for (int i = 0; i < group.Count; i++)
                    verts[group[i]] = avg;
            }
        }

        private static void WeldGroupNormals(List<int>[] groups, Vector3[] normals)
        {
            if (groups == null)
                return;

            for (int g = 0; g < groups.Length; g++)
            {
                List<int> group = groups[g];
                if (group == null || group.Count < 2)
                    continue;

                Vector3 sum = Vector3.zero;
                for (int i = 0; i < group.Count; i++)
                    sum += normals[group[i]];

                if (sum.sqrMagnitude < 1e-8f)
                    continue;

                Vector3 avg = sum.normalized;
                for (int i = 0; i < group.Count; i++)
                    normals[group[i]] = avg;
            }
        }

        private static int[][] BuildNeighbors(Mesh mesh)
        {
            int count = mesh.vertexCount;
            List<int>[] lists = new List<int>[count];

            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                int[] tris = mesh.GetTriangles(sub);
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int a = tris[i];
                    int b = tris[i + 1];
                    int c = tris[i + 2];
                    AddNeighbor(lists, a, b);
                    AddNeighbor(lists, a, c);
                    AddNeighbor(lists, b, a);
                    AddNeighbor(lists, b, c);
                    AddNeighbor(lists, c, a);
                    AddNeighbor(lists, c, b);
                }
            }

            int[][] result = new int[count][];
            for (int i = 0; i < count; i++)
            {
                if (lists[i] != null)
                    result[i] = lists[i].ToArray();
            }
            return result;
        }

        private static void AddNeighbor(List<int>[] lists, int from, int to)
        {
            if (from < 0 || to < 0 || from >= lists.Length || to >= lists.Length)
                return;

            List<int> list = lists[from];
            if (list == null)
            {
                list = new List<int>();
                lists[from] = list;
            }
            list.Add(to);
        }

        private static Transform FindBoneInArray(Transform[] bones, string name)
        {
            if (bones == null) return null;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && bones[i].name == name)
                    return bones[i];
            }
            return null;
        }

        private static int FindBoneIndex(Transform[] bones, Transform target)
        {
            if (bones == null || target == null) return -1;

            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == target)
                    return i;
            }

            // KKS sometimes has duplicate bone hierarchies (body vs animation),
            // so the transform instance can differ even though the bone name matches.
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] != null && bones[i].name == target.name)
                    return i;
            }

            return -1;
        }

        private static float WeightFor(BoneWeight bw, int index)
        {
            if (index < 0) return 0f;
            if (bw.boneIndex0 == index) return bw.weight0;
            if (bw.boneIndex1 == index) return bw.weight1;
            if (bw.boneIndex2 == index) return bw.weight2;
            if (bw.boneIndex3 == index) return bw.weight3;
            return 0f;
        }

        private void DisposeMeshOnly()
        {
            DisposeClothing();
            ClothingSignature = 0;

            if (_smr != null && _mesh != null)
            {
                if (_smr.sharedMesh == _mesh && _originalSharedMesh != null)
                    _smr.sharedMesh = _originalSharedMesh;
                UnityEngine.Object.Destroy(_mesh);
            }

            _smr = null;
            _mesh = null;
            _originalSharedMesh = null;
            _positions = _scratch = null;
            _origVerts = null;
            _origNormals = null;
            _weights = null;
            _bindposes = null;
            _bones = null;
            _bindings = null;
            _neighbors = null;
            _weldGroups = null;
            _legs = null;
            _subdivided = false;
            _valid = false;
        }

        public void Dispose()
        {
            try
            {
                Restore();
            }
            catch
            {
                // ignored
            }
            DisposeMeshOnly();
        }
    }
}
