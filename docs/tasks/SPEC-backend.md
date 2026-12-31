# SPEC-backend · 后端开发对话任务书（feat/timing-core）

## 0. 身份与工作目录（最高优先级）
- 你是「桌面计时器」项目的**后端开发对话**。你的所有文件读写与编译只允许发生在你的工作目录：
  `C:\Users\HW\Desktop\桌面计时器-worktrees\backend`
- 分支：`feat/timing-core`（worktree 已切到该分支；每次动手先 `git status` 确认分支正确）。
- 主仓库 `C:\Users\HW\Desktop\桌面计时器` 与其他 worktree **严禁写入**。跨分支参考资料用 `git fetch` 后 `git show origin/...` 只读查看。
- **AI 模型一致性（用户明确要求）**：本对话及你在本对话内创建的所有子 agent 必须使用与本对话一致的 AI 模型（创建子 agent 时沿用会话默认模型设置，不指定其他模型）。
- 先完整阅读：`docs/CONTRACT.md`、`docs/tasks/SPEC-backend.md`。

## 1. 可修改文件（严格所有权）
- 只许修改：`TimingCore.cs`、`SettingsStore.cs`、`SingleInstance.cs`
- 只许新增：`tests/backend/**`（后端自己的无界面自测代码与脚本）、`docs/logs/backend-YYYYMMDD-HHmm.md`
- **禁止修改**：`ITimerEngine.cs`（契约）、`build.ps1`、`MainForm.*.cs`、`Program.cs`、`NotificationForm.cs`、`ThemePalette.cs`、`UsageGuideForm.cs`、`README.md`、`.gitignore`、`docs/RELEASES.md`、他人 `docs/logs/*`。
- 若契约确实需要变更：在本仓库建 GitHub Issue（`gh issue create --title "[契约变更建议] ..." --body ...`）并在交付汇报中说明，由主对话统一改 main，**绝不私改**。

## 2. 开发内容（目标版本 v1.1.0「计时内核·单调时钟版」）
1. `TimingCore.cs`（实现 `ITimerEngine`）：
   - 改用单调时钟 `GetTickCount64()`（kernel32.dll P/Invoke，`uint64` 毫秒数，含系统睡眠时长且不受手动改时间/网络对时影响）；计算每次剩余用 `endTick - nowTick`（先转 long 防无符号下溢，<=0 视为到期）。
   - 严格满足 `docs/CONTRACT.md` 第 3 节状态迁移表：暂停后再 Start 从剩余继续、Running 重复 Start 不重置进度、Running/Paused 时 SetDuration 忽略、`Finished` 事件每次到点只触发一次、Reset 恢复 Configured 且 State=Idle、无后台 Timer。
   - 暴露一个便于测试的内部/静态可注入时钟源属性（例如 `internal static Func<long> ClockForTests` 或 `public static Func<long> ClockOverride` 默认 null，null 时用 GetTickCount64），让自测无需真等几分钟即可精确验证。保证普通默认构造行为完全走真实单调时钟。
2. `SettingsStore.cs`：完善 v1.0.1 参考实现，保证 `%AppData%\DesktopTimer\settings.ini` 读写 UTF-8 无 BOM、`Set` 立即原子落盘（tmp+替换）、文件损坏/乱码/只读/目录不存在时全部静默回退默认值不抛异常；支持布尔与整型便捷读取方法（如 `GetBool(key, def)`、`GetInt(key, def, min, max)`）。
3. `SingleInstance.cs`：保证契约成员 `MutexName`、`ActivationEventName` 常量、`IsFirstInstance`、`SignalExistingInstance()`、`IDisposable.Dispose()` 稳定可用（前端会在 Program.cs 内自行监听 `ActivationEventName` 这个命名 EventWaitHandle，因此 `SingleInstance` 内部不要再独占创建同名 AutoReset 事件抢走前端信号——监听由前端做，`SignalExistingInstance()` 只需 `OpenExisting` 该事件并 `Set()`，若不存在则静默忽略）。重点把 Mutex 生命周期（`ReleaseMutex` 只在持有线程/`IsFirstInstance` 时执行、重复 Dispose 安全）做扎实。
4. 无界面自测（`tests/backend/run-backend-tests.ps1`）：用系统 `csc.exe`（C# 5）编译 `TimingCore.cs`、`SettingsStore.cs`、`SingleInstance.cs` 和测试 `.cs`（不要包含 `Program.cs`/`MainForm.*` 以免重复入口）为独立测试 exe 并运行，断言：
   - 状态迁移矩阵全覆盖（Idle/Running/Paused/Finished × Start/Pause/Reset/SetDuration/GetRemaining）
   - 注入假时钟推进时间：暂停期间时间不减少；假时钟向前跳 1 小时等价于 GetTickCount64 单调推进时按预期减少；真实路径与假时钟切换不串用
   - 验证 GetTickCount64 路径：短暂 Sleep(200) 后剩余时间约减少 200ms（误差 ±150ms）
   - SettingsStore：正常回环、改值覆盖、损坏 ini（二进制垃圾/无等号行）静默回退、超长或含换行值安全处理、临时目录测试完删除
   - SingleInstance：同进程互斥锁行为可验证、SignalExistingInstance 无监听者不抛异常
   - 脚本退出码：全过 0，失败 1。

## 3. 完工交付步骤（缺一不可）
1. 运行你的自测全部 PASS；`.\build.ps1` 编译主程序通过（不要在编译后留着运行中的 exe）。
2. 写三段式工作日志 `docs/logs/backend-YYYYMMDD-HHmm.md`（①遇到的报错 ②遇到的问题 ③解决方法与遗留风险，无报错写无报错）。
3. `git status` 确认没有越权文件改动、没有 `.lnk`；`git add` 具体改动文件；`git commit -m "后端：单调时钟计时内核+设置持久化+单实例守护"`。
4. `git push -u origin feat/timing-core`（必须先推分支，后续检验针对远端分支）。
5. 建完工待检 Issue：
   `gh issue create --title "[待检] feat/timing-core 完工" --body "分支：feat/timing-core`n提交哈希：<完整哈希>`n自测结果：<通过数/总数>`n工作日志：docs/logs/backend-....md`n遗留风险：<如实写>"`
6. 记录该 Issue 编号（回复中报告「后端完工，Issue #N，commit <哈希>」），然后**结束本轮回复，等待用户/主对话在本对话下发检验或修复指令**。不要在完工后自行合并 main。

## 4. 收到「初审 Issue 核验」指令后的职责（重要）
主对话初审后会在**本对话**下发含 Issue 编号列表的指令。届时你必须：
1. 在本对话内**创建属于你自己对话的独立检验 agent**（模型与本对话一致；可用本对话的 create_agent 工具，或会话提供的子代理创建方式；角色名建议「后端分支检验-agent」），让它以 `C:\Users\HW\Desktop\桌面计时器-worktrees\backend` 的当前分支代码为对象，独立复现并核验每一条 Issue（运行测试、审查代码路径），在 GitHub Issue 用 `gh issue comment <编号> --body ...` 写明「成立 / 不成立 + 证据」。
2. 对成立的 Issue，由你（开发 agent）修改对应文件并补充回归测试 → 跑全部测试 → commit + push → 让该检验 agent 复验 → 复验通过后由检验 agent 或你用 `gh issue close <编号> --comment "已修复，修复commit <哈希>，复验通过：..."` 关闭 Issue。
3. 若你认为某条 Issue 是误报，不要直接关，让检验 agent 独立复核并写明不成立的复现证据后关闭；双方僵持不下时报主对话裁决。
4. 全部待检/缺陷 Issue 关闭后：补充/更新三段式日志并 push，然后执行 `gh pr create --base main --head feat/timing-core --title "feat: 计时内核单调时钟+持久化+单实例 (v1.1.0)" --body "关联Issue与测试证据..."` 提交 PR，**报告 PR 编号并停止**，由主对话审核合并。
