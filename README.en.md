# KKS LegSqueeze

[中文](README.md) · [Build](BUILDING.md) · [Changelog](CHANGELOG.md)

A BepInEx plugin for Koikatsu Sunshine. Adjust thigh indentation and bulges around stocking tops or leg bands in Character Maker. Settings are stored per outfit on the character card and applied in Studio.

## Installation

1. Install BepInEx 5.4.23.x (x64), KKSAPI (IllusionModdingAPI) and KKS_ExtensibleSaveFormat.
2. Download **KKS_LegSqueeze_v0.1.0.zip** from Releases. The automatic source archives contain no compiled plugin.
3. Close the game and Studio. Merge the archive’s BepInEx folder into the game directory. Keep a single copy at `BepInEx/plugins/LegSqueeze/KKS_LegSqueeze.dll`.
4. Restart the game. If Studio runs from a separate installation, install the plugin and dependencies there too.

## Usage

Open **Clothes → Leg Squeeze** in Maker. Enable the effect for the current outfit, align the band with the stocking top, then adjust its width, depth and bulges. Save the character card for Studio. Local subdivision defaults to level 2. Level 3 can increase loading time and memory use.

In **Advanced → Clothing follow**, select an item to see its binding status. **Auto** uses mesh names and leg weights. **Force follow** lets close-fitting items such as Body Suit (ACP) bypass the bottom-clothing name filter. **Exclude** keeps the selected item unchanged.

Enable **Show all skinned clothes and accessories** and refresh if an item is missing. Unreadable meshes and unsupported rigs may still fail to bind. Overrides are stored per outfit, slot and item resource.

Switch between Chinese, English and Japanese in Advanced, then reopen Maker to refresh all labels. To uninstall, close the game and remove `BepInEx/plugins/LegSqueeze`.

## License

The [zlib license](LICENSE) permits commercial use, modification and redistribution. Do not misrepresent the origin or claim authorship of the original plugin. Keep the notice intact in source distributions and clearly mark modified source versions. Credit in product documentation is optional.
