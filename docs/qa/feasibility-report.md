# 桌面计时器 · 可行性检验报告（第一阶段 · SPEC-qa）

- **分支**：`feat/qa-harness`（本 worktree 基线 HEAD `c4568ec64bce245f1fa07041858764cfe6e15709`，v1.0.2 契约基线）
- **完成实测时间**：2026-12-31 20:47（开工 20:36，约 11 分钟完成全部实测，早于 40 分钟时限）
- **检验环境**：Windows NT 10.0.26300.0（x64），系统 ANSI 代码页 **ACP=936（GBK）**；`csc.exe`（.NET Framework `v4.0.30319` 目录自带 Roslyn，默认 C# 5）；Windows PowerShell 5.1.26100.10248（`powershell.exe`）与 PowerShell 7.6.4（`pwsh`）并存；机器装有 .NET 4.8 原地升级版（注意：其 `mscorlib` 程序集版本号仍是 `4.0.0.0`，但包含 4.5–4.8 新增 BCL 类型）。
- **复现脚本**：`tests/phase1/run-feasibility.ps1` + `tests/phase1/FeasProbe.cs`（均已用 UTF-8 with BOM 保存，在 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File` 下实测退出码 `0`）
  - 完整结构化实测数据：`docs/qa/feasibility-results.json`（`overallAllAssertionsPass = true`，语法矩阵 23 项意外结果 0，探针运行退出码 0）。
  - 运行方式（在任意 checkout 了 `feat/qa-harness` 的目录执行）：`powershell -NoProfile -ExecutionPolicy Bypass -File tests\phase1\run-feasibility.ps1 -DrillRef origin/feat/ui-shell`
- **非交互与安全承诺**：全部测试非交互；未弹出可见主窗、未注入鼠标键盘、未修改系统时间、未外放可听提示音（`SoundPlayer` 验证全部使用内存合成静音 PCM WAV）；临时 worktree 仅放在 `%TEMP%\dt-qa-*` 且测完已 `git worktree remove --force` 清理干净；未修改主仓库、其他 worktree、`build.ps1`、根目录 `.cs` 或契约文件；未提交本 worktree 预存的 `桌面计时器.exe` 未暂存改动。

---

## 总览结论

| # | 验证项 | 结论 | 关键发现 / 一句话风险 |
| --- | --- | --- | --- |
| 1 | C# 5 / .NET 4.0 `csc` 多文件编译 | **可行** | 默认编译器锁定 C# 5，C# 6/7/8 语法实测全部拒绝；但 `csc.rsp` 会隐式引用 `Microsoft.CSharp.dll`/`System.Core.dll` 等，`dynamic` 与 `async/await` 有“假兼容”陷阱，必须按黑名单禁用。 |
| 2 | `NotifyIcon` / 圆点自绘 / `SmoothingMode` 圆角 / `FlashWindowEx` 实例化 | **可行** | 4 项全部在本机编译并实例化成功、立即释放无残留；`FlashWindowEx` 与 `ShowWindow` 返回值均不是“操作成功布尔值”（MSDN 语义陷阱已实测确认）。 |
| 3 | 单调时钟 `GetTickCount64()` vs `Stopwatch.GetTimestamp()` | **可行（推荐 `GetTickCount64`）** | 分辨率 ~15.6ms 足够倒计时；`GetTickCount64` 计入睡眠时长、不受改系统时间影响，最符合倒计时直觉；`Stopwatch`(QPC) 在 S3 睡眠时通常暂停计时。 |
| 4 | `SettingsStore` 临时目录读写回环与损坏容错 | **可行** | 回环/覆盖/损坏/只读/锁文件均不抛异常、UTF-8 无 BOM；发现 BOM 头误判编码、多实例整表回写互相覆盖、`.tmp` 锁定失败残留等具体细节，已给出 A/B 规避建议。 |
| 5 | Git worktree 隔离演练、`csc` 路径、`gh` 可用性 | **隔离可行 / 环境有风险** | 临时 detached worktree 编译与清理完全隔离；`build.ps1` 无 BOM 在 PS5.1 报 `CS2021`（主对话 Issue #3 / `main` `4200b04` 已修，但未推上远端）；`github.com:443` 直连间歇重置（已建 Issue #6），`gh api` 完全正常。 |
| 6 | 循环提醒音非交互安全方案 | **可行（推荐 `SoundPlayer` 方案）** | `SystemSounds` 无 `Stop()` 无时长上限；本机 `notify.wav` 实测 **1.295s > 1.2s** 触发间隔，直接 1.2s 定时器 `Play()` 会叠音；推荐 `SoundPlayer` + 每次 `Play()` 前 `Stop()`（或 `PlayLooping`）+ 硬上限自动停。 |

---

## 1. C# 5 / .NET 4.0 `csc.exe` 多文件编译能力验证

### 结论：【可行】（需遵守下方语法与隐式引用黑名单）

### 实测方法与编译器事实
- `csc.exe` 路径检查：`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 与 `Framework\v4.0.30319\csc.exe` 均存在可用；`build.ps1` 中的查找顺序可用。
- 编译器版本横幅实测：`Microsoft (R) Visual C# Compiler version 14.8.10001.0 for C# 5`。即系统自带 Roslyn 编译器**默认语言版本就是 C# 5**，`build.ps1` 不传 `/langversion` 也会拒绝 C# 6+ 语法。
- 编译引用实测：本阶段探针与正例编译仅显式传 `/reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll` 与 `/codepage:65001`，产物经独立子进程反射检查实际引用为：
  `mscorlib=4.0.0.0, System.Windows.Forms=4.0.0.0, System.Drawing=4.0.0.0, System=4.0.0.0`。
- 多文件正例（3 个 `.cs` 文件分别定义同一 `partial class` 的方法与 `Main`）一次编译成功且运行返回 `0`；覆盖语法：`partial`、`{ get; private set; }` 后备字段/私有 setter、`??`、三元、`delegate(int x){...}`、lambda `(x) => x + 1`（**lambda 的 `=>` 是 C# 3 合法语法，不在黑名单！**）、默认参数与命名参数（C# 4）、`DateTime?`、`[DllImport("kernel32.dll")]`、`string.Format`、中文字符串字面量。

### C# 语法黑名单（全部经 `csc.exe` 真实编译验证）

| 语法特性 | 默认 `csc` 实测结果 | 实测错误码 | 结论与避雷写法 |
| --- | --- | --- | --- |
| 多文件 C# 5 基础组合（partial/`??`/delegate/lambda/默认参数） | 编译通过并运行通过 | 无 | **白名单，放心用** |
| `$""` 字符串插值（C# 6） | REJECTED | `CS1056` | 用 `string.Format("{0}", x)` 或 `x.ToString()` 拼接 |
| `nameof(x)`（C# 6） | REJECTED | `CS0103` | 直接写字符串字面量 `"PropertyName"` |
| `?.` 空条件运算符（C# 6） | REJECTED | `CS1525,CS1003` | `if (x != null) ...`（注意 **`??` 可用**，`?.` 不可用） |
| `a?[0]` 索引空条件（C# 6） | REJECTED | `CS1525,CS1003,CS1002` | `if (a != null && a.Length > 0)` |
| `??=` 空合并赋值（C# 8） | REJECTED | `CS1525,CS1002` | `if (x == null) x = fallback;` |
| 表达式体方法 `int M() => ...`（C# 6） | REJECTED | `CS1002,CS1519` | `int M() { return ...; }`（勿与 lambda 混淆） |
| 表达式体属性 `int P => ...`（C# 6） | REJECTED | `CS1002` | `int P { get { return ...; } }` |
| 自动属性初始化器 `P { get; set; } = 5`（C# 6） | REJECTED | `CS1519` | 在构造函数里赋值 `P = 5;` |
| 只读自动属性 `{ get; }`（C# 6） | REJECTED | `CS0840` | 显式后备字段 `readonly` + `get { return _x; }` |
| `out var n` 内联声明（C# 7） | REJECTED | `CS1026,CS1002,CS1525` | 先写 `int n;` 再 `int.TryParse(s, out n)` |
| 元组字面量与解构 `(a,b)` / `(1,2)`（C# 7） | REJECTED | `CS1026,CS1001,CS1002,CS1525,CS1003` | 用 `Tuple.Create(...)` / 自定义小类 / `out` 参数；**类型 `Tuple<T>` 在 .NET 4.0 存在，但 C# 7 元组语法不可用** |
| `is string s` 类型模式匹配（C# 7） | REJECTED | `CS1002` | `if (o is string) { string s = (string)o; ... }` |
| `switch { case int n: ... }` 模式分支（C# 7） | REJECTED | `CS1525` | 先 `is` 判断再进入传统常量 `switch` |
| 局部函数 `int Local(int z){...}`（C# 7） | REJECTED | `CS1513,CS1519,...` | 写类内 `private` 方法或用 `Func<T>` 局部委托 |
| `using static System.Math;`（C# 6） | REJECTED | `CS1041,CS1518` | 写完整静态类名 `Math.Abs(x)` |
| 异常表达式 `?? throw new ...`（C# 7） | REJECTED | `CS1525` | `if (s == null) throw new ArgumentNullException("s");` |
| `default` 字面量（C# 7.1，无类型参数） | REJECTED | `CS1003,CS1026` | 写 `default(int)` 或显式 `0` / `TimeSpan.Zero` |
| `dynamic`（`/noconfig` 仅契约 3 引用） | REJECTED | `CS0518,CS1969` | **严禁使用**（原因见下方 `csc.rsp` 陷阱） |
| `System.Linq.Enumerable`（`/noconfig` 不引 `System.Core`） | REJECTED | `CS0234` | `System.Core.dll` 不在契约 3 显式引用内，但默认 `csc.rsp` 会隐式带上（见下） |
| `??`（正面控制） | COMPILED | 无 | **可用** |
| 对象/集合初始化器 + LINQ（默认 `csc`） | COMPILED | 无 | 语法 C# 3 可用；注意 LINQ 扩展方法依赖隐式 `System.Core.dll` |

### 三个“本地编译通过 ≠ 契约/目标运行环境可用”的实测陷阱（重点给 A/B）

1. **`csc.rsp` 隐式引用陷阱（`dynamic` 假通过）**
   - 本机 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.rsp` 默认隐式传了约 40 个 `/r:` 引用，包括 `Microsoft.CSharp.dll`、`System.Core.dll`、`System.Xml.Linq.dll`、`System.Web.dll` 等。
   - 实测 `dynamic d = 1; return d + 1;` 在默认 `csc`（不带 `/noconfig`）下**编译通过**——因为 `csc.rsp` 偷偷引用了 `Microsoft.CSharp.dll`；但加 `/noconfig` 只给契约 3 个引用后立即报 **`CS0518`（缺少 `Microsoft.CSharp.RuntimeBinder.Binder`）/`CS1969`**。
   - **建议**：`dynamic` 列入禁用黑名单。同理避免直接 `using System.Web...`、`System.Xml.Linq` 等非契约程序集命名空间（若用了，本地能编过但违背 CONTRACT §1「仅引用 System.dll、System.Drawing.dll、System.Windows.Forms.dll」）。
   - `System.Linq`（`Enumerable`）位于 `System.Core.dll`，当前 `build.ps1` 默认 `csc.rsp` 下可编译；若想零额外依赖最稳妥，优先用 `List<T>.Count`、`foreach` 与 `for`（`List<T>` 在 `mscorlib` 内）。若主对话希望严格强制只引用 3 个 DLL，需主对话在 `build.ps1` 加 `/noconfig`（**A/B/C 均不得私改 `build.ps1`**，此处仅为上报事实）。

2. **`async/await` 与 .NET 4.5+ BCL API 版本陷阱（纯 .NET 4.0 运行时陷阱）**
   - 实测 `public async Task<int> M() { await Task.Delay(10); return 1; }` 在本机 `csc` **编译退出码 0**，且产物引用列表只有 `mscorlib=4.0.0.0`。
   - 原因：.NET 4.x 家族共用 `4.0.0.0` 程序集版本号原地升级，本机 `mscorlib` 实为 .NET 4.8，内置了 .NET 4.5 才引入的 `AsyncTaskMethodBuilder` 与 `Task.Delay`；**在干净的 .NET 4.0 目标机上 `mscorlib 4.0.0.0` 里没有这些类型，运行时会直接 `TypeLoadException` / `MissingMethodException`**。
   - **建议黑名单**：`async`/`await`（也违反引擎不启后台线程/状态推进同步契约）、`Task.Delay`、`Task.Run`、`StreamReader.ReadLineAsync` 等一切 .NET 4.5+ 新增 BCL API；需要异步延时一律用 `System.Windows.Forms.Timer` 或 `Thread.Sleep`（仅限测试线程）。
   - .NET 4.0 **可用**的常用 API（避免误杀）：`string.IsNullOrWhiteSpace`、`string.IsNullOrEmpty`、`Path.Combine`、`File.ReadAllLines`、`Encoding.UTF8`、`Tuple<T>`、`Lazy<T>`、`Guid.NewGuid`。

3. **C# 源文件与 `.ps1` 脚本编码（中文系统 ACP=936 实测）**
   - 本机 `ACP=936`，Windows PowerShell 5.1 解析**无 BOM** 的 `.ps1` 时按 GBK 解码，会把 UTF-8 中文路径/中文消息读成乱码（第 5 节有 `CS2021` 实测）。
   - **建议**：所有含中文的 `.ps1` 与 `.cs` 一律保存为 **UTF-8 with BOM**（或源码全 ASCII + `\uXXXX` 字符串转义），`csc` 编译统一带 `/codepage:65001`（`build.ps1` 已带）。每个 `.ps1` 完工前都用 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File ...` 实测一次退出码。

---

## 2. `NotifyIcon`、圆点自绘、`SmoothingMode` 圆角、`FlashWindowEx` 可行性

### 结论：【可行】（4 项全部编译通过并在本机实例化/调用验证，测完即释放）

### 实测方法与证据输出摘要
探针以 `[STAThread]` 编译为独立 `exe` 运行。测试 `Form` 只创建句柄（`IntPtr handle = form.Handle`，`Visible=False` 不 `Show()`），全程屏幕无可见窗口弹出、无焦点抢占。

| 组件 | 实测方法 | 实测证据输出摘要 | 结果 |
| --- | --- | --- | --- |
| `NotifyIcon` | `Icon.ExtractAssociatedIcon(Application.ExecutablePath)` + `ContextMenuStrip` 两项菜单 + `Visible=true`（NIM_ADD）→ `Visible=false`（NIM_DELETE）→ `Dispose()` | `iconSource=ExtractAssociatedIcon (32x32)`，`menuItems=2`，`NIM_ADD visible=True`，`NIM_DELETE hidden=True`，`disposed=true` | PASS |
| 圆点自绘按钮（18×18） | 继承 `Button` 重写 `OnPaint` 调 `Graphics.SmoothingMode = AntiAlias` 绘制 `GraphicsPath.AddEllipse` 填充+描边；用 `GraphicsPath.AddEllipse` + `Region` 圆形裁剪并渲染到内存 `Bitmap` 读像素；子控件句柄通过 `CreateHandle` 强制创建（不 `Show` 父窗） | `btnHandle=True`，`ellipseRegionBounds=18x18`，中心像素 `RGB(252,165,165)` = `#FCA5A5`（与填充色一致），圆外角点 `RGB(0,0,0)`（保持底色未被画出圆外） | PASS |
| `Graphics.SmoothingMode` 圆角矩形 | 自绘圆角矩形（`AddArc` 四段弧 + `CloseFigure`，40×40、半径 10，`SmoothingMode.AntiAlias`）填充到内存 `Bitmap` 并读像素 | 中心像素 `RGB(17,34,51)` = `#112233`（与填充一致），圆角外点 `RGB(255,255,255)`（圆角外未被填充） | PASS |
| `FlashWindowEx` P/Invoke | `[StructLayout(LayoutKind.Sequential)]` 字段 `uint cbSize; IntPtr hwnd; uint dwFlags; uint uCount; uint dwTimeout;`；`ShowWindow(hwnd, SW_SHOWNOACTIVATE)` 让离屏窗可见（位置 `-32000,-32000`、`ShowInTaskbar=false`，不抢焦点不上任务栏）后调 `FLASHW_ALL\|FLASHW_TIMERNOFG` 再立即 `FLASHW_STOP` 并 `SW_HIDE` | x64 `Marshal.SizeOf=32`（预期 32）、`hwnd` 字段偏移 `8`（预期 8）；API 调用全程无异常，`FLASHW_STOP`/`FLASHW_ALL` 均正常返回，`hiddenAfter=True` | PASS |

### 给前端 B 的关键建议（可直接避坑）

1. **`FlashWindowEx` 返回值语义陷阱（实测确认）**
   - 按 MSDN，`FlashWindowEx` 返回值表示的是**调用前窗口标题栏是否处于激活状态**（1=激活/0=非激活），**不是**“闪烁命令是否成功”！同理 `ShowWindow` 返回值表示**调用前窗口是否可见**：本次实测 `ShowWindow` 返回 `False`，但随后 `IsWindowVisible` 实测为 `True`（窗口已成功显示）。
   - 因此**不要把返回值 `false` 当作失败去重试或抛异常**，也不要在 P/Invoke 上无意义地靠 `GetLastWin32Error()` 判断（本函数不保证设置 LastError，实测读到残留错误码 `6`）。
   - 已只读核对 `origin/feat/ui-shell`（`a47eae6`）`NotificationForm.cs`：前端写法正确 ✅ —— `cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO))`、`dwFlags = FlashwAll | FlashwTimerNoFg`（`3 | 12 = 15`）、停止用 `FlashwStop (0)`、忽略返回值且包在 `try/catch` 内、主窗 `Activated` 时也发 `FLASHW_STOP`（因为 `FLASHW_TIMERNOFG` 只在窗口成为前台窗口时才自动停闪，若窗口一直隐藏/未获焦需手动 `FLASHW_STOP` 兜底）。
2. **`FLASHWINFO` 结构体布局**：x64 下因 `IntPtr` 8 字节对齐，`cbSize` 后自动填充 4 字节，总大小 **32 字节**（x86 为 **20 字节**）。**必须用 `Marshal.SizeOf(typeof(FLASHWINFO))` 赋值 `cbSize`，严禁硬编码 `20` 或 `sizeof`**。`StructLayout(LayoutKind.Sequential)` 默认 Pack=0 即平台默认对齐即可，不要画蛇添足加 `Pack=1`（Pack=1 在 x64 下会变成 28 字节导致结构大小不符）。
3. **圆点按钮与圆角自绘**：`SmoothingMode.AntiAlias` 圆外角点像素验证干净。改 `Control.Region` 为新 `Region` 前建议先把旧 `Region` 引用取出并 `Dispose()`（`Control.Region` setter 不会自动帮你 Dispose 旧 GDI Region，频繁换主题/重绘会累积 GDI 句柄）。浅色圆点（如 `light` `#F6F6F6`）在浅色卡片底上务必带细描边；`dark` 圆点 `#000000` 带 2px 白边。测试或后台刷新未 `Show` 的窗体控件时，子控件句柄不会自动创建，不能用 `btnHandle != 0` 判失败（真实运行 `Application.Run` 后主窗及可见子控件句柄均正常创建）。

---

## 3. 单调时钟选择：`GetTickCount64()` vs `Stopwatch.GetTimestamp()`

### 结论：【可行，推荐 `GetTickCount64()` 作为倒计时/番茄钟时钟源】

### 实测数据（`kernel32.dll GetTickCount64` vs `Stopwatch.GetTimestamp`）

| 测量项 | `GetTickCount64()`（kernel32） | `Stopwatch.GetTimestamp()`（QPC） |
| --- | --- | --- |
| 实测分辨率（相邻非零增量分布） | 40 个样本：min / median / max = **15 / 16 / 16 ms**（系统计时器 tick 约 15.625ms 量化） | `IsHighResolution=True`，`Frequency = 10,000,000 Hz`；相邻非零增量 min/median = **1 tick ≈ 0.1 µs** |
| 3 秒对照（伴随 `Thread.Sleep(3000)`） | 3015 ms（另一轮实测 3000 ms） | 3018.81 ms（另一轮实测 3008.81 ms） |
| `Thread.Sleep(200)` 精度（3 次实测） | **203 ms、203 ms、188 ms**（与 200ms 偏差最大 12ms，远优于契约要求的 ±150ms） | — |
| 是否受手动改系统时间 / NTP 对时影响 | **否**（单调递增） | **否**（单调递增） |
| 系统睡眠（S3/合盖/休眠）期间是否累计流逝时间 | **是**：恢复运行时内核会补偿睡眠跨度，`GetTickCount64` 与真实墙钟流逝一致 | **通常否（关键差异）**：QPC 计量处理器运行时间，S3 睡眠/休眠期间通常停止累加（唤醒后读数“冻结”了睡眠那段） |
| 调用复杂度 | 直接返回毫秒 `ulong`（C# `ulong`），无需换算 | 需乘除 `Stopwatch.Frequency` 换算为毫秒/秒，注意溢出与浮点精度 |

补充说明：
- 3 秒对照中 `GetTickCount64`（3015ms）与 `Stopwatch`（3018.81ms）相差约 3.8ms（另一轮差 8.8ms），完全来自 `GetTickCount64` 15.625ms tick 边界的对齐量化，**不是漂移**；UI 主窗 100ms Tick 刷新下这一误差完全无感，且远小于契约要求的 `Sleep` 精度 ±150ms。
- 正计时 `Stopwatch`（`System.Diagnostics.Stopwatch` 实例维护 `Elapsed`）本身也是单调时钟且精度到亚毫秒，继续用于正计时 `HH:mm:ss.f` 展示完全正确（契约 §3.4），不需要也不应该占用 `ITimerEngine`。
- **为什么不推荐倒计时用 `DateTime.Now`**：v1.0.2 参考实现 `TimingCore.cs` 第 41/67 行用 `_endAt = DateTime.Now + _remaining` 与 `DateTime.Now` 做差，一旦系统对时回拨 5 分钟，倒计时就会平白多出 5 分钟（手动改快时间则会提前结束）。这属于基线已知与契约的差异，后端 M1 改为 `GetTickCount64` 即可彻底解决。

### 为什么 `GetTickCount64` 在睡眠场景下更符合倒计时直觉
- 用户设置「25 分钟番茄钟」后合盖让笔记本睡眠 20 分钟再打开：直觉上应当只剩约 5 分钟（或已结束提醒）。`GetTickCount64` 把睡眠的 20 分钟算在内，唤醒后下一次 UI `GetRemaining()` 立即反映真实剩余；而基于 QPC 的 `Stopwatch.GetTimestamp()` 在 S3 睡眠期间不计时，醒来后仍显示接近 25 分钟，用户会觉得“计时器坏了/少计时”。
- 定时提醒（闹钟 `alarm.*`）则相反：契约 §3 明确规定用墙上时钟 `DateTime.Now` 判断 `DateTime.Now >= alarmTarget`，因为闹钟要的是「每天几点几分响」的日历语义——后端 A 改 `TimingCore` 时**不要误改闹钟墙上时钟逻辑**（闹钟逻辑在前端，后端只管 `TimingCore` 单调时钟）。

### 给后端 A 的 `TimingCore` 实现要点
1. P/Invoke 签名：`[DllImport("kernel32.dll")] private static extern ulong GetTickCount64();`（C# 关键字是 **`ulong`**，C# 里没有 `uint64` 关键字，任务书里的 `uint64` 指 `UInt64`/`ulong`）。
2. **防 `ulong` 无符号下溢**：所有减法先转 `long`！推荐内部以 `long NowMs()` 统一返回毫秒（`ClockOverride != null ? ClockOverride() : (long)GetTickCount64()`），`_endTickMs = NowMs() + (long)_remaining.TotalMilliseconds`，`long leftMs = _endTickMs - NowMs()`，`leftMs <= 0` 视为到期。切勿直接写 `ulong left = _endTick - nowTick`，到期后无符号回绕成天文数字将永不结束。
3. **假时钟注入开关**：SPEC-backend 允许暴露 `public static Func<long> ClockOverride`（默认 `null`）。注意真实路径与假时钟路径不要混算（若已有 `_endTick` 用真实钟、又切到假钟会瞬间到期或永不结束；自测开始与结束在 `try/finally` 中设置/还原 `ClockOverride` 并在切换前 `Reset()`/`SetDuration`）。QA 后续 `tests/LogicTests.cs` 会**优先用反射探测 `ClockOverride`/`ClockForTests`**：有注入点时用它确定性跑完整状态矩阵（不用真等几分钟），没有注入点时（如当前 v1.0.2 基线）自动降级为真实 `Thread.Sleep` 测试，保证同一份测试脚本跨分支可编译运行。
4. **`Finished` 回调重入顺序（番茄钟在 `Finished` 里同步切下一阶段，契约 §4）**：请保持 v1.0.2 `GetRemaining` 的事件顺序与重入安全性——先把内部 `_remaining = TimeSpan.Zero`、`_state = Finished`，触发一次 `StateChanged`，置 `_finishFired = true`，再触发 `Finished`；**`Finished` 回调执行完之后，不要再强行把 `_state` 写回 `Finished` 或把 `_remaining` 覆写成 0**（因为前端 `Finished` 订阅者可能已经在回调里同步调用了 `SetDuration(休息时长)` + `Start()` 开始下一阶段）。`_finishFired` 也必须在回调前或状态推进前置位（v1.0.2 已如此），保证回调里再读 `GetRemaining()` 不会二次触发 `Finished`。内部保持无 `Timer`、无后台线程。

---

## 4. `SettingsStore` 临时目录 ini 读写回环与损坏容错

### 结论：【可行】（v1.0.2 基线容错回环已可用；后端 v1.1.0 按 SPEC-backend 补齐 `GetBool`/`GetInt` 与细节加固后更稳）

### 实测证据摘要（全部使用 `%TEMP%\dt-qa-probe-*` 独立临时路径，测完目录已删除，绝不触碰用户真实 `%AppData%\DesktopTimer\settings.ini`）

| 场景 | 实测结果 | 结论 |
| --- | --- | --- |
| 文件不存在时构造 + 读默认值 | `Get("ui.theme","dark")` 返回 `"dark"`，默认键不自动建文件 | PASS |
| 正常读写回环（含中文） | `ui.theme=cyan`、`cd.minutes=25`、`alarm.message=喝水提醒·中文`、值含多个等号 `a=b=c` 重开读取完全一致；首字节确认**无 UTF-8 BOM**（非 `EF BB BF`）；正常保存后 `.tmp` 已删除 | PASS |
| 改值覆盖 + 旧实例刷新 | `Set` 覆盖 `25`→`45` 落盘成功；**先前已构造的另一 `SettingsStore` 实例在调用 `Load()` 前仍读到旧值 `25`，调用 `Load()` 后读到 `45`** | PASS（机制说明见下） |
| 换行值与 `null` 值 | `Set(k, null)` 存为 `""`；含 `\r\n` 值在**磁盘上**把 `\r`/`\n` 替换为空格（重读为 `line1  line2`），但**当前实例内存里仍是带 `\r\n` 的原字符串**，重开/`Load()` 后才一致 | PASS（建议内存同步清洗） |
| 损坏容错（非 BOM 二进制垃圾 + 无 `=` 行 + 空键行 + 重复键 + 非数字 + 10 万字符超长行） | **全程无异常**；无 `=` 行与空键行跳过；重复键后者覆盖前者（`ui.theme` → `slate`）；`cd.minutes` 原样存为非数字字符串 `"notanumber"`；随后 `Set` 正常重写文件并可读回新键 `after.corrupt=ok` | PASS |
| 损坏容错（`FF FE` 开头的二进制垃圾） | **全程无异常**，安全回退默认值；但由于 `0xFF 0xFE` 是 UTF-16 LE BOM 特征头，`StreamReader` 自动 BOM 探测把后续 UTF-8 字节按 UTF-16 解码，导致垃圾后面的 `ui.theme=purple` 行被吞、未读到（回退默认） | PASS（不抛异常、安全降级；见优化建议） |
| 只读 ini | 设 `FileAttributes.ReadOnly` 后 `Set` **不抛异常**；内存值更新但磁盘保持原值（去掉只读后重读仍为 `orig`） | PASS（契约容错语义：持久化失败不抛异常） |
| I/O 边界（深层不存在目录 / 路径指向已存在目录 / 文件被独占锁定） | 深层目录自动 `CreateDirectory` 成功；路径是已存在目录时构造与 `Set` 均不抛异常；文件被 `FileShare.None` 独占锁定时 `Set` 不抛异常、磁盘原值不变，但 **`.tmp` 临时文件残留**（下次正常保存会覆盖并清除） | PASS |

### 给 A / B 的具体建议
1. **给 B（前端）最重要的一条：全局只用一个 `SettingsStore` 实例，绝不在多个窗体/辅助类各 `new SettingsStore()`！**
   - 原因：`Save()` 是把**本实例内存字典 `_values` 整表重写**到 ini。若 `s1` 与 `s2` 两个实例同时存活，`s1.Set("ui.theme","cyan")` 落盘后，较旧的 `s2` 再执行 `s2.Set("ui.topMost","true")`，会用 `s2` 内存里那份旧字典覆盖整个文件，**把 `ui.theme=cyan` 静默抹回旧值**！
   - 前端 `a47eae6` 已通过 `MainForm.settings` 统一注入使用（✅ 保持），请确保 `UsageGuideForm`、托盘菜单回调等其它地方不要再自行 `new SettingsStore()`，统一通过主窗传入的实例读写。前端对读取的数字与枚举值做 `int.TryParse` + 范围 Clamp（SPEC-frontend §2.3 已要求 ✅）。
2. **给 A（后端）的 `SettingsStore` 加固建议**（不破坏契约 `Get`/`Set`/`Load` 与 `new SettingsStore(string path)` 签名）：
   - `GetBool(key, defaultValue)`：`bool.TryParse` 之外可兼容 `"1"/"0"`，解析失败回默认；`GetInt(key, defaultValue, min, max)`：先检查字符串长度（>20 直接回默认防 10 万字符解析耗时）→ `int.TryParse` → `Math.Min(max, Math.Max(min, v))` Clamp，解析失败回默认（回默认前也建议将默认值 Clamp 到合法区间）。
   - `Set` 时对存入 `_values` 的值也立即做 `(value ?? "").Replace("\r", " ").Replace("\n", " ")`，让**内存值与落盘值一致**，消除重开前后值不同的小不一致。
   - 若希望 `FF FE` 垃圾文件后的合法 UTF-8 行也能救回，可在读文件时禁用 BOM 自动探测：`using (StreamReader sr = new StreamReader(_path, Encoding.UTF8, false))` 逐行 `ReadLine()`（`detectEncodingFromByteOrderMarks: false`），并对第 1 行 key 去掉可能存在的 UTF-8 BOM 字符 `\uFEFF`（`key = key.Trim('\uFEFF')`）。这仍是纯 .NET 4.0 API。
   - 原子写与 `.tmp` 清理：`Save()` 在 `finally` 里对残留 `tmp` 尝试 `File.Delete`（包 `try/catch`），避免文件被锁失败后 `.tmp` 留在 `%AppData%\DesktopTimer`；`File.Copy(tmp, _path, true)` 也可在 NTFS 同卷下优先 `File.Replace(tmp, _path, null)`（不存在时退回 `File.Move`），更接近真正的原子替换（SPEC-backend 提的「tmp+替换」语义）。
   - `Load()` 的 `_values.Clear()` 在 `try` 外，若文件读取抛异常会留下空字典（回默认，不抛异常，符合容错语义），前端切勿假设 `Load()` 后之前手动未保存的键还在——`Set` 本来就是立即落盘的。

---

## 5. Git worktree 隔离流程演练、`csc` 路径与 `gh` 检查

### 结论：【worktree 隔离流程可行；当前存在两项环境风险（`build.ps1` BOM 未同步上远端、`github.com:443` 直连间歇失败）】

### 5.1 实测证据
1. **工具可用性**：
   - `csc.exe`：Framework64 / Framework 两个 `v4.0.30319\csc.exe` 均存在且可执行（版本 14.8.10001.0 for C# 5）。
   - `gh` CLI：已安装（`gh version 2.108.0`），`gh auth status` 退出码 `0`：已登录账号 `1352618`，Git 协议 `https`，Token scopes `'gist', 'read:org', 'repo'`，凭据助手 `git-credential` 由 `gh` 提供。`gh issue list/view/create`、`gh api` 全程实测可用（本报告上报风险 Issue #6 即通过 `gh` 创建成功）。敏感 token 字段未写入任何仓库文件。
2. **临时 detached worktree 隔离演练（非仅口头推演，真实执行完整闭环）**：
   - 命令：`git worktree add --detach < %TEMP%\dt-qa-wt-xxxxxxxx > origin/feat/ui-shell`。
   - 检出 SHA：`a47eae699f0aa5efdf9298b7a28f60109c93c3f7`（与 `origin/feat/ui-shell` 完全一致）。
   - detached 校验：在临时 worktree 内 `git branch --show-current` 输出为**空字符串**（确认处于 detached HEAD，没有 checkout 或改动任何人的命名分支）。
   - 编译：在临时 worktree 内完成多文件 `build.ps1` 编译并产出 `桌面计时器.exe`（详见 5.2 关于 BOM 的两步实测）。
   - 清理：`git worktree remove --force <临时目录>` 退出码 `0`；临时目录已从磁盘删除（`Test-Path = False`）；演练后 `git worktree list --porcelain` 中无该路径；本报告脚本执行后 `%TEMP%\dt-qa-*` 目录残留数为 **0**。
   - 隔离性证明（演练前后对比）：
     - 本 QA worktree：`HEAD` 前后均为 `c4568ec64bce245f1fa07041858764cfe6e15709`，当前分支前后均为 `feat/qa-harness`，已跟踪文件改动列表前后完全一致（只有开工前就存在的 `桌面计时器.exe` 未暂存二进制差异），`feat/qa-harness` 分支引用哈希前后未变。
     - 主仓库 worktree（`main`）：`HEAD` 前后均为 `4200b04f10485ef6057a16a975a7b9c4ae161b6c`，完全未变。
     - 对其他 worktree 的所有只读检查均设置 `GIT_OPTIONAL_LOCKS=0` 并仅使用 `rev-parse` / `diff` / `worktree list --porcelain`，不会因 `git status` 刷新索引而写其他 worktree 的 `.git` 索引文件。

### 5.2 顺带实测确认的环境风险（重要，A/B 和主对话请知悉）

**风险 A：`origin/feat/ui-shell` 等分支上的旧 `build.ps1` 无 BOM，在系统自带 PowerShell 5.1 下直接跑必报 `CS2021`**
- 实测 `origin/feat/ui-shell`（`a47eae6`）的 `build.ps1` 首三字节为 `35,32,228`（无 UTF-8 BOM），在 ACP=936 机器执行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File build.ps1`：
  - 退出码 **1**；csc 报错原文：`fatal error CS2021: 文件名“...\妗岄潰璁℃椂鍣?exe”太长或无效`（`桌面计时器.exe` 被按 GBK 误解码成乱码名，文件末尾 `.` 也乱码）。
- 仅在**临时目录**内把同一 `build.ps1` 文本转为 UTF-8 with BOM 副本运行，退出码立即变为 **0** 并正确生成 `桌面计时器.exe`——证明唯一原因是脚本文件 BOM，不是各分支 C# 代码问题。
- 主对话已通过 Issue #3 说明此问题，并在本地 `main` 提交 `4200b04` 修复；但截至 20:48，本地 `origin/main` 跟踪引用仍为 `c4568ec`（`4200b04` 尚未成功推到远端，原因见风险 B）。
- **给 A/B 建议**：
  - 严禁私改仓库 `build.ps1`（所有权归主对话）。拿到 `4200b04` 后执行 `git merge origin/main` 合并获取 BOM 修复。
  - 若合并前急需在临时 detached worktree 编译前端分支，可用 `pwsh`（PS 7 默认 UTF-8 读取无 BOM 正常）或在 `%TEMP%` 里生成 BOM 副本执行，切勿把乱码文件名提交进仓库。

**风险 B：`git.exe` 直连 `github.com:443` 间歇性失败，而 `gh api`（`api.github.com`）持续正常**
- 实测时间线（20:36–20:49）：`git fetch origin` / `git ls-remote` / `git worktree add` 脚本内 `git fetch` 多次出现：
  - `Recv failure: Connection was reset`
  - `Failed to connect to github.com:443 after 21s: Could not connect to server`
  - 期间也偶发成功过 1 次 `git fetch`，说明是**间歇性链路/出口 IP 问题，不是凭据或仓库权限问题**。
- 网络对照证据：
  - 系统 DNS 解析 `github.com` 曾得到 `20.6.7.17`（实测 TCP 443 连接超时不可达）；而 GitHub 常用 Web IP `20.205.243.166`、`20.27.177.113`、`140.82.112.3`、`140.82.114.3` 用 `curl.exe --resolve github.com:443:<IP>` 保留严格 TLS/SNI 校验访问均返回 **HTTP 200**。
  - `api.github.com`（`20.205.243.168`）TCP 443 持续可达，`gh api rate_limit` 返回 `5000` 配额正常。
  - 本机系统代理未启用（`ProxyEnable=0`，`127.0.0.1:7890` 无进程监听）；当前会话非管理员，写系统 `hosts` 被拒绝（实测未改动成功，文件原样）。
- **已处置**：已按 SPEC §2 建风险 Issue **#6**（`[阻断/风险] github.com:443 直连间歇性连接重置导致 git fetch/push 受阻（gh api 与 api.github.com 正常）`）。
- **建议**：A/B 执行 `git fetch`/`git push` 遇到上述错误时隔 10–20 秒重试 2–3 次，不要误判为 token 失效；若急需推送纯文本提交而直连持续不通，可用 `gh api` Git Data API（`git/blobs` → `git/trees` → `git/commits` → `PATCH git/refs/heads/<branch>`，`force=false` 仅快进）经 `api.github.com` 推送，并核对返回 commit SHA 与本地 `git rev-parse HEAD` 完全一致后更新本地远端跟踪引用。具体用法示例已写在 Issue #6 正文里，也可参考主对话如何将其 `main` `4200b04` 推上远端。

---

## 6. 循环提醒音的非交互安全方案：`SoundPlayer` 自定义循环定时器 vs `SystemSounds`

### 结论：【可行，推荐 `SoundPlayer` 方案；`SystemSounds` 不适合作为循环提醒的实现底座】

### 实测方法与证据（非交互、零可听噪音）
测试不点击「开始」、不播放任何真实系统提示音：循环播放逻辑使用**内存即时生成的静音 PCM WAV**（8kHz 16bit 全零采样数据构造标准 44 字节 RIFF/WAVE 头），保证 `SoundPlayer` 真实走 `Load()`/`Play()`/`PlayLooping()`/`Stop()`/`Dispose()` 代码路径，但扬声器输出为纯静音，绝不打扰用户。

| 验证子项 | 实测方法 | 实测证据 | 结论 |
| --- | --- | --- | --- |
| `SystemSounds` / `SystemSound` API 上限 | 反射列出 `System.Media.SystemSound` 全部公共实例方法 | 仅 `Equals, GetHashCode, GetType, Play, ToString`；**无 `Stop()`、无时长限制参数** | 限制确认 |
| 本机系统 WAV 真实时长 vs 1.2s 定时器 | 解析 `%SystemRoot%\Media\*.wav` 的 RIFF `fmt `（byteRate/位深）与 `data` 块大小精确计算时长 | `notify.wav` = **1.295s**（16-bit、byteRate 176400B/s）；`Windows Notify.wav` = 1.289s；`Windows Notify System Generic.wav` = 1.292s；`ding.wav` = **0.397s**；`Windows Ding.wav` = 1.087s；`chimes.wav` = 1.226s | `notify.wav` **大于** 1.2s，直接 1.2s 间隔重播会叠音 |
| `SoundPlayer` + 定时器循环 + 硬上限自动停 | 静音 `MemoryStream` → `SoundPlayer` → `Load()`；`System.Windows.Forms.Timer`（200ms 间隔）驱动 `Stop()`→`Play()`，到测试上限（1.5s 等效缩短生产 60s 窗口）自动停 Timer 并 `Stop()` 播放器 | 实际触发 `playCalls=7`，`autoStopped=True`，`stopCalls>=1`，结束后 `soundTimer.Enabled=False`，窗体消息循环干净退出、`Dispose()` 无异常 | PASS |
| `PlayLooping()` 即时停止 | 静音流 `PlayLooping()` 播放 150ms 后 `Stop()` 并 `Dispose()` | 立即停播无异常、无后台残留播放句柄泄漏 | PASS |
| `soundEnabled=false` 分支 | 关闭声音开关路径检查不调用 `Play()` | 不触发播放调用（与前端 `SuppressAudioForTests` / `soundEnabled` 门控思路一致） | PASS |

### 为什么 `SystemSounds` 不适合做循环强提醒
1. `SystemSounds.Asterisk.Play()` 底层是系统声音别名的异步单次播放（`SND_ALIAS`），`SystemSound` 对象**没有 `Stop()` 方法**：你只能停掉触发下一次播放的 Timer，**当前正在播的这一遍停不下来**。若用户把系统「星号」音效自定义成了一首 30 秒音频，Timer 停了声音还在响，无法满足「『停止提醒』按钮立即静音」的契约要求。
2. 循环触发本身不受控：每次 `Play()` 都会重新发起一次异步播放，没有句柄跟踪，无法判断上一遍是否播完，容易重叠。
3. `SystemSounds` 作为「单次短提示」用没问题（例如 v1.0.2 基线提醒窗弹出时响一声），但强提醒的「循环 + 最多 60 秒自动停 + 一键立即静音」必须用 `SoundPlayer` 才能完全掌控。

### 给前端 B 的实现与验收建议（对照 `origin/feat/ui-shell` `a47eae6`）
- **推荐两种安全模式二选一**：
  1. **节拍循环（无叠音）**：`SoundPlayer` 加载 `%SystemRoot%\Media\ding.wav`（实测 0.397s，小于 1.2s 间隔，天然不叠音）或 `notify.wav`（1.295s，**必须**在每次 `Play()` 前先 `Stop()` 强制截断尾音）→ `Timer.Interval = 1200`（或约 1300ms），Tick 中执行 `player.Stop(); player.Play();`。
  2. **连续循环（无缝隙）**：`player.PlayLooping()` 连续循环，无需高频重播；停止时统一 `player.Stop()`。配合硬上限定时检查（如每 250ms 检查一次已响时长），彻底消除“1.2s 间隔但音频 1.295s”导致的重叠问题。
- **60 秒上限计时基准**：建议用单调时钟（`GetTickCount64()` 或 `Stopwatch`）计算已响时长，而不是 `DateTime.Now`——避免系统时间被改导致提醒一直响不停或提前哑掉（前端 `a47eae6` 已把 `ShouldStopSoundLoop(TimeSpan)` 独立为可测方法，M2 检验时核对其传入 `elapsed` 的来源即可）。60 秒到点后不仅要停 `Timer`，还必须调 `soundPlayer.Stop()` 并执行 `FLASHW_STOP`（若强提醒窗关闭策略要求停闪则按 SPEC 停，或保留任务栏闪到用户激活但声音必须停）。
- **所有退出路径收敛到同一个 `StopSound()`**：「停止提醒」按钮、窗体右上角 X（建议禁掉用户忽略声音只关窗后还在后台响，或关窗即视为停止本次提醒）、`StopNotice()`、`Dispose()`/`OnFormClosing` 都调用同一方法（`soundTimer.Stop(); if (soundPlayer != null) { soundPlayer.Stop(); soundPlayer.Dispose(); }`），保证任何路径关闭提醒都立刻静音且无定时器泄漏。
- **`soundEnabled = false`**：不 `Play`/`PlayLooping`、不启动循环声音 Timer（强提醒窗与任务栏闪烁仍正常）。单例新提醒到来时更新标题/正文、置顶显示、重置 60s 计时起点并重启声音循环，绝不 `new NotificationForm()` 叠窗。
- **自动化测试纪律**：QA 的 `tests/smoke-gui.ps1` 与 `run-tests.ps1` 均**不会**点击「开始」或触发提醒；前端自测继续使用 `SuppressAudioForTests = true` 或 `soundEnabled = false`。真实听音与单例弹窗视觉体验放入 `docs/qa/acceptance-checklist.md` 由用户在 M2/M3 人工勾选（预计 1–2 分钟即可点完）。

---

## 附：本阶段产物与后续衔接

- 本阶段提交文件（全部在 SPEC-qa §1 严格所有权内）：
  - `docs/qa/feasibility-report.md`（本报告）
  - `docs/qa/feasibility-results.json`（机器可读的原始实测结果：语法错误码、探针逐项状态、worktree 演练前后哈希、BOM 对照数据）
  - `tests/phase1/FeasProbe.cs`（非交互探针源码，C# 5，UTF-8 with BOM）
  - `tests/phase1/run-feasibility.ps1`（可重复执行的编译/探针/worktree 演练脚本，兼容 Windows PowerShell 5.1 与 PowerShell 7）
- 阅读方式：A/B 与主对话可用 `git fetch`（网络恢复后）及 `git show origin/feat/qa-harness:docs/qa/feasibility-report.md` 查看本报告；若 `git fetch` 受 Issue #6 网络问题影响，也可在 GitHub 网页或通过 `gh api repos/1352618/desktop-timer/contents/docs/qa/feasibility-report.md?ref=feat/qa-harness` 直接读取远端已推送内容。
- 第二阶段（测试基座）将紧接本阶段继续在本 worktree 构建：`tests/LogicTests.cs` + `tests/run-tests.ps1`（支持 `-TargetDir`、全状态迁移矩阵契约断言、`Finished` 单次触发、暂停改值忽略、`GetTickCount64` 真实 Sleep ±150ms、SettingsStore 回环/覆盖/损坏、SingleInstance 信号安全，并含 `ThemePalette` 8 主题色值非空静态检查扩展）、`tests/smoke-gui.ps1`、`docs/qa/acceptance-checklist.md`（M1/M2/M3 分组），随后完成三段式日志、push、建 `[待检]` Issue 并停止汇报（绝不自行合并 main）。
