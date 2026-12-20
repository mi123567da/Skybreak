# 断空 · NightBatch 05 · Weapon Skins

隔离资产批次，仅包含枪械外观图集候选和验证资料。主工程 Game、正式包、桌面入口与射击逻辑未修改。

- 基线图集：00-base-rollback/GunFinish.png
- 基线 SHA-256：d1651352af0c45a807e6ddbca18ef1ccb7108367c089332ef3eff5d0432293a1
- 隔离批次基线提交：b5e39175d74cf330b6fdd97f80b77fa4d7cd9022
- 目标资源引用：Game/Assets/Skybreak/Resources/GunFinish.png
- 复用导入设置：候选随附原 GunFinish.png.meta，含 2048、BC7、MipMap、Trilinear、Clamp、Aniso 1
- 候选应用方式：将候选包内 Game/Assets/Skybreak/Resources/GunFinish.png 替换到隔离工作副本，保留项目中的 .meta

候选名称和验收结论以 验收报告.md 为准。候选是图集替换方案，未接入主线菜单或武器逻辑。
