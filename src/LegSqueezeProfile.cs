using System;
using UnityEngine;

namespace KKS.LegSqueeze
{
    // CurveLab Natural-3, using each leg's sampled mesh radius.
    public sealed class LegSqueezeProfile
    {
        public const int ProfileBins = 64;
        private readonly float[] _radii = new float[ProfileBins];
        private readonly Side _top = new Side(), _bottom = new Side();

        public float BoneLength = 1f;
        public LegSqueezeSettings Settings;
        public float Center, HalfWidth, Rc, DepthC, RBand;
        public float EdgeTop, EdgeBot, BulgeTop, BulgeBot;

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
            settings.Clamp();
            var s = Settings = CurveShape.Resolve(settings);
            Center = s.BandCenter;
            HalfWidth = s.BandWidth * 0.5f;
            Rc = Radius(Center);
            DepthC = s.DepthPct * 0.01f * Rc;
            RBand = Rc - DepthC;
            _top.Prepare(this, -1, s.PeakDist, s.Reach, s.Rise);
            _bottom.Prepare(this, 1, s.LowerPeakDist, s.LowerReach, s.LowerRise);
            EdgeTop = _top.Rim;
            EdgeBot = _bottom.Rim;

            if (s.Conserve)
            {
                bool up = s.UpperBulgeEnabled && Center > HalfWidth;
                bool down = s.LowerBulgeEnabled && 1f - Center > HalfWidth;
                double lower = down ? (up ? s.LowerShare * 0.01 : 1) : 0;
                SolveHeights(up ? 1 - lower : 0, lower);
                _top.SetHeight(_top.Height * s.BulgeScale);
                _bottom.SetHeight(_bottom.Height * s.BulgeScale);
            }
            else
            {
                _top.SetHeight(s.UpperBulgeEnabled ? s.BulgePct * 0.01f * Rc : 0);
                _bottom.SetHeight(s.LowerBulgeEnabled ? s.LowerBulgePct * 0.01f * Rc : 0);
            }
            BulgeTop = _top.Height;
            BulgeBot = _bottom.Height;
        }

        // The shoulder's negative area also changes when its peak moves.
        // Solve the total deficit and the two positive area targets together.
        private void SolveHeights(double top, double bottom)
        {
            double x = 0, fx = _top.FitArea(0) + _bottom.FitArea(0);
            if (fx <= 1e-12 || top + bottom == 0) return;
            double y = fx;
            for (int i = 0; i < 12; i++)
            {
                double fy = _top.FitArea(top * y) + _bottom.FitArea(bottom * y) - y;
                if (Math.Abs(fy) < Rc * 1e-8) break;
                double next = y - fy * (y - x) / (fy - fx);
                x = y;
                fx = fy;
                y = next > 0 && !double.IsInfinity(next) ? next : y + fy;
            }
        }

        public float AxialDisp(float s) =>
            (s < Center ? _top : _bottom).Evaluate(Mathf.Abs(s - Center));

        private sealed class Side
        {
            internal float Rim, Height;
            private LegSqueezeProfile _leg;
            private float _dir, _peak, _extent, _rise, _round, _transition;
            private float _inner, _slope, _ki, _ko;
            private const int Samples = 96;
            private readonly float[] _floor = new float[Samples];
            private float _insideStep, _riseStep;
            private double _baseDeficit, _tailArea;

            internal void Prepare(LegSqueezeProfile leg, int dir, float peak, float reach, float rise)
            {
                _leg = leg;
                _dir = dir;
                _peak = peak;
                _extent = Mathf.Max(peak + 0.0001f, reach);
                _rise = rise;
                var s = leg.Settings;
                _round = s.Roundness;
                float h = leg.HalfWidth;
                _transition = Mathf.Min(s.EdgeRound, h * 0.999f);
                float edge = s.GrooveEnabled ? Floor(h) : 0;
                Rim = edge * s.EdgePress;
                _inner = Rim - edge;
                // One-sided derivative of the sampled radius at the inside edge.
                _slope = edge < 0 ? (Squeeze(h - 0.001f) - Squeeze(h)) / (0.001f * (1 + s.Bow)) : 0;
                if (s.Conserve) PrepareAreas(dir < 0 ? leg.Center : 1f - leg.Center);
            }

            private float Squeeze(float r) => _leg.DepthC + _leg.Settings.Blend *
                (_leg.Radius(_leg.Center + _dir * r) - _leg.Rc);

            private float Floor(float r)
            {
                float t = r / _leg.HalfWidth, u = 1 - t * t, bow = _leg.Settings.Bow;
                return -Mathf.Max(0, Squeeze(r)) * (1 + bow * u * u) / (1 + bow);
            }

            internal void SetHeight(float b)
            {
                Height = b;
                float outer = b - Rim;
                float slope = Mathf.Max(_rise * outer / _peak, 1.35f * _inner / _transition + _slope);
                _ki = _inner > 0 ? (slope - _slope) * _transition / _inner : 2;
                _ko = outer > 0 ? slope * _peak / outer : 2;
            }

            private static float Arc(float t, float k) => t * t / (1 + (k - 2) * (1 - t));

            private float Fall(float t)
            {
                float u = 1 - t * t;
                return (1 - _round) * (1 - t * t * (3 - 2 * t)) + _round * u * u;
            }

            private float Rising(float t)
            {
                float outer = Height - Rim;
                if (_inner <= 1e-10f || outer <= 1e-10f)
                    return Rim + outer * (1 - Fall(t));
                return Height - outer * Arc(1 - t, _ko) * (1 - _round * t * t);
            }

            internal float Evaluate(float r)
            {
                float x = r - _leg.HalfWidth;
                if (x < 0)
                {
                    if (!_leg.Settings.GrooveEnabled) return 0;
                    return x <= -_transition ? Floor(r) :
                        Floor(r) + _inner * Arc(1 + x / _transition, _ki);
                }
                if (x >= _extent) return 0;
                if (x >= _peak) return Height * Fall((x - _peak) / (_extent - _peak));
                return Rising(x / _peak);
            }

            // Clip each integration interval to the visible leg. Cache samples
            // independent of height so fitting doesn't repeatedly read the mesh.
            private void PrepareAreas(float end)
            {
                float h = _leg.HalfWidth;
                float flat = Mathf.Min(end, h - _transition);
                _baseDeficit = _tailArea = 0;
                _insideStep = 0;
                if (_leg.Settings.GrooveEnabled)
                {
                    float dx = flat / 24;
                    for (int i = 0; i < 24; i++) _baseDeficit -= Floor((i + 0.5f) * dx) * dx;
                    _insideStep = (Mathf.Min(h, end) - flat) / Samples;
                    for (int i = 0; i < Samples; i++)
                        _floor[i] = Floor(flat + (i + 0.5f) * _insideStep);
                }
                _riseStep = Mathf.Clamp(end - h, 0, _peak) / Samples;
                float tailStep = Mathf.Clamp(end - h - _peak, 0, _extent - _peak) / Samples;
                for (int i = 0; i < Samples; i++)
                    _tailArea += Fall((i + 0.5f) * tailStep / (_extent - _peak)) * tailStep;
            }

            private double Measure(out double deficit)
            {
                double positive = Height * _tailArea;
                deficit = _baseDeficit;
                for (int i = 0; i < Samples; i++)
                {
                    if (_insideStep > 0)
                    {
                        float t = (i + 0.5f) * _insideStep / _transition;
                        float v = (_floor[i] + _inner * Arc(t, _ki)) * _insideStep;
                        if (v > 0) positive += v;
                        else deficit -= v;
                    }
                    float y = Rising((i + 0.5f) * _riseStep / _peak) * _riseStep;
                    if (y > 0) positive += y;
                    else deficit -= y;
                }
                return positive;
            }

            internal double FitArea(double target)
            {
                float lo = 0, hi = 0.6f * _leg.Rc;
                double deficit;
                if (target > 0)
                {
                    for (int i = 0; i < 24; i++)
                    {
                        float mid = (lo + hi) * 0.5f;
                        SetHeight(mid);
                        if (Measure(out deficit) < target) lo = mid;
                        else hi = mid;
                    }
                }
                SetHeight(target > 0 ? (lo + hi) * 0.5f : 0);
                Measure(out deficit);
                return deficit;
            }
        }
    }
}
