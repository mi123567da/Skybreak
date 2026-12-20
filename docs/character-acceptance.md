# 《断空》角色验收记录

日期：2026-12-20（Asia/Shanghai）
范围：`NightBatch/04-characters`
分支：`nightbatch-04-characters`

## 改动

- `Game/Assets/Skybreak/OperatorRig.cs`
- 保留 `Init(int id)`，新增 `Init(int id, int factionId)`。
- 为 Ember 与 Tide 增加胸前和背部阵营标记，近景与远景使用共享网格。
- 为常态、受击、出生保护状态增加阵营材质，并将受击可读时间调整为 0.11 秒。
- LOD 切换同步切换身体、武器和阵营标记网格。
- 共享资源释放时回收阵营网格和 6 个阵营材质。

## 静态审计

- `Resources.Load` 路径已核对为 `SuitFinish`、`SuitHit`、`SuitGuard`。
- 三张贴图均存在对应 PNG 和 `.meta`，已纳入 Git。导入配置为 sRGB、不可读、关闭流式 mipmap、默认纹理类型、压缩开启。
- 骨骼绑定保留 `body.bones = joints`、`body.rootBone = visual`，网格生成使用 14 个关节的 identity bind pose 和单骨骼权重。
- 近景和远景阵营网格均有生成路径，LOD 分支包含阵营网格切换。
- `git diff --check` 通过。

## 验证

- Unity CLI 1.4.0，Unity 6000.7.1f1。
- `Tests/Verify.ps1`：Unity API 编译通过，28 个源码文件参与编译。
- 逻辑回归：89 PASS，0 FAIL。
- Unity EditMode 批量运行退出码为 0，NUnit 报告为 Passed。工程当前没有登记 Unity 测试用例，因此统计为 0 tests passed。
- 图形实测仍按任务要求排队，未启动桌面或正式包验证。

## 范围与限制

- 主工程、正式包和桌面入口未修改。
- Unity 批处理会触碰部分项目设置文件，已在检查后恢复。工作树中的新增文件只有角色源码、验收记录和本次 NUnit XML 报告。
- 阵营入口已提供，现有 `Relay` 仍调用兼容的 `Init(id)`，因此当前自由对战场景按编号交替生成 Ember 与 Tide。接入真实队伍表时可调用双参数入口。
