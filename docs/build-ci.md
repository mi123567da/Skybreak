# 断空构建与回归入口

这套入口把版本、资源完整性、逻辑回归和联机回归放在同一条可复现检查链里。GitHub Actions 只执行不需要 Unity 和正式游戏输出的静态检查、逻辑测试与 TCP 测试。

## 本地 CI

在仓库根目录使用 PowerShell 7。

```powershell
pwsh -File ./Tools/CI.ps1 -Task All
```

这条命令依次执行以下检查。

- `Tools/VerifyRepository.ps1` 检查 Unity 版本、游戏版本、场景、九张运行时贴图、所有 Unity 资源的 `.meta` 配对和构建/打包入口。
- `Tests/Verify.ps1 -LogicOnly` 编译并执行逻辑与确定性时序用例。它不需要 Unity 安装。
- `Tests/WireLoopback.ps1` 编译原始 `LanWire.cs`，然后在回环地址执行基础 TCP 与断线恢复用例。

有 Unity 6000.7.1f1 时，可以把真实 Unity API 编译加入本地回归。

```powershell
pwsh -File ./Tools/CI.ps1 -Task All -UnityData 'C:/Program Files/Unity/Hub/Editor/6000.7.1f1/Editor/Data'
```

在未生成本地 `Game/Library/ScriptAssemblies` 的 git worktree 中，`Tests/Verify.ps1` 会自动只读复用主仓库的 `Game/Library/ScriptAssemblies`；也可通过 `-ScriptAssemblies` 显式指定目录。

只跑单项时使用 `-Task Static`、`-Task Logic`、`-Task Wire` 或 `-Task UnityCompile`。已有 Windows player 后，联机冒烟属于显式操作。

```powershell
pwsh -File ./Tools/CI.ps1 -Task RoomSmoke -Binary './Builds/Windows/Skybreak.exe' -Scenario duel -Stage 2 -Seconds 36
```

## Windows 构建候选

`Tools/BuildWindows.ps1` 默认只做预检和打印命令，不启动 Unity，不写入 `Builds`。这样本地 CI 和 GitHub Actions 不会因为漏传参数而重建输出。

```powershell
pwsh -File ./Tools/BuildWindows.ps1 -UnityEditor 'C:/Program Files/Unity/Hub/Editor/6000.7.1f1/Editor/Unity.exe'
```

传入 `-Execute` 才会调用 `Skybreak.Editor.SkyBuild.Windows`。构建脚本拒绝覆盖已有 `Builds/Windows`，并把 Unity 日志放在 `Local/BuildLogs`。正式包仍需要人工明确调用打包步骤，CI 的 `All` 不包含构建和打包。

## 包和哈希

`Tools/Package.ps1` 在复制前重新执行仓库静态检查，确认 player 的关键文件存在（含 `Unity.Scripting.dll` 与 `RuntimeInitializeOnLoads.json`），复制试玩说明、DX11 启动入口、`VerifyRelease.ps1` 和 `InstallRelease.ps1`，并拒绝把源码、Unity 工程文件、调试符号或编辑器目录带进包。压缩时先写入 `.zip.part` 再原子移动为正式 `.zip`，失败时自动清理临时产物。它同时生成以下校验清单：

- `Skybreak-v<版本>-Windows-x64/release-manifest.json` 随包内嵌，记录包内文件大小与 SHA-256，供 `VerifyRelease.ps1` 独立核验。
- `Skybreak-v<版本>-Windows-x64.SHA256SUMS` 记录 ZIP 解压目录中每个文件（含 `release-manifest.json` 与附带脚本）的 SHA-256。
- `Skybreak-v<版本>-Windows-x64.zip.sha256` 记录 ZIP 本身的 SHA-256。

```powershell
pwsh -File ./Tools/Package.ps1 -Source './Builds/Windows' -Output './Artifacts'
```

`Tools/HashManifest.ps1` 也可以单独给目录生成清单。

```powershell
pwsh -File ./Tools/HashManifest.ps1 -Path './Builds/Windows' -Output './Local/windows.SHA256SUMS'
```

## 版本来源

`Game/ProjectSettings/ProjectSettings.asset` 的 `bundleVersion` 是唯一版本来源。静态检查会把它和 `SkyBuild.cs`、README 的当前 Windows x64 行以及 `Tools/Play.txt` 首行逐一比较。历史性能文档里的旧版本记录可以保留，不参与当前版本比较。

## GitHub Actions

`.github/workflows/ci.yml` 在 Windows runner 上安装 .NET 8，执行 `Static`、`Logic` 和 `Wire` 三个任务。工作流不申请 Unity license，不下载项目外的正式包，也不执行 `BuildWindows.ps1 -Execute` 或 `Package.ps1`。Unity API 编译和真实 player 冒烟保留给有对应安装和输出的本地机器。
