# 引擎与前后端契约（CONTRACT.md · 仅主对话可修改）

版本：v1.0.1 建立。任何契约变更由主对话在 main 修改并推送，开发分支通过 `git merge main` 获取，不得私改 `ITimerEngine.cs`。

## 1. 编译环境硬约束

- 编译器：Windows 自带 `csc.exe`（.NET Framework 4.0，**C# 5 语法上限**）。
- **禁止**使用 C# 6+ 语法：`$""` 插值字符串、`nameof()`、`?.`/`??=`（注意 `??` 可用，`?.` 不可用）、自动属性只写 `{ get; }` 无初始化器、表达式体成员 `=>`（C# 5 不允许属性表达式体）、`async/await` 之外的元组解构等。稳妥写法：显式 `get; private set;` 后备字段、`string.Format`、`delegate { }` 或命名方法。
- 零第三方 NuGet 依赖；仅引用 `System.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`。
- 主程序编译：`powershell -ExecutionPolicy Bypass -File .\build.ps1`（在项目根目录执行，编译前确保本 worktree 的 `桌面计时器.exe` 没有在运行）。

## 2. 文件所有权矩阵（防冲突铁律）

| 文件 | 所有者 | 谁能改 |
| --- | --- | --- |
| `ITimerEngine.cs`、`build.ps1`、`docs/CONTRACT.md`、`docs/RELEASES.md`、`docs/tasks/*` | 主对话（main） | 只有主对话 |
| `TimingCore.cs`、`SettingsStore.cs`、`SingleInstance.cs` | 后端 A | 只有 `feat/timing-core` |
| `Program.cs`、`MainForm.Layout.cs`、`MainForm.Events.cs`、`NotificationForm.cs` | 前端 B | 只有 `feat/ui-shell` |
| 新增 `ThemePalette.cs`、`UsageGuideForm.cs`（已在 `build.ps1` 白名单预登记，存在即编译） | 前端 B | 只有 `feat/ui-shell`（后端禁止创建同名文件） |
| `tests/**`、`docs/qa/**` | 可行性检验 C | 只有 `feat/qa-harness` |
| `docs/logs/backend-*.md` / `frontend-*.md` / `qa-*.md` | 各自写各自前缀的日志文件 | 不得改他人日志文件 |
| `README.md`、`.gitignore` | 主对话 | 各分支不改（如需更新记入 SPEC 交付说明，由主对话在合并时统一更新，避免 M1/M2 冲突） |
| `桌面计时器.exe` | 各分支各自编译产物 | 仅在自己分支提交编译通过的 exe（`build.ps1` 输出到各自 worktree 根目录） |

注意：主仓库根目录未跟踪文件 `桌面计时器.lnk` 是用户快捷方式，**任何分支、任何人不得 `git add` 它**；请按具体文件路径 `git add` 或使用排除 `.lnk` 的方式，提交前 `git status` 核对。

## 3. ITimerEngine 语义与状态迁移表

`TimerState`：`Idle`（未开始） / `Running`（运行中） / `Paused`（已暂停） / `Finished`（已结束）。

| 当前状态 | Start() | Pause() | Reset() | SetDuration(d) | GetRemaining() |
| --- | --- | --- | --- | --- | --- |
| Idle | 以 Configured 起计→Running（Configured<=0 返回 false 保持 Idle） | 无操作 | 保持 Idle | 允许（d<0 视为 0）→Idle | Configured（或当前值） |
| Running | 幂等返回 true，**不重置进度** | 冻结剩余→Paused | 停止→Idle，Remaining=Configured | **忽略**，返回原状 | 实时剩余；<=0 时置 0→Finished，并**仅触发一次** `Finished` 事件 |
| Paused | 从暂停剩余继续→Running（若剩余<=0 则从头 Configured 起计；仍<=0 返回 false） | 无操作 | 停止→Idle | **忽略** | 当前冻结剩余 |
| Finished | 从 Configured 重新起计→Running | 无操作 | →Idle | 允许→Idle | 0 |

**线程与刷新规则（前后端必须共同遵守）：**
1. `ITimerEngine` 实现内部**不创建 Timer、不启后台线程**；所有计算与状态推进都发生在 `Start/Pause/Reset/SetDuration/GetRemaining` 调用内。
2. UI 主窗保持 100ms 的 `System.Windows.Forms.Timer`，在 `Tick` 中对活动引擎调用 `GetRemaining()` 刷新显示。这样状态推进、`StateChanged`、`Finished` 回调全部在 **UI 线程同步发生**，前端订阅者无需 `Invoke`。
3. `StateChanged` 在每次状态真正改变时触发一次；`Finished` 每次到达终点只触发一次（重置或重新 Start 后重新武装）。
4. 正计时（Stopwatch）不占用 `ITimerEngine`，由前端用 `System.Diagnostics.Stopwatch` 维护，四态映射：`Stopwatch.Elapsed==0 && !IsRunning` → Idle；`IsRunning` → Running；`Elapsed>0 && !IsRunning` → Paused。暂停时禁止叠加多个计时源。

**时钟语义：**
- 倒计时、番茄钟引擎（`TimingCore`）：后端必须改为**单调时钟**（`GetTickCount64()` 或 `Stopwatch.GetTimestamp()`；优先 `GetTickCount64`，天然包含睡眠时长且不受系统改时间影响，同时与 .NET 4.0 兼容良好）。系统对时/手动改系统时间不得改变剩余时间。
- 定时提醒（闹钟 `alarm.*`）：使用墙上时钟 `DateTime.Now`，到点逻辑由前端按 `DateTime.Now >= alarmTarget` 判断（v1.0.1 行为已有），保持「每天 HH:mm 提醒」语义。

## 4. 番茄钟前端映射约定

前端在 UI 层管理 `phase ∈ {work, rest, done}` 与 `completedRounds`，每进入一个阶段用当前 `TimingCore` 实例：`SetDuration(阶段时长)` → `Start()`；在 `Finished` 事件里推进到下一阶段（休息或下一轮专注）或 `done` 并停止。`Reset()` 将阶段、轮数清零并按输入框专注分钟重新 `SetDuration`。暂停时调用 `Pause()` 且禁用三个参数输入框。

## 5. 单实例接入约定（前端 v1.2.0 接入，解耦）

`SingleInstance` 契约保证提供：`new SingleInstance()`（`IsFirstInstance`）、常量 `SingleInstance.MutexName`、常量 `SingleInstance.ActivationEventName`、静态方法 `SignalExistingInstance()`、`IDisposable.Dispose()`。

前端 `Program.cs` 只依赖上述成员，并自行在 `Program.cs` 内用 `EventWaitHandle(SingleInstance.ActivationEventName)` 起后台线程监听激活信号（收到信号后 `form.BeginInvoke` 还原+激活主窗，退出时停止线程并 `Dispose`）。后端 `SignalExistingInstance()` 负责向该命名事件发送信号。双方通过命名 EventWaitHandle 解耦，互不依赖对方新增的类成员，杜绝跨分支编译断裂。

## 6. 测试与交付通用要求（三个开发对话全部遵守）

1. **只在自己的 worktree 目录内读写代码与编译**，严禁改主仓库 `C:\Users\HW\Desktop\桌面计时器` 或其他 worktree 的文件（可用 `git fetch` 只读查看其他分支内容，如 `git show origin/feat/qa-harness:docs/qa/feasibility-report.md`）。
2. 所有测试必须**非交互**：测试控制台程序跑完自行退出；启动 GUI exe 冒烟时记录 PID、用 `CloseMainWindow()` 或 `Close()` 主动关闭并在测试结束时确保无残留 `桌面计时器` 进程，禁止让弹窗挡住无人值守流程（循环提醒音测试须测试自动停止逻辑或立即通过代码路径关闭，不得让蜂鸣持续响）。
3. 不修改 `Program.Main` 的默认无参入口；需要无界面自测时在 `tests/` 下用独立 `csc /target:exe` 脚本编译核心 `.cs` + 测试 `Main`（`tests/run-tests.ps1` 由 C 建立，A/B 也可在自己日志或临时目录验证，正式自测统一走 `tests/`）。
4. **三段式工作日志**：完工必须写 `docs/logs/{backend|frontend|qa}-YYYYMMDD-HHmm.md`，含三段「①遇到的报错 → ②遇到的问题 → ③解决方法与遗留风险」（无报错也需明确写「无报错」）。
5. **模型一致性（用户明确要求）**：本对话内创建的子 agent（含后续检验 agent）必须与主对话使用**一致的 AI 模型**；创建任务书中明确该约束，不擅自切换模型。
6. **分支纪律**：所有工作 commit 到指定 `feat/*` 分支并 `git push -u origin <branch>`；**绝不直接 push main、绝不合并其他 feat 分支进自己分支（除主对话通知 merge main 外）**；遇到冲突需要拍板的语义分歧，建 Issue 并写明两种方案，由主对话转用户拍板。
7. **GitHub 操作工具**：本机已安装并登录 `gh` CLI（账号 1352618，有 `repo` 权限）。在 PowerShell 中用 `gh issue create --title ... --body ...`、`gh issue comment <编号> --body ...`、`gh issue close <编号>`、`gh pr create --base main --head <分支> --title ... --body ...`。若某命令失败，把完整报错写进工作日志并在交付汇报中说明，由主对话代建。
