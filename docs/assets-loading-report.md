# 资源加载与运行时内存记录

## 范围

工作树是 `NightBatch/16-assets-loading`，基线为 `b5e3917`。本轮只修改资源加载、预热和程序化场地资产所有权，没有修改正式包、桌面入口或玩法逻辑。

## 改动前后静态数据

数据由 `Tools/AssetLoadingAudit.ps1` 生成，完整 JSON 保存在 `docs/assets-loading-audit.json`。

| 项目 | 基线 | 当前 |
| --- | ---: | ---: |
| 运行时代码中的直接 `Resources.Load` 调用点 | 8 | 0 |
| 分散的 `Shader.Find` 调用点 | 8 | 1 |
| 异步预热入口 | 0 | 3 |
| 程序化场地资产所有权引用 | 0 | 5 |
| 必需 Resources 文件 | 11/11 | 11/11 |
| 生成的 Stage prefab（工作树） | 0 | 0 |
| Windows 构建 LZ4 | 已启用 | 保持启用 |

剩余的一个 `Shader.Find` 是 Skyline 的兼容回退路径。资源 Shader 仍优先走统一缓存，回退失败时会输出明确的 `[ASSETS][MISSING]` 错误。

## 实施内容

- `RuntimeAssetCache` 统一同步加载、异步预热、缓存命中计数和缺资源错误。
- 地图加载后在下一帧只预热相邻地图。预热到的 prefab 在实例化后从托管缓存移除，避免随着地图切换把访问过的 prefab 全部留在静态字典中。
- 程序化地图创建的 Mesh、Material 和烘焙贴图由 `RuntimeStageAssets` 统一持有。地图销毁时同步释放，避免开发模式反复换图造成原生资源累积。
- `StageBaker` 生成的 prefab 路径仍是优先路径。工作树没有生成的 prefab 时继续使用原有程序化回退。
- Windows 构建继续使用 LZ4，源贴图继续使用 BC7。没有改变发行压缩格式，因此没有增加启动解压成本或包兼容风险。

## 验证记录

已运行

```powershell
pwsh -File .\Tools\AssetLoadingAudit.ps1 -Project . -Output .\docs\assets-loading-audit.json
pwsh -File .\Tests\Verify.ps1 -UnityData "F:\Unity Hub\6000.7.1f1\Editor\Data" -LogicOnly
git diff --check
```

审计结果为 `PASS`，11 个必需资源全部存在，运行时代码没有分散的直接 `Resources.Load` 调用，构建脚本仍包含 `BuildOptions.CompressWithLz4`。

逻辑回归测试（`Tests/Verify.ps1 -LogicOnly`）结果为 `CASES 89 PASS 89 FAIL 0`（仅 `Relay.cs` 存在 2 条既有 CS0414 未使用字段警告）。

真实 Unity 6000.7.1f1 API 编译验证已通过：使用 `F:\Unity Hub\6000.7.1f1\Editor\Data`（`NetStandard\ref\2.1.0\netstandard.dll`、`Managed\UnityEngine\Unity.Scripting.dll` 与 `UnityEngine*.dll`）并只读引用主工程 `Game\Library\ScriptAssemblies` 中的 `Unity.InputSystem.dll`、`Unity.RenderPipelines.Core.Runtime.dll`、`Unity.RenderPipelines.Universal.Runtime.dll`，对 `Game\Assets\Skybreak` 全部 30 个 `.cs` 文件执行 `csc.dll` 编译，结果为 **0 错误、0 警告（EXIT=0）**。

新增两个脚本的 `.meta` 配对及 GUID 唯一性已核验：
- `RuntimeAssetCache.cs.meta` (`guid: 9f3fd3f5f7cc4b5e8afad36c8a83c9b2`)
- `RuntimeStageAssets.cs.meta` (`guid: 6c8017ce6a4b4bf3b5c3f6454f6f92b1`)

说明：受 v0.3.0 整合战役并行保护约束，本轮未启动 `Unity.exe` 或 `Skybreak.exe`；当前隔离工作树自身未生成 `Game\Library\ScriptAssemblies` 与 `Stage` 预制体，因此直接运行不带 `-LogicOnly` 的 `Tests/Verify.ps1` 会缺少那 3 个 `ScriptAssemblies` 元数据 DLL，上述等效 `csc.dll` 编译已完成全部 Unity API 校验。运行时换图帧时间、启动时间与工作集对比仍需在后续整合后的隔离图形构建中实测。

低风险后续关注点：若 `Stage.cs` 在 `PreloadNextStage` 的 `yield return request;` 期间调用 `StopCoroutine`，`RuntimeAssetCache.pending` 中的条目会保留到下次预热同一路径时才被移除；建议在后续迭代中于 `Forget<T>` 或 `Preload` 复用前顺带清理已完成的旧请求。

## 恢复

只需回退本工作树本轮提交即可恢复基线。正式包和桌面未写入。
