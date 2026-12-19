# 断空 · 对局与 Win64 打包

目标版本为 UE 5.7。以下步骤用于合并后的 `Skybreak.uproject`，工作目录为该文件所在的 `Unreal` 目录。本次交付未用 UE 编译或实机联机。

## 开局

直接启动游戏会进入大厅。菜单支持方向键和回车，也可用数字键选择。

| 菜单 | 行为 | 开发版控制台命令 |
| --- | --- | --- |
| SOLO | 本机与 3 个机器人对局 | `open /Engine/Maps/Entry?play=1?bots=3` |
| HOST GAME | 房主参战，监听默认 UDP 7777 | `open /Engine/Maps/Entry?play=1?bots=3?listen` |
| JOIN BY IP | 输入房主 IPv4，可附端口 | `open 127.0.0.1:7777` 用于同机双进程 |
| MAIN MENU | 离开当前对局并回到大厅 | 菜单通过绝对旅行清除本局 URL 参数 |

第二台机器加入时请使用房主的局域网 IPv4。房主退出后，其他客户端与本场的连接会断开。菜单、直连和失败提示由 `SkyHUD` 中的控制器处理。

## 规则

- 仅 `play=1` 进入比赛。大厅没有可控 Pawn、机器人或倒计时。`bots` 省略时目标为 3，限制在 0 到 7，设为 0 可仅供真人对战。
- 真人和机器人共用 8 个席位。满员后新加入的真人优先替换一个机器人。已有 8 名真人时拒绝新连接。离开者不保留个人战绩，空位按机器人的目标数量补回。
- 每局 300 秒，先得 12 杀立即获胜。到时按击杀多、死亡少排序。最高分仍相同或全场零击杀时显示 `DRAW`。结算 8 秒后原地图自动进入下一局，清分并更换全部角色。结算期间加入的人从下一局开始参战。
- 自杀和坠落只增加死亡数。对局中死亡 2.5 秒后销毁旧 Pawn，控制器和 PlayerState 沿用。出生点取自 `ASkyArena::GetStarts()`，优先选择距离最近存活角色最远的位置，保留原始朝向和 100 cm 中心高度。
- 服务器以世界游戏时间计时。大厅禁用对局 Tick，单机暂停会暂停计时。结算期间禁止新计分和重生。HUD 显示最后一次淘汰，快速连续淘汰只保证同步最后一条。

## 构建

使用完整的 UE 5.7、Win64 C++ 工具链和 Windows SDK。脚本默认读取同目录的 `Skybreak.uproject`，另放脚本时传入 `-Project` 指向该文件。引擎参数接受安装根目录或其 `Engine` 子目录。

```powershell
$ue = 'D:\Epic Games\UE_5.7'
.\Package.ps1 -EnginePath $ue -DryRun
.\Package.ps1 -EnginePath $ue -Configuration Development
.\Package.ps1 -EnginePath $ue -Configuration Shipping -OutputDirectory 'D:\Builds\Skybreak'
```

`-DryRun` 只打印命令，跳过文件与版本检查。实际构建会检查引擎版本和工程入口，先构建 `SkybreakEditor Win64 Development`，再用 `RunUAT.bat BuildCookRun` 构建游戏、烘焙 `/Engine/Maps/Entry` 并打包归档。任一步失败或找不到归档启动器都会报错。默认启动器位于 `Saved\Packages\Win64-Development\Windows\Skybreak.exe`。指定输出目录时，启动器位于该目录的 `Windows\Skybreak.exe`，分发时保留整个 `Windows` 目录。

## 集成与复验

`SkyMatch.h` 与 `SkyMatch.cpp` 放在 `Source/Skybreak/`，和 `SkyArena`、`SkyCharacter`、`SkyBot`、`SkyHUD` 同一模块。`Config/DefaultEngine.ini` 指定默认地图、模式与 IP 网络参数。人数配置属于 `Config/DefaultGame.ini`，保留已有工程信息与 Entry 烘焙项，确保以下节名正确。运行时游戏模式也会把 `GameSession->MaxPlayers` 设为 8。

```ini
[/Script/Engine.GameSession]
MaxPlayers=8
```

1. 打开 Development 包，停留在大厅 10 秒。进入 SOLO 后检查 05:00、R01 和 Tab 榜中的四个参赛者。
2. 在两个独立进程中通过 HOST GAME 和 JOIN BY IP 联机。核对后加入端的时间、场地碰撞和双方战绩，观察一次真人与机器人互杀、一次坠落和一次重生。
3. 用 `?play=1?bots=7?listen` 开局。第二人加入后应为两名真人和六个机器人。让新玩家在重生前退出，确认席位补回，旧角色不会复活。
4. 分别触发 12 杀和计时结束。结算期间加入一个客户端，确认下一局才出生。检查局号加一、计时恢复、武器与分数重置且场景没有重复生成。
