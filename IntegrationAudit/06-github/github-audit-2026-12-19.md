# Skybreak GitHub 远程审计

审计时间为 `2026-12-19 18:22:14 UTC`。审计对象为 `E:\Agent output\Projects\Skybreak`，远程为 `origin`，地址为 `https://github.com/mi123567da/Skybreak.git`。本报告只记录读取结果和恢复命令，没有强推、删除分支或上传凭据。

## 结论

- GitHub 远程当前有两个分支，`main` 和 `unreal`。
- `main` 已与本地 `origin/main` 对齐，最新提交为 `b5e39175d74cf330b6fdd97f80b77fa4d7cd9022`，提交时间为 `2026-12-19T18:06:55Z`。该提交已在 GitHub 上可见，仓库 `pushed_at` 为 `2026-12-19T18:07:08Z`。
- 精确名称为 `NightBatch` 的远程分支不存在。远程也没有任何 `nightbatch-*` 分支。
- 本地有 21 个 `nightbatch-*` 分支。它们都没有上游，分支引用没有被 GitHub 备份。它们的当前提交都已经包含在远程 `main` 历史中，因此提交对象和代码历史已有 GitHub 备份。
- 本地工作树没有检测到已跟踪文件修改。`NightBatch/01-models` 有 1 个未跟踪文件和 10 个被忽略文件，`NightBatch/07-aim-ui` 有 113 个未跟踪文件和 3 个被忽略文件，`NightBatch/03-weapons` 有 1 个被忽略文件。这些工作树成果尚未进入 Git 历史，也没有 GitHub 备份证据。
- GitHub `main` 和 `unreal` 均未启用分支保护。规则集查询为空。精确 `NightBatch` 查询返回分支不存在。

## 远程分支与提交时间

| 远程分支 | 提交 | 提交时间 UTC | 本地对应 | 备份判定 | 保护状态 |
|---|---|---|---|---|---|
| `main` | `b5e39175d74cf330b6fdd97f80b77fa4d7cd9022` | `2026-12-19T18:06:55Z` | `main`，同 SHA | 已备份 | 未保护 |
| `unreal` | `ddcd84c5411a0a5c89bed0ac2746bbc571615ec5` | `2026-12-19T11:29:59Z` | `unreal`，同 SHA | 已备份 | 未保护 |
| `NightBatch` | 无 | 无 | 无精确同名本地分支 | 无远程分支 | 分支不存在 |

GitHub 分支列表接口只返回 `main` 和 `unreal`。`git ls-remote --heads origin` 也只返回 `refs/heads/main` 与 `refs/heads/unreal`。

## NightBatch 本地分支逐项结果

`remote_ref` 一栏为远程同名分支是否存在。所有本地 NightBatch 分支都为“否”。`untracked` 和 `ignored` 统计来自对应 worktree 的 `git status --porcelain=v1 --ignored --untracked-files=all`。

| Worktree | 本地分支 | 当前提交 | 提交时间 UTC | 上游 | 远程同名分支 | 未跟踪 | 被忽略 | 备注 |
|---|---|---|---|---|---|---:|---:|---|
| 01-models | `nightbatch-01-models` | `f0d45563` | 2026-12-19T17:03:26Z | 无 | 否 | 1 | 10 | 未跟踪 `NightBatchArtifacts/baseline/prefab-summary.txt`，被忽略生成 stage prefab |
| 02-gameplay | `nightbatch-gameplay` | `f0d45563` | 2026-12-19T17:03:26Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 03-network | `nightbatch-03-network` | `f0d45563` | 2026-12-19T17:03:26Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 03-weapons | `nightbatch-weapons` | `f0d45563` | 2026-12-19T17:03:26Z | 无 | 否 | 0 | 1 | 被忽略 Tests/.check baseline project |
| 04-characters | `nightbatch-04-characters` | `f0d45563` | 2026-12-19T17:03:26Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 05-weapon-skins | `nightbatch-05-weapon-skins` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 06-vfx | `nightbatch-vfx` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 07-aim-ui | `nightbatch-07-aim-ui` | `f0d45563` | 2026-12-19T17:03:26Z | 无 | 否 | 113 | 3 | 未跟踪 RuntimeBaseline 文件，被忽略 executable 和 log |
| 08-audio | `nightbatch-08-audio` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 09-performance | `nightbatch-09-performance` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 10-accessibility | `nightbatch-10-accessibility` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 11-release-qa | `nightbatch-release-qa` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 12-ui-hud | `nightbatch-12-ui-hud` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 13-match-modes | `nightbatch-13-match-modes` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 14-ai-bots | `nightbatch-14-ai-bots` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 15-replay-spectator | `nightbatch-15-replay-spectator` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 16-assets-loading | `nightbatch-16-assets-loading` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 17-localization-tutorial | `nightbatch-17-localization-tutorial` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 18-weather-lighting | `nightbatch-18-weather-lighting` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 19-build-ci | `nightbatch-19-build-ci` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |
| 20-security-integrity | `nightbatch-20-security-integrity` | `b5e39175` | 2026-12-19T18:06:55Z | 无 | 否 | 0 | 0 | 无 worktree 变化 |

## 未推送提交判断

- 对每个本地分支执行了本地提交图与远程跟踪引用的差集检查。所有分支的未备份提交数均为 0。
- `main` 的上游为 `origin/main`，状态为对齐。
- `unreal` 的上游为 `origin/unreal`，状态为对齐。
- 21 个 `nightbatch-*` 分支没有配置上游。它们没有可从远程分支名直接定位的分支引用，但当前提交分别为 `f0d45563fe659aa895a4b9f0574488d9aeb8b8b9` 或 `b5e39175d74cf330b6fdd97f80b77fa4d7cd9022`，两者均已在远程 `main` 历史中。
- 本次没有观察到推送失败，因为没有对 NightBatch 分支发起实际推送。未跟踪和被忽略文件属于工作树内容，提交图比较不会覆盖它们。

## 本地成果备份边界

已确认备份的内容包括 `main` 和 `unreal` 的提交，以及 NightBatch 分支指向的两个提交对象。以下内容没有备份证据。

- `NightBatch/01-models/NightBatchArtifacts/baseline/prefab-summary.txt`
- `NightBatch/01-models/Game/Assets/Resources/Stages/` 下的被忽略 Stage prefab 文件
- `NightBatch/03-weapons/Tests/.check/baseline-e1242fb7cf6046e8ad08a64fb46a0599/Baseline.csproj`
- `NightBatch/07-aim-ui/RuntimeBaseline/` 下的 113 个未跟踪文件
- `NightBatch/07-aim-ui/RuntimeBaseline/Skybreak.exe`、`UnityCrashHandler64.exe` 和 `baseline-run.log`
- 主工作树中被忽略的 `Artifacts`、`Builds`、`Game`、`Local`、`NightBatch`、`Tools/Baking` 和 `Unreal` 生成内容。主工作树审计共看到 29,713 条被忽略状态记录

这些路径受 `.gitignore` 中 `/NightBatch/` 规则影响。是否把生成物纳入 GitHub 需要项目维护者决定文件筛选和存储方式。

## 恢复命令

以下命令均为普通推送命令，未使用强推。执行前应先审阅工作树中的未跟踪和被忽略文件。

### 恢复某个本地 NightBatch 分支到 GitHub

```powershell
Set-Location 'E:\Agent output\Projects\Skybreak'
git push --set-upstream origin <local-branch>
```

例如恢复 `nightbatch-01-models` 的分支引用。

```powershell
git push --set-upstream origin nightbatch-01-models
```

这个命令只推送提交和分支引用。它不会上传未跟踪或被忽略文件。

### 恢复精确名称为 NightBatch 的远程分支

当前没有本地 `NightBatch` 分支。若项目确认需要这个名称，可从已备份提交创建再推送。

```powershell
Set-Location 'E:\Agent output\Projects\Skybreak'
git switch -c NightBatch origin/main
git push --set-upstream origin NightBatch
```

### 备份工作树成果后再推送

先只选择项目确认需要的文件，避免把 Unity 缓存、运行时和大型构建物加入历史。

```powershell
Set-Location 'E:\Agent output\Projects\Skybreak\NightBatch\01-models'
git status --ignored --short
git add -f -- 'NightBatchArtifacts/baseline/prefab-summary.txt'
git commit -m 'backup: preserve nightbatch 01 models evidence'
git push --set-upstream origin nightbatch-01-models
```

`07-aim-ui` 的 `RuntimeBaseline` 含大量运行时文件。当前报告只记录其未备份状态，没有自动强制加入或上传。

## 阻塞原因

| 项目 | 阻塞原因 | 可继续的动作 |
|---|---|---|
| `nightbatch-*` 分支引用 | GitHub 没有同名远程分支，本地也没有上游配置 | 审阅后执行 `git push --set-upstream origin <local-branch>` |
| `NightBatch` 精确分支 | 本地和远程都没有该分支名 | 确认命名后从 `origin/main` 创建并推送 |
| `01-models` 和 `07-aim-ui` 工作树成果 | 文件未跟踪或被忽略，Git 提交图无法备份 | 逐文件审阅，选择性 `git add -f` 或采用项目认可的制品存储 |
| 分支保护 | GitHub API 返回未保护，规则集为空 | 如需保护，应由仓库管理员配置规则 |
| 推送失败 | 本次没有对 NightBatch 分支执行实际推送，因此没有可归因的失败回执 | 需要备份分支时执行普通推送并保留命令输出 |

## 审计证据与限制

本报告基于以下新鲜证据生成。

- `git status --short --branch`
- `git for-each-ref` 对本地和远程跟踪引用的读取
- `git ls-remote --heads origin`
- `git worktree list --porcelain`
- 每个 worktree 的 `git status --porcelain=v1 --ignored --untracked-files=all`
- GitHub API 的仓库、分支、提交、保护和规则集查询

仓库是私有仓库。审计只记录公开的仓库地址、分支名、提交哈希和文件状态，没有读取、写入或输出凭据。