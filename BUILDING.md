# Build · 从源码构建

Windows · .NET SDK · .NET Framework 4.7.2 targeting pack (or equivalent reference assemblies).

使用自己的游戏安装提供 Unity、游戏和插件引用。先按 [README](README.md) 安装依赖。项目默认只编译，路径通过环境变量传入，无需修改项目文件。

From the repository root in PowerShell, replace the example path with your local installation. Game assemblies and third-party plugins are not distributed with the source.

```powershell
$env:KKS_GAME_ROOT = 'C:\Games\Koikatsu Sunshine'
dotnet build .\src\KKS_LegSqueeze.csproj -c Release
```

输出 / Output: `src/bin/Release/net472/KKS_LegSqueeze.dll`

## 依赖路径 / Reference layout

- `KoikatsuSunshine_Data/Managed/` — Assembly-CSharp, UnityEngine modules, TextMeshPro, UniRx
- `BepInEx/core/` — BepInEx.dll, 0Harmony.dll
- `BepInEx/plugins/KKSAPI.dll`
- `BepInEx/plugins/KKS_BepisPlugins/KKS_ExtensibleSaveFormat.dll`

也可传入 `-p:GameRoot="C:\Games\Koikatsu Sunshine"` 覆盖环境变量。缺少引用时，请按构建错误中显示的路径检查依赖。

## 本地测试 / Local testing

关闭游戏和工作室。确认环境变量指向测试安装后，可显式启用部署。此命令会覆盖目标目录中的同名 DLL。

Close the game and Studio. The following command overwrites the plugin DLL in the selected installation.

```powershell
dotnet build .\src\KKS_LegSqueeze.csproj -c Release -p:DeployToPlugins=true
```

检查普通丝袜和配件位紧身衣，切换跟随模式，保存不同套装后分别在 Maker 与 Studio 读卡。发布包只放插件 DLL 和说明文件。
