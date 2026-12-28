using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using ExtensibleSaveFormat;
using KKAPI;
using KKAPI.Chara;
using UnityEngine;

namespace KKS.LegSqueeze
{
    /// <summary>
    /// 每个角色一个；负责按 coordinate 读写参数，并把参数应用到身体网格。
    /// </summary>
    public class LegSqueezeController : CharaCustomFunctionController
    {
        public LegSqueezeSettings Settings = LegSqueezeSettings.CreateDefault();

        private LegSqueezeDeformer _deformer;
        private Coroutine _refreshRoutine;
        private float _nextBodyCheck;
        private float _refineAfter;
        private float _skipCoordinateUntil;
        private ChaFileCoordinate _lastCoordinate;
        private int _lastOutfitType = -1;
        private Dictionary<int, LegSqueezeSettings> _outfits = new Dictionary<int, LegSqueezeSettings>();

        public bool HasDeformer => _deformer != null && _deformer.IsValid;
        public float ThighLength => _deformer != null ? _deformer.ThighLength : 0f;

        protected override void OnReload(GameMode currentGameMode, bool maintainState)
        {
            base.OnReload(currentGameMode, maintainState);

            if (!maintainState)
            {
                EnsureOutfits();
                _outfits.Clear();
                Settings = LegSqueezeSettings.CreateDefault();
                LoadFromCharacterCard(currentGameMode);
                _lastOutfitType = GetCurrentOutfitType();
                _lastCoordinate = GetCurrentOutfit();
                _skipCoordinateUntil = Time.realtimeSinceStartup + 2f;

                LegSqueezePlugin.Log?.LogDebug(
                    "[LegSqueeze] OnReload: character data loaded, enabled=" + Settings.Enabled);
            }

            ScheduleRefresh();
            MakerUI.RefreshFromController(this);
        }

        protected override void OnCoordinateBeingLoaded(ChaFileCoordinate coordinate, bool maintainState)
        {
            base.OnCoordinateBeingLoaded(coordinate, maintainState);

            if (!maintainState)
            {
                if (Time.realtimeSinceStartup < _skipCoordinateUntil)
                {
                    _skipCoordinateUntil = 0f;
                    LegSqueezePlugin.Log?.LogDebug(
                        "[LegSqueeze] card-load coordinate skipped, keeping character settings enabled=" +
                        Settings.Enabled);
                }
                else
                {
                    PluginData coordinateData = null;
                    try
                    {
                        coordinateData = GetCoordinateExtendedData(coordinate);
                    }
                    catch
                    {
                        // ignored
                    }

                    bool isCharacterBlob = coordinateData != null && coordinateData.data != null &&
                                           coordinateData.data.ContainsKey("outfitCount");
                    bool isSingleCoordinate = coordinateData != null && coordinateData.data != null &&
                                              coordinateData.data.ContainsKey("enabled") &&
                                              !isCharacterBlob;

                    if (isSingleCoordinate)
                    {
                        bool loaded = LoadFromCoordinate(coordinate);
                        if (loaded)
                            SaveCurrentToOutfits();
                        LegSqueezePlugin.Log?.LogDebug(
                            "[LegSqueeze] coordinate card load: data=" + loaded +
                            " enabled=" + Settings.Enabled);
                        _lastOutfitType = GetCurrentOutfitType();
                    }
                    else
                    {
                        LegSqueezePlugin.Log?.LogDebug(
                            "[LegSqueeze] outfit/character coordinate ignored; keeping per-outfit settings enabled=" +
                            Settings.Enabled);
                    }
                }

                _lastCoordinate = coordinate;
            }

            ScheduleRefresh();
            MakerUI.RefreshFromController(this);
        }

        public void SaveToCharacterFile(ChaFile file)
        {
            if (file == null)
                return;

            try
            {
                ExtensibleSaveFormat.ExtendedSave.SetExtendedDataById(
                    file, LegSqueezePlugin.Guid, BuildAllOutfitsData());
                LegSqueezePlugin.Log?.LogDebug(
                    "[LegSqueeze] CardBeingSaved event wrote 4 outfits enabled=" + Settings.Enabled);
            }
            catch (Exception e)
            {
                LegSqueezePlugin.Log?.LogError("[LegSqueeze] CardBeingSaved write failed: " + e);
            }
        }

        protected override void OnCoordinateBeingSaved(ChaFileCoordinate coordinate)
        {
            SaveToCoordinate(coordinate);
            LegSqueezePlugin.Log?.LogDebug(
                "[LegSqueeze] OnCoordinateBeingSaved enabled=" + Settings.Enabled);
            base.OnCoordinateBeingSaved(coordinate);
        }

        protected override void OnCardBeingSaved(GameMode currentGameMode)
        {
            // Character cards and Studio scenes use character-level extended data,
            // not the nested coordinate data.
            try
            {
                PluginData data = BuildAllOutfitsData();
                SetExtendedData(data);

                ChaFileCoordinate currentCoordinate = GetCurrentOutfit();
                if (currentCoordinate != null)
                    SetCoordinateExtendedData(currentCoordinate, data);

                LegSqueezePlugin.Log?.LogDebug(
                    "[LegSqueeze] OnCardBeingSaved wrote 4 outfits enabled=" + Settings.Enabled);
            }
            catch (Exception e)
            {
                LegSqueezePlugin.Log?.LogError("[LegSqueeze] save character data failed: " + e);
            }
        }

        internal LegSqueezeDeformer CurrentDeformer => _deformer;
        internal void ScheduleRefresh()
        {
            _refineAfter = 0f;
            if (!isActiveAndEnabled)
                return;

            if (_refreshRoutine != null)
                StopCoroutine(_refreshRoutine);
            _refreshRoutine = StartCoroutine(RefreshRoutine());
        }

        private IEnumerator RefreshRoutine()
        {
            // 等游戏把网格/骨骼重建完
            yield return null;
            yield return null;

            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (this == null || ChaControl == null)
                {
                    _refreshRoutine = null;
                    yield break;
                }

                try
                {
                    if (_deformer != null)
                    {
                        _deformer.Dispose();
                        _deformer = null;
                    }

                    _deformer = new LegSqueezeDeformer(ChaControl, LegSqueezePlugin.Log, Settings);
                    if (_deformer.Refresh(Settings.SubdivisionLevel, Settings.Enabled))
                    {
                        ApplyLocalAnchors();
                        _deformer.Apply(Settings);
                        MakerUI.RefreshFromController(this);
                        _refreshRoutine = null;
                        yield break;
                    }

                    _deformer.Dispose();
                    _deformer = null;
                }
                catch (Exception e)
                {
                    LegSqueezePlugin.Log?.LogError("[LegSqueeze] refresh failed on " + ChaControl.name + ": " + e);
                    if (_deformer != null)
                    {
                        _deformer.Dispose();
                        _deformer = null;
                    }
                }

                yield return new WaitForSeconds(0.5f);
            }

            LegSqueezePlugin.Log?.LogWarning("[LegSqueeze] gave up refreshing body mesh on " + ChaControl.name);
            _refreshRoutine = null;
            MakerUI.RefreshFromController(this);
        }

        private void LateUpdate()
        {
            if (_refineAfter > 0f && Time.realtimeSinceStartup >= _refineAfter)
            {
                _refineAfter = 0f;
                if (Settings.Enabled && Settings.SubdivisionLevel > 3 && _refreshRoutine == null)
                    ScheduleRefresh();
            }
            if (_refreshRoutine == null && ChaControl != null)
                _deformer?.UpdateVisibility(Settings);
            float now = Time.realtimeSinceStartup;
            if (now < _nextBodyCheck)
                return;
            _nextBodyCheck = now + 0.5f;

            if (ChaControl == null)
                return;

            CheckOutfitChange();

            if (_refreshRoutine != null || _deformer == null)
                return;

            Renderer body = ChaControl.rendBody;
            if (body == null)
                return;

            if (body != _deformer.BodyRenderer)
            {
                ScheduleRefresh();
                return;
            }

            SkinnedMeshRenderer smr = body as SkinnedMeshRenderer;
            if (smr != null && smr.sharedMesh != _deformer.CurrentMesh)
            {
                ScheduleRefresh();
                return;
            }

            long clothingSignature = LegSqueezeDeformer.ComputeClothingSignature(ChaControl);
            if (clothingSignature != _deformer.ClothingSignature)
                ScheduleRefresh();
        }

        private void CheckOutfitChange()
        {
            int outfitType = GetCurrentOutfitType();
            if (outfitType < 0 || outfitType == _lastOutfitType)
                return;

            if (_lastOutfitType >= 0)
            {
                SaveCurrentToOutfits(_lastOutfitType);
                LegSqueezePlugin.Log?.LogDebug(
                    "[LegSqueeze] outfit switch: saved previous outfit " + _lastOutfitType +
                    " enabled=" + Settings.Enabled);
            }

            _lastOutfitType = outfitType;
            _lastCoordinate = GetCurrentOutfit();

            if (Time.realtimeSinceStartup < _skipCoordinateUntil)
            {
                _skipCoordinateUntil = 0f;
                return;
            }

            Settings = GetOutfitSettings(outfitType).Clone();
            LegSqueezePlugin.Log?.LogDebug(
                "[LegSqueeze] outfit switch: outfit=" + outfitType +
                " enabled=" + Settings.Enabled);

            ScheduleRefresh();
            MakerUI.RefreshFromController(this);
        }

        private int GetCurrentOutfitType()
        {
            return ChaControl != null && ChaControl.fileStatus != null
                ? ChaControl.fileStatus.coordinateType
                : -1;
        }

        private ChaFileCoordinate GetCurrentOutfit()
        {
            return GetOutfitCoordinate(GetCurrentOutfitType());
        }

        private ChaFileCoordinate GetOutfitCoordinate(int outfitType)
        {
            if (ChaControl == null || ChaControl.chaFile == null)
                return null;

            ChaFileCoordinate[] coordinates = ChaControl.chaFile.coordinate;
            if (coordinates == null || outfitType < 0 || outfitType >= coordinates.Length)
                return null;

            return coordinates[outfitType];
        }

        public void ApplySettings()
        {
            if (_deformer == null || !_deformer.IsValid)
            {
                ScheduleRefresh();
                return;
            }

            if (Settings.Enabled && !_deformer.Subdivided)
            {
                ScheduleRefresh();
                return;
            }

            if (Settings.Enabled && _deformer.SubdivisionLevel != Settings.SubdivisionLevel)
            {
                ScheduleRefresh();
                return;
            }

            try
            {
                _deformer.Apply(Settings);
                // Preview with the current topology while dragging. Rebuild from the
                // original mesh once the user stops moving the controls.
                if (Settings.Enabled && Settings.SubdivisionLevel > 3)
                    _refineAfter = Time.realtimeSinceStartup + 0.35f;
            }
            catch (Exception e)
            {
                LegSqueezePlugin.Log?.LogError("[LegSqueeze] apply failed: " + e);
            }
        }

        /// <summary>用腿骨局部锚点换算当前角色的归一化位置。</summary>
        private void ApplyLocalAnchors()
        {
            float len = ThighLength;
            if (len <= 0f)
                return;

            if (Settings.BandCenterLocal > 0f)
                Settings.BandCenter = Mathf.Clamp(Settings.BandCenterLocal / len, 0.01f, 0.99f);
            if (Settings.BandWidthLocal > 0f)
                Settings.BandWidth = Mathf.Clamp(Settings.BandWidthLocal / len, 0.02f, 0.25f);
        }

        private bool LoadFromCoordinate(ChaFileCoordinate coordinate)
        {
            Settings = LegSqueezeSettings.CreateDefault();
            if (coordinate == null)
                return false;

            PluginData data;
            try
            {
                data = GetCoordinateExtendedData(coordinate);
            }
            catch (Exception e)
            {
                LegSqueezePlugin.Log?.LogWarning("[LegSqueeze] read extended data failed: " + e.Message);
                return false;
            }

            if (data == null || data.data == null)
                return false;

            ApplyData(data);
            return true;
        }

        private bool LoadFromCharacterCard(GameMode mode)
        {
            try
            {
                // In Maker, OnReload runs while the card is being loaded. The
                // current character data is still the previous one; read the
                // character data that is being loaded instead.
                bool fromLoadedChara = mode == GameMode.Maker;
                PluginData data = GetExtendedData(fromLoadedChara);
                if (data != null && data.data != null)
                {
                    if (data.data.ContainsKey("outfitCount"))
                    {
                        LoadAllOutfits(data);
                        LegSqueezePlugin.Log?.LogDebug(
                            "[LegSqueeze] loaded 4-outfit character data fromLoaded=" + fromLoadedChara +
                            " enabled=" + Settings.Enabled);
                    }
                    else
                    {
                        ApplyData(data);
                        LegSqueezePlugin.Log?.LogDebug(
                            "[LegSqueeze] loaded legacy character data fromLoaded=" + fromLoadedChara +
                            " enabled=" + Settings.Enabled);
                    }
                    return true;
                }

                LegSqueezePlugin.Log?.LogDebug(
                    "[LegSqueeze] character card data missing fromLoaded=" + fromLoadedChara);
            }
            catch (Exception e)
            {
                LegSqueezePlugin.Log?.LogWarning("[LegSqueeze] read character data failed: " + e.Message);
            }
            return false;
        }

        private void EnsureOutfits()
        {
            if (_outfits == null)
                _outfits = new Dictionary<int, LegSqueezeSettings>();
        }

        private int GetRuntimeOutfitCount()
        {
            int count = 1;

            if (ChaControl != null && ChaControl.chaFile != null &&
                ChaControl.chaFile.coordinate != null)
            {
                count = Math.Max(count, ChaControl.chaFile.coordinate.Length);
            }

            count = Math.Max(count, Enum.GetValues(typeof(ChaFileDefine.CoordinateType)).Length);

            if (_outfits != null)
            {
                foreach (int key in _outfits.Keys)
                    count = Math.Max(count, key + 1);
            }

            return count;
        }

        private void LoadAllOutfits(PluginData data)
        {
            EnsureOutfits();

            int savedCount = (int)GetFloat(data, "outfitCount", 0f);
            int count = Math.Max(GetRuntimeOutfitCount(), savedCount);

            for (int i = 0; i < count; i++)
                _outfits[i] = ReadOutfitSettings(data, "o" + i + "_");

            int type = GetCurrentOutfitType();
            Settings = GetOutfitSettings(type).Clone();
        }

        private LegSqueezeSettings GetOutfitSettings(int outfitType)
        {
            EnsureOutfits();
            if (outfitType < 0)
                return LegSqueezeSettings.CreateDefault();

            LegSqueezeSettings settings;
            if (!_outfits.TryGetValue(outfitType, out settings) || settings == null)
            {
                settings = LegSqueezeSettings.CreateDefault();
                _outfits[outfitType] = settings;
            }

            return settings;
        }

        private void SaveCurrentToOutfits()
        {
            SaveCurrentToOutfits(GetCurrentOutfitType());
        }

        private void SaveCurrentToOutfits(int outfitType)
        {
            if (outfitType < 0)
                return;

            EnsureOutfits();
            _outfits[outfitType] = Settings.Clone();
        }

        private PluginData BuildAllOutfitsData()
        {
            SaveCurrentToOutfits();
            EnsureOutfits();

            int count = GetRuntimeOutfitCount();
            PluginData data = new PluginData();
            data.version = 2;
            data.data["outfitCount"] = count;
            for (int i = 0; i < count; i++)
                WriteOutfitSettings(data, "o" + i + "_", GetOutfitSettings(i));
            return data;
        }

        private static void WriteCurve(PluginData data, string p, LegSqueezeSettings s)
        {
            data.data[p + "autoShape"] = s.AutoShape;
            data.data[p + "lowerShare"] = s.LowerShare;
            data.data[p + "lowerPeak"] = s.LowerPeakDist;
            data.data[p + "lowerReach"] = s.LowerReach;
            data.data[p + "rise"] = s.Rise;
            data.data[p + "lowerRise"] = s.LowerRise;
            data.data[p + "lowerBulgePct"] = s.LowerBulgePct;
        }

        private static void ReadCurve(PluginData data, string p, LegSqueezeSettings s)
        {
            s.AutoShape = (int)GetFloat(data, p + "autoShape", CurveShape.All);
            s.LowerShare = GetFloat(data, p + "lowerShare", 50f);
            s.LowerPeakDist = GetFloat(data, p + "lowerPeak", 0.070f);
            s.LowerReach = GetFloat(data, p + "lowerReach", 0.210f);
            s.Rise = GetFloat(data, p + "rise", 4f);
            s.LowerRise = GetFloat(data, p + "lowerRise", 2f);
            s.LowerBulgePct = GetFloat(data, p + "lowerBulgePct", s.BulgePct);
        }

        private static void WriteOutfitSettings(PluginData data, string p, LegSqueezeSettings s)
        {
            data.data[p + "enabled"] = s.Enabled;
            data.data[p + "leftLeg"] = s.LeftLegEnabled;
            data.data[p + "rightLeg"] = s.RightLegEnabled;
            data.data[p + "groove"] = s.GrooveEnabled;
            data.data[p + "upper"] = s.UpperBulgeEnabled;
            data.data[p + "lower"] = s.LowerBulgeEnabled;
            data.data[p + "center"] = s.BandCenter;
            data.data[p + "width"] = s.BandWidth;
            data.data[p + "centerLocal"] = s.BandCenterLocal;
            data.data[p + "widthLocal"] = s.BandWidthLocal;
            data.data[p + "depth"] = s.DepthPct;
            data.data[p + "blend"] = s.Blend;
            data.data[p + "edgeRound"] = s.EdgeRound;
            data.data[p + "edgePress"] = s.EdgePress;
            data.data[p + "peak"] = s.PeakDist;
            data.data[p + "reach"] = s.Reach;
            data.data[p + "bow"] = s.Bow;
            data.data[p + "gravity"] = s.Gravity;
            data.data[p + "roundness"] = s.Roundness;
            data.data[p + "smooth"] = s.Smooth;
            data.data[p + "normalSmooth"] = s.NormalSmooth;
            data.data[p + "subdiv"] = s.SubdivisionLevel;
            data.data[p + "followRules"] = s.FollowRules;
            data.data[p + "conserve"] = s.Conserve;
            data.data[p + "bulgePct"] = s.BulgePct;
            WriteCurve(data, p, s);
            data.data[p + "bulgeScale"] = s.BulgeScale;
        }

        private static LegSqueezeSettings ReadOutfitSettings(PluginData data, string p)
        {
            LegSqueezeSettings s = LegSqueezeSettings.CreateDefault();
            s.Enabled = GetBool(data, p + "enabled", s.Enabled);
            s.LeftLegEnabled = GetBool(data, p + "leftLeg", s.LeftLegEnabled);
            s.RightLegEnabled = GetBool(data, p + "rightLeg", s.RightLegEnabled);
            s.GrooveEnabled = GetBool(data, p + "groove", s.GrooveEnabled);
            s.UpperBulgeEnabled = GetBool(data, p + "upper", s.UpperBulgeEnabled);
            s.LowerBulgeEnabled = GetBool(data, p + "lower", s.LowerBulgeEnabled);
            s.BandCenter = GetFloat(data, p + "center", s.BandCenter);
            s.BandWidth = GetFloat(data, p + "width", s.BandWidth);
            s.BandCenterLocal = GetFloat(data, p + "centerLocal", -1f);
            s.BandWidthLocal = GetFloat(data, p + "widthLocal", -1f);
            s.DepthPct = GetFloat(data, p + "depth", s.DepthPct);
            s.Blend = GetFloat(data, p + "blend", s.Blend);
            s.EdgeRound = GetFloat(data, p + "edgeRound", s.EdgeRound);
            s.EdgePress = GetFloat(data, p + "edgePress", s.EdgePress);
            s.PeakDist = GetFloat(data, p + "peak", s.PeakDist);
            s.Reach = GetFloat(data, p + "reach", s.Reach);
            s.Bow = GetFloat(data, p + "bow", s.Bow);
            s.Gravity = GetFloat(data, p + "gravity", s.Gravity);
            s.Roundness = GetFloat(data, p + "roundness", s.Roundness);
            s.Smooth = GetFloat(data, p + "smooth", s.Smooth);
            s.NormalSmooth = GetFloat(data, p + "normalSmooth", s.NormalSmooth);
            s.SubdivisionLevel = (int)GetFloat(data, p + "subdiv", s.SubdivisionLevel);
            s.FollowRules = ReadFollowRules(data, p);
            s.Conserve = GetBool(data, p + "conserve", s.Conserve);
            s.BulgePct = GetFloat(data, p + "bulgePct", s.BulgePct);
            ReadCurve(data, p, s);
            s.BulgeScale = GetFloat(data, p + "bulgeScale", s.BulgeScale);
            s.Clamp();
            return s;
        }

        private static string ReadFollowRules(PluginData data, string prefix)
        {
            object value;
            return data.data.TryGetValue(prefix + "followRules", out value) ? value as string ?? "" : "";
        }

        private void ApplyData(PluginData data)
        {
            Settings.FollowRules = ReadFollowRules(data, "");
            Settings.Enabled = GetBool(data, "enabled", Settings.Enabled);
            Settings.LeftLegEnabled = GetBool(data, "leftLegEnabled", Settings.LeftLegEnabled);
            Settings.RightLegEnabled = GetBool(data, "rightLegEnabled", Settings.RightLegEnabled);
            Settings.GrooveEnabled = GetBool(data, "grooveEnabled", Settings.GrooveEnabled);
            Settings.UpperBulgeEnabled = GetBool(data, "upperBulgeEnabled", Settings.UpperBulgeEnabled);
            Settings.LowerBulgeEnabled = GetBool(data, "lowerBulgeEnabled", Settings.LowerBulgeEnabled);
            Settings.BandCenter = GetFloat(data, "bandCenter", Settings.BandCenter);
            Settings.BandWidth = GetFloat(data, "bandWidth", Settings.BandWidth);
            Settings.BandCenterLocal = GetFloat(data, "bandCenterLocal", -1f);
            Settings.BandWidthLocal = GetFloat(data, "bandWidthLocal", -1f);
            Settings.DepthPct = GetFloat(data, "depthPct", Settings.DepthPct);
            Settings.Blend = GetFloat(data, "blend", Settings.Blend);
            Settings.EdgeRound = GetFloat(data, "edgeRound", Settings.EdgeRound);
            Settings.EdgePress = GetFloat(data, "edgePress", Settings.EdgePress);
            Settings.PeakDist = GetFloat(data, "peakDist", Settings.PeakDist);
            Settings.Reach = GetFloat(data, "reach", Settings.Reach);
            Settings.Bow = GetFloat(data, "bow", Settings.Bow);
            Settings.Gravity = GetFloat(data, "gravity", Settings.Gravity);
            Settings.Roundness = GetFloat(data, "roundness", Settings.Roundness);
            Settings.Smooth = GetFloat(data, "smooth", Settings.Smooth);
            Settings.NormalSmooth = GetFloat(data, "normalSmooth", Settings.NormalSmooth);
            Settings.SubdivisionLevel = (int)GetFloat(data, "subdivisionLevel", Settings.SubdivisionLevel);
            Settings.Conserve = GetBool(data, "conserve", Settings.Conserve);
            Settings.BulgePct = GetFloat(data, "bulgePct", Settings.BulgePct);
            ReadCurve(data, "", Settings);
            Settings.BulgeScale = GetFloat(data, "bulgeScale", Settings.BulgeScale);
            Settings.Clamp();
        }

        private void SaveToCoordinate(ChaFileCoordinate coordinate)
        {
            if (coordinate == null)
                return;

            try
            {
                SetCoordinateExtendedData(coordinate, BuildData());
            }
            catch (Exception e)
            {
                LegSqueezePlugin.Log?.LogError("[LegSqueeze] write extended data failed: " + e);
            }
        }

        private PluginData BuildData()
        {
            float len = ThighLength;
            Settings.BandCenterLocal = len > 0f ? Settings.BandCenter * len : -1f;
            Settings.BandWidthLocal = len > 0f ? Settings.BandWidth * len : -1f;

            PluginData data = new PluginData();
            data.version = 1;
            data.data["enabled"] = Settings.Enabled;
            data.data["leftLegEnabled"] = Settings.LeftLegEnabled;
            data.data["rightLegEnabled"] = Settings.RightLegEnabled;
            data.data["grooveEnabled"] = Settings.GrooveEnabled;
            data.data["upperBulgeEnabled"] = Settings.UpperBulgeEnabled;
            data.data["lowerBulgeEnabled"] = Settings.LowerBulgeEnabled;
            data.data["bandCenter"] = Settings.BandCenter;
            data.data["bandWidth"] = Settings.BandWidth;
            data.data["bandCenterLocal"] = Settings.BandCenterLocal;
            data.data["bandWidthLocal"] = Settings.BandWidthLocal;
            data.data["depthPct"] = Settings.DepthPct;
            data.data["blend"] = Settings.Blend;
            data.data["edgeRound"] = Settings.EdgeRound;
            data.data["edgePress"] = Settings.EdgePress;
            data.data["peakDist"] = Settings.PeakDist;
            data.data["reach"] = Settings.Reach;
            data.data["bow"] = Settings.Bow;
            data.data["gravity"] = Settings.Gravity;
            data.data["roundness"] = Settings.Roundness;
            data.data["smooth"] = Settings.Smooth;
            data.data["normalSmooth"] = Settings.NormalSmooth;
            data.data["subdivisionLevel"] = Settings.SubdivisionLevel;
            data.data["followRules"] = Settings.FollowRules;
            data.data["conserve"] = Settings.Conserve;
            data.data["bulgePct"] = Settings.BulgePct;
            WriteCurve(data, "", Settings);
            data.data["bulgeScale"] = Settings.BulgeScale;
            return data;
        }

        private static bool GetBool(PluginData data, string key, bool fallback)
        {
            object value;
            if (data.data.TryGetValue(key, out value) && value != null)
            {
                try { return Convert.ToBoolean(value, CultureInfo.InvariantCulture); }
                catch { }
            }
            return fallback;
        }

        private static float GetFloat(PluginData data, string key, float fallback)
        {
            object value;
            if (data.data.TryGetValue(key, out value) && value != null)
            {
                try { return Convert.ToSingle(value, CultureInfo.InvariantCulture); }
                catch { }
            }
            return fallback;
        }

        protected override void OnDestroy()
        {
            if (_refreshRoutine != null)
            {
                StopCoroutine(_refreshRoutine);
                _refreshRoutine = null;
            }

            if (_deformer != null)
            {
                _deformer.Dispose();
                _deformer = null;
            }

            base.OnDestroy();
        }
    }
}
