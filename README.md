# 断空 · SKYBREAK

一个轻量的第一人称射击小游戏，基于 Unity 制作。可以在五座空中设施里带机器人练枪、打五关单人闯关，或者和朋友开一间最多 8 人的局域网 / 跨网房间。

[下载 v0.8.0（Windows）](https://github.com/mi123567da/Skybreak/releases/tag/v0.8.0) · [键位与联机说明](Tools/Play.txt) · [更新记录](CHANGELOG.md)

![锻造厂实机画面，战术地图和个人实时战绩](docs/tactical-v0.8.0.png)

## 下载和运行

Windows x64 **0.8.0** · [下载绿色压缩包](https://github.com/mi123567da/Skybreak/releases/download/v0.8.0/Skybreak-v0.8.0-Windows-x64.zip)。完整解压后双击 `Skybreak.exe`。请保留同目录的游戏数据。

按住 `Tab` 或按 `M` 打开战术地图，右上角可以查看个人命中率、爆头率、最高连杀和总伤害。联机协议已升级到 v3，房主和好友请一起更新。旧版下载仍保留在 [历史版本](https://github.com/mi123567da/Skybreak/releases)。

如果遇到画面闪烁、长帧或显卡兼容问题，退出游戏后试一下同目录里的 `Skybreak-DX11.cmd`（切到 Direct3D 11 运行，下次打开 `Skybreak.exe` 会恢复默认）。

## 玩法和模式

- **自由混战** 先拿 12 杀获胜。可选全装备或仅主武器，也可设置阵亡后换主枪，或局内用 `1–5` 随时切换。机器人遵守相同规则。
- **团队竞技** 蓝橙两队对抗，默认率先获得 25 杀的队伍获胜。无友军伤害，瞄到队友会有提示，结算按阵营统计战绩与 MVP。
- **单人闯关** 连打 5 张图，逐关提升对手强度。
- **对局节奏** 常规对局限时 5 分钟，时间到时按比分结算。阵亡后有约 2.5 秒击杀镜头，期间按 `1–5` 换下一条命的主武器，默认沿用上一把。

五张地图风格和交火距离各有侧重：

| 地图 | 主要交火区域 |
| --- | --- |
| 中继站 · RELAY 09 | 中央环架、双翼斜坡、货运区 |
| 锻造厂 · FOUNDRY 17 | 炉体背面、管廊、侧道 |
| 临港码头 · HARBOR 24 | 龙门吊、装卸高台、桥下通道 |
| 穹顶花园 · EDEN 31 | 树庭、花池矮墙、环廊 |
| 深层仓库 · VAULT 05 | 金库门、保险柜阵列、两侧翼廊 |

![锻造厂 AX-30 开镜实战](docs/combat-ax30.jpg)

![临港码头 SR-9 栓动狙击开镜](docs/combat-sr9.jpg)

## 武器和键位

5 把主武器覆盖近中远距离：**AX-30** 自动步枪、**SG-7** 霰弹枪、**VX-45** 冲锋枪、**MR-12** 精确步枪、**SR-9** 栓动狙击枪；全装备模式下还会带 **P-19** 手枪、**BF-1** 蝴蝶刀（切刀带移速加成、支持背刺和检视）和 **HE-1** 破片手雷（可按住蓄力控制抛投距离）。

| 按键 | 功能 |
| --- | --- |
| `WASD` / `Shift` / `Space` | 移动 / 冲刺 / 跳跃 |
| `Left Ctrl` | 下蹲（设置里可改长按或切换） |
| `左键` / `右键` / `R` | 开火 / 瞄准 / 换弹 |
| `1`–`4`（或 `1`–`5`） / 滚轮 | 切换装备（大乱斗自由换枪模式用 `1`–`5` 切主枪） |
| `Q` / `F` | 快速切回上一把装备 / 检视武器 |
| 按住 `Tab` / `M` | 查看战绩和战术地图 / 固定或关闭地图 |
| `Esc` / `F3` | 关闭固定地图或打开菜单 / 帧率监控 |
| `F11` 或 `Alt + Enter` | 切换全屏和窗口 |

主界面和设置页左侧都能直接选主枪、配涂装和倍镜；「舒适」设置里可以单独调 FOV、晃动和闪光亮度，晕 3D 可以直接开「极简动态」。

![深层仓库 SG-7 霰弹枪近距离交火](docs/combat-sg7.jpg)

## 局域网 / 跨网联机

联机走的是房主裁定模式（带 200ms 延迟补偿），没有账号系统和公网匹配，适合宿舍局域网或者拉朋友用虚拟局域网开黑：

1. 房主点「创建房间」，选好地图、模式、规则和 0–7 个机器人，记下界面显示的局域网 IPv4 地址，点「开启对局」。
2. 好友用**同一版本**进同一局域网（异地可以配合 EasyTier、Tailscale 或 FRP 转发），点「加入房间」，填房主的 IPv4（自定义端口填 `IPv4:端口`，默认 TCP `27941`）连接即可。

房间一共 8 个席位，有真人进来会自动顶替机器人，退出后再按房主设定补位。联机时按 Esc 不会暂停对局，房主退出房间即结束。

## 从源码打开与开发

主分支基于 **Unity 6000.7.1f1**（URP 17.7.0）：

1. 用 Unity Hub 打开 `Game` 目录，加载 `Assets/Scenes/Relay09.unity` 即可直接 Play（程序入口在 `Assets/Skybreak/Relay.cs`）。
2. 在 `Skybreak → Bake All Stages` 烘焙五张地图。用 `Build Windows Review` 将当前版本单独构建到 `Builds/Skybreak-v0.8.0-Windows-x64`。原来的 `Build Windows` 仍用于开发目录 `Builds/Windows`。
3. 仓库根目录下可以跑本地校验和逻辑测试（逻辑测试不依赖启动 Unity 编辑器）：

```powershell
pwsh -File ./Tools/CI.ps1 -Task Static
pwsh -File ./Tests/Verify.ps1 -UnityData "<Unity安装目录>\Editor\Data"
pwsh -File ./Tools/Package.ps1 -Source "./Builds/Skybreak-v0.8.0-Windows-x64" -Output "./Artifacts"
pwsh -File ./Tests/TacticalSmoke.ps1
pwsh -File ./Tests/RoomSmoke.ps1 -Binary "./Artifacts/Skybreak-v0.8.0-Windows-x64/Skybreak.exe" -Scenario duel -Stage 2
```

已有试玩包时可以直接跑最后两条。地图测试会逐张回放按键并检查刷新，联机测试只连接本机。图像验收需另看实机截图。

如果需要排查联机问题，可以在成品目录运行 `./Skybreak.exe -skyRecord yes`，房主端会把对局事件和状态快照按行写进 `Records` 目录方便复盘。

另外仓库里还有一个未完成编译的 [UE 5.7 C++ 实验分支](https://github.com/mi123567da/Skybreak/tree/unreal/Unreal)，仅作技术尝试，和 Unity 主分支不互通。
