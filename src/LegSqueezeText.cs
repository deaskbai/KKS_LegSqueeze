using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace KKS.LegSqueeze
{
    public enum LegSqueezeLanguage
    {
        Auto,
        Chinese,
        English,
        Japanese
    }

    internal static class LegSqueezeText
    {
        private static readonly Dictionary<string, string[]> Table =
            new Dictionary<string, string[]>
            {
                { "category", new[] { "勒肉", "Leg Squeeze", "太もも締め付け" } },
                { "enable", new[] { "启用（这套衣服）", "Enable (this outfit)", "有効（この衣装）" } },
                { "leftLeg", new[] { "左腿", "Left leg", "左脚" } },
                { "rightLeg", new[] { "右腿", "Right leg", "右脚" } },
                { "groove", new[] { "凹陷", "Groove", "凹み" } },
                { "upper", new[] { "上侧鼓出", "Upper bulge", "上側の張り出し" } },
                { "lower", new[] { "下侧鼓出", "Lower bulge", "下側の張り出し" } },
                { "center", new[] { "带中心", "Band center", "バンド中心" } },
                { "width", new[] { "带宽", "Band width", "バンド幅" } },
                { "depth", new[] { "压入深度 %", "Depth %", "押し込み深さ %" } },
                { "blend", new[] { "带形混合（平行 / 圆柱）", "Band blend (parallel / cylinder)", "バンド形状（平行 / 円筒）" } },
                { "gravity", new[] { "重力下垂", "Gravity sag", "重力による下垂" } },
                { "roundness", new[] { "鼓包圆润度", "Bulge roundness", "張り出しの丸み" } },
                { "smooth", new[] { "网格平滑", "Mesh smoothing", "メッシュ平滑化" } },
                { "normalSmooth", new[] { "法线平滑", "Normal smoothing", "法線平滑化" } },
                { "subdiv", new[] { "细分级别", "Subdivision level", "細分割レベル" } },
                { "subdivBase", new[] { "1–3 级：常规细分，默认 2 级", "1–3: Standard (default 2)", "1～3：通常分割（初期値 2）" } },
                { "subdivFine", new[] { "4 级：加密勒痕和鼓包的弯曲处", "4: Refine curved edges", "4：くびれや膨らみを細分化" } },
                { "subdivClose", new[] { "5 级：特写用，加载更慢", "5: Close-ups, slower loading", "5：近撮用（読み込みが遅くなります）" } },
                { "subdivWait", new[] { "4–5 级：停止调整后自动加密", "4–5: Refines after adjusting", "4～5：調整後に自動で細分化" } },
                { "conserve", new[] { "整体面积守恒", "Balance profile area", "断面積を維持" } },
                { "advanced", new[] { "高级", "Advanced", "詳細" } },
                { "edgeRound", new[] { "边缘圆角", "Edge roundness", "エッジの丸み" } },
                { "edgePress", new[] { "带缘压紧程度", "Edge pressure", "エッジ圧" } },
                { "bow", new[] { "带内弧度", "Band bow", "バンド内の反り" } },
                { "bulgeScale", new[] { "外鼓倍率", "Bulge scale", "張り出し倍率" } },
                { "reset", new[] { "恢复默认", "Reset to defaults", "デフォルトに戻す" } },
                { "language", new[] { "语言", "Language", "言語" } },
                { "changeLanguage", new[] { "更换语言", "Change Language", "言語を変更" } },
                { "currentLanguage", new[] { "当前语言", "Current language", "現在の言語" } },
                { "clickToSwitch", new[]
                    {
                        "点击“更换语言”按钮切换语言",
                        "Click \"Change Language\" to switch",
                        "「言語を変更」を押して切り替えます"
                    }
                },
                { "languageSentence", new[]
                    {
                        "当前语言：{0}，即将切换：{1}",
                        "Current language: {0}; switching to {1} shortly",
                        "現在の言語：{0}、まもなく{1}に切り替わります"
                    }
                },
                { "restartToApply", new[]
                    {
                        "退出 Maker 再进（或重启游戏）后生效",
                        "Exit Maker and re-enter (or restart the game) to apply",
                        "Maker を開き直す（またはゲームを再起動する）と反映されます"
                    }
                },
                { "langAuto", new[] { "自动", "Auto", "自動" } },
                { "langChinese", new[] { "中文", "Chinese", "中国語" } },
                { "langEnglish", new[] { "英文", "English", "英語" } },
                { "langJapanese", new[] { "日文", "Japanese", "日本語" } }
            };

        private static ConfigEntry<string> _config;

        public static LegSqueezeLanguage Selected { get; private set; } = LegSqueezeLanguage.Auto;
        public static LegSqueezeLanguage Effective { get; private set; } = LegSqueezeLanguage.Chinese;

        public static void Initialize(ConfigEntry<string> config)
        {
            _config = config;
            Selected = Parse(config != null ? config.Value : "Auto");
            ApplyPendingLanguage();
        }

        public static void ApplyPendingLanguage()
        {
            Effective = Selected == LegSqueezeLanguage.Auto ? Detect() : Selected;
        }

        public static void CycleLanguage()
        {
            Selected = NextInCycle(Selected == LegSqueezeLanguage.Auto ? Effective : Selected);

            if (_config != null)
            {
                _config.Value = Selected.ToString();
                try
                {
                    _config.ConfigFile.Save();
                }
                catch
                {
                    // ignored
                }
            }

            LegSqueezePlugin.Log?.LogDebug(
                "[LegSqueeze] language pending=" + Selected + " effective=" + Effective);
        }

        public static string T(string key)
        {
            string[] values;
            if (!Table.TryGetValue(key, out values) || values == null)
                return key;

            int index = Effective == LegSqueezeLanguage.English ? 1 :
                        Effective == LegSqueezeLanguage.Japanese ? 2 : 0;
            return values[Mathf.Clamp(index, 0, values.Length - 1)];
        }

        public static string ButtonText
        {
            get { return T("changeLanguage"); }
        }

        public static string LanguageHint
        {
            get
            {
                LegSqueezeLanguage current = Effective;

                if (!HasPending)
                {
                    return TIn(current, "currentLanguage") + ": " + CurrentNameIn(current) +
                           "\n" + TIn(current, "clickToSwitch");
                }

                LegSqueezeLanguage target = PendingTarget;

                string currentSentence = string.Format(
                    TIn(current, "languageSentence"),
                    CurrentNameIn(current),
                    TargetNameIn(current));

                string targetSentence = string.Format(
                    TIn(target, "languageSentence"),
                    CurrentNameIn(target),
                    TargetNameIn(target));

                string notes = TIn(current, "restartToApply") + "\n" +
                               TIn(target, "restartToApply");

                return currentSentence + "\n" + targetSentence + "\n" + notes;
            }
        }

        private static bool HasPending
        {
            get
            {
                return Selected != LegSqueezeLanguage.Auto &&
                       Selected != Effective;
            }
        }

        private static LegSqueezeLanguage PendingTarget
        {
            get { return Selected; }
        }

        private static LegSqueezeLanguage NextInCycle(LegSqueezeLanguage language)
        {
            switch (language)
            {
                case LegSqueezeLanguage.Chinese: return LegSqueezeLanguage.English;
                case LegSqueezeLanguage.English: return LegSqueezeLanguage.Japanese;
                default: return LegSqueezeLanguage.Chinese;
            }
        }

        private static string CurrentNameIn(LegSqueezeLanguage textLanguage)
        {
            if (Selected == LegSqueezeLanguage.Auto)
                return AutoNameIn(textLanguage, Effective);

            return TIn(textLanguage, LanguageKey(Effective));
        }

        private static string TargetNameIn(LegSqueezeLanguage textLanguage)
        {
            LegSqueezeLanguage target = PendingTarget;
            if (target == LegSqueezeLanguage.Auto)
            {
                LegSqueezeLanguage effective = Detect();
                return AutoNameIn(textLanguage, effective);
            }

            return TIn(textLanguage, LanguageKey(target));
        }

        private static string AutoNameIn(LegSqueezeLanguage textLanguage, LegSqueezeLanguage effective)
        {
            return TIn(textLanguage, "langAuto") + " (" +
                   TIn(textLanguage, LanguageKey(effective)) + ")";
        }

        private static string TIn(LegSqueezeLanguage language, string key)
        {
            string[] values;
            if (!Table.TryGetValue(key, out values) || values == null)
                return key;

            int index = language == LegSqueezeLanguage.English ? 1 :
                        language == LegSqueezeLanguage.Japanese ? 2 : 0;
            return values[Mathf.Clamp(index, 0, values.Length - 1)];
        }

        private static string LanguageKey(LegSqueezeLanguage language)
        {
            switch (language)
            {
                case LegSqueezeLanguage.Chinese: return "langChinese";
                case LegSqueezeLanguage.English: return "langEnglish";
                case LegSqueezeLanguage.Japanese: return "langJapanese";
                default: return "langAuto";
            }
        }

        private static LegSqueezeLanguage Parse(string value)
        {
            if (string.IsNullOrEmpty(value))
                return LegSqueezeLanguage.Auto;

            switch (value.Trim().ToLowerInvariant())
            {
                case "chinese":
                case "zh":
                case "zh-cn":
                    return LegSqueezeLanguage.Chinese;
                case "english":
                case "en":
                    return LegSqueezeLanguage.English;
                case "japanese":
                case "ja":
                case "jp":
                    return LegSqueezeLanguage.Japanese;
                default:
                    return LegSqueezeLanguage.Auto;
            }
        }

        private static LegSqueezeLanguage Detect()
        {
            switch (Application.systemLanguage)
            {
                case SystemLanguage.Japanese:
                    return LegSqueezeLanguage.Japanese;
                case SystemLanguage.Chinese:
                case SystemLanguage.ChineseSimplified:
                case SystemLanguage.ChineseTraditional:
                    return LegSqueezeLanguage.Chinese;
                case SystemLanguage.English:
                    return LegSqueezeLanguage.English;
                default:
                    return LegSqueezeLanguage.English;
            }
        }
    }
}
