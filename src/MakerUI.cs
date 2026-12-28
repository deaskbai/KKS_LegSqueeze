using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using KKAPI.Maker;
using KKAPI.Maker.UI;
using UniRx;
using UnityEngine;

namespace KKS.LegSqueeze
{
    /// <summary>
    /// Clothes-page LegSqueeze subcategory. Uses KKSAPI Maker UI controls so it
    /// looks and behaves like a native maker tab.
    /// </summary>
    internal static partial class MakerUI
    {
        private static MakerCategory _category;
        private static MakerToggle _enable;
        private static MakerToggle _leftLeg;
        private static MakerToggle _rightLeg;
        private static MakerToggle _groove;
        private static MakerToggle _upperBulge;
        private static MakerToggle _lowerBulge;
        private static MakerToggle _conserve;
        private static MakerToggle _advanced;
        private static MakerSlider _center;
        private static MakerSlider _width;
        private static MakerSlider _depth;
        private static MakerSlider _blend;
        private static MakerSlider _gravity;
        private static MakerSlider _roundness;
        private static MakerSlider _smooth;
        private static MakerSlider _normalSmooth;
        private static MakerSlider _subdiv;
        private static MakerSlider _edgeRound;
        private static MakerSlider _edgePress;
        private static MakerSlider _bow;
        private static MakerSlider _bulgeScale;
        private static MakerButton _reset;
        private static MakerButton _languageButton;
        private static MakerText _languageLine1;
        private static MakerText _languageLine2;
        private static MakerText _languageLine3;
        private static MakerText _languageLine4;

        private static readonly List<BaseGuiEntry> AdvancedControls = new List<BaseGuiEntry>();
        private static bool _built;
        private static bool _suppress;

        public static void Register()
        {
            MakerAPI.RegisterCustomSubCategories += OnRegisterCustomSubCategories;
            MakerAPI.ReloadCustomInterface += OnReloadInterface;
            MakerAPI.MakerExiting += OnMakerExiting;
        }

        private static void OnRegisterCustomSubCategories(object sender, RegisterSubCategoriesEvent e)
        {
            try
            {
                LegSqueezePlugin.Log?.LogDebug("[LegSqueeze] OnRegisterCustomSubCategories fired");
                LegSqueezeText.ApplyPendingLanguage();
                AdvancedControls.Clear();
                _category = new MakerCategory("03_ClothesTop", "LegSqueeze", 0, LegSqueezeText.T("category"));
                LegSqueezePlugin.Log?.LogDebug("[LegSqueeze] category: " + _category);
                e.AddSubCategory(_category);

                BuildControls();
                LogMakerHierarchy();
            }
            catch (Exception ex)
            {
                LegSqueezePlugin.Log?.LogError("[LegSqueeze] failed to build maker UI: " + ex);
            }
        }

        private static void BuildControls()
        {
            BaseUnityPlugin owner = LegSqueezePlugin.Instance;

            _enable = Add(new MakerToggle(_category, LegSqueezeText.T("enable"), false, owner));
            _leftLeg = Add(new MakerToggle(_category, LegSqueezeText.T("leftLeg"), true, owner));
            _rightLeg = Add(new MakerToggle(_category, LegSqueezeText.T("rightLeg"), true, owner));
            _groove = Add(new MakerToggle(_category, LegSqueezeText.T("groove"), true, owner));
            _upperBulge = Add(new MakerToggle(_category, LegSqueezeText.T("upper"), true, owner));
            _lowerBulge = Add(new MakerToggle(_category, LegSqueezeText.T("lower"), true, owner));

            _center = AddSlider(LegSqueezeText.T("center"), 0.01f, 0.99f, 0.44f, owner, "F3");
            _width = AddSlider(LegSqueezeText.T("width"), 0.02f, 0.25f, 0.1f, owner, "F3");
            _depth = AddSlider(LegSqueezeText.T("depth"), 0f, 26f, 10f, owner, "F1");
            _blend = AddSlider(LegSqueezeText.T("blend"), 0f, 1f, 1f, owner, "F2");
            _gravity = AddSlider(LegSqueezeText.T("gravity"), 0f, 1f, 1f, owner, "F2");
            _roundness = AddSlider(LegSqueezeText.T("roundness"), 0f, 1f, 0.12f, owner, "F2");
            _edgePress = AddSlider(LegSqueezeText.T("edgePress"), 0f, 0.95f, 0.95f, owner, "F2");
            _smooth = AddSlider(LegSqueezeText.T("smooth"), 0f, 1f, 0.35f, owner, "F2");
            _normalSmooth = AddSlider(LegSqueezeText.T("normalSmooth"), 0f, 1f, 0.20f, owner, "F2");
            _subdiv = AddSlider(LegSqueezeText.T("subdiv"), 1f, LegSqueezeSettings.MaxSubdivisionLevel,
                LegSqueezeSettings.DefaultSubdivisionLevel, owner, "F0");
            _subdiv.WholeNumbers = true;
            foreach (string key in new[] { "subdivBase", "subdivFine", "subdivClose", "subdivWait" })
                AdvancedControls.Add(Add(new MakerText(LegSqueezeText.T(key), _category, owner)));
            _conserve = Add(new MakerToggle(_category, LegSqueezeText.T("conserve"), true, owner));

            _advanced = Add(new MakerToggle(_category, LegSqueezeText.T("advanced"), false, owner));
            _edgeRound = AddSlider(LegSqueezeText.T("edgeRound"), 0.002f, 0.09f, 0.016f, owner, "F3");
            _bow = AddSlider(LegSqueezeText.T("bow"), 0f, 1f, 0.05f, owner, "F2");
            _bulgeScale = AddSlider(LegSqueezeText.T("bulgeScale"), 0.2f, 2.5f, 1f, owner, "F2");

            BuildCurveControls(owner);
            BuildFollowControls(owner);
            _languageButton = Add(new MakerButton(LegSqueezeText.ButtonText, _category, owner));
            _languageLine1 = Add(new MakerText("", _category, owner));
            _languageLine2 = Add(new MakerText("", _category, owner));
            _languageLine3 = Add(new MakerText("", _category, owner));
            _languageLine4 = Add(new MakerText("", _category, owner));

            Color hintColor = new Color(0.72f, 0.74f, 0.80f);
            _languageLine1.TextColor = hintColor;
            _languageLine2.TextColor = hintColor;
            _languageLine3.TextColor = hintColor;
            _languageLine4.TextColor = hintColor;

            AdvancedControls.Add(_edgeRound);
            AdvancedControls.Add(_bow);
            AdvancedControls.Add(_smooth);
            AdvancedControls.Add(_normalSmooth);
            AdvancedControls.Add(_subdiv);
            AdvancedControls.Add(_languageButton);
            AdvancedControls.Add(_languageLine1);
            AdvancedControls.Add(_languageLine2);
            AdvancedControls.Add(_languageLine3);
            AdvancedControls.Add(_languageLine4);

            _reset = Add(new MakerButton(LegSqueezeText.T("reset"), _category, owner));

            WireEvents();
            _built = true;
            SetAdvancedVisible(false);
            RefreshLanguageHint();
            LegSqueezePlugin.Log?.LogDebug("[LegSqueeze] maker UI built.");
            RefreshFromCurrent();
        }

        private static MakerSlider AddSlider(string name, float min, float max, float value,
            BaseUnityPlugin owner, string format)
        {
            MakerSlider slider = Add(new MakerSlider(_category, name, min, max, value, owner));
            slider.ValueToString = f => f.ToString(format, CultureInfo.InvariantCulture);
            slider.StringToValue = s =>
            {
                float v;
                return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : value;
            };
            return slider;
        }

        private static T Add<T>(T control) where T : BaseGuiEntry
        {
            MakerAPI.AddControl(control);
            return control;
        }

        private static void WireEvents()
        {
            _enable.ValueChanged.Subscribe(v => OnChanged(false));
            _leftLeg.ValueChanged.Subscribe(v => OnChanged(false));
            _rightLeg.ValueChanged.Subscribe(v => OnChanged(false));
            _groove.ValueChanged.Subscribe(v => OnChanged(false));
            _upperBulge.ValueChanged.Subscribe(v => OnChanged(false));
            _lowerBulge.ValueChanged.Subscribe(v => OnChanged(false));
            _conserve.ValueChanged.Subscribe(v => OnChanged(false));
            _center.ValueChanged.Subscribe(v => OnChanged(true));
            _width.ValueChanged.Subscribe(v => OnChanged(true));
            _depth.ValueChanged.Subscribe(v => OnChanged(false));
            _blend.ValueChanged.Subscribe(v => OnChanged(false));
            _gravity.ValueChanged.Subscribe(v => OnChanged(false));
            _roundness.ValueChanged.Subscribe(v => OnChanged(false));
            _smooth.ValueChanged.Subscribe(v => OnChanged(false));
            _normalSmooth.ValueChanged.Subscribe(v => OnChanged(false));
            _subdiv.ValueChanged.Subscribe(v => OnChanged(false));
            _edgeRound.ValueChanged.Subscribe(v => OnChanged(false));
            _edgePress.ValueChanged.Subscribe(v => OnChanged(false));
            _bow.ValueChanged.Subscribe(v => OnChanged(false));
            _bulgeScale.ValueChanged.Subscribe(v => OnChanged(false));

            _advanced.ValueChanged.Subscribe(SetAdvancedVisible);

            _languageButton.OnClick.AddListener(() =>
            {
                LegSqueezeText.CycleLanguage();
                RefreshLanguageHint();
            });

            _reset.OnClick.AddListener(() =>
            {
                LegSqueezeController controller = GetCurrentController();
                if (controller == null)
                    return;

                bool wasEnabled = controller.Settings.Enabled;
                controller.Settings = LegSqueezeSettings.CreateDefault();
                controller.Settings.Enabled = wasEnabled;
                controller.Settings.BandCenterLocal = -1f;
                controller.Settings.BandWidthLocal = -1f;
                controller.ScheduleRefresh();
                RefreshFromController(controller);
            });
        }

        private static void OnChanged(bool anchorChanged)
        {
            if (_suppress || !_built)
                return;

            LegSqueezeController controller = GetCurrentController();
            if (controller == null)
                return;

            bool enabledChanged = controller.Settings.Enabled != _enable.Value;
            controller.Settings.Enabled = _enable.Value;
            controller.Settings.LeftLegEnabled = _leftLeg.Value;
            controller.Settings.RightLegEnabled = _rightLeg.Value;
            controller.Settings.GrooveEnabled = _groove.Value;
            controller.Settings.UpperBulgeEnabled = _upperBulge.Value;
            controller.Settings.LowerBulgeEnabled = _lowerBulge.Value;
            controller.Settings.BandCenter = _center.Value;
            controller.Settings.BandWidth = _width.Value;
            controller.Settings.DepthPct = _depth.Value;
            controller.Settings.Blend = _blend.Value;
            controller.Settings.Gravity = _gravity.Value;
            controller.Settings.Roundness = _roundness.Value;
            controller.Settings.Smooth = _smooth.Value;
            controller.Settings.NormalSmooth = _normalSmooth.Value;
            controller.Settings.SubdivisionLevel = Mathf.RoundToInt(_subdiv.Value);
            controller.Settings.Conserve = _conserve.Value;
            controller.Settings.EdgeRound = _edgeRound.Value;
            controller.Settings.EdgePress = _edgePress.Value;
            controller.Settings.Bow = _bow.Value;
            controller.Settings.BulgeScale = _bulgeScale.Value;

            if (anchorChanged)
            {
                controller.Settings.BandCenterLocal = -1f;
                controller.Settings.BandWidthLocal = -1f;
            }

            controller.Settings.Clamp();
            RefreshCurveControls(controller.Settings);
            controller.ApplySettings();
            if (enabledChanged && _advanced.Value) RefreshFollow(controller);
        }

        public static void RefreshFromController(LegSqueezeController controller)
        {
            if (!_built || controller == null || _suppress)
                return;
            if (!MakerAPI.InsideMaker)
                return;

            ChaControl current = MakerAPI.GetCharacterControl();
            if (current != null && controller.ChaControl != current)
                return;

            try
            {
                _suppress = true;
                LegSqueezeSettings s = controller.Settings;
                _enable.SetValue(s.Enabled, false);
                _leftLeg.SetValue(s.LeftLegEnabled, false);
                _rightLeg.SetValue(s.RightLegEnabled, false);
                _groove.SetValue(s.GrooveEnabled, false);
                _upperBulge.SetValue(s.UpperBulgeEnabled, false);
                _lowerBulge.SetValue(s.LowerBulgeEnabled, false);
                _center.SetValue(s.BandCenter, false);
                _width.SetValue(s.BandWidth, false);
                _depth.SetValue(s.DepthPct, false);
                _blend.SetValue(s.Blend, false);
                _gravity.SetValue(s.Gravity, false);
                _roundness.SetValue(s.Roundness, false);
                _smooth.SetValue(s.Smooth, false);
                _normalSmooth.SetValue(s.NormalSmooth, false);
                _subdiv.SetValue(s.SubdivisionLevel, false);
                _conserve.SetValue(s.Conserve, false);
                _edgeRound.SetValue(s.EdgeRound, false);
                _edgePress.SetValue(s.EdgePress, false);
                _bow.SetValue(s.Bow, false);
                _bulgeScale.SetValue(s.BulgeScale, false);
                RefreshCurveControls(s);
                if (_advanced.Value) RefreshFollow(controller);
            }
            catch (Exception ex)
            {
                LegSqueezePlugin.Log?.LogWarning("[LegSqueeze] refresh UI failed: " + ex.Message);
            }
            finally
            {
                _suppress = false;
            }
        }

        private static void RefreshFromCurrent()
        {
            if (!_built)
                return;
            RefreshFromController(GetCurrentController());
        }

        private static void SetAdvancedVisible(bool visible)
        {
            for (int i = 0; i < AdvancedControls.Count; i++)
            {
                BaseGuiEntry c = AdvancedControls[i];
                if (c != null)
                    c.Visible.OnNext(visible);
            }

            ShowCurveControls(visible);
            RefreshLanguageHint();
            if (visible) RefreshFollow(GetCurrentController());
        }

        private static void RefreshLanguageHint()
        {
            if (!_built || _advanced == null)
                return;

            string[] lines = LegSqueezeText.LanguageHint.Split('\n');
            MakerText[] controls = { _languageLine1, _languageLine2, _languageLine3, _languageLine4 };
            bool advancedVisible = _advanced.Value;

            for (int i = 0; i < controls.Length; i++)
            {
                MakerText control = controls[i];
                if (control == null)
                    continue;

                string text = i < lines.Length ? lines[i] : "";
                control.Text = text;
                control.Visible.OnNext(advancedVisible && !string.IsNullOrEmpty(text));
            }
        }

        private static LegSqueezeController GetCurrentController()
        {
            try
            {
                ChaControl cha = MakerAPI.GetCharacterControl();
                return cha != null ? cha.GetComponent<LegSqueezeController>() : null;
            }
            catch
            {
                return null;
            }
        }

        private static void LogMakerHierarchy()
        {
            try
            {
                var makerBase = MakerAPI.GetMakerBase();
                if (makerBase == null)
                {
                    LegSqueezePlugin.Log?.LogDebug("[LegSqueeze] maker base is null");
                    return;
                }

                Transform root = makerBase.transform;
                LegSqueezePlugin.Log?.LogDebug("[LegSqueeze] maker base='" + makerBase.name + "' children=" + root.childCount);

                Transform[] all = root.GetComponentsInChildren<Transform>(true);
                int printed = 0;
                for (int i = 0; i < all.Length && printed < 80; i++)
                {
                    string name = all[i].name;
                    if (name.IndexOf("Cvs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Clothes", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("LegSqueeze", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        LegSqueezePlugin.Log?.LogDebug("[LegSqueeze] ui: " + PathOf(all[i], root));
                        printed++;
                    }
                }
            }
            catch (Exception ex)
            {
                LegSqueezePlugin.Log?.LogWarning("[LegSqueeze] hierarchy log failed: " + ex.Message);
            }
        }

        private static string PathOf(Transform t, Transform root)
        {
            if (t == null) return "<null>";
            var parts = new List<string>();
            Transform cur = t;
            while (cur != null)
            {
                parts.Add(cur.name);
                if (cur == root) break;
                cur = cur.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static void OnReloadInterface(object sender, EventArgs e)
        {
            RefreshFromCurrent();
        }

        private static void OnMakerExiting(object sender, EventArgs e)
        {
            _built = false;
            ClearFollow();
            _suppress = false;
            AdvancedControls.Clear();
            _category = null;
            _enable = null;
            _leftLeg = null;
            _rightLeg = null;
            _groove = null;
            _upperBulge = null;
            _lowerBulge = null;
            _subdiv = null;
            _center = null;
            _width = null;
            _depth = null;
            _blend = null;
            ClearCurveControls();
            _gravity = null;
            _roundness = null;
            _smooth = null;
            _normalSmooth = null;
            _subdiv = null;
            _conserve = null;
            _advanced = null;
            _edgeRound = null;
            _edgePress = null;
            _bow = null;
            _bulgeScale = null;
            _reset = null;
            _languageButton = null;
            _languageLine1 = null;
            _languageLine2 = null;
            _languageLine3 = null;
            _languageLine4 = null;
        }
    }
}
