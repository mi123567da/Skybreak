# 断空 · SKYBREAK

[下载 Windows x64 游戏](https://github.com/mi123567da/Skybreak/releases/tag/v0.1.0)　·　[键鼠和联机说明](Tools/Play.txt)　·　[开发与验证](#开发与验证)

在云海上的 09 号中继站打一场自由混战。沿两侧斜坡登上高台，用 AX-30 步枪压制中路，或带着 SG-7 霰弹枪穿过集装箱，绕到对手身后。

![第一人称视角下的中央环形装置与货运区](docs/relay09.png)

## 第一局

下载发行页的 **Skybreak-v0.1.0-Windows-x64.zip**，解压整个文件夹，双击 **Skybreak.exe**。选择「快速开战」与 3 个机器人交手，也可以在「游戏设置」调整对手数量、难度、音量、视野和鼠标灵敏度。

每局 5 分钟，先拿到 12 次击杀即获胜。超时先比击杀数，再比谁的阵亡更少，仍相同则平局。阵亡后约 2.5 秒重生。出生保护会在开火时解除。结算后 9 秒自动开始下一局。

| 动作 | 键鼠 |
| --- | --- |
| 移动、冲刺、跳跃 | WASD、左 Shift、空格 |
| 射击、瞄准、换弹 | 鼠标左键、右键、R |
| 切换步枪和霰弹枪 | 1、2 或滚轮 |
| 战绩、菜单、切换全屏 | Tab、Esc、Alt + Enter |

## 局域网联机

1. 房主选「创建房间」，设置 0 至 7 个机器人，记下显示的局域网 IPv4 地址，然后点击「开启对局」。
2. 好友用相同版本连到同一局域网，选择「加入房间」，输入房主在该网络上的地址，点击「连接房间」。同机测试可用 `127.0.0.1`。
3. 房间使用 TCP 27941。连接失败时先确认房间已开启、地址对应同一网段、专用网络允许游戏接收连接。联机期间打开菜单，比赛仍在继续。

8 个席位由玩家和机器人共用。满房时新玩家替换机器人，空位按房主设定补齐。房主裁定移动、命中、伤害与得分。客户端预测本地移动并同步其他角色。

此版用于可信局域网，没有账号验证、公网匹配或房主迁移。房主退出会关闭房间，重新加入按新玩家计分。

![霰弹枪开火与命中反馈](docs/sg7.png)

## 开发与验证

主分支使用 **Unity 6000.7.1f1** 和 URP 17.7.0。用 Unity Hub 打开 `Game`，加载 `Assets/Scenes/Relay09.unity`，按 Play。关卡、角色、武器和音效在运行时生成，编辑器初始场景为空。入口在 `Assets/Skybreak/Relay.cs`。

执行编辑器菜单 **Skybreak → Build Windows**。默认输出到 `Builds/Windows`。PowerShell 7 下运行 `./Tools/Package.ps1` 可生成 ZIP 和 SHA-256 文件。若同版本已有产物，使用 `-Output` 指定新目录。

以下命令在仓库根运行。逻辑测试使用 .NET SDK 编译，需要本机 Unity 的 Editor/Data 目录，并先打开过工程以生成引用程序集。联机测试直接启动 Windows 游戏进程，日志保存在本地 Local 目录。

```powershell
pwsh -File ./Tests/Verify.ps1 -UnityData "<Unity 安装目录>\Editor\Data"
pwsh -File ./Tests/RoomSmoke.ps1 -Scenario duel
pwsh -File ./Tests/RoomSmoke.ps1 -Scenario full -Seconds 33
pwsh -File ./Tests/RoomSmoke.ps1 -Scenario squad -Seconds 49
```

| v0.1.0 的检查 | 结果 |
| --- | --- |
| 逻辑回归 | 31 项通过。包含遮挡、短点射、换局、席位、难度设置及掉线恢复。逻辑测试使用模拟时钟、地形和传输。 |
| 8 个 Windows 进程 | 同一台电脑通过 TCP 回环连接，自动输入。七个客户端和房主均记录胜者 12 杀 3 死，进入第二局，离开后机器人补位。 |
| 解压包复测 | 菜单输入、快速开战、连接失败返回大厅均通过。15 帧房主与客户端在缩短击杀目标的测试中连打三局。 |
| 测试范围 | 尚未用两台物理电脑验证局域网互通或外部网络延迟。只发布 Windows x64。 |

[UE 5.7 C++ 实验分支](https://github.com/mi123567da/Skybreak/tree/unreal/Unreal) 另含场地、角色、机器人、对局复制与打包脚本。该分支尚未在 UE 里编译和运行，两种引擎的版本无法互联。

![断空主菜单](docs/menu.png)
