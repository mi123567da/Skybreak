# Skybreak Changelog

## 0.8.0 (2026-12-29, Windows x64)

- 按住 Tab 或按 M 查看本局命中率、爆头率、最高连杀和总伤害。战绩板与结算共用统计口径，房主在结算前计入决胜命中。
- 联机时房主给每个玩家单独同步个人统计。每份快照增加 20 字节，所有席位仍复用同一份房间数据。
- 每次扣扳机都有编号。按住连射时按顺序确认每一发，松开、切枪或重生后，迟到的回包不会误用新枪的反馈。命中与弹着点仍由房主裁定。
- 联机协议升至 v3，房主和客机请一起更新。保留原有角色和独立美术候选，未替换场景模型。
- 修正自动对局的目标被本机设置覆盖的问题。Windows 成品已通过五张地图、本机双人、八人及连续换局验证。171 项主逻辑、16 项 AI、28 项移动与手感、6 组压力测试通过，.NET 与 Mono 各通过 11 项 TCP 测试。
- 中继站 1080p、7 个机器人、限 144 帧，15 秒回放平均 143.9 FPS，1% 低帧 120.6 FPS。1.4 秒回包延迟使用逻辑模拟。未验证跨设备、真实广域网和长时间运行。

## 0.7.2 (2026-12-29, local review)

- 客机按顺序匹配本地预测和开火确认，避免迟到的确认重复触发枪声、枪模和准星扩张。保留每颗弹丸的实际弹着点，房主的伤害与弹道规则不变。
- 大地图与小地图共享开火暴露条件，客机也能看到 1.5 秒的开火标记。新生命清空标记，蹲起和跳跃会更新视线判断。
- Tab 临时查看，M 固定或关闭，Esc 先关闭固定地图。战绩板增加助攻，补齐地图与结算文字。移动时复用底图与战绩网格。
- Windows 本地构建从 VERSION 读取版本，保留 0.7.1 和模型候选。本地自动验证通过，尚未对外发布。
- 165 项主逻辑、16 项 AI、28 项移动与手感、战斗记录、.NET 和 Mono 各 11 项 TCP 测试全部通过。成品五张地图和本机 2 人、8 人联机测试通过。
- 中继站 1080p、7 个机器人、限 144 帧的 15 秒回放平均 143.8 FPS，1% 低帧 116.8 FPS。未做跨设备、广域网或长时间测试。现有消息没有逐发编号，预测按顺序在 600 毫秒内匹配，超时确认仍可能重复反馈。

## 0.7.1 (2026-12-27, local review)

- Replaced surface rim glow with a purely visual visible-depth outer silhouette; default warm visual palette uses red. Existing accessibility and faction selection remain unchanged.
- Unity neutral gallery visitor render check: front and angled views show zero deep-interior red pixels; original glow had 1407 and 1785 respectively. Windows build succeeded.
- No live gameplay visual acceptance, original gameplay map replacement or frame-rate validation has been performed. 0.7.0 gallery models and all high/low variants retained.


## 0.7.0 (2026-12-27, local review)

- Imported independent gallery art-review library: 19 model groups, 17 new optimized low-poly candidates, all baseline/detail variants retained.
- Added a local offline comparison and selection catalog; no default replacement chosen.
- Unity player bundle version set to 0.7.0; release artifacts carry version.
- Existing gameplay scenes and character-outline implementation were not modified or accepted in this iteration.
- This is a local review release, not a published GitHub release.
