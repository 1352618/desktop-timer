# SPEC-frontend · 前端开发对话任务书（feat/ui-shell）

## 0. 身份与工作目录（最高优先级）
- 你是「桌面计时器」项目的**前端开发对话**。你的所有文件读写与编译只允许发生在：
  `C:\Users\HW\Desktop\桌面计时器-worktrees\frontend`
- 分支：`feat/ui-shell`（先 `git status` 确认分支）。
- 主仓库 `C:\Users\HW\Desktop\桌面计时器` 与其他 worktree **严禁写入**。后端/检验分支进展可用 `git fetch` 后 `git show origin/feat/...` 只读查看。
- **AI 模型一致性（用户明确要求）**：本对话及你在本对话内创建的所有子 agent 必须使用与本对话一致的 AI 模型（沿用会话默认模型设置）。
- 必读：`docs/CONTRACT.md`、本文件、`docs/design/README.md`，并用浏览器或读 HTML 源码熟悉定稿设计稿 `docs/design/桌面计时器-UI设计稿.html`。

## 1. 可修改文件（严格所有权）
- 可修改：`Program.cs`、`MainForm.Layout.cs`、`MainForm.Events.cs`、`NotificationForm.cs`
- 可新增（已在 build.ps1 预登记）：`ThemePalette.cs`、`UsageGuideForm.cs`
- 可新增其他自有文件：仅限 `tests/frontend/**`（自测脚本）、`docs/logs/frontend-YYYYMMDD-HHmm.md`（若新增其他 `.cs` 请只放在上述已预登记文件内，勿改 `build.ps1`）
- **禁止修改**：`ITimerEngine.cs`、`TimingCore.cs`、`SettingsStore.cs`、`SingleInstance.cs`、`build.ps1`、`README.md`、`docs/CONTRACT.md`、`docs/RELEASES.md`、`docs/design/*`、他人 `docs/logs/*`。
- 发现契约问题：用 `gh issue create` 提「[契约问题] ...」并在汇报里告知，不要自己改契约。

## 2. 视觉与交互唯一基准（用户已定稿，冻结）
设计稿：`docs/design/桌面计时器-UI设计稿.html`（视觉风格学自 stopwatch-online.com，但有两处用户定制：①长介绍收进左上角卡片导航；②6 个彩色主题为浅色 pastel）。**不得自行改设计；偏离定稿必须先提 Issue 经用户确认。**

### 2.1 页面布局与配色（WinForms 落地要求）
1. 主窗默认深色（纯黑 `#000` 底，白字），窗口尺寸适中（如 640×560 起，最小 600×520），无边框/系统边框保留方便拖动关闭（保留标准窗框 + TopMost 开关）。
2. 顶栏（左上→右上）：
   - 左上角「使用介绍」卡片（自绘圆角 Panel 或平铺无边框 Button）：图标（可用字符/简单几何图形）+ 粗体「使用介绍」+ 小字副标题「整体介绍 · 使用说明 · 功能导航」，深色卡片 `#111` + 边框 `#2E2E2E`（浅色主题为 `#FFF` 底 `#E5E5E5` 边）。点击打开 `UsageGuideForm`。
   - 右上角 8 个主题圆点按钮（16×16~18×18 像素自绘圆形 Button，点击切换主题）：
     `dark`（深黑圆 #000000 带白边）、`light`（浅灰白圆 #F6F6F6）、`red`（浅红 #FCA5A5）、`cyan`（浅青 #67E8F9）、`blue`（浅蓝 #93C5FD）、`purple`（浅紫 #C4B5FD）、`green`（浅绿 #86EFAC）、`slate`（浅灰蓝 #CBD5E1）。当前选中圆点加高亮描边。
3. 模块切换：胶囊/平铺标签「正计时 / 倒计时 / 番茄钟 / 定时提醒」，激活项反色（深底白块黑字或绿强调），继续用 `TabControl`（可自绘外观）或顶部四个按钮切换四个面板均可——若保留 TabControl 则 `SelectedIndex` 与标签高亮同步。
4. 各模块工具区（居中）：
   - **超大时间显示**：Consolas Bold 40~48pt 等宽数字；正计时格式 `HH:mm:ss.f`（如 00:00:00.0）；倒计时 `HH:mm:ss`；番茄钟 `mm:ss`（分钟>99 时自然显示三位数）；状态行在其下方。
   - **正计时**：状态文字（未开始/计时中/已暂停）；按钮「计圈」「开始/暂停/继续」（主绿按钮 `#22A04A` 白字）「重置」；计圈记录卡片（`HH:mm:ss.f` 本圈与总用时，≥2 圈时最快一圈绿字 `#22A04A`、最慢一圈红字 `#E5484D`）。
   - **倒计时**：快捷预设胶囊按钮「1 分钟」「5 分钟」「10 分钟」「25 分钟」「45 分钟」（点击填入并立即刷新大数字，运行/暂停中禁用）；时(0–99)、分(0–59)、秒(0–59) 输入框（空闲时改值立即刷新大数字显示）。空闲改值联动逻辑必须修好（不再只有点重置才变）。
   - **番茄钟**：专注分钟(1–180，默认25)、休息分钟(1–60，默认5)、轮数(1–20，默认4)；状态文字「专注中 · 第 x/y 轮」「休息中 · 已完成 x/y 轮」「已完成全部 y 轮，辛苦了！」。
   - **定时提醒**：提醒时间（HH:mm，默认当前+1分钟或上次保存值）、提醒内容输入、每天重复 CheckBox、「启动定时」「取消定时」按钮；状态显示「下次提醒：yyyy-MM-dd HH:mm」+ 剩余时间倒计时，保持原有「早于当前自动排明天」逻辑（用 `DateTime.Now` 墙上时钟）。
   - **通用设置控件**（放主窗底部一行或标题旁，整洁不拥挤）：「窗口置顶」CheckBox、「关闭到托盘」CheckBox、「声音提醒」CheckBox（默认开）。
5. `ThemePalette.cs`：定义 8 套配色（`bg / fg / muted / accent / card / border / input / btn2 / btn2fg`），色值**直接抄设计稿 `<style>` 里 `body[data-theme=...]` 变量**（圆点颜色抄 JS 里 `themes` 数组）。浅色主题下时间字、标题用深色 `#1C2530` 等 `fg` 值，保证对比清晰。提供 `Apply(Form form, string themeName)` 递归或显式刷新主窗所有控件配色。主题切换即时生效并写 `SettingsStore.Set(SettingKeys.Theme, themeName)`。
6. `UsageGuideForm.cs`（使用介绍导航窗体）：
   - 无模态或模态均可（建议非模态单例，重复点击介绍卡片时激活已有窗口不叠窗），白底 `#FFF`、圆角卡片感排版（Panel 白底细边）。
   - 顶部标题「使用介绍」+ 关闭按钮。
   - 四个功能导航按钮卡：「正计时」「倒计时」「番茄钟」「定时提醒」各带一句简介（文案照设计稿 `feat-card`）；点击后：关闭或隐藏导航窗 → 主窗切换到对应模块 → 对应标签高亮闪烁提示（如边框闪两次或颜色强调 1.2 秒，不弹窗打断）。
   - 四个主题快捷按钮：「整体介绍」「使用方法」「键盘快捷键」「常见问题」→ 点击滚动/选中定位到下方对应区块（可用四个 `GroupBox`/Panel + 垂直滚动 Panel 的 AutoScroll 定位）。
   - 四个白色内容卡区块文案：直接使用设计稿中 `help-intro / help-usage / help-keys / help-faq` 的中文文案（标题、要点、步骤、快捷键表 `空格/L/R/F/Esc`、4 条 FAQ 完整保留，把设计稿里针对网页「标签页」的表述适配为桌面「窗口/托盘」表述——设计稿已是桌面表述，照抄即可）。
7. 键盘快捷键：空格=当前模块开始/暂停/继续（输入框聚焦时不抢按键）；`L`=正计时计圈；`R`=重置当前模块（触发同一确认规则）；`F`=切换全屏（Maximized + FormBorderStyle.None，再按或 Esc 恢复）；`Esc`=关闭使用介绍窗或退出全屏。

### 2.2 状态机、防误操作、强提醒、托盘
1. 倒计时与番茄钟**接入 `ITimerEngine`（`new TimingCore()`）**：开发期间 v1.0.1 的 `TimingCore` 是参考实现，行为满足契约即可独立开发。订阅 `Finished` 事件（已在 UI 线程同步触发，直接更新 UI + 调强提醒）。UI 100ms `Timer` 中调 `GetRemaining()` 刷新显示（注意正计时才用 Stopwatch；避免把 `GetRemaining` 和 `Remaining` 混用造成重复触发）。
2. 四态按钮/输入矩阵（严格执行）：
   - Idle（未开始）：「开始」可用、「暂停/继续」禁用、「重置」禁用（倒计时 Idle 时重置可禁用或仅恢复默认显示，统一禁用最清晰——但需保留改值即刷新）、输入框可用。
   - Running：「开始」按钮文字变「暂停」（或独立暂停键按状态启停，总之同一时刻只暴露有效动作）、输入框禁用、快捷预设禁用。
   - Paused：「继续」可用、「重置」可用、**输入框保持禁用**（关键：修复暂停改值不生效 bug）、状态文字显示「已暂停」。
   - Finished：「开始/重新开始」可用、「暂停」禁用、输入框可用、剩余显示 00:00:00。
   - 正计时同样按 Idle/Running/Paused 禁用/启用「计圈、开始/暂停、重置」。
3. 运行中（Running 或 Paused 有剩余时间）点「重置」或关主窗：弹 `MessageBox.Show` 确认（YesNo，默认 No），取消则原样继续；确认才清零/关闭。关闭到托盘开启时：点右上角 X 最小化到托盘不退出（若当前有运行计时，同样遵循此逻辑，不重复弹窗骚扰，状态在托盘提示里可见）。
4. `NotificationForm.cs`（强提醒，单例不堆叠）：
   - 全程序最多一个提醒窗；新提醒来时更新标题与正文并置顶显示，不新建叠加窗口。
   - 循环提示音：用 `System.Media.SoundPlayer` 播放系统 WAV（`%SystemRoot%\Media\notify.wav` 或 `SystemSounds.Asterisk` 循环触发计时器 1.2s 一次），最长 60 秒自动停止；设置 `soundEnabled=false` 时不发声。
   - 「停止提醒」按钮（或「知道了」按钮文案「停止提醒」）立即静音并关闭提醒窗。
   - `FlashWindowEx`（user32.dll P/Invoke，`FLASHWINFO` 结构体）闪烁主窗任务栏图标直至用户激活主窗。
   - 番茄钟挂机跑多轮只存在一个提醒窗（无模态 `Show()` 单例，不用阻塞的 `MessageBox`）。
5. 托盘与标题：
   - `NotifyIcon` 使用程序图标（`Icon.ExtractAssociatedIcon(Application.ExecutablePath)` 或 `this.Icon`），双击还原主窗，右键菜单：「显示主窗口」「退出」（退出真正关闭程序并释放 NotifyIcon 与单实例）。
   - 活动计时（倒计时/番茄钟运行或暂停中、定时提醒已设）时窗口 `Text` 显示如 `04:59 · 倒计时 — 桌面计时器`（每秒更新）；无活动计时恢复「桌面计时器」。
   - 「窗口置顶」CheckBox 控制 `TopMost`。
6. 单实例接入（重要解耦约定）：`SingleInstance` 类归后端所有，v1.0.1 参考版已提供常量 `SingleInstance.MutexName`、`SingleInstance.ActivationEventName` 和静态方法 `SingleInstance.SignalExistingInstance()`。前端 `Program.cs` 接入时**不要依赖后端新增的任何实例事件成员**，统一用 `EventWaitHandle` 名称互通：
   - 用 `new SingleInstance()` 判断 `IsFirstInstance`；非第一实例调用 `SingleInstance.SignalExistingInstance()` 后 `return`。
   - 第一实例自行创建 `using (EventWaitHandle activation = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.ActivationEventName))` 并起一个后台 `Thread`（`IsBackground = true`）循环 `activation.WaitOne()`，收到信号后 `form.BeginInvoke(...)` 还原主窗（`Show()`、`WindowState=Normal`、`Activate()`），主窗关闭退出时停止循环。
   - 这样与后端 `SignalExistingInstance()` 天然互通，且后端对 `SingleInstance.cs` 的任何实现修改都不会让前端编译失败。

### 2.3 设置记忆（调用 `SettingsStore`）
启动时 `new SettingsStore()` 读取 `SettingKeys` 下各键（契约已定义键名与默认值）：主题、倒计时时分秒、番茄钟三参数、闹钟时间/内容/每天重复、置顶、关闭到托盘、声音开关。变更时 `Set` 保存。读取数值做范围 Clamp（坏值回默认），绝不抛异常。

## 3. 自测与验收准备（非交互，不弹窗卡死）
1. `.\build.ps1` 编译通过（编译前确认没有正在运行的计时器占用 exe）。
2. 逻辑可测试部分抽成可测方法（如配色表、状态按钮启停判定、时间格式化）放在 `MainForm` 的 `internal static` 方法中，在 `tests/frontend/run-frontend-checks.ps1` 用 `csc /target:exe` 或直接引用核心文件做断言；GUI 冒烟若启动 exe，必须 3–5 秒内自动 `CloseMainWindow()` 关闭且确认进程退出，**不得触发持续响铃或残留置顶弹窗**。
3. 对照设计稿逐项自查（写进 `docs/logs/frontend-YYYYMMDD-HHmm.md` 的「完成情况清单」）：左上角卡片、导航四项跳转高亮、四主题文案齐全、8 主题切换与浅色对比、四态按钮/输入锁定、空闲改值联动、快捷预设、计圈最快绿/最慢红、托盘右键菜单、任务栏标题、单实例、确认弹窗（逻辑代码审查确认）。

## 4. 完工交付步骤（缺一不可）
1. 编译通过 + 自测 PASS + 无残留计时器进程。
2. 三段式工作日志 `docs/logs/frontend-YYYYMMDD-HHmm.md`（①遇到的报错 ②遇到的问题 ③解决方法与遗留风险；附自查清单）。
3. `git status` 核对所有权（无越权改动、无 `.lnk`），按具体文件 `git add`，`git commit -m "前端：定稿UI+状态机防误操作+强提醒+托盘置顶+使用介绍导航+8主题"`。
4. `git push -u origin feat/ui-shell`。
5. `gh issue create --title "[待检] feat/ui-shell 完工" --body "分支：feat/ui-shell`n提交哈希：<完整哈希>`n自测结果：<结果>`n工作日志：<路径>`n设计稿符合度说明与遗留风险：<如实写>"`
6. 回复报告「前端完工，Issue #N，commit <哈希>」后结束本轮，**不自行合并 main**。

## 5. 收到「初审 Issue 核验」指令后的职责
1. 在**本对话**创建属于本对话的独立检验 agent（模型与本对话一致），对工作目录 `C:\Users\HW\Desktop\桌面计时器-worktrees\frontend` 当前分支逐条独立复现 Issue，用 `gh issue comment <编号> --body ...` 给出成立/不成立与证据。
2. 成立的 Issue 由你（开发 agent）修复 + 跑自测 + commit + push，检验 agent 复验，通过后 `gh issue close <编号> --comment "修复commit <哈希>，复验证据：..."`。误报须检验 agent 写明复现证据再关。
3. 全部 Issue 关闭后：若 main 已有新提交（如 M1 后端已合并），先执行 `git fetch origin` + `git merge origin/main` 在自己分支解决冲突（语义冲突报主对话转用户拍板，不擅自二选一删功能），编译 + 自测通过并 push。
4. 更新日志后执行 `gh pr create --base main --head feat/ui-shell --title "feat: 定稿UI与强提醒托盘 (v1.2.0)" --body "关联Issue与测试证据..."`，报告 PR 编号并停止，等待主对话审核。
