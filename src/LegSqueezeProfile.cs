using UnityEngine;

namespace KKS.LegSqueeze
{
    /// <summary>
    /// 单条腿的 2D 剖面模型（和 index.html / _render.py 同一套数学）。
    /// 3D 里把 halfAt(s) 换成网格采样出来的平均半径 R(s)，
    /// 位移只沿骨轴径向施加。
    /// </summary>
    public sealed class LegSqueezeProfile
    {
        public const int ProfileBins = 64;

        private readonly float[] _radii = new float[ProfileBins];

        public float BoneLength = 1f;
        public LegSqueezeSettings Settings;

        public float Center;
        public float HalfWidth;
        public float Rc;
        public float DepthC;
        public float RBand;
        public float EdgeTop;
        public float EdgeBot;
        public float BulgeTop;
        public float BulgeBot;

        public void SetRadii(float[] radii, float boneLength)
        {
            BoneLength = Mathf.Max(0.0001f, boneLength);
            for (int i = 0; i < ProfileBins; i++)
                _radii[i] = radii != null && i < radii.Length ? Mathf.Max(0.01f, radii[i]) : 0.01f;
        }

        public float Radius(float s)
        {
            s = Mathf.Clamp01(s);
            float x = s * (ProfileBins - 1);
            int i = Mathf.Clamp((int)x, 0, ProfileBins - 1);
            int j = Mathf.Min(i + 1, ProfileBins - 1);
            float f = x - i;
            return Mathf.Max(0.01f, _radii[i] * (1f - f) + _radii[j] * f);
        }

        public void Prepare(LegSqueezeSettings settings)
        {
            Settings = settings;
            Settings.Clamp();

            Center = Mathf.Clamp(Settings.BandCenter, 0.01f, 0.99f);
            HalfWidth = Mathf.Clamp(Settings.BandWidth * 0.5f, 0.005f, 0.125f);

            Rc = Radius(Center);
            DepthC = Settings.DepthPct * 0.01f * Rc;
            RBand = Rc - DepthC;

            EdgeTop = Settings.GrooveEnabled ? EdgeValue(true) : 0f;
            EdgeBot = Settings.GrooveEnabled ? EdgeValue(false) : 0f;

            if (Settings.UpperBulgeEnabled)
            {
                BulgeTop = Settings.Conserve ? SolveBulge(true) : Settings.BulgePct * 0.01f * Rc;
            }
            else
            {
                BulgeTop = 0f;
            }

            if (Settings.LowerBulgeEnabled)
            {
                BulgeBot = Settings.Conserve ? SolveBulge(false) : Settings.BulgePct * 0.01f * Rc;
            }
            else
            {
                BulgeBot = 0f;
            }

            BulgeTop = Mathf.Max(0f, BulgeTop * Settings.BulgeScale);
            BulgeBot = Mathf.Max(0f, BulgeBot * Settings.BulgeScale);
        }

        private static float SmoothStep(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private float InsideRaw(float s)
        {
            float par = -DepthC;
            float cyl = RBand - Radius(s);
            float blend = Mathf.Clamp01(Settings.Blend);
            if (blend <= 0f) return par;
            if (blend >= 1f) return cyl;
            return par + (cyl - par) * blend;
        }

        private float GrooveFactor(float r)
        {
            float round = Mathf.Min(Settings.EdgeRound, HalfWidth * 0.999f);
            float flat = HalfWidth - round;
            if (r <= flat) return 1f;
            return 1f - (1f - Settings.EdgePress) * SmoothStep((r - flat) / round);
        }

        private float BowFactor(float r)
        {
            float t = Mathf.Clamp01(r / HalfWidth);
            float k = (1f - t * t) * (1f - t * t);
            return (1f + Settings.Bow * k) / (1f + Settings.Bow);
        }

        private float SideDepth(float r, bool top)
        {
            float s = top ? Center - r : Center + r;
            return Mathf.Abs(InsideRaw(s));
        }

        private float SideInside(float r, bool top)
        {
            return -SideDepth(r, top) * GrooveFactor(r) * BowFactor(r);
        }

        private float EdgeValue(bool top)
        {
            return -SideDepth(HalfWidth, top) * Settings.EdgePress * BowFactor(HalfWidth);
        }

        private void SideShape(bool top, out float peak, out float reach)
        {
            float g = Mathf.Clamp01(Settings.Gravity);
            peak = Mathf.Max(1e-4f, Settings.PeakDist * (top ? 1f - 0.35f * g : 1f + 0.55f * g));
            reach = Mathf.Max(peak + 1e-4f, Settings.Reach * (top ? 1f - 0.15f * g : 1f + 0.45f * g));
        }

        private float OutsideShape(float dd, float peak, float reach)
        {
            if (dd <= 0f || dd >= reach) return 0f;
            float q = Mathf.Clamp01(Settings.Roundness);

            if (dd <= peak)
            {
                float t = Mathf.Clamp01(dd / peak);
                float cur = SmoothStep(t);
                float rnd = 1f - (1f - t * t) * (1f - t * t);
                return cur + (rnd - cur) * q;
            }

            float x = Mathf.Clamp01((dd - peak) / (reach - peak));
            float curF = 1f - SmoothStep(x);
            float rndF = (1f - x * x) * (1f - x * x);
            return curF + (rndF - curF) * q;
        }

        private float SideOutside(float dd, float ev, float b, bool top)
        {
            float peak, reach;
            SideShape(top, out peak, out reach);

            if (dd <= 0f) return ev;
            if (dd >= reach) return 0f;

            float sh = OutsideShape(dd, peak, reach);
            if (dd <= peak) return ev + (b - ev) * sh;
            return b * sh;
        }

        private float SolveBulge(bool top)
        {
            float ev = Settings.GrooveEnabled ? EdgeValue(top) : 0f;
            const int M = 160;
            float inArea = 0f;
            for (int i = 0; i < M; i++)
            {
                float r = HalfWidth * (i + 0.5f) / M;
                inArea += -SideInside(r, top) * (HalfWidth / M);
            }

            float peak, reach;
            SideShape(top, out peak, out reach);

            float add = 0f, rem = 0f;
            const int N = 240;
            float step = reach / N;

            float Outer(float b)
            {
                add = 0f;
                rem = 0f;
                for (int i = 0; i < N; i++)
                {
                    float dd = step * (i + 0.5f);
                    float d = SideOutside(dd, ev, b, top);
                    if (d > 0f) add += d * step;
                    else rem += -d * step;
                }
                return add - rem;
            }

            float lo = 0f;
            float hi = Mathf.Max(40f, (inArea / reach) * 12f + Mathf.Abs(ev) * 2f);
            for (int it = 0; it < 44; it++)
            {
                float mid = (lo + hi) * 0.5f;
                if (Outer(mid) < inArea) lo = mid;
                else hi = mid;
            }

            return Mathf.Max(0f, (lo + hi) * 0.5f);
        }

        public float AxialDisp(float s)
        {
            float r = Mathf.Abs(s - Center);
            bool top = s <= Center;

            if (r <= HalfWidth)
                return Settings.GrooveEnabled ? SideInside(r, top) : 0f;

            float b = top ? BulgeTop : BulgeBot;
            float ev = top ? EdgeTop : EdgeBot;
            return SideOutside(r - HalfWidth, ev, b, top);
        }
    }
}
