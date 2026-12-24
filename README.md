# 断空 · SKYBREAK

[上一版 0.2.0 发布页](https://github.com/mi123567da/Skybreak/releases/tag/v0.2.0)　·　[键位和联机](Tools/Play.txt)　·　[0.2.0 实机测试](docs/performance.md)

在五座空中设施里打自由混战或团队竞技。可以带七名机器人练习、挑战五关闯关，也可以开一间八人局域网或跨网房间。本地 Windows x64 测试版为 **0.5.0**。将 **Skybreak-v0.5.0-Windows-x64.zip** 完整解压后双击 **Skybreak.exe**，在大厅左下角确认版本号。0.4.0、0.3.0、0.2.2、0.2.1 和 0.2.0 仍保留在本机交付目录。

0.5.0 在 0.4.0 基础上新增与重塑：重塑修长曲刃 **BF-1 蝴蝶刀**（纤细钛合金镂空双柄 + 3 段丝滑切刀甩开动画与连续检视）、升级为「一条命一主枪」4 槽战术配装（`1` 主枪 / `2` **P-19 战术手枪** / `3` **BF-1 蝴蝶刀** / `4` **HE-1 破片手雷**，支持蓄力投掷且团队竞技 0 友伤）、新增 **Left Ctrl 下蹲**（含头顶净空防卡检测、5 部位动态命中框与 3P 下蹲姿态、下蹲后坐减震），以及武器库主枪选择与 8 件装备 3D 预览居中。下方截图来自历史版本。

0.4.0 在 0.3.0 基础上新增：5 部位纯数学解析命中（头/胸/腹/大腿/四肢，防手臂遮挡优先结算）、5 号位 **SR-9 栓动狙击枪**（头 180 / 胸 115 / 腹 105 / 大腿 82 / 四肢 68、5 发弹匣、拉栓动画音效、支持「左键开火 / 右键松手开火」）、6 号位 **BF-1 蝴蝶刀**（双柄甩刀、`F` 键检视、`Q` 键快速切枪、轻击 50 / 重击 75 / 背刺 120、持刀移速 +10%）、团队竞技蓝橙双队（0 友伤、友军准星提示、TDM 分队战绩与 MVP）、2.5s 平滑死亡击杀镜头与部位距离详情、设置页左侧实时 3D 武器预览与单枪独立涂装/倍镜武器库、中继站坡道护墙 Z-fighting 闪屏修复，以及闯关剩命与结算按钮收口。因新增 2 个武器槽位与团队阵营状态，联机协议升级至 **v2**（同为 0.4.0 互通）。下方截图来自历史版本。

![中继站实机菜单](docs/menu.png)

## 第一局

按 **M** 打开地图列表，用左右方向键预览，按 **Enter** 或点「快速开战」。默认有三名练习对手。先获得 12 次击杀或在五分钟结束时领先即可获胜。同分先比阵亡次数，仍然相同则平局。阵亡约 2.5 秒后重生，出生保护在开火时解除。结算后 9 秒自动开始下一局。

| 地图 | 交火位置 |
| --- | --- |
| 中继站 · RELAY 09 | 中央环架、双翼斜坡和货运区 |
| 锻造厂 · FOUNDRY 17 | 炉体背面、管廊和侧道 |
| 临港码头 · HARBOR 24 | 龙门吊、装卸高台和桥下通道 |
| 穹顶花园 · EDEN 31 | 树庭、花池矮墙和环廊 |
| 深层仓库 · VAULT 05 | 金库门、保险柜阵列和两侧翼廊 |

![五张地图及局内画面](docs/maps.jpg)

| 键位 | 动作 |
| --- | --- |
| WASD、左 Shift、空格 | 移动、冲刺、跳跃 |
| 鼠标左键、右键、R | 开火、瞄准、换弹 |
| 1、2、3、4 或滚轮 | AX-30 自动步枪、SG-7 霰弹枪、VX-45 冲锋枪、MR-12 半自动精确步枪 |
| Tab、Esc、F3 | 战绩、菜单、帧率和帧时间图 |
| F11 或 Alt + Enter | 窗口与全屏切换 |

![四把枪的第一人称视角和开镜对照](docs/weapons.jpg)

「游戏设置 → 舒适」可以分别调整视野、瞄准缩放、枪身晃动和闪光亮度。「极简动态」一键把后三项降到零。冲刺不会自动拉大视野，阵亡时镜头保持水平。「画面」默认使用原生分辨率、4× MSAA 和 144 帧上限。性能档使用 85% 渲染比例与 2× MSAA。帧率上限可单独调整。

如果遇到长帧或图形兼容问题，退出后双击同目录的 **Skybreak-DX11.cmd** 试用 Direct3D 11。下次打开 Skybreak.exe 时恢复默认接口。

## 建筑与画面

0.2.2 对五张地图增加了轴承、转盘、锁杆、滑轮、钢索、鼓风扇、树根和金库锁盘等几何细节。构建时仍会剔除被实体完全包住的三角形，五张地图的场地三角形分别为 24,743、39,002、49,071、42,869 和 48,246。旋转件只负责画面表现，碰撞体和出生点与上一版逐项保持一致。

![建筑倒角实机](docs/corners.jpg)

本轮在同一台 Windows 机器上以 1440×900 实测，场地和机器人组合的采样约为 95 至 109 FPS，四把枪场景约为 136 FPS。结果受显卡、分辨率和后台负载影响，当前数据不代表所有设备稳定 144 FPS。[本轮交接报告](Local/交接.md)保留构建、解压和复测记录。

## 局域网与跨网联机

1. 房主选「创建房间」，设置战场、难度与 0 至 7 个机器人，记下显示的局域网 IPv4 地址，点击「开启对局」。
2. 好友使用 **同一版本** 连到同一局域网（或 EasyTier / Tailscale 虚拟局域网），选择「加入房间」，输入房主 IPv4（或 `IPv4:端口`，如配合 FRP 转发），点击「连接房间」。默认端口为 TCP 27941，同一台机器可用 `127.0.0.1` 测试。
3. 加入时自动切到房主地图，退出后回到本地所选地图。v0.1.0 的协议与 v0.2.0+ 不兼容；v0.3.0 与 v0.2.x 保持协议 v1 兼容。

玩家和机器人共用 8 个席位。房间满员时新玩家可以替换机器人，离开时按房主的设置补位。房主裁定移动、命中、伤害与得分。客户端预测本地移动。联机时菜单不暂停比赛。房主退出即关闭房间。适用于可信局域网或专用虚拟局域网，无账号验证、公网匹配或房主迁移。

## 联机调试与战斗记录

现有联机架构由房主裁定移动、命中、伤害与得分，完整输入重放会受到客户端预测和随机散布影响。本分支提供一个默认关闭的主机侧战斗记录，适合排查联机问题和复盘关键事件。它按逐行 JSON 保存回合、玩家进出、出生、射击、伤害、击杀结果和 30Hz 状态快照，记录写入时会立即刷新，异常退出前已经写入的行仍可检查。

在 Windows x64 成品目录执行以下命令，记录会放进当前目录的 `Records` 文件夹。

```powershell
./Skybreak.exe -skyRecord yes
```

也可以指定文件名。已有文件不会被覆盖，会自动加上序号。

```powershell
./Skybreak.exe -skyRecord ./Records/duel.skylog
pwsh -File ./Tools/Replay/Inspect-SkybreakRecord.ps1 -InputPath ./Builds/Windows/Records/duel.skylog
```

只有房主写入记录。客户端不改变协议，也不会生成空记录。离线检查器默认接受损坏的最后一行并报告 `partialFinalLine=True`，中间行损坏或时间倒退会失败。

## 开发与验证

主分支使用 **Unity 6000.7.1f1** 和 URP 17.7.0。用 Unity Hub 打开 `Game`，加载 `Assets/Scenes/Relay09.unity`，按 Play。入口在 `Assets/Skybreak/Relay.cs`。关卡可以通过 **Skybreak → Bake All Stages** 更新。没有预制体的编辑器工作区可按需直接生成场地。

**Skybreak → Build Windows** 会重建五个预制体，逐一回读网格、材质和出生点，之后生成 `Builds/Windows`。本版采用 Game/Assets/Skybreak/Resources 中的九张重绘图集。安装 Python、NumPy 和 Pillow 后运行 `python -B Tools/Baking/build.py`，可在 Local/ProceduralAtlases 单独生成旧版程序化参考图，保留现有重绘文件。加 --hulls-only 仅生成五套场景图，加 --mip5 另导出三种角色状态的五级纹理。预制体、缓存、测试日志和本机路径不进仓库。

在仓库根目录执行以下命令。推荐先运行统一本地 CI。逻辑测试不需要 Unity，带 `-UnityData` 时会额外编译真实 Unity API。联机测试会启动多个 Windows 游戏进程，请依次执行。

```powershell
pwsh -File ./Tools/CI.ps1 -Task All
pwsh -File ./Tests/Verify.ps1 -UnityData "<Unity 安装目录>\Editor\Data"
pwsh -File ./Tests/WireLoopback.ps1 -UnityData "<Unity 安装目录>\Editor\Data"
pwsh -File ./Tests/RoomSmoke.ps1 -Scenario duel -Stage 2 -Seconds 36
pwsh -File ./Tests/RoomSmoke.ps1 -Scenario full -Stage 4 -Seconds 68
pwsh -File ./Tests/RoomSmoke.ps1 -Scenario squad -Stage 1 -Seconds 49
pwsh -File ./Tests/RecordSmoke.ps1
pwsh -File ./Tools/Package.ps1 -Output "./Artifacts"
```

[UE 5.7 C++ 实验分支](https://github.com/mi123567da/Skybreak/tree/unreal/Unreal) 另含场地、角色、机器人、对局复制与打包脚本。该分支尚未用 UE 编译和运行，两种引擎的版本无法互联。
