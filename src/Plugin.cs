using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ExtensibleSaveFormat;
using KKAPI;
using KKAPI.Chara;
using UnityEngine;

namespace KKS.LegSqueeze
{
    [BepInPlugin(Guid, "KKS LegSqueeze", Version)]
    [BepInDependency(KoikatuAPI.GUID)]
    public class LegSqueezePlugin : BaseUnityPlugin
    {
        public const string Guid = "com.kks.legsqueeze";
        public const string Version = "0.1.0";

        internal static LegSqueezePlugin Instance { get; private set; }
        internal static ManualLogSource Log => Instance != null ? Instance.Logger : null;
        internal static ConfigEntry<string> LanguageConfig { get; private set; }

        private void Awake()
        {
            Instance = this;

            LanguageConfig = Config.Bind(
                "General",
                "Language",
                "Auto",
                "UI language: Auto, Chinese, English, Japanese");

            LegSqueezeText.Initialize(LanguageConfig);
            CharacterApi.RegisterExtraBehaviour<LegSqueezeController>(Guid);
            MakerUI.Register();
            ExtendedSave.CardBeingSaved += OnCardBeingSaved;

            Logger.LogInfo("KKS LegSqueeze " + Version + " loaded.");
            Logger.LogInfo("Language: " + LegSqueezeText.Selected +
                           " (effective: " + LegSqueezeText.Effective + ")");
        }

        private static void OnCardBeingSaved(ChaFile file)
        {
            try
            {
                if (file == null)
                    return;

                ChaControl chaControl = file.GetChaControl();
                if (chaControl == null)
                    return;

                LegSqueezeController controller = chaControl.GetComponent<LegSqueezeController>();
                if (controller != null)
                    controller.SaveToCharacterFile(file);
            }
            catch (System.Exception e)
            {
                Log?.LogError("[LegSqueeze] CardBeingSaved handler failed: " + e);
            }
        }
    }
}
