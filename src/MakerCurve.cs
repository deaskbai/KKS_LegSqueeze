using System;
using BepInEx;
using KKAPI.Maker.UI;
using UniRx;
using static KKS.LegSqueeze.FollowItem;

namespace KKS.LegSqueeze
{
    internal static partial class MakerUI
    {
        private sealed class CurveControl
        {
            internal int Bit;
            internal MakerToggle Auto;
            internal MakerSlider Slider;
            internal Func<LegSqueezeSettings, float> Read;
            internal Action<LegSqueezeSettings, float> Write;
        }

        private static CurveControl[] _curveControls;
        private static MakerToggle _fine;
        private static MakerText _shapeMode;
        private static bool _syncCurve;

        private static void BuildCurveControls(BaseUnityPlugin owner)
        {
            _shapeMode = Add(new MakerText("", _category, owner));
            var auto = Add(new MakerButton(L("恢复全自动", "Restore auto shape", "自動調整に戻す"), _category, owner));
            var manual = Add(new MakerButton(L("转为手调", "Switch to manual", "手動に切替"), _category, owner));
            _fine = Add(new MakerToggle(_category, L("单项微调", "Fine tune", "個別調整"), false, owner));
            AdvancedControls.Add(_shapeMode);
            AdvancedControls.Add(auto);
            AdvancedControls.Add(manual);
            AdvancedControls.Add(_fine);
            auto.OnClick.AddListener(() => ChangeShape(CurveShape.All));
            manual.OnClick.AddListener(() => ChangeShape(0));
            _fine.ValueChanged.Subscribe(v => { if (_built) ShowCurveControls(_advanced.Value); });

            var defaults = CurveShape.Resolve(LegSqueezeSettings.CreateDefault());
            CurveControl Field(int bit, string label, float min, float max, string format,
                Func<LegSqueezeSettings, float> read, Action<LegSqueezeSettings, float> write)
            {
                var c = new CurveControl { Bit = bit, Read = read, Write = write };
                if (bit != 0)
                {
                    c.Auto = Add(new MakerToggle(_category, L("自动 · ", "Auto · ", "自動 · ") + label, true, owner));
                    c.Auto.ValueChanged.Subscribe(on => EditCurve(c, on, null));
                }
                c.Slider = AddSlider(label, min, max, read(defaults), owner, format);
                c.Slider.ValueChanged.Subscribe(v => EditCurve(c, false, v));
                return c;
            }

            _curveControls = new[]
            {
                Field(0, L("上峰高度 %", "Upper height %", "上の高さ %"), 0, 26, "F1",
                    s => s.BulgePct, (s,v) => s.BulgePct = v),
                Field(0, L("下峰高度 %", "Lower height %", "下の高さ %"), 0, 26, "F1",
                    s => s.LowerBulgePct, (s,v) => s.LowerBulgePct = v),
                Field(CurveShape.Share, L("下侧面积占比 %", "Lower share %", "下側の面積比 %"), 0, 100, "F0",
                    s => s.LowerShare, (s,v) => s.LowerShare = v),
                Field(CurveShape.TopRange, L("上侧范围", "Upper reach", "上側の範囲"), 0.06f, 0.4f, "F3",
                    s => s.Reach, (s,v) => s.Reach = v),
                Field(CurveShape.TopPeak, L("上侧峰距", "Upper peak distance", "上側のピーク距離"), 0.004f, 0.14f, "F3",
                    s => s.PeakDist, (s,v) => s.PeakDist = v),
                Field(CurveShape.TopRise, L("上侧陡度", "Upper steepness", "上側の傾斜"), 2, 8, "F1",
                    s => s.Rise, (s,v) => s.Rise = v),
                Field(CurveShape.BottomRange, L("下侧范围", "Lower reach", "下側の範囲"), 0.06f, 0.4f, "F3",
                    s => s.LowerReach, (s,v) => s.LowerReach = v),
                Field(CurveShape.BottomPeak, L("下侧峰距", "Lower peak distance", "下側のピーク距離"), 0.004f, 0.14f, "F3",
                    s => s.LowerPeakDist, (s,v) => s.LowerPeakDist = v),
                Field(CurveShape.BottomRise, L("下侧陡度", "Lower steepness", "下側の傾斜"), 2, 8, "F1",
                    s => s.LowerRise, (s,v) => s.LowerRise = v)
            };
        }

        private static void EditCurve(CurveControl c, bool auto, float? value)
        {
            if (!_built || _suppress || _syncCurve) return;
            var controller = GetCurrentController();
            if (controller == null) return;
            int mask = controller.Settings.AutoShape;
            ChangeShape(auto ? mask | c.Bit : mask & ~c.Bit, c, value);
        }

        private static void ChangeShape(int mask, CurveControl field = null, float? value = null)
        {
            if (!_built || _suppress || _syncCurve) return;
            var controller = GetCurrentController();
            if (controller == null) return;
            var s = controller.Settings;
            if (mask != s.AutoShape)
            {
                // Freeze the current contour before changing the meaning of gravity.
                var effective = CurveShape.Resolve(s);
                foreach (var c in _curveControls)
                    if (c.Bit != 0 && (mask & c.Bit) == 0) c.Write(s, c.Read(effective));
                if (mask == 0)
                {
                    s.Gravity = 1;
                    _gravity.SetValue(1f, false);
                }
                s.AutoShape = mask;
            }
            if (field == null) _fine.SetValue(mask == 0, false);
            if (value.HasValue) field.Write(s, value.Value);
            s.Clamp();
            RefreshCurveControls(s);
            controller.ApplySettings();
        }

        private static void RefreshCurveControls(LegSqueezeSettings s)
        {
            if (_curveControls == null) return;
            _syncCurve = true;
            try
            {
                var shown = s.AutoShape == 0 ? s : CurveShape.Resolve(s);
                _shapeMode.Text = s.AutoShape == CurveShape.All ? L("轮廓全自动", "Automatic shape", "輪郭は自動") :
                    s.AutoShape == 0 ? L("轮廓手调", "Manual shape", "輪郭は手動") :
                    L("部分手调", "Partial overrides", "一部手動");
                if (!s.GrooveEnabled && s.Conserve)
                    _shapeMode.Text = L("无凹陷时请关闭面积守恒", "Disable area balance without groove", "凹みなしでは断面積維持をオフ");
                foreach (var c in _curveControls)
                {
                    c.Auto?.SetValue((s.AutoShape & c.Bit) != 0, false);
                    c.Slider.SetValue(c.Read(shown), false);
                }
                ShowCurveControls(_advanced.Value);
            }
            finally { _syncCurve = false; }
        }

        private static void ShowCurveControls(bool advanced)
        {
            if (_curveControls == null) return;
            _bulgeScale.Visible.OnNext(advanced && _conserve.Value);
            foreach (var c in _curveControls)
            {
                bool show = c.Bit == 0 ? !_conserve.Value :
                    advanced && _fine.Value && (c.Bit != CurveShape.Share || _conserve.Value);
                c.Auto?.Visible.OnNext(show);
                c.Slider.Visible.OnNext(show);
            }
        }

        private static void ClearCurveControls()
        {
            _curveControls = null;
            _fine = null;
            _shapeMode = null;
            _syncCurve = false;
        }
    }
}
