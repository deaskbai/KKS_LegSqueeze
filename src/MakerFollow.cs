using System;
using System.Linq;
using BepInEx;
using KKAPI.Maker.UI;
using TMPro;
using UniRx;
using static KKS.LegSqueeze.FollowItem;

namespace KKS.LegSqueeze
{
    internal static partial class MakerUI
    {
        private static MakerDropdown _target, _mode;
        private static MakerToggle _all;
        private static MakerText _status;
        private static FollowItem[] _items = Array.Empty<FollowItem>();
        private static bool _syncFollow;
        private static string _selectedKey;
        private static LegSqueezeController _followOwner;

        private static void ClearFollow()
        {
            _target = _mode = null;
            _status = null;
            _all = null;
            _followOwner = null;
            _selectedKey = null;
            _items = Array.Empty<FollowItem>();
        }

        private static void BuildFollowControls(BaseUnityPlugin owner)
        {
            ClearFollow();
            AdvancedControls.Add(Add(new MakerText(L("服装跟随管理", "Clothing follow", "衣装の追従設定"), _category, owner)));
            _target = Add(new MakerDropdown(L("目标服装", "Item", "対象"), new[] { "—" }, _category, 0, owner));
            _mode = Add(new MakerDropdown(L("跟随模式", "Follow mode", "追従モード"),
                new[] { L("自动识别", "Auto", "自動"), L("强制跟随", "Force follow", "強制追従"),
                        L("强制排除", "Exclude", "強制除外") }, _category, 0, owner));
            _status = Add(new MakerText("", _category, owner));
            _all = Add(new MakerToggle(_category, L("显示全部蒙皮服装及配件", "Show all skinned clothes and accessories", "全スキン衣装・アクセを表示"), false, owner));
            var refresh = Add(new MakerButton(L("刷新列表", "Refresh list", "一覧更新"), _category, owner));
            AdvancedControls.AddRange(new BaseGuiEntry[] { _target, _mode, _status, _all, refresh });
            refresh.OnClick.AddListener(() => RefreshFollow(GetCurrentController()));
            _all.ValueChanged.Subscribe(v => { if (_built && !_syncFollow) RefreshFollow(GetCurrentController()); });
            _target.ValueChanged.Subscribe(index =>
            {
                if (!_built || _syncFollow || _suppress) return;
                ShowFollow(index);
            });
            _mode.ValueChanged.Subscribe(mode =>
            {
                if (!_built || _syncFollow || _suppress || _selectedKey == null) return;
                var c = GetCurrentController();
                if (c == null || c != _followOwner) return;
                var selected = _items.FirstOrDefault(i => i.Key == _selectedKey);
                if (selected == null || !selected.Renderers.Exists(r => r != null))
                {
                    RefreshFollow(c);
                    return;
                }
                if (c.Settings.FollowMode(_selectedKey) == mode) return;
                c.Settings.SetFollowMode(_selectedKey, mode);
                _status.Text = L("正在更新…", "Updating…", "更新中…");
                c.ScheduleRefresh();
            });
        }

        private static void RefreshFollow(LegSqueezeController c)
        {
            if (!_built || _syncFollow || c == null || _target == null || !_target.Exists) return;
            var menu = _target.ControlObject.GetComponentInChildren<TMP_Dropdown>(true);
            if (menu == null) return;
            _syncFollow = true;
            try
            {
                _followOwner = c;
                _items = FollowItem.Collect(c.ChaControl).Values.Distinct()
                    .Where(i => _all.Value || c.Settings.FollowMode(i.Key) != 0 || i.HasThigh())
                    .OrderBy(i => i.Label).ToArray();
                var labels = _items.Select(i => i.Label).ToList();
                if (labels.Count == 0) labels.Add("—");
                int index = Math.Max(0, Array.FindIndex(_items, i => i.Key == _selectedKey));
                menu.ClearOptions();
                menu.AddOptions(labels);
                _target.SetValue(index, false);
                menu.value = index;
                menu.RefreshShownValue();
                ShowFollow(index);
            }
            catch (Exception e) { LegSqueezePlugin.Log?.LogWarning("[LegSqueeze] follow UI: " + e); }
            finally { _syncFollow = false; }
        }

        private static void ShowFollow(int index)
        {
            bool previous = _syncFollow;
            _syncFollow = true;
            try
            {
                var item = index >= 0 && index < _items.Length ? _items[index] : null;
                _selectedKey = item?.Key;
                int mode = item == null ? 0 : _followOwner.Settings.FollowMode(item.Key);
                _mode.SetValue(mode, false);
                if (_mode.Exists)
                {
                    var menu = _mode.ControlObject.GetComponentInChildren<TMP_Dropdown>(true);
                    if (menu != null) { menu.interactable = item != null; menu.value = mode; }
                }
                _status.Text = item == null ? L("未找到匹配项", "No matching items", "該当なし") :
                    L("状态：", "Status: ", "状態：") + item.Status(_followOwner, mode);
            }
            finally { _syncFollow = previous; }
        }
    }
}
