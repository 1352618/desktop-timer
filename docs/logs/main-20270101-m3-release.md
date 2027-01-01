# 主对话（主 Agent）M1–M3 监督合并与发布工作日志（2027-01-01）

## ① 遇到的报错
1. GitHub 推送间歇报错 `Recv failure: Connection was reset` / `Failed to connect to github.com:443`（DNS 将 `github.com` 解析到不可达 IP，而 `api.github.com` 与 `gh` 正常）。
2. 调用 `gh api --input -` 用 PowerShell 管道传 JSON 时遇到 `Problems parsing JSON (HTTP 400)`：PowerShell 5.1 管道编码改变了 JSON 字节流。
3. M2 前端分支合入含 M1 的 `main` 时，`桌面计时器.exe` 二进制编译产物冲突（源码 `.cs` 无冲突）。
4. M3 首轮审核 PR #12 时发现 `tests/smoke-gui.ps1` 出现 `WARN`，深入连跑复现 `SMOKE|RESULT|PASS exitCode=0 ... ERROR数=1`（脚本自身假绿缺陷）。

## ② 遇到的问题
1. 本机 `github.com` 存在间歇性 DNS 污染/连接重置，标准 `git push` 不稳定，但不能违反「tag 永不移动、main 永不 force-push」铁律。
2. M3 首轮拦截 QA 脚本假绿后，QA 在自己对话内完成了「原检验 agent 复核 #13 → 开发修复（`5080dc2`）→ 原检验 agent 复验 PASS 关闭」的完整闭环；后续验证还发现 QA 脚本超时不退类判读规则需区分「托盘正常驻留（句柄归零）」与「窗口未关（句柄非零）」。
3. 用户桌面有本人正在使用的计时器窗口（如 PID 64900）占单实例 Mutex，测试前必须尊重用户进程、绝不强杀。

## ③ 解决方法与遗留风险
- **解决（网络同步）**：编写并通过官方 Git Data API 无损同步脚本（`tools\Sync-BranchViaGhApi.ps1`、`Sync-TagViaGhApi.ps1`、`GhApiJsonHelper.ps1`），全部使用临时 UTF-8 文件传 JSON、blob 直接从 `git cat-file` 对象库字节流读取、每个 tree/commit/tag 对象在更新 ref 前强校验远端 SHA 与本地逐字节一致，ref 更新一律 `force=false` 快进或新建 tag ref（绝不覆盖已有 tag）。
- **解决（二进制冲突）**：M2 前端合并 main 时仅编译产物 exe 冲突，从合并后的 `.cs` 源码用 `build.ps1` 重编译解决。
- **解决（测试假绿）**：M3 首轮不合并，建 Issue #13 附证据交回 QA 本对话修复并自建检验 agent 复验关闭；复审确认 `5080dc2` 后仅 3 文档变更，防假绿自测 `smoke-gui-selftest.ps1` 20/20 全过，正常冒烟 5 连跑全 PASS 且 WARN=0/ERROR=0。
- **已发布节点**：`v1.1.0`（commit `3651b21`，PR #10）、`v1.2.0`（commit `6e09387`，PR #7）均已合入 main、附注 tag、Release 附 exe；M3 `v1.3.0`（PR #12，Issue #8/#11/#13 已关闭）随本日志发布。
- **遗留风险**：GitHub `github.com` 直连仍存在间歇性 DNS 污染（Issue #6 留档跟踪网络风险）；M4 最终版（`v1.4.0`）尚未发布，必须等待用户在真实桌面完成提示音听感、确认框默认「否」、系统改时间抗干扰（测完恢复自动对时）与界面目视验收后，再经用户明确同意合入/发布，不代判人工验收。