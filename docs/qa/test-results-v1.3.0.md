# 桌面计时器 · 阶段二自动化测试基座实测报告（v1.3.0）

- 生成时间：2026-12-31（开工后约 22 分钟内完成全部基座编写与三分支实测）
- 分支：`feat/qa-harness`（本报告与测试脚本均在 QA 所有权目录内：`tests/**`（非 `backend`/`frontend` 子目录）、`docs/qa/**`、`docs/logs/qa-*.md`）
- 原始 JSON 结果：`docs/qa/test-results-v1.3.0.json`（由 `tests/run-tests.ps1 -JsonOut` 与 `tests/smoke-gui.ps1 -JsonOut` 直接输出汇总，未手工编造数字）
- 测试原则：**全部按 `docs/CONTRACT.md` 契约表与 `SPEC-qa.md` 断言**；测试过程非交互（不注入鼠标键盘、不点开始按钮、不发提醒音、不改系统时间），绝不写用户真实 `%AppData%\DesktopTimer\settings.ini` 和 QA 工作目录的 `桌面计时器.exe`。

## 1. 测试基座交付文件与使用方式

| 文件 | 作用 | 关键参数 / 退出码约定 |
| --- | --- | --- |
| `tests/LogicTests.cs` | 无界面核心契约测试（C# 5，无 LINQ 依赖也可编译、零外部库）：契约 4 状态 × 5 方法迁移矩阵、`StateChanged` 链与单次触发、`Finished` 每次到点只触发一次且重新 `Start` 后重新武装、`Finished` 回调内 `SetDuration`+`Start` 番茄钟重入安全、Running 重复 `Start` 幂等不重置、Paused 与 Running 下 `SetDuration` 忽略、真实 `Sleep(200)` 精度 ±150ms（直接 P/Invoke `GetTickCount64` 与引擎默认真实时钟双路）、引擎无内部 Timer/线程（不轮询不自行推进）、600 次固定种子随机操作不变量 fuzz；`SettingsStore` 回环（中文与含 `=` 值）/UTF-8 无 BOM/覆盖即时落盘/损坏与 256 轮随机字节容错/只读静默/换行与 `null` 值安全；`SingleInstance` 常量、无监听 `SignalExistingInstance` 不抛且不抢建事件、互斥首/次实例与跨线程排他、非首实例 `Dispose` 不释放首实例锁、命名 AutoReset `EventWaitHandle` 信号握手、释放后可重获与跨线程/重复 `Dispose` 安全。 | 仅用契约与基线共有 API 编译；`ClockOverride`/`GetBool`/`GetInt` 一律用反射探测（有则测，无则 INFO 跳过），基线/后端同一测试源码直接编译。 |
| `tests/run-tests.ps1` | 一键运行器：从 `TargetDir` **复制** `TimingCore.cs`、`SettingsStore.cs`、`SingleInstance.cs`、`ITimerEngine.cs` 到 `%TEMP%\dt-qa-runtests-*` 再连同 `LogicTests.cs` 用 `csc.exe`（`System.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`）编译为临时 exe 运行，最后强制删除临时目录。若 `TargetDir` 存在 `ThemePalette.cs`（前端分支）自动追加 `ThemePaletteChecks.cs` 编译运行。 | `-TargetDir <路径>`（默认当前 worktree 根目录），可选 `-SkipThemePalette`、`-JsonOut <路径>`。退出码 **0=全过**，**1=有编译错误或断言 FAIL 或参数/目录错误**。 |
| `tests/ThemePaletteChecks.cs` | 前端 `ThemePalette` 静态扩展检查：8 主题名齐全唯一、每个主题 SPEC 9 色板（`bg/fg/muted/accent/card/border/input/btn2/btn2fg`）非 `Color.Empty`、Fg/Bg WCAG 对比度 ≥4.0、圆点色与设计稿 8 色精确一致、dark 深底 / 其余浅色 pastel 浅底策略、7 个浅色主题不全部回退成 dark、`Apply(Form, string)` 在含 Label/Button/TextBox/Panel/CheckBox/NumericUpDown 的**未显示测试窗**上依次刷 8 主题不抛异常且背景生效（用完 `Dispose()`）。 | 由 `run-tests.ps1` 自动调用，也可单独用 `csc` 与 `ThemePalette.cs` 编译；退出码 0/1。 |
| `tests/smoke-gui.ps1` | GUI 非交互冒烟：预检按目标同名（`ProcessName -eq $exeStem`）拒绝启动并绝不杀已有进程（测 `桌面计时器.exe` 时 `$exeStem='桌面计时器'`，保护范围不变）；通过 `DESKTOPTIMER_SETTINGS_FILE` 把前端设置重定向到 `%TEMP%\dt-qa-smoke-*\settings.ini`（默认预写 `ui.closeToTray=false`、`ui.soundEnabled=false`）；启动记录 PID → 等 3s 查未提前崩溃 → 验证 `MainWindowHandle != 0` → 调 `CloseMainWindow()` 并等 `CloseTimeoutSeconds`（默认 5s）。超时未退出按检验裁决 **A–D 规则**判读（详见第 7 节）：**A**（默认参数超时句柄归零）记 **WARN**/0、**B**（默认参数超时句柄非零）判 **FAIL**/1、**C**（显式 `-ExpectCloseToTray` 超时未退出）记 **WARN**/0、**D**（Kill 失败/仍存活或 finally 残留/无法确认退出）一律判 **FAIL**/1。清理只通过持有的 `$proc` 句柄对象（`Refresh`/`HasExited`/`Kill`），不按裸 PID 调 `Get-Process -Id`/`Stop-Process`。收尾顺序固定：清理 → 最终一致性归一化（`errors` 非空或 `stillAliveAfterKill` 强制 `result=FAIL, exitCode=1`）→ 原子写 JSON（`.tmp-<hex>` + `Move-Item -Force`）→ 输出唯一 `SMOKE|RESULT|` 行 → `exit $report.exitCode`。 | `-ExePath <路径>`，可选 `-JsonOut`、`-StartupWaitSeconds 3`、`-CloseTimeoutSeconds 5`、`-ExpectCloseToTray`。退出码：**PASS=0、仅 WARN=0（无 errors）、FAIL=1（含一切 errors 非空场景）**。最终裁决以唯一 `SMOKE|RESULT|` 行、OS 退出码、JSON 三者一致为准（正常中间日志只打 `SMOKE|INFO|`）。 |
| `tests/smoke-gui-selftest.ps1` | Issue #13 退出码与防假绿非交互自测（`smoke-gui.ps1` 本身不加任何测试后门参数）：外层生成临时 wrapper mock `Get-Process`/`Start-Process`/`Stop-Process`/`Start-Sleep` 与脚本化假 `$proc` 对象，以真实独立 WinPS 5.1 `powershell.exe -File` 子进程调用原样脚本，wrapper 末尾 `exit [int]$LASTEXITCODE` 把内层 `exit` 真实值传给 OS 退出码；每项断言三层一致（OS ExitCode、唯一 `SMOKE|RESULT|`、JSON 字段与 errors/warnings 计数），并用自有无害 `Start-Sleep` 哨兵进程校验非目标进程零误伤；现场用 `csc.exe` 编译真实 WinForms 小窗体 `qa-gui-fixture.exe` 测真实进程预存保护不误杀与真实 GUI 正常路径 PASS；真实 `桌面计时器.exe` 仅在系统 0 个同名进程时机会性补测（`realTimerExeRan`/`realTimerExeSkipped` 如实记录），绝不强杀外部计时器。 | `-ExePath <路径>`、`-RealGuiRuns <N>`（默认 3）、`-RealGuiWaitSeconds`（保留兼容参数）、`-SkipRealGui`（仅跑 mock 部分，用于阴性对照）、`-JsonOut <路径>`。退出码：**0=全部断言通过，1=任一断言失败**。 |

## 2. 跨分支实测矩阵结果（全部实测，非推演）

测试前先 `git fetch origin`（1 次成功）。测试其他分支统一通过 `git worktree add --detach %TEMP%\dt-qa-* <远端ref>` 检出临时 detached worktree，在临时目录内编译与冒烟，测完逐个 `git worktree remove --force` 删除。全程未改动其他 worktree 任何文件、未改动 `ITimerEngine.cs`/`build.ps1`/契约文档。

| 被测目标 | 实测 commit | 核心逻辑 `run-tests.ps1` | 配色 `ThemePalette` | `build.ps1` 编译 | GUI 冒烟 `smoke-gui.ps1` | 临时 worktree / 进程 / 目录残留 |
| --- | --- | --- | --- | --- | --- | --- |
| QA worktree 本机基线核心（与 `c4568ec` 完全相同） | `c4568ec64bce245f1fa07041858764cfe6e15709`（工作区 `c231b94`） | **51/51 PASS，退出码 0**（不传 `-TargetDir` 默认参数实测通过） | 自动 INFO 跳过（无 `ThemePalette.cs`） | 不在 QA 本目录编译（保护预存 exe） | 由 `origin/main`（同核心代码）编译产物实测 PASS 覆盖 | 临时构建目录 100% 清理 |
| 基线里程碑 `origin/main`（含 BOM 修复版 `build.ps1`） | `4200b04f10485ef6057a16a975a7b9c4ae161b6c` | **51/51 PASS，退出码 0** | 自动 INFO 跳过 | **退出码 0**（用 `powershell.exe` 5.1 直接跑，BOM 修复生效） | **PASS（0）**：PID 30940，3s 后存活，句柄 `0x6712C0`，标题 `简单桌面计时器`，`CloseMainWindow()` 后 **159ms** 退出 | 已删除，0 残留进程，0 临时目录 |
| 后端 `origin/feat/timing-core` | `4c6581b31cb589682ae0561db7b37d685e504e56` | **79/79 PASS，退出码 0**（`ClockOverride` 假时钟探针通过后自动开启假时钟确定性状态矩阵 + 真实时钟状态矩阵 + 实时精度/重入/600 次 fuzz + SettingsStore 含 `GetInt`/`GetBool` 反射项 + SingleInstance，失败 0） | 自动 INFO 跳过（无 `ThemePalette.cs`） | **退出码 0**（该分支 `build.ps1` 尚未含 main 的 BOM 修复，故在临时目录用 `pwsh` 7 编译） | **PASS（0）**：PID 27728，句柄 `0x4711FC`，标题 `简单桌面计时器`（后端分支 UI 尚未合前端新 UI，符合预期），`CloseMainWindow()` 后 **162ms** 退出 | 已删除，0 残留进程，0 临时目录 |
| 前端 `origin/feat/ui-shell`（测试时远端最新，已包含 Issue #2 修复提交） | `c63271c2c73fc46e1201d341face43e4e2ed135a`（commit message：`修复介绍窗正文高度临界截断并支持宽度重排（Issue #2）`） | 核心逻辑 **51/51 PASS**（前端分支内核心三文件仍为参考实现 v1.0.2，状态契约全过） | **37/37 PASS**（8 主题色板、对比度 14.17:1~21:1、圆点色、浅底策略、`Apply` 递归刷新全部通过） | **退出码 0**（`a47eae6`/`c63271c` 的 `build.ps1` 无 BOM，临时目录用 `pwsh` 7 编译；或合 main 后即可 PS5.1 直接跑） | **默认 PASS（0）**：PID 21920，句柄 `0x28129C`，标题 `桌面计时器`，隔离 ini 下 `CloseMainWindow()` 后 **160ms** 退出，证明前端 `DESKTOPTIMER_SETTINGS_FILE` 隔离生效 | 已删除，0 残留进程，0 临时目录 |

### 额外专项验证（同一前端 commit `c63271c`）

- **验证 `smoke-gui.ps1` 的 WARN + Kill + 托盘逻辑说明分支**：传 `-ExpectCloseToTray`（隔离 ini 写 `ui.closeToTray=true`），前端「关闭到托盘」真实生效：PID 51432 在 `CloseMainWindow()` 后 5 秒内未退出，且 `MainWindowHandle` 变为 **`0x0`**（主窗隐藏驻留托盘，属设计预期），脚本按 SPEC 记 **WARN**、输出托盘逻辑说明、仅对本测试 PID 执行 `Kill()`、确认进程消失、清理临时 ini 目录并以 **退出码 0（result=WARN）** 结束。说明 `smoke-gui.ps1` 的 PASS 与 WARN 两条分支均已实测正确。

## 3. 基线（v1.0.2 参考实现）与契约/目标设计的差异说明（按 SPEC-qa §4 如实列出）

测试严格按 `CONTRACT.md` 断言，以下差异均**未通过放宽契约状态断言掩盖**，而是区分「公开状态迁移矩阵」与「时钟源/内部实现约束」客观记录：

1. **倒计时/番茄钟时钟源（基线差异）**：契约 §3 要求倒计时/番茄钟用单调时钟（`GetTickCount64()` 或 `Stopwatch`），后端 `TimingCore.cs` 用 `GetTickCount64()`（测试反射检查 `DateTime` 实例字段为空）；基线 v1.0.2 参考实现内部字段为 `DateTime _endAt`（墙钟 `DateTime.Now`）。在不改系统时间的真实 `Sleep` 测试下，两者 `Sleep(200)` 剩余减少量均为 ~201–205ms，均在 ±150ms 内通过，状态矩阵 51/51 全过。**系统时间拨快/拨慢 1–3 小时下的抗干扰验收**依赖 M1 合并后端后的人工步骤（已写入 `acceptance-checklist.md` 节点 M1-1），自动化测试遵守非交互边界不修改系统时间。
2. **`Paused` 状态下剩余 `<=0` 再 `Start` 的边缘回退（不可达分支）**：契约表写 Paused 下若剩余 `<=0` 则从头 Configured 起计。公开 API 无法把 `remaining<=0` 停在 `Paused`（一旦时间耗尽，`Pause` 内部也会调 `GetRemaining` 推进到 `Finished`），因此测试用「逾期未轮询直接 `Pause()` 不得复活为正剩余 Paused」覆盖了公开可达边缘行为；未用反射篡改私有字段硬造不可达状态。
3. **`SettingsStore` 基线实现细节（非契约状态矩阵项，后端 v1.1.0 已修复）**：
   - 基线 `Set(k, null)` 存空串、`Get` 在测试中的换行值经写盘重载后清洗为单行（基线内存 `_values` 中换行清洗发生在写盘阶段，重载后一致且不影响其它键），通用契约测试断言「换行/null 不破坏行结构、其它键完好」在基线和后端上**均通过**；后端 v1.1.0 在内存与磁盘同步清洗更彻底。
   - 基线 `SettingsStore.Get(key, ...)` 对 `key=null` 未判空会抛 `ArgumentNullException`（后端 v1.1.0 已加判空）；本套件通用测试不传 `null` key，只测空键行/垃圾文件容错（两者均通过）。
   - 基线在文件被其他句柄独占锁定导致写失败时会残留一个 `.tmp`（后端 v1.1.0 改为 Guid `.tmp` + `File.Replace` + `finally` 删除已修复）。本套件的只读测试断言「`Set` 不抛异常、磁盘原值不损坏」（两者均过），并在正常 `Save` 断言无 `.tmp`。
   - 多实例并发各持 `_values` 字典整表回写：基线与后端目前都是单实例内原子替换文件，**两个 `SettingsStore` 实例各自缓存旧表互相 `Set` 仍会整表覆盖丢对方未感知的键** → 已在阶段一报告建议前端全局单实例使用；前端 `a47eae6`/`c63271c` 使用单实例 `SettingsStore`，符合建议。
4. **`build.ps1` 编码注意（归主对话文件，QA 不改）**：`origin/main`（`4200b04`）已修好 UTF-8 BOM，`powershell.exe` 5.1 直接编译通过；后端 `4c6581b` 与前端 `c63271c` 尚未包含该 main 提交，它们分支上的 `build.ps1` 在 WinPS 5.1 下会报 `CS2021` 中文路径乱码，但在 `pwsh` 7 下编译均 0 错误（本次临时测试用 `pwsh` 跑它们分支的 `build.ps1`，**未改它们任何文件**）。前端/后端后续按 SPEC 合并 `origin/main` 后即可在 WinPS 5.1 直接用 `build.ps1`。

## 4. 给主对话的直接复现命令

在合并了 QA 分支与对应开发分支的仓库根目录（或在 QA worktree 中用 `-TargetDir` 指向被测目录）：

```powershell
# 1) 核心逻辑契约测试（+ 存在 ThemePalette.cs 时自动测 8 主题配色）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
# 指定后端或前端目录示例：
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\run-tests.ps1 -TargetDir C:\path\to\target

# 2) GUI 非交互冒烟（先确保任务管理器无正在运行的桌面计时器）
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\smoke-gui.ps1 -ExePath .\桌面计时器.exe
```

> 注意：前端分支在合并后端 `TimingCore`（`ClockOverride` 假时钟）之前，核心测试按真实时钟套件跑（约 51 项断言）；合并后端后会自动启用假时钟矩阵（约 79+ 项断言）并同时跑 `ThemePalette`（37 项断言），总断言数可达 110+。脚本同时兼容 `powershell.exe`（5.1）与 `pwsh`（7）。

## 5. 后续阶段衔接（按 SPEC-qa 纪律，本轮不提前做）

- 本轮仅交付可行性报告 + 测试基座（`tests/LogicTests.cs` 等）并创建 `[待检] feat/qa-harness 完工` Issue，**不自行创建 PR、不合并 `main`**。
- 主对话通知「初审 Issue 核验」时，在本对话用同模型检验 agent 逐条核验缺陷 Issue 并 `gh issue comment/close`；收到主对话 M1 合并通知后，在 `feat/qa-harness` 分支 `git fetch origin` + `git merge origin/main`（若语义冲突报主对话，不擅自删改契约），重跑测试基座，再更新日志并向主对话报告提 PR `test: 可行性报告与自动化测试基座 (v1.3.0)`。

---

## 6. 初审闭环与合并 origin/main (v1.2.0) 后复测（2027-01-01 01:05–01:15，M3）

> 说明：第 5 节「不自行创建 PR」是阶段二当轮指令下的约束；本节记录主对话初审（Issue #11）下达后按 SPEC-qa 第 4 节执行的完整闭环。本次分支推 PR 到 `main`，但**不自行合并 `main`**。

### 6.1 独立检验复核、M2-1 修正与原检验 agent 复验闭环

- **模型一致性**：独立检验 agent（`o_000HvFwZpVx`，由 QA 对话在本对话内创建）与 QA 主对话均沿用会话默认所选模型，未切换模型；两轮命令均由其本人直接执行，未再派生其他子 agent。
- **第一轮独立复核（初审 #11）**：在 `%TEMP%` 临时 detached worktree 对 `ebee5a3` 真实 `git merge --no-ff --no-edit 6e0938776be1483dd0457f11032fea75331c2a7b`（临时合并 commit `f916ef3f75560f059804dc9159e919e6d5aa2542`），零冲突；WinPS 5.1 实测 `build.ps1` exit 0（287,232 字节）、`LogicTests` 79/79、`ThemePalette` 37/37、GUI 冒烟 PASS（`MainWindowHandle=0x1E10A0`、标题 `'桌面计时器'`、158ms 内退出、WARN=0/ERROR=0）。复核评论：https://github.com/1352618/desktop-timer/issues/11#issuecomment-8260484757
- **开发 agent 修正**：仅修改 `docs/qa/acceptance-checklist.md` M2-1 分句为「窗口尺寸适中（默认客户区 ClientSize 660×580、窗口最小尺寸 MinimumSize 620×560；SPEC 的 640×560/600×520 为示例参考值）」，自测 `run-tests.ps1` 退出码 0（合并前基线核心 51/51 PASS，`TempCleanedUp=True`），修正 commit `a606a5bfcfecce29ed94099192e58b0137bb3412` 已 push 并经 GitHub API 核对远端一致。
- **原检验 agent 复验与关闭**：原检验 agent 核对远端 SHA、diff 范围（仅 1 文件 1 行，`1 insertion(+), 1 deletion(-)`）与文案逐字一致性（对照 `MainForm.Layout.cs:205-206` 的 `ClientSize=660×580`、`MinimumSize=620×560`），发表复验通过评论 https://github.com/1352618/desktop-timer/issues/11#issuecomment-8260546275 ，随后关闭 **Issue #11**（关闭评论 `issuecomment-8260550001`）与 **Issue #8**（附闭环证据评论）；QA 主对话独立核实两 Issue `state` 均为 `CLOSED`。临时 worktree 与临时目录均已清理。

### 6.2 `git merge origin/main` 后在 `powershell.exe`（5.1）下复测（QA 自有全套测试）

- 合并提交：`4052965a80661287877d13104f39a4f02c1dd008`（双父：`a606a5bfcfecce29ed94099192e58b0137bb3412` 与 `origin/main` `6e0938776be1483dd0457f11032fea75331c2a7b`；`ort` 策略无冲突）。合并后 `TimingCore.cs`、`MainForm.Layout.cs`、`Program.cs`、`ThemePalette.cs`、`build.ps1` 的 blob SHA 与 `origin/main` 完全一致。
- 运行方式：在 QA worktree 根目录用 `powershell.exe -NoProfile -ExecutionPolicy Bypass -Command`（实测版本 `5.1.26100.10248`）依次运行点路径调用：

| 项目 | 命令 | 退出码 | 关键结果 |
|---|---|---|---|
| 编译 | `.\build.ps1` | 0 | 编译成功，`桌面计时器.exe` 287,232 字节（SHA256 `6FB7D6B67A8BD4A6B567913A6C1D999B8211034A2344D438350B863DD31FC5BA`） |
| 核心逻辑 + 色板测试 | `.\tests\run-tests.ps1` | 0 | `LogicTests` 79/79 PASS、`ThemePalette` 37/37 PASS（合计 116/116），`OverallPass=True TempCleanedUp=True` |
| GUI 非交互冒烟 | `.\tests\smoke-gui.ps1 -ExePath .\桌面计时器.exe` | 0 | `result=PASS`，`MainWindowHandle=0x65124A`（十进制 6623818）非零、标题 `'桌面计时器'`，`CloseMainWindow()` 后 157ms 内退出（未强杀），WARN=0 ERROR=0，配置隔离与临时目录清理均为 True |

- 进程与环境核验：测试前 `preExistingPids=[]`，全部测试结束后系统 `桌面计时器` 进程数为 0；用户真实 `settings.ini` 未被测试写入。
- 文件所有权处理：编译重写的根目录 `桌面计时器.exe` 按 SPEC-qa §1 白名单原则用 `git checkout -- 桌面计时器.exe` 还原到合并提交中的版本（与 `origin/main` 一致，PR diff 中不含任何非白名单文件改动）。

### 6.3 合并提交上 A/B 自带自检交叉核验（临时 detached worktree）

在 `%TEMP%` 下以 `git worktree add --detach` 检出 `4052965a80661287877d13104f39a4f02c1dd008`，用 `powershell.exe` 执行 A/B 自带自检后立即清理：

- 后端 `tests/backend/run-backend-tests.ps1`：退出码 0，**35/35** 测试项、**386** 条断言通过，0 失败（`ALL BACKEND TESTS PASSED`）。
- 前端 `tests/frontend/run-frontend-checks.ps1`：退出码 0，**886** 条断言通过，0 失败（`ALL FRONTEND CHECKS PASSED`）；内置非交互 GUI 冒烟全部 PASS（单实例互斥激活、默认非交互关闭、关闭到托盘驻留、真实 `settings.ini` 未改动、临时 `.build` 清理、无残留计时器进程与置顶提醒窗）。
- 清理确认：临时 worktree 已 `git worktree remove --force` 并 `prune`，`Test-Path` 为 False；`git worktree list` 仅剩原有 main、backend、frontend、qa 四个项目 worktree。
## 7. Issue #13 smoke-gui.ps1 假绿缺陷拦截修复与独立复验闭环（2027-01-01 下午，M3 拦截修复）

> 背景：主对话 M3 审核 PR #12（创建时 head `e0f3dfdbaef0e4425da2d6b3e2cb703efb9f423e`）发现 `tests/smoke-gui.ps1` 在 `finally` 清理发现目标残留时向 `errors` 追加了「判 FAIL」文本，但未同步置 `$report.result='FAIL'`，随后归一化把 `exitCode` 写回 0，实测抓到 `PASS exitCode=0 ... ERROR数=1` 假绿（`OS ExitCode=0`）。主对话下达【M3 拦截修复指令】并开 Issue #13，要求 PR #12 **暂不合并但保持 OPEN**，由 QA 本对话按 SPEC-qa 闭环处理。

### 7.1 流程与闭环证据（模型一致、原检验 agent 两轮闭环）

- **模型一致性**：QA 主对话与本对话内创建的 Issue #13 独立检验 agent（`agent_id=o_000H9yoweFJ`，`thread_id=65326672029116162`，title `QA复核#13假绿缺陷`）均沿用会话默认所选模型，未指定/切换模型；两轮均由该检验 agent 本人直接执行，未派生下级 agent，且在其 GitHub 评论首行声明模型一致。
- **闭环链路**：原检验 agent 第一轮只读复核 #13 并评论裁决规则（**不关闭**）→ 开发修复脚本与自测、commit、push → 唤醒**同一原检验 agent `o_000H9yoweFJ`** 第二轮独立复验 → 复验 PASS 后它本人发表复验报告并执行 `gh issue close` 关闭 #13 → 主 QA 独立核验状态后更新本报告与 JSON、写三段式日志并 push → 报告最新 commit 哈希停下，**不合并 main、不合并 PR #12**。
- **修复 commit**：`5080dc2a3cea7bf8655b9817f9b0e8eba39614b5`（`fix: 修复 smoke-gui.ps1 清理残留假绿并补非交互退出码自测 (Issue #13)`，仅含 `tests/smoke-gui.ps1` 与新增 `tests/smoke-gui-selftest.ps1`，均 UTF-8 BOM；`docs/tasks/SPEC-qa.md` 零改动、无测试后门参数）。
- **Issue #13 状态**：`CLOSED`（主 QA 经 `gh issue view 13 --json state` 独立核实 `state=CLOSED`）。
  - 第一轮复核评论：`https://github.com/1352618/desktop-timer/issues/13#issuecomment-8261337657`
  - 第二轮原检验 agent 复验通过报告：`https://github.com/1352618/desktop-timer/issues/13#issuecomment-8273671437`
  - 关闭说明评论（`修复commit 5080dc2a3cea7bf8655b9817f9b0e8eba39614b5，复验证据：...`）：`https://github.com/1352618/desktop-timer/issues/13#issuecomment-8273672143`
- **其余 Issue / PR 边界**：Issue #6（`github.com:443` 间歇连接重置风险记录）保持 `OPEN`；#8、#11 保持 `CLOSED` 未改动。PR #12 保持 `OPEN`、`mergedAt` 为空，随 `feat/qa-harness` push 自动更新 `headRefOid`；本次闭环**从未执行 `gh pr merge` 或 push `main`**。

### 7.2 根因修复与 A–D 超时判读规则定稿（检验 agent 裁决）

旧版根因：`finally` 198–205 行查残留时只在 `if ($report.result -ne 'FAIL')` 内追加 `errors` 并 `Stop-Process`，未改 `result`；随后按 `result` 把 `exitCode` 归一化回 0；且 `-JsonOut` 在最终 `exitCode` 归一化之前写出，三方可能不一致。

修复后定稿规则（已写入 `tests/smoke-gui.ps1` 顶部与分支注释）：

| 场景 | 判读 | `errors` / `warnings` | OS 退出码与最终 `result` |
|---|---|---|---|
| **A**：未指定 `-ExpectCloseToTray`，超时后 `MainWindowHandle == 0`（隐藏/托盘驻留特征） | `WARN`（Kill 成功且已退出前提下） | 仅加 `warnings` 与托盘说明，不加 `errors`；若后续清理/存活核验追加 error 则升级 FAIL | Kill 成功、进程已退出、errors 空 → `WARN`/0；否则按 errors/D 判 FAIL/1 |
| **B**：未指定 `-ExpectCloseToTray`，超时且 `MainWindowHandle -ne 0`（窗口未关也未隐藏） | **`FAIL`**（隔离 ini 已置 `closeToTray=false`，疑似模态确认框阻塞/关闭失败/UI 卡死） | 加 `errors`（输出 `SMOKE|FAIL|`），仍尽力 Kill 清理 | `FAIL`/1 |
| **C**：显式指定 `-ExpectCloseToTray`（隔离 ini `ui.closeToTray=true`），超时未退出 | `WARN`（不冒充 PASS） | 加 `warnings` 与托盘/确认说明 | Kill 后退出且 errors 空 → `WARN`/0；若存在 error 一律升级 `FAIL`/1 |
| **D**：任何场景下 Kill 后目标仍存活（最终 `stillAliveAfterKill=true`）、Kill 异常无法确认终止、或 `finally` 仍确认目标残留/无法确认已退出 | **一律 `FAIL`** | 必须加 `errors` | `FAIL`/1 |

其他防假绿与安全性加固：
1. **最终一致性兜底**：幂等函数 `Update-SmokeFinalStatus` 在写 JSON 前与输出 `SMOKE|RESULT|` 前均执行——只要 `@($report.errors).Count -gt 0` 或 `stillAliveAfterKill` 为真，强制 `result='FAIL'`；`result -eq 'FAIL'` 则 `exitCode=1`，否则 `0`。
2. **顺序与原子 JSON**：所有清理完成 → 归一化 → `Write-SmokeJsonAtomic` 原子写 JSON（同目录隐藏 `.文件名.tmp-<8位hex>` + `Move-Item -Force`；写失败 catch 中追加 error、置 FAIL/1、再归一化并尽力重写 FAIL JSON）→ 输出**唯一** `SMOKE|RESULT|`（WARN>0 时附 `SMOKE|TRAY-NOTE|`）→ `exit $report.exitCode`。正常路径中间日志只打 `SMOKE|INFO|`，避免被误读为最终 PASS。
3. **句柄级清理与防 PID 复用误杀**：`finally` 只通过本次启动持有的 `$proc` 对象句柄做 `Refresh()`/`HasExited`/`Kill()`/`WaitForExit()`，不按数字 PID 调用 `Get-Process -Id` 或 `Stop-Process`；区分 `leftoverDetectedInFinally` 与最终 `stillAliveAfterKill` 并在 Kill 后二次核验；报告新增 `leftoverDetectedInFinally` 与 `verdictReason` 字段。
4. **临时目录与编码**：临时目录删除前严格校验完整路径前缀 `%TEMP%\dt-qa-smoke-`（OrdinalIgnoreCase），删除异常或目录仍存在均加 `errors` 判 FAIL/1；环境变量恢复失败记 warning；两个 `.ps1` 均保留 **UTF-8 BOM** 并通过 PS 5.1 `Parser.ParseFile` 0 错误校验。

### 7.3 开发侧自测与阴性对照实测（WinPS 5.1 `5.1.26100.10248`）

- **旧版阴性对照（自测灵敏度证明）**：取 `e0f3dfd` 旧 `smoke-gui.ps1` 与最终版 `smoke-gui-selftest.ps1` 放入 `%TEMP%` 临时目录，运行 `-SkipRealGui`：
  - 自测子进程 **OS 退出码 = 1**，`total=12 passed=9 failedChecks=3 tempCleaned=True OverallPass=False`。
  - 两个「主路径 PASS 后 `finally` 复活残留（可强杀 / Kill 无效）」用例均抓到旧版真实假绿原文：`OS退出码=0`、`JSON result=PASS, exitCode=0`、`SMOKE|RESULT|PASS exitCode=0 tempCleaned=True WARN数=0 ERROR数=1`。
  - 第 3 项差异为场景 B：旧版给 `WARN/0`（`ERROR数=0`），按新裁决应判 `FAIL/1`。
- **修复后全量自测**（`powershell.exe` 5.1 跑 `.\tests\smoke-gui-selftest.ps1 -ExePath .\桌面计时器.exe -RealGuiRuns 5`）：OS 退出码 **0**，`SELFTEST-SUMMARY|total=19 passed=19 failedChecks=0 tempCleaned=True OverallPass=True`（哨兵存活、临时目录清理 True、无 fixture/哨兵残留；跑后 `桌面计时器.exe` 用 `git checkout --` 还原）。

### 7.4 原检验 agent 第二轮独立复验实测（不复用开发探针，全部独立验证通过）

检验 agent 在只读 QA worktree 与 `%TEMP%\dt-qa-verify13-*`（测后已整体删除）独立执行，核验结论 **PASS**：

1. **开发自测独立复跑**：WinPS 5.1 `powershell.exe -File tests/smoke-gui-selftest.ps1 -ExePath <qa>\桌面计时器.exe -RealGuiRuns 5` → OS ExitCode **0**，`total=19 passed=19 failedChecks=0 tempCleaned=True OverallPass=True`、`sentinelSurvivedDuringRun=True`；12 个 mock/安全断言全过；真实运行 fixture 预存保护通过（`osExit=1 result=FAIL holderAlive=True pidMatched=True launched=False`）；真实 WinForms fixture 5/5 默认 PASS + 1 次 `-ExpectCloseToTray` PASS。
2. **旧版阴性对照独立复跑**（用 `git cat-file blob` 按原始字节导出并核对 `git hash-object`）：OS ExitCode **1**，`overallPass=False`、`passedCases=9`、`failedChecks=3`，两个假绿注入均抓到 `OS=0 / result=PASS / ERROR数=1`。
3. **检验 agent 自研独立故障注入探针（8 个用例，真实 WinPS 5.1 子进程三层一致全过）**：
   - 「PASS 后仅追加 error（非残留，`leftoverDetectedInFinally=false`）」→ `FAIL/1`、OS=1、唯一 `SMOKE|RESULT|FAIL exitCode=1 ... ERROR数=1`（证明纯 `errors` 归一化兜底生效）；
   - 「WARN 后追加 error」→ WARN 成功升级为 `FAIL/1`（`WARN数=1 ERROR数=1`）；
   - 「PASS 后 finally 残留复活」、场景 B、场景 D（Kill 无效、Kill 抛异常两种）全部 `FAIL/1`、OS=1、JSON `errors.Count>=1`；正常场景 A、场景 C WARN 均 `WARN/0`、OS=0、`errors=0`、有 `TRAY-NOTE`、无 PASS RESULT。
   - 运行审计：新版 8 个用例 **`getProcessByIdCalls=0`、`stopProcessCalls=0`**（旧版对照组审计到调用 `Get-Process -Id` 和 `Stop-Process -Id` 各 1 次）；同一自研探针打旧版复现 `OS=0`、`PASS/0`、`ERRORS=1`。
   - **JSON 写失败加固实测**：将 `-JsonOut` 指向不可写目标（已存在目录）使原子替换失败 → OS 退出码 **1**、`SMOKE|RESULT|FAIL exitCode=1 ... ERROR数=2`、`.tmp-*` 临时文件泄漏 **0**。
4. **真实 GUI 正常路径 PASS（WinPS 5.1、真实 Win32 窗口与真实进程）**：共 **9 次全部 PASS**（均 OS=0、唯一 `SMOKE|RESULT|PASS exitCode=0 tempCleaned=True WARN数=0 ERROR数=0`、JSON `PASS/0 errors=0`、`MainWindowHandle` 非零）：
   - 自测现场编译 fixture 默认正常路径 5 次 + `-ExpectCloseToTray` 1 次；
   - 检验 agent 自行用 `csc.exe` 另编译独立 `qa-independent-gui.exe` 直接调 `smoke-gui.ps1 -ExePath` 跑 3 次：PID 50028（句柄 `0x201436`、163ms 退出）、PID 13528（句柄 `0xF03E4`、156ms）、PID 21180（句柄 `0x4713D0`、161ms），3 次后测试进程残留 0。
5. **真实 `桌面计时器.exe` 在 PID 64900 在场下的预存保护实测**：WinPS 5.1 直接调 `smoke-gui.ps1` 对 QA `桌面计时器.exe` → OS=1、`FAIL/1`、`launched=false`、`preExistingPids=[64900]`、`errors.Count=1`；测后 PID 64900 仍存活、`StartTime=2027-01-01 12:49:59` 与 `MainWindowHandle=6033268` 均未变、`Responding=True`（证明 `$exeStem` 预检保护范围未缩小、零误伤）。

### 7.5 环境并行说明与遗留事项（不隐瞒、可追溯）

- **用户桌面 PID 64900 未受任何干扰**：PID 64900 是 `explorer.exe` 启动（2027-01-01 12:49:59）、路径在 frontend worktree、窗口可见的 `桌面计时器.exe`，持有固定互斥锁 `Local\DesktopTimer.SingleInstance.1352618`（`SingleInstance.cs:13`）。闭环全程未 Kill、未 CloseMainWindow、未以任何方式干扰它。检验 agent 专业裁决（复验报告 §5c）：Issue #13 第 3 条要求的是 PS 5.1 下 `smoke-gui.ps1` 正常路径 PASS 结果，未强制正常路径二进制文件名必须是 `桌面计时器.exe`；上述 9 次真实 WinForms GUI 正常路径测试全部走真实 `Start-Process`/`MainWindowHandle`/`CloseMainWindow()`/进程退出路径，且对真实 `桌面计时器.exe` 预检保护范围未变，故满足第 3 条并据此关闭 #13。
- **`run-tests.ps1` 中 3 个全局 Mutex 用例环境性失败**：开发侧与原检验 agent 各自独立实测均一致——`LogicTests total=78 passed=75 failed=3`，失败项仅 `Single.mutex.firstVsSecond`、`Single.dispose.nonFirstDoesNotReleaseFirst`、`Single.dispose.releaseAndReacquire`（因 PID 64900 持有全局单实例 Mutex 使测试进程首实例 `IsFirstInstance=False`）；`ThemePalette` **37/37** PASS，`tempCleanedUp=True`。**与本次仅改 `smoke-gui.ps1`/新增自测无关**，未修改 `SingleInstance.cs`/`LogicTests.cs`/`run-tests.ps1` 绕过。待用户关闭桌面计时器窗口（系统 0 个 `桌面计时器` 进程）后重跑 `tests/run-tests.ps1` 可复现 79/79 + 37/37 全绿，以及真实 `桌面计时器.exe` 正常路径冒烟 PASS。
