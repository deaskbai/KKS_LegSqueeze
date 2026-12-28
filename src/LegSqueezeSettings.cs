using System;
using UnityEngine;

namespace KKS.LegSqueeze
{
    [Serializable]
    public class LegSqueezeSettings
    {
        public bool Enabled;
        public bool LeftLegEnabled = true;
        public bool RightLegEnabled = true;
        public bool IsLegEnabled(int leg) => leg == 0 ? LeftLegEnabled : leg == 1 && RightLegEnabled;
        public bool GrooveEnabled = true;
        public bool UpperBulgeEnabled = true;
        public bool LowerBulgeEnabled = true;

        // 沿大腿归一化位置（0=髋，1=膝）
        public float BandCenter = 0.44f;
        public float BandWidth = 0.1f;

        public float DepthPct = 10f;
        public float Blend = 1f;          // 0=平行等深, 1=圆柱等半径
        public float EdgeRound = 0.016f;
        public float EdgePress = 0.95f;
        public float PeakDist = 0.026f, LowerPeakDist = 0.070f;
        public float Reach = 0.148f, LowerReach = 0.210f;
        public float Rise = 4f, LowerRise = 2f;
        public float LowerShare = 50f;
        public int AutoShape = CurveShape.All;
        public float Bow = 0.05f;
        public float Gravity = 1f;
        public float Roundness = 0.12f;
        public float Smooth = 0.35f;
        public float NormalSmooth = 0.20f;
        public const int DefaultSubdivisionLevel = 2;
        public const int MaxSubdivisionLevel = 5;
        public int SubdivisionLevel = DefaultSubdivisionLevel;
        // Immutable across outfit clones. Each entry contains a mode and a base64 item key.
        public string FollowRules = "";

        public int FollowMode(string key)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(FollowRules)) return 0;
            foreach (string rule in FollowRules.Split(';'))
                if (rule == "1" + key || rule == "2" + key) return rule[0] - '0';
            return 0;
        }

        public void SetFollowMode(string key, int mode)
        {
            if (string.IsNullOrEmpty(key) || mode < 0 || mode > 2) return;
            var entries = new System.Collections.Generic.List<string>();
            foreach (string rule in FollowRules.Split(';'))
                if (rule.Length > 1 && rule.Substring(1) != key) entries.Add(rule);
            if (mode != 0) entries.Add(mode + key);
            FollowRules = string.Join(";", entries);
        }
        public bool Conserve = true;
        public float BulgePct = 9f;
        public float LowerBulgePct = 9f;
        public float BulgeScale = 1f;

        // 按骨骼局部长度存的锚点；<0 表示还没算过
        public float BandCenterLocal = -1f;
        public float BandWidthLocal = -1f;

        public static LegSqueezeSettings CreateDefault()
        {
            return new LegSqueezeSettings();
        }

        public LegSqueezeSettings Clone()
        {
            return (LegSqueezeSettings)MemberwiseClone();
        }

        public void Clamp()
        {
            BandCenter = Mathf.Clamp(BandCenter, 0.01f, 0.99f);
            BandWidth = Mathf.Clamp(BandWidth, 0.02f, 0.25f);
            DepthPct = Mathf.Clamp(DepthPct, 0f, 26f);
            Blend = Mathf.Clamp01(Blend);
            EdgeRound = Mathf.Clamp(EdgeRound, 0.002f, 0.09f);
            EdgePress = Mathf.Clamp(EdgePress, 0f, 0.95f);
            PeakDist = Mathf.Clamp(PeakDist, 0.004f, 0.14f);
            LowerPeakDist = Mathf.Clamp(LowerPeakDist, 0.004f, 0.14f);
            LowerReach = Mathf.Clamp(LowerReach, 0.06f, 0.40f);
            Rise = Mathf.Clamp(Rise, 2f, 8f);
            LowerRise = Mathf.Clamp(LowerRise, 2f, 8f);
            LowerShare = Mathf.Clamp(LowerShare, 0f, 100f);
            AutoShape &= CurveShape.All;
            LowerBulgePct = Mathf.Clamp(LowerBulgePct, 0f, 26f);
            Reach = Mathf.Clamp(Reach, 0.06f, 0.40f);
            Bow = Mathf.Clamp01(Bow);
            Gravity = Mathf.Clamp01(Gravity);
            Roundness = Mathf.Clamp01(Roundness);
            Smooth = Mathf.Clamp01(Smooth);
            NormalSmooth = Mathf.Clamp01(NormalSmooth);
            SubdivisionLevel = Mathf.Clamp(SubdivisionLevel, 1, MaxSubdivisionLevel);
            BulgePct = Mathf.Clamp(BulgePct, 0f, 26f);
            BulgeScale = Mathf.Clamp(BulgeScale, 0.2f, 2.5f);
        }
    }
}
