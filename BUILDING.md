# Build · 从源码构建

Windows · .NET SDK · .NET Framework 4.7.2 targeting pack (or equivalent reference assemblies).

使用自己的游戏安装提供 Unity、游戏和插件引用。先按 [README](README.md) 安装依赖。项目默认只编译，路径通过环境变量传入，无需修改项目文件。

From the repository root in PowerShell, replace the example path with your local installation. Game assemblies and third-party plugins are not distributed with the source.

```powershell
$env:KKS_GAME_ROOT = 'C:\Games\Koikatsu Sunshine'
dotnet build .\src\KKS_LegSqueeze.csproj -c Release
```

编译输出位于 `src/bin/Release/net472/KKS_LegSqueeze.dll`。Release 构建把项目目录映射到 `/_/src`，避免在 DLL 的调试信息中写入本机项目路径。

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

检查普通丝袜和配件位紧身衣，切换跟随模式和衣服显示状态。分别保存全自动、单项微调和单腿设置，在 Maker 与 Studio 读卡并换装。

测试五级细分时，在 Studio 日志中检查 `dynamic=True`，再查看目标网格的 `adaptive` 和 `level=5`。基础细分记录中的 `levels=3` 只统计前三层。第四、五层会单独记录。

发布包保留 `BepInEx/plugins/LegSqueeze/KKS_LegSqueeze.dll`、使用说明和许可证。将 ZIP 作为 Release 附件单独上传，仓库的 `.gitignore` 已忽略 ZIP。发布前核对更新记录中的 SHA-256。
