using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace KKS.LegSqueeze
{
    internal sealed class FollowItem
    {
        internal string Key, Label;
        internal readonly List<SkinnedMeshRenderer> Renderers = new List<SkinnedMeshRenderer>();

        internal static string L(string zh, string en, string ja)
        {
            return LegSqueezeText.Effective == LegSqueezeLanguage.English ? en :
                   LegSqueezeText.Effective == LegSqueezeLanguage.Japanese ? ja : zh;
        }

        // Match by hierarchy, never by a translated item label or a mesh instance ID.
        internal static Dictionary<SkinnedMeshRenderer, FollowItem> Collect(ChaControl cha)
        {
            var result = new Dictionary<SkinnedMeshRenderer, FollowItem>();
            var items = new Dictionary<string, FollowItem>();
            var clothes = cha.objClothes;
            var accessories = cha.objAccessory;
            var ci = cha.infoClothes;
            var ai = cha.infoAccessory;
            foreach (var smr in cha.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr == cha.rendBody || smr.sharedMesh == null) continue;
                for (var t = smr.transform; t != null && t != cha.transform; t = t.parent)
                {
                    int slot = accessories == null ? -1 : Array.IndexOf(accessories, t.gameObject);
                    if (slot < 0 && t.name.StartsWith("ca_slot", StringComparison.Ordinal))
                    {
                        int parsed;
                        if (int.TryParse(t.name.Substring(7), out parsed) && parsed >= 0) slot = parsed;
                    }
                    bool acc = slot >= 0;
                    if (!acc && clothes != null) slot = Array.IndexOf(clothes, t.gameObject);
                    if (slot < 0) continue;

                    var info = acc ? ai : ci;
                    var row = info != null && slot < info.Length ? info[slot] : null;
                    string asset = row == null ? "" : row.GetInfo(ChaListDefine.KeyType.MainAB);
                    string prefab = row == null ? "" : row.GetInfo(ChaListDefine.KeyType.MainData);
                    string identity = string.IsNullOrEmpty(asset) || asset == "0" ||
                                      string.IsNullOrEmpty(prefab) || prefab == "0"
                        ? (row?.Id.ToString() ?? "") + "|" + smr.name + "|" + smr.sharedMesh.name.Replace("(Clone)", "")
                        : asset + "|" + prefab;
                    string key = Convert.ToBase64String(Encoding.UTF8.GetBytes((acc ? "A" : "C") + slot + "|" + identity));
                    FollowItem item;
                    if (!items.TryGetValue(key, out item))
                    {
                        string label = acc ? L("配件", "Acc ", "アクセ") : L("服装", "Clothes ", "衣装");
                        string name = string.IsNullOrEmpty(row?.Name) ? smr.name : row.Name;
                        item = new FollowItem { Key = key, Label = label + (slot + 1).ToString("00") + " · " + name };
                        items.Add(key, item);
                    }
                    item.Renderers.Add(smr);
                    result[smr] = item;
                    break;
                }
            }
            return result;
        }

        internal bool HasThigh()
        {
            return Renderers.Exists(r => r != null && r.sharedMesh != null && r.sharedMesh.isReadable &&
                LegSqueezeDeformer.HasLegWeights(r, true));
        }

        internal string Status(LegSqueezeController controller, int mode)
        {
            if (mode == 2) return L("已强制排除", "Excluded", "強制除外");
            var d = controller.CurrentDeformer;
            int active = 0, usable = 0, filtered = 0, eligible = 0, bound = 0;
            foreach (var r in Renderers)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                active++;
                var body = controller.ChaControl.rendBody as SkinnedMeshRenderer;
                if (!LegSqueezeDeformer.IsClothingCandidate(r, body, true)) continue;
                usable++;
                if (!LegSqueezeDeformer.IsClothingCandidate(r, body, mode == 1)) { filtered++; continue; }
                if (!LegSqueezeDeformer.HasLegWeights(r)) continue;
                eligible++;
                if (d != null && d.Following.Contains(r)) bound++;
            }
            if (active == 0) return L("当前隐藏", "Hidden", "非表示");
            if (usable == 0) return L("网格不可读或辅助模型", "Unreadable or helper mesh", "読取不可・補助メッシュ");
            if (filtered == usable) return L("已排除：下装名称过滤", "Excluded by clothing name", "下衣名で除外");
            if (eligible == 0) return L("无有效腿部权重", "No leg weights", "脚のウェイトなし");
            if (!controller.Settings.Enabled) return L("勒肉未开启", "Effect disabled", "効果オフ");
            if (bound == 0) return L("未绑定", "Not bound", "未バインド");
            return L("已绑定网格 ", "Bound meshes ", "バインド済み ") + bound + "/" + eligible;
        }
    }
}
