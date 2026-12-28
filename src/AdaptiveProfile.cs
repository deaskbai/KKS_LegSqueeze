using UnityEngine;

namespace KKS.LegSqueeze
{
    // Used only to select edges. Final displacements still use AxialDisp directly.
    internal sealed class AdaptiveProfile
    {
        private const int Steps = 4096;
        private readonly float[] _offsets = new float[Steps + 1];
        private readonly float _radius;
        private readonly float _min, _max;

        internal AdaptiveProfile(LegSqueezeProfile profile)
        {
            _radius = profile.Rc;
            int first = Steps + 1, last = -1;
            for (int i = 0; i <= Steps; i++)
            {
                float d = profile.AxialDisp((float)i / Steps);
                _offsets[i] = d;
                if (d == 0f) continue;
                if (i < first) first = i;
                last = i;
            }
            _min = (first - 1f) / Steps;
            _max = (last + 1f) / Steps;
        }

        private float Sample(float s)
        {
            float x = Mathf.Clamp01(s) * Steps;
            int i = Mathf.Min((int)x, Steps - 1);
            return _offsets[i] + (_offsets[i + 1] - _offsets[i]) * (x - i);
        }

        internal bool NeedsSplit(float a, float b, int level)
        {
            // Order endpoints consistently on the two faces sharing this edge.
            float lo = Mathf.Min(a, b), hi = Mathf.Max(a, b);
            if (hi <= _min || lo >= _max || hi - lo < 1f / Steps) return false;
            float tolerance = _radius * (level == 4 ? 0.00045f : 0.00014f);
            float left = Sample(lo), right = Sample(hi);
            float middle = (lo + hi) * 0.5f;
            if (Mathf.Abs(Sample(middle) - (left + right) * 0.5f) > tolerance) return true;
            // A midpoint alone misses S-shaped transitions with opposite curvature.
            return Mathf.Abs(Sample((lo + middle) * 0.5f) - (3f * left + right) * 0.25f) > tolerance ||
                   Mathf.Abs(Sample((middle + hi) * 0.5f) - (left + 3f * right) * 0.25f) > tolerance;
        }
    }
}
