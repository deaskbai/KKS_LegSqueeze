# KKS LegSqueeze

[中文](README.md) · [Build](BUILDING.md) · [Changelog](CHANGELOG.md)

A BepInEx plugin for Koikatsu Sunshine. Adjust thigh indentation and bulges around stocking tops or leg bands in Character Maker. Settings are stored per outfit on the character card and applied in Studio.

## Installation

1. Install BepInEx 5.4.23.x (x64), KKSAPI (IllusionModdingAPI) and KKS_ExtensibleSaveFormat.
2. Download **KKS_LegSqueeze_v0.2.0.zip** from [Releases](https://github.com/deaskbai/KKS_LegSqueeze/releases/tag/v0.2.0). The automatic source archives contain no compiled plugin.
3. Close the game and Studio. Merge the archive’s BepInEx folder into the game directory. Keep a single copy at `BepInEx/plugins/LegSqueeze/KKS_LegSqueeze.dll`.
4. Restart the game. If Studio runs from a separate installation, install the plugin and dependencies there too.

## Usage

Open **Clothes → Leg Squeeze** in Maker and enable the effect for the current outfit. Choose either leg or both, align the band with the stocking top, then adjust width, depth and gravity. Save the character card. Studio reads the settings for the active outfit.

The effect follows the visibility of detected stockings and forced items. Removing all clothing pauses deformation. Outfits with no detected stockings or forced items can still use the effect independently.

## Shape and subdivision

- Auto shape calculates the reach, peak distance and steepness on each side, plus the lower share of the bulge area. In **Advanced → Fine tune**, drag a slider to override just that value. Check its Auto box to restore it.
- **Switch to manual** keeps the current contour and sets gravity to 1. Lowering gravity then blends each pair toward its average. **Restore auto shape** recalculates all seven values.
- **Balance profile area** estimates peak heights from the indentation. Turn it off to set the heights separately or to keep bulges when the groove is off.
- Subdivision defaults to **level 2**. Start with levels 1–2 for groups or 3 for closer views. Levels 4–5 refine curved areas after you stop dragging. Level 5 is intended for close-ups and increases loading time.

Maker subdivides a wider thigh area to let you move the band. Studio narrows the area on supported meshes, so total vertex counts can differ at the same level.

Back up older cards before saving. Existing basic settings carry over, but missing shape settings default to automatic and the contour may change.

## Clothing follow

In **Advanced → Clothing follow**, select an item to see its binding status. **Auto** uses mesh names and leg weights. **Force follow** lets close-fitting items such as Body Suit (ACP) bypass the bottom-clothing name filter. **Exclude** keeps the selected item unchanged.

Enable **Show all skinned clothes and accessories** and refresh if an item is missing. Unreadable meshes and unsupported rigs may still fail to bind. Overrides are stored per outfit, slot and item resource.

Switch between Chinese, English and Japanese in Advanced, then reopen Maker to refresh all labels. To uninstall, close the game and remove `BepInEx/plugins/LegSqueeze`.

## License

The [zlib license](LICENSE) permits commercial use, modification and redistribution. Do not misrepresent the origin or claim authorship of the original plugin. Keep the notice intact in source distributions and clearly mark modified source versions. Credit in product documentation is optional.
