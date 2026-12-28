# KKS LegSqueeze v0.2.0

适用于 Koikatsu Sunshine 的 BepInEx 大腿勒肉插件。

- 左右腿可独立开关，凹陷、上侧隆起与下侧隆起可分别启用。
- 默认全自动计算上下轮廓。支持单项微调、恢复自动和转为手调。
- 使用整体剖面面积估算鼓包高度，关闭面积守恒后可独立调整上下峰高。
- 支持 1–5 级细分，默认 2 级。4–5 级在曲线弯曲处自适应加密，工作室按变形范围动态细分。
- 服装及配件可选择自动识别、强制跟随或强制排除。
- 变形跟随袜子和强制跟随物品的显示状态，全裸时暂停。
- 按套装保存角色卡设置，Studio 读卡和换装时恢复对应设置。
- 中文、English、日本語界面。

**Highlights**

Choose either leg or both. Automatic shaping supports individual overrides and manual peak heights. Subdivision defaults to level 2, with adaptive refinement at levels 4–5. Studio uses the active outfit's saved settings and narrows the subdivision region on supported meshes. The effect responds to clothing visibility.

**安装 / Installation**

准备 BepInEx 5.4.23.x (x64)、KKSAPI 和 KKS_ExtensibleSaveFormat。下载 `KKS_LegSqueeze_v0.2.0.zip`，退出游戏，将 BepInEx 文件夹合并到游戏根目录。

Download the plugin ZIP below. With the game closed, merge its BepInEx folder into your Koikatsu Sunshine directory. Open **Clothes → Leg Squeeze** in Maker.

**兼容性 / Compatibility**

旧角色卡的轮廓可能变化，请先备份。特殊骨骼、不可读网格或缺少腿部权重的服装可能无法跟随。

Back up older cards because contours can change. Some custom rigs, unreadable meshes and items without leg weights may not bind.

**SHA-256**

```text
a90831aae26355784ef97b4a3986aa6826e124ea84fbdfa601d17fd38b2d5d64  KKS_LegSqueeze_v0.2.0.zip
```

# KKS LegSqueeze v0.1.0

适用于 Koikatsu Sunshine 的 BepInEx 大腿勒肉插件。

- 独立调整凹陷、上侧隆起与下侧隆起。
- 大腿局部细分 1–3 级，默认 2 级。
- 服装及配件可选择自动识别、强制跟随或强制排除。
- 按套装保存角色卡设置，支持 Studio 读取。
- 中文、English、日本語界面。

**安装 / Installation**

准备 BepInEx 5.4.23.x (x64)、KKSAPI 和 KKS_ExtensibleSaveFormat。下载 `KKS_LegSqueeze_v0.1.0.zip`，退出游戏，将 BepInEx 文件夹合并到游戏根目录。

Download the plugin ZIP below. With the game closed, merge its BepInEx folder into your Koikatsu Sunshine directory. Open **Clothes → Leg Squeeze** in Maker.

**兼容性 / Compatibility**

特殊骨骼、不可读网格或缺少腿部权重的服装可能无法跟随。Some custom rigs and unreadable meshes may not bind.

**SHA-256**

```text
2c022ef9a1ccc60701c190e1eefc2a04cf095ddbbcad6d018226ed545fb865ed  KKS_LegSqueeze_v0.1.0.zip
```
