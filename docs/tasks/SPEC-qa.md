# SPEC-qa · 可行性检验对话任务书（feat/qa-harness）

## 0. 身份与工作目录（最高优先级）
- 你是「桌面计时器」项目的**可行性检验与测试基座对话**。所有文件读写与编译只允许发生在：
  `C:\Users\HW\Desktop\桌面计时器-worktrees\qa`
- 分支：`feat/qa-harness`（先 `git status` 确认）。
- 主仓库与其他 worktree **严禁写入**。检验后端/前端分支时，一律通过 `git fetch origin` + `git worktree add --detach <临时目录> origin/feat/xxx` 在**临时 detached worktree**里测试（放在 `%TEMP%\dt-qa-*` 下），测完 `git worktree remove --force <临时目录>` 清理干净，绝不把测试 worktree 留在项目目录污染，也不 checkout 改动自己的 `feat/qa-harness` 工作分支。
- **AI 模型一致性（用户明确要求）**：本对话及你在本对话内创建的所有子 agent 必须使用与本对话一致的 AI 模型（沿用会话默认模型设置）。
- 必读：`docs/CONTRACT.md`、`docs/tasks/SPEC-backend.md`、`docs/tasks/SPEC-frontend.md`（只读参考它们的公开契约，不要改它们）。

## 1. 可修改文件（严格所有权）
- 只许写：`tests/**`（除 `tests/backend/`、`tests/frontend/` 这两个各自所有者的子目录外，你的主测试放在 `tests/LogicTests.cs`、`tests/run-tests.ps1`、`tests/smoke-gui.ps1`）、`docs/qa/**`（可行性报告、验收清单、测试结果 JSON/MD）、`docs/logs/qa-YYYYMMDD-HHmm.md`
- **禁止修改**：所有根目录 `.cs` 源码、`build.ps1`、`.gitignore`、`README.md`、`docs/CONTRACT.md`、`docs/RELEASES.md`、`docs/tasks/*`、`docs/design/*`、他人日志。

## 2. 第一阶段：可行性验证（最高优先级，开工后 40 分钟内出报告并先推送）
验证项（全部非交互、有实测证据，不允许只写「应该可以」）：
1. C# 5 / .NET 4.0 csc 多文件编译能力验证（检查哪些语法不可用并给出黑名单，写入报告供前后端避雷）。
2. `NotifyIcon`、圆点自绘按钮、`Graphics.SmoothingMode` 圆角绘制、`FlashWindowEx` P/Invoke（user32.dll，`FLASHWINFO` 结构体布局）在当前机器编译并实例化的可行性（不弹窗驻留，测完即 Dispose）。
3. 单调时钟选择：`GetTickCount64()` vs `Stopwatch.GetTimestamp()` 精度、分辨率实测对比，并解释系统睡眠场景下哪个更符合倒计时直觉（结论：推荐 GetTickCount64）。
4. `SettingsStore` 临时目录 ini 读写回环与损坏容错测试。
5. Git worktree 隔离流程演练：证明在独立临时 detached worktree 检出远端分支编译不影响主仓库与 `feat/qa-harness` 工作区；检查 `csc.exe` 路径可用性；检查 `gh` CLI 可用（`gh auth status`）。
6. 循环提醒音非交互安全方案：`SoundPlayer` 自定义循环定时器 vs `SystemSounds` 最大时长限制的实现建议。

交付：写 `docs/qa/feasibility-report.md`（每项：结论【可行/有风险/不可行】+ 实测方法 + 证据输出摘要 + 给 A/B 的建议）。commit 到 `feat/qa-harness` 并 `git push -u origin feat/qa-harness`，让 A/B 与主对话能通过 `git fetch && git show origin/feat/qa-harness:docs/qa/feasibility-report.md` 读到。若发现阻断性问题立即 `gh issue create --title "[阻断/风险] ..." --body ...`。

## 3. 第二阶段：无界面逻辑测试集与验收脚本（长期维护至 M3 合并）
1. `tests/LogicTests.cs` + `tests/run-tests.ps1`：
   - 参数 `-TargetDir <路径>`（默认当前 worktree 根目录），只编译 `TimingCore.cs`、`SettingsStore.cs`、`SingleInstance.cs` 三个核心文件 + `ITimerEngine.cs` + 测试入口，输出临时 exe 到 `%TEMP%`，运行并收集断言结果，输出清晰 PASS/FAIL 明细并以退出码 0/1 表示结果，最后清理临时 exe。
   - 覆盖契约全部状态迁移矩阵、`Finished` 只触发一次、重复 Start 不重置、暂停 SetDuration 忽略、GetTickCount64 真实 Sleep 精度（±150ms）、SettingsStore 回环/覆盖/损坏容错、SingleInstance 信号安全。
   - 支持后续扩展对前端静态逻辑（如 ThemePalette 色值非空且 8 主题齐全）的检查脚本。
2. `tests/smoke-gui.ps1`：
   - 参数 `-ExePath <路径>`。启动 GUI 进程记录 PID，等待 3 秒确认未崩溃退出，验证主窗口句柄存在（`MainWindowHandle -ne 0`），然后调用 `CloseMainWindow()` 并在 5 秒内确认进程退出（未退出则 `Kill()` 并在报告记 WARN——因为可能有托盘驻留，此时应检查托盘逻辑说明）。全程不注入鼠标键盘，不点「开始」以免触发长响铃。
3. `docs/qa/acceptance-checklist.md`：给主对话和用户勾选用的 GUI 总验收清单，按 M1（后端相关：改系统时间测试指引、持久化重启还原、单实例双击）、M2（前端：设计稿 3.3 全部 UI 项、四态矩阵、强提醒单例与停止、托盘、快捷预设）、M3（测试全绿）分组，每项给具体步骤与预期结果，控制在每节点 1–3 分钟可点完。

## 4. 完工交付与后续配合（M3 合并）
1. 阶段一完成后先推送 `docs/qa/feasibility-report.md`（不必等全部测试写完）；阶段二全部测试脚本在 v1.0.1 参考实现上跑通（基线 `TimingCore` 若暂停改值等行为按参考实现语义核对契约表，若发现参考实现与契约差异，在报告中列出，测试按 `CONTRACT.md` 契约表断言并注明基线预期差异）。
2. 完工时：三段式日志 `docs/logs/qa-YYYYMMDD-HHmm.md` + `git push origin feat/qa-harness` + `gh issue create --title "[待检] feat/qa-harness 完工" --body "分支、commit哈希、测试结果摘要、可行性报告路径、遗留风险"`，回复「检验基座完工，Issue #N，commit <哈希>」后结束本轮，不自行合并 main。
3. 后续支持（收到主对话深链指令时执行）：
   - 在 M1（后端合并）之后，主对话可能通知你更新测试集以适配后端最终实现，或对前端分支做只读 detached 检验——按指令在临时 detached worktree 执行 `tests/run-tests.ps1 -TargetDir ...` 与 `tests/smoke-gui.ps1`，结果写成报告 push 到 `feat/qa-harness` 并在指定 Issue 评论。
   - 收到「初审 Issue 核验」指令时，同 A/B 规则：在本对话自建模型一致的检验 agent 核验 Issue → 修复复验关闭 → 提交 `gh pr create --base main --head feat/qa-harness --title "test: 可行性报告与自动化测试基座 (v1.3.0)" ...` 并报告 PR 编号停止。
