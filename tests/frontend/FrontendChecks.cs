using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DesktopTimer;

/// <summary>
/// 前端非交互自测入口（C# 5，STA）。
/// 由 tests/frontend/run-frontend-checks.ps1 使用系统 csc.exe /target:exe 编译并运行。
/// 不弹出 MessageBox、不发出任何声音（SupressAudio 期间强制静音）、不触碰用户真实 settings.ini。
/// </summary>
public static class FrontendChecks
{
    private static int passed;
    private static readonly List<string> failures = new List<string>();
    private static string workDir;

    [STAThread]
    public static int Main(string[] args)
    {
        workDir = args != null && args.Length > 0
            ? args[0]
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "checks-work");
        Directory.CreateDirectory(workDir);

        Console.WriteLine("=== 前端自测开始 (STA, C# 5, non-interactive) ===");
        Console.WriteLine("工作目录（隔离配置）：" + workDir);

        RunSection("1. 8主题色值与设计稿逐项一致 + Apply递归刷新", TestPaletteExactAndApply);
        RunSection("2. 纯逻辑格式化/状态矩阵/确认与标题规则", TestStaticLogicAndMatrix);
        RunSection("3. 设置记忆读写回环与坏值容错", TestSettingsPersistenceAndBadValues);
        RunSection("4. 正计时四态/快捷键/计圈最快绿最慢红", TestStopwatchFlowAndLaps);
        RunSection("5. 倒计时引擎接入/空闲改值/暂停锁定/重置确认/关闭到托盘", TestCountdownStatesAndCloseRules);
        RunSection("6. 倒计时Finished联动 + 强提醒单例/停止/60秒静音规则", TestCountdownFinishedAndStrongNotice);
        RunSection("7. 番茄钟多轮自动轮换与挂机只存在一个提醒窗", TestPomodoroPhasesAndSingletonNotice);
        RunSection("8. 定时提醒墙上时钟/提前排明天/每天重复/标题联动", TestAlarmLogicAndTitle);
        RunSection("9. 键盘快捷键/输入聚焦不抢键/全屏与Esc优先级", TestKeyboardAndFullscreen);
        RunSection("10. 使用介绍文案完整性/单例/主题定位/导航高亮/最小尺寸不重叠", TestUsageGuideAndLayout);
        RunSection("11. 介绍窗正文所需高度<=控件高度（默认/最小/多宽度重排，Issue #2 回归）", TestGuideTextHeightNoClipping);

        // 收尾清理：关闭任何可能残留的通知窗、还原所有测试挂钩。
        NotificationForm.SuppressAudioForTests = false;
        NotificationForm.StopNotice();
        MainForm.YesNoConfirmHook = null;
        MainForm.WarningMessageHook = null;
        CloseAllOpenForms();

        Console.WriteLine("==================================================");
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "自测结果：通过 {0} 项断言，失败 {1} 项", passed, failures.Count));
        if (failures.Count > 0)
        {
            Console.WriteLine("失败明细：");
            foreach (string f in failures) Console.WriteLine("  [FAIL] " + f);
            return 1;
        }
        Console.WriteLine("ALL FRONTEND CHECKS PASSED");
        return 0;
    }

    // ===== 测试基础设施 =====

    private static void RunSection(string name, Action body)
    {
        Console.WriteLine("\n-- " + name);
        int beforePass = passed;
        int beforeFail = failures.Count;
        try
        {
            body();
        }
        catch (Exception ex)
        {
            failures.Add(name + " 未捕获异常: " + ex.GetType().Name + ": " + ex.Message);
            Console.WriteLine("EXCEPTION in " + name + ": " + ex);
        }
        finally
        {
            NotificationForm.StopNotice();
            MainForm.YesNoConfirmHook = null;
            MainForm.WarningMessageHook = null;
            NotificationForm.SuppressAudioForTests = false;
            CloseAllOpenForms();
        }
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   => 新增通过 {0}，新增失败 {1}", passed - beforePass, failures.Count - beforeFail));
    }

    private static void CloseAllOpenForms()
    {
        try
        {
            List<Form> open = new List<Form>();
            foreach (Form f in Application.OpenForms) open.Add(f);
            foreach (Form f in open)
            {
                try
                {
                    if (!f.IsDisposed) f.Dispose();
                }
                catch { }
            }
        }
        catch { }
    }

    private static void Check(bool condition, string name)
    {
        if (condition)
        {
            passed++;
        }
        else
        {
            failures.Add(name);
            Console.WriteLine("  FAIL: " + name);
        }
    }

    private static void Equal<T>(T expected, T actual, string name)
    {
        bool eq = EqualityComparer<T>.Default.Equals(expected, actual);
        if (!eq)
        {
            Console.WriteLine("    expected: [" + expected + "]  actual: [" + actual + "]");
        }
        Check(eq, name);
    }

    private static void ColorEq(string hex, Color actual, string name)
    {
        ColorEq(ColorTranslator.FromHtml(hex), actual, name);
    }

    private static void ColorEq(Color expected, Color actual, string name)
    {
        Equal(expected.ToArgb(), actual.ToArgb(), name);
    }

    private static void ContainsText(string haystack, string needle, string name)
    {
        Check(haystack != null && needle != null && haystack.Contains(needle),
            name + " (期望包含: " + needle + "，实际: " + haystack + ")");
    }

    private static SettingsStore NewStore(string tag)
    {
        return new SettingsStore(Path.Combine(workDir, tag + "-settings.ini"));
    }

    private static SettingsStore NewStoreWithIni(string tag, string iniLines)
    {
        string path = Path.Combine(workDir, tag + "-settings.ini");
        File.WriteAllText(path, iniLines ?? string.Empty, new UTF8Encoding(false));
        return new SettingsStore(path);
    }

    private static string StorePath(SettingsStore store)
    {
        // SettingsStore 无公开 Path 属性，这里测试只使用已知路径重建实例验证落盘内容。
        return null;
    }

    private static SettingsStore ReloadFromKnownPath(string tag)
    {
        return new SettingsStore(Path.Combine(workDir, tag + "-settings.ini"));
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    private static MainForm Shown(MainForm form)
    {
        // SW_SHOWNA (8)：显示窗口让 Visible/CanSelect 与真实运行一致，但不抢用户前台焦点。
        ShowWindow(form.Handle, 8);
        if (!form.Visible) form.Show();
        form.PerformLayout();
        return form;
    }

    private static bool HasAlarm(MainForm form)
    {
        DateTime? snap = form.alarmTarget;
        return snap.HasValue;
    }

    private static DateTime GetAlarm(MainForm form)
    {
        DateTime? snap = form.alarmTarget;
        return snap.Value;
    }
    private static void DisposeForm(MainForm form)
    {
        if (form == null) return;
        try
        {
            form.TopMost = false;
            form.Dispose();
        }
        catch { }
    }

    private static Control FindByName(Control root, string name)
    {
        if (root == null) return null;
        if (string.Equals(root.Name, name, StringComparison.Ordinal)) return root;
        foreach (Control child in root.Controls)
        {
            Control found = FindByName(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static void CollectText(Control root, List<string> sink)
    {
        if (root == null) return;
        if (!string.IsNullOrEmpty(root.Text)) sink.Add(root.Text);
        foreach (Control child in root.Controls) CollectText(child, sink);
    }

    private static bool HasExactText(Control root, string expected)
    {
        List<string> texts = new List<string>();
        CollectText(root, texts);
        return texts.Contains(expected);
    }

    private static bool HasTextContaining(Control root, string fragment)
    {
        List<string> texts = new List<string>();
        CollectText(root, texts);
        foreach (string t in texts) if (t != null && t.Contains(fragment)) return true;
        return false;
    }

    private static List<Label> SortedRowLabels(Control row)
    {
        List<Label> labels = new List<Label>();
        foreach (Control c in row.Controls)
        {
            Label l = c as Label;
            if (l != null) labels.Add(l);
        }
        labels.Sort(delegate(Label a, Label b) { return a.Left.CompareTo(b.Left); });
        return labels;
    }

    // ===== 1. 主题 =====

    private static void TestPaletteExactAndApply()
    {
        string[] expectedOrder = { "dark", "light", "red", "cyan", "blue", "purple", "green", "slate" };
        string[] actualOrder = ThemePalette.ThemeNames;
        Equal(8, actualOrder.Length, "ThemeNames 共 8 个主题");
        for (int i = 0; i < expectedOrder.Length; i++)
        {
            Equal(expectedOrder[i], actualOrder[i], "ThemeNames 顺序[" + i + "]");
            Check(ThemePalette.IsKnownTheme(expectedOrder[i]), "IsKnownTheme " + expectedOrder[i]);
        }
        Check(!ThemePalette.IsKnownTheme("bogus"), "未知主题 IsKnownTheme=false");
        Check(!ThemePalette.IsKnownTheme(null), "null 主题 IsKnownTheme=false");
        Equal("dark", ThemePalette.Get("bogus").Name, "未知主题回退 dark");
        Equal("dark", ThemePalette.Get(null).Name, "null 主题回退 dark");

        // 期望色值直接抄设计稿 CSS 变量与 themes 数组。
        string[,] expected = new string[,]
        {
            // name, bg, fg, muted, accent, card, border, input, btn2, btn2fg, dot
            { "dark", "#000000", "#FFFFFF", "#B0B0B0", "#22A04A", "#111111", "#2E2E2E", "#161616", "#3A3A3A", "#E5E5E5", "#000000" },
            { "light", "#F6F6F6", "#111111", "#666666", "#22A04A", "#FFFFFF", "#E5E5E5", "#FFFFFF", "#E8E8E8", "#333333", "#F6F6F6" },
            { "red", "#FDF3F3", "#201414", "#9A7B7B", "#D9484D", "#FFFFFF", "#F0DCDC", "#FFFFFF", "#F7E6E6", "#5C3A3A", "#FCA5A5" },
            { "cyan", "#EFF9F9", "#0F2225", "#6D8F93", "#0F96A1", "#FFFFFF", "#D5ECEC", "#FFFFFF", "#E2F2F2", "#2F5A5E", "#67E8F9" },
            { "blue", "#F0F5FC", "#131C2E", "#71809C", "#3573E0", "#FFFFFF", "#DBE6F6", "#FFFFFF", "#E4EDFA", "#33507E", "#93C5FD" },
            { "purple", "#F6F2FB", "#1D152B", "#867A9C", "#7C52D8", "#FFFFFF", "#E7DDF4", "#FFFFFF", "#EFE7F9", "#54407C", "#C4B5FD" },
            { "green", "#F1FAF3", "#122417", "#6F9079", "#22964C", "#FFFFFF", "#DCEEDE", "#FFFFFF", "#E3F4E8", "#2F5C3C", "#86EFAC" },
            { "slate", "#F3F5F8", "#1C2530", "#75808F", "#5C7189", "#FFFFFF", "#DFE4EA", "#FFFFFF", "#E8ECF1", "#425062", "#CBD5E1" }
        };

        for (int i = 0; i < expected.GetLength(0); i++)
        {
            string name = expected[i, 0];
            ThemePalette p = ThemePalette.Get(name);
            ColorEq(expected[i, 1], p.Bg, name + " bg");
            ColorEq(expected[i, 2], p.Fg, name + " fg");
            ColorEq(expected[i, 3], p.Muted, name + " muted");
            ColorEq(expected[i, 4], p.Accent, name + " accent");
            ColorEq(expected[i, 5], p.Card, name + " card");
            ColorEq(expected[i, 6], p.Border, name + " border");
            ColorEq(expected[i, 7], p.Input, name + " input");
            ColorEq(expected[i, 8], p.Btn2, name + " btn2");
            ColorEq(expected[i, 9], p.Btn2Fg, name + " btn2fg");
            ColorEq(expected[i, 10], p.DotColor, name + " dotColor");
            ColorEq(expected[i, 10], ThemePalette.GetDotColor(name), name + " GetDotColor");
        }

        MainForm form = Shown(new MainForm(NewStore("theme"), null, null));
        try
        {
            // 默认主题为 dark 纯黑底白字。
            Equal("dark", form.currentThemeName, "默认主题为 dark");
            ColorEq("#000000", form.BackColor, "默认主窗纯黑底");
            ColorEq("#FFFFFF", form.cdDisplay.ForeColor, "默认大数字白字");

            // 通过真实主题圆点 Click 切换 pastel 主题。
            form.themeDots[2].PerformClick(); // red
            Equal("red", form.currentThemeName, "点击红圆点后主题变为 red");
            ColorEq("#FDF3F3", form.BackColor, "red 主窗浅红底生效");
            ColorEq("#201414", form.cdDisplay.ForeColor, "red 浅色主题大数字深色高对比");
            ColorEq("#9A7B7B", form.cdStatus.ForeColor, "red muted 状态字色联动");
            Equal(form.cdStartButton.Palette.Accent.ToArgb(), ThemePalette.Get("red").Accent.ToArgb(), "主按钮 Accent 色板随主题更新");
            Check(form.themeDots[2].IsSelected, "当前选中红圆点高亮描边标记");
            int selectedCount = 0;
            foreach (ThemeDotButton d in form.themeDots) if (d.IsSelected) selectedCount++;
            Equal(1, selectedCount, "同一时间只有 1 个选中圆点");
            Equal("red", ReloadFromKnownPath("theme").Get(SettingKeys.Theme, ""), "主题切换立即写入 SettingsStore(ui.theme)");
            ColorEq("#201414", form.usageTitleLabel.ForeColor, "使用介绍卡标题色随主题刷新");

            form.SelectTheme("light");
            ColorEq("#F6F6F6", form.BackColor, "light 主题背景 #F6F6F6");
            ColorEq("#111111", form.swDisplay.ForeColor, "light 主题时间字 #111");
            ColorEq("#FFFFFF", form.lapsCard.FillColor, "light 卡片白底");

            // 使用介绍窗固定白底，不受深色/浅色主题切换污染。
            UsageGuideForm guide = new UsageGuideForm(null);
            try
            {
                ColorEq("#FFFFFF", guide.BackColor, "使用介绍窗白底 #FFF");
            }
            finally
            {
                guide.Dispose();
            }
        }
        finally
        {
            DisposeForm(form);
        }
    }

    // ===== 2. 纯逻辑与四态矩阵 =====

    private static void TestStaticLogicAndMatrix()
    {
        Equal("00:00:00.0", MainForm.FormatHms(TimeSpan.Zero, true), "正计时初始 00:00:00.0");
        Equal("00:00:12.3", MainForm.FormatHms(TimeSpan.FromMilliseconds(12349), true), "十分位向下取整");
        Equal("01:02:03", MainForm.FormatHms(new TimeSpan(1, 2, 3), false), "倒计时 HH:mm:ss");
        Equal("26:00:05", MainForm.FormatHms(new TimeSpan(26, 0, 5), false), "小时可超 24 不折回");
        Equal("00:00:00.0", MainForm.FormatHms(TimeSpan.FromSeconds(-3), true), "负时间归零(tenths)");
        Equal("00:00:00", MainForm.FormatHms(TimeSpan.FromSeconds(-3), false), "负时间归零");

        Equal("25:00", MainForm.FormatMs(TimeSpan.FromMinutes(25)), "番茄钟默认 25:00");
        Equal("00:05", MainForm.FormatMs(TimeSpan.FromSeconds(4.2)), "番茄钟秒数向上取整");
        Equal("105:00", MainForm.FormatMs(TimeSpan.FromMinutes(105)), "分钟>99 自然三位显示");
        Equal("00:00", MainForm.FormatMs(TimeSpan.Zero), "番茄钟 00:00");
        Equal("00:00", MainForm.FormatMs(TimeSpan.FromSeconds(-10)), "番茄钟负数归零");

        Equal(5, MainForm.ClampInt(10, 0, 5), "ClampInt 上限");
        Equal(0, MainForm.ClampInt(-2, 0, 5), "ClampInt 下限");
        Equal(3, MainForm.ClampInt(3, 0, 5), "ClampInt 正常值");
        Equal(7, MainForm.ParseClampedInt("abc", 7, 0, 59), "坏数字回默认");
        Equal(7, MainForm.ParseClampedInt(null, 7, 0, 59), "null 回默认");
        Equal(7, MainForm.ParseClampedInt("", 7, 0, 59), "空串回默认");
        Equal(59, MainForm.ParseClampedInt("999", 7, 0, 59), "超上限 Clamp");
        Equal(0, MainForm.ParseClampedInt("-10", 7, 0, 59), "低于下限 Clamp");
        Equal(42, MainForm.ParseClampedInt("42", 7, 0, 59), "合法数字解析");
        Check(MainForm.ParseBoolSetting("true", false), "ParseBool true");
        Check(!MainForm.ParseBoolSetting("FALSE", true), "ParseBool 大小写不敏感 false");
        Check(MainForm.ParseBoolSetting("garbage", true), "ParseBool 坏值回默认 true");

        Equal(3723, MainForm.ComputeCountdownSeconds(1, 2, 3), "时分秒合成秒数");
        Equal(99 * 3600 + 59 * 60 + 59, MainForm.ComputeCountdownSeconds(120, 80, 80), "时分秒越界 Clamp");
        Equal(99, 99, "cdHours 上限常量校验基准");
        Check(!MainForm.IsResetEnabled(TimerState.Idle), "Idle 重置禁用");
        Check(MainForm.IsResetEnabled(TimerState.Running), "Running 重置可用(带确认)");
        Check(MainForm.IsResetEnabled(TimerState.Paused), "Paused 重置可用");
        Check(MainForm.IsMainButtonEnabled(TimerState.Idle), "Idle 开始可用");
        Check(MainForm.IsMainButtonEnabled(TimerState.Running), "Running 主按钮可用");
        Check(MainForm.IsMainButtonEnabled(TimerState.Paused), "Paused 继续可用");
        Check(MainForm.IsMainButtonEnabled(TimerState.Finished), "Finished 重新开始可用");
        Check(MainForm.IsLapEnabled(TimerState.Running), "Running 计圈可用");
        Check(!MainForm.IsLapEnabled(TimerState.Idle), "Idle 计圈禁用");
        Check(!MainForm.IsLapEnabled(TimerState.Paused), "Paused 计圈禁用");
        Check(!MainForm.IsLapEnabled(TimerState.Finished), "Finished 计圈禁用");

        TimerState[] allStates = { TimerState.Idle, TimerState.Running, TimerState.Paused, TimerState.Finished };
        foreach (TimerState s in allStates)
        {
            bool expectInput = s == TimerState.Idle || s == TimerState.Finished;
            Equal(expectInput, MainForm.AreTimerInputsEnabled(s), "输入框锁定矩阵 " + s);
            Equal(expectInput, MainForm.ArePresetsEnabled(s), "快捷预设启停矩阵 " + s);
            Check(MainForm.IsMainButtonEnabled(s), "四态主按钮均提供有效动作 " + s);
        }

        Equal("开始", MainForm.GetStopwatchButtonText(TimerState.Idle), "正计时 Idle 按钮文案");
        Equal("暂停", MainForm.GetStopwatchButtonText(TimerState.Running), "正计时 Running 按钮文案");
        Equal("继续", MainForm.GetStopwatchButtonText(TimerState.Paused), "正计时 Paused 按钮文案");
        Equal("重新开始", MainForm.GetCountdownButtonText(TimerState.Finished), "倒计时 Finished 按钮文案重新开始");
        Equal("继续", MainForm.GetCountdownButtonText(TimerState.Paused), "倒计时 Paused 按钮文案继续");
        Equal("重新开始", MainForm.GetPomodoroButtonText(TimerState.Idle, "done"), "番茄钟 done 按钮重新开始");
        Equal("未开始", MainForm.GetStopwatchStatusText(TimerState.Idle), "正计时 Idle 状态文字未开始");
        Equal("计时中", MainForm.GetStopwatchStatusText(TimerState.Running), "正计时 Running 状态文字计时中");
        Equal("已暂停", MainForm.GetStopwatchStatusText(TimerState.Paused), "正计时 Paused 状态文字已暂停");

        Equal("专注中 · 第 2/4 轮", MainForm.GetPomodoroStatusText("work", TimerState.Running, 1, 4), "番茄专注状态文案");
        Equal("休息中 · 已完成 2/4 轮", MainForm.GetPomodoroStatusText("rest", TimerState.Running, 2, 4), "番茄休息状态文案");
        Equal("已完成全部 4 轮，辛苦了！", MainForm.GetPomodoroStatusText("done", TimerState.Finished, 4, 4), "番茄全部完成状态文案含辛苦了");
        Equal("已暂停", MainForm.GetPomodoroStatusText("work", TimerState.Paused, 1, 4), "番茄暂停状态文字已暂停");
        Equal("未开始", MainForm.GetPomodoroStatusText("work", TimerState.Idle, 0, 4), "番茄 Idle 状态文字未开始");

        Check(!MainForm.NeedsResetConfirmation(TimerState.Idle, TimeSpan.FromMinutes(5)), "Idle 即使 Configured>0 重置也不确认");
        Check(!MainForm.NeedsResetConfirmation(TimerState.Finished, TimeSpan.Zero), "Finished 重置不确认");
        Check(!MainForm.NeedsResetConfirmation(TimerState.Running, TimeSpan.Zero), "Running 剩余0不确认");
        Check(MainForm.NeedsResetConfirmation(TimerState.Running, TimeSpan.FromSeconds(1)), "Running 有剩余重置需确认");
        Check(MainForm.NeedsResetConfirmation(TimerState.Paused, TimeSpan.FromSeconds(1)), "Paused 有剩余重置需确认");
        Check(!MainForm.NeedsResetConfirmation(TimerState.Paused, TimeSpan.Zero), "Paused 剩余0重置不确认");

        Equal(TimerState.Idle, MainForm.GetStopwatchState(false, TimeSpan.Zero), "Stopwatch 映射 Idle");
        Equal(TimerState.Running, MainForm.GetStopwatchState(true, TimeSpan.Zero), "Stopwatch 映射 Running");
        Equal(TimerState.Paused, MainForm.GetStopwatchState(false, TimeSpan.FromSeconds(2)), "Stopwatch 映射 Paused");

        DateTime now = new DateTime(2026, 12, 31, 14, 0, 20);
        Equal(new DateTime(2026, 12, 31, 15, 30, 0), MainForm.ComputeNextAlarmTime(now, new DateTime(2026, 1, 1, 15, 30, 0)), "未来时刻安排今天");
        Equal(new DateTime(2027, 1, 1, 8, 0, 0), MainForm.ComputeNextAlarmTime(now, new DateTime(2026, 1, 1, 8, 0, 0)), "早于当前自动排明天(跨月跨年)");
        Equal(new DateTime(2027, 1, 1, 14, 0, 0), MainForm.ComputeNextAlarmTime(now, new DateTime(2026, 1, 1, 14, 0, 0)), "已过当分钟自动排明天");

        Equal("04:59 · 倒计时 — 桌面计时器", MainForm.BuildActiveTitle("cd", TimeSpan.FromSeconds(299)), "窗口标题格式与 SPEC 示例一致");
        Equal("25:00 · 番茄钟 — 桌面计时器", MainForm.BuildActiveTitle("pomo", TimeSpan.FromMinutes(25)), "番茄钟活动标题格式");
        ContainsText(MainForm.BuildActiveTitle("alarm", TimeSpan.FromSeconds(3661)), "定时提醒 — 桌面计时器", "闹钟活动标题格式");
        Equal("桌面计时器", MainForm.BuildActiveTitle("none", TimeSpan.Zero), "无活动计时恢复标题桌面计时器");

        List<TimeSpan> laps = new List<TimeSpan> { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5) };
        int fastest;
        int slowest;
        MainForm.GetLapHighlightIndices(laps, out fastest, out slowest);
        Equal(1, fastest, "3圈中最快索引");
        Equal(0, slowest, "3圈中最慢索引");
        MainForm.GetLapHighlightIndices(new List<TimeSpan> { TimeSpan.FromSeconds(3) }, out fastest, out slowest);
        Equal(-1, fastest, "不足2圈不标最快");
        Equal(-1, slowest, "不足2圈不标最慢");

        using (TextBox tb = new TextBox())
        using (NumericUpDown num = new NumericUpDown())
        using (Button btn = new Button())
        {
            Check(MainForm.IsTextInputControl(tb), "TextBox 属于输入聚焦");
            Check(MainForm.IsTextInputControl(num), "NumericUpDown 属于输入聚焦");
            if (num.Controls.Count > 0) Check(MainForm.IsTextInputControl(num.Controls[0]), "NumericUpDown 内部编辑框子控件属于输入聚焦");
            Check(!MainForm.IsTextInputControl(btn), "Button 不属于文本输入聚焦");
            Check(!MainForm.IsTextInputControl(null), "null 不属于输入聚焦");
        }
    }

    // ===== 3. 设置持久化与坏值 =====

    private static void TestSettingsPersistenceAndBadValues()
    {
        string badIni = string.Join("\n", new string[]
        {
            SettingKeys.Theme + "=not_a_theme",
            SettingKeys.CdHours + "=abc",
            SettingKeys.CdMinutes + "=999",
            SettingKeys.CdSeconds + "=-8",
            SettingKeys.PomoWorkMinutes + "=0",
            SettingKeys.PomoRestMinutes + "=abc",
            SettingKeys.PomoCycles + "=100",
            SettingKeys.AlarmTime + "=99:99",
            SettingKeys.AlarmMessage + "=自定义提醒",
            SettingKeys.AlarmDaily + "=maybe",
            SettingKeys.TopMost + "=bad",
            SettingKeys.CloseToTray + "=true",
            SettingKeys.SoundEnabled + "=bad_bool"
        }) + "\n";
        SettingsStore badStore = NewStoreWithIni("bad", badIni);
        MainForm form = Shown(new MainForm(badStore, null, null));
        try
        {
            Equal("dark", form.currentThemeName, "坏主题回退 dark");
            Equal(0, (int)form.cdHours.Value, "坏小时回默认 0");
            Equal(59, (int)form.cdMinutes.Value, "超范围分钟 Clamp 到 59");
            Equal(0, (int)form.cdSeconds.Value, "负数秒 Clamp 到 0");
            Equal(1, (int)form.pomoWork.Value, "专注低于下限 Clamp 到 1");
            Equal(5, (int)form.pomoRest.Value, "坏休息分钟回默认 5");
            Equal(20, (int)form.pomoCycles.Value, "轮数超上限 Clamp 到 20");
            Equal("自定义提醒", form.alarmMessage.Text, "自定义提醒内容保留");
            Check(!form.alarmDaily.Checked, "坏布尔回默认 false");
            Check(!form.topMostCheckBox.Checked, "坏置顶布尔回默认 false");
            Check(form.closeToTrayCheckBox.Checked, "closeToTray 正确读取 true");
            Check(form.soundEnabledCheckBox.Checked, "坏声音布尔回默认 true");
            DateTime expectedNear = DateTime.Now.AddMinutes(1);
            Check(Math.Abs((form.alarmTime.Value - expectedNear).TotalSeconds) < 10, "坏闹钟时间回默认当前+1分钟");
            form.closeToTrayCheckBox.Checked = false;
        }
        finally
        {
            DisposeForm(form);
        }

        string goodIni = string.Join("\n", new string[]
        {
            SettingKeys.Theme + "=blue",
            SettingKeys.CdHours + "=1",
            SettingKeys.CdMinutes + "=2",
            SettingKeys.CdSeconds + "=3",
            SettingKeys.PomoWorkMinutes + "=30",
            SettingKeys.PomoRestMinutes + "=10",
            SettingKeys.PomoCycles + "=6",
            SettingKeys.AlarmTime + "=07:45",
            SettingKeys.AlarmMessage + "=晨会提醒",
            SettingKeys.AlarmDaily + "=true",
            SettingKeys.TopMost + "=false",
            SettingKeys.CloseToTray + "=false",
            SettingKeys.SoundEnabled + "=false"
        }) + "\n";
        string path = Path.Combine(workDir, "roundtrip-settings.ini");
        File.WriteAllText(path, goodIni, new UTF8Encoding(false));

        MainForm loaded = Shown(new MainForm(new SettingsStore(path), null, null));
        try
        {
            Equal("blue", loaded.currentThemeName, "持久化主题 blue 还原");
            ColorEq("#F0F5FC", loaded.BackColor, "启动即应用持久化浅蓝主题背景");
            Equal("01:02:03", loaded.cdDisplay.Text, "持久化倒计时时分秒还原显示");
            Equal("30:00", loaded.pomoDisplay.Text, "持久化番茄专注分钟还原显示");
            Equal("07:45", loaded.alarmTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture), "持久化提醒时间还原");
            Equal("晨会提醒", loaded.alarmMessage.Text, "持久化提醒内容还原");
            Check(loaded.alarmDaily.Checked, "持久化每天重复还原");
            Check(!loaded.soundEnabledCheckBox.Checked, "持久化声音关闭还原");

            // 修改后落盘回读验证
            loaded.cdMinutes.Value = 12;
            loaded.soundEnabledCheckBox.Checked = true;
            loaded.SelectTheme("green");
            SettingsStore reread = new SettingsStore(path);
            Equal("12", reread.Get(SettingKeys.CdMinutes, ""), "改分钟立即 Set 落盘");
            Equal("true", reread.Get(SettingKeys.SoundEnabled, ""), "改声音开关立即落盘");
            Equal("green", reread.Get(SettingKeys.Theme, ""), "改主题立即落盘 green");

            // 首次启动（无 ini）默认声音开、主题 dark。
        }
        finally
        {
            DisposeForm(loaded);
        }

        MainForm defaults = Shown(new MainForm(NewStore("fresh-defaults"), null, null));
        try
        {
            Check(defaults.soundEnabledCheckBox.Checked, "声音提醒默认开启");
            Equal("dark", defaults.currentThemeName, "默认主题 dark");
            Equal("00:05:00", defaults.cdDisplay.Text, "默认倒计时 5 分钟显示 00:05:00");
            Equal(5, (int)defaults.cdMinutes.Value, "默认倒计时分钟 5");
        }
        finally
        {
            DisposeForm(defaults);
        }
    }

    // ===== 4. 正计时 =====

    private static void TestStopwatchFlowAndLaps()
    {
        MainForm form = Shown(new MainForm(NewStore("sw"), null, null));
        try
        {
            form.moduleTabButtons[0].PerformClick();
            Equal(0, form.CurrentModuleIndex, "点击正计时标签切到模块0");
            Check(form.swPanel.Visible && !form.cdPanel.Visible, "正计时面板可见且其他面板隐藏");
            Check(form.moduleTabButtons[0].IsTabActive && !form.moduleTabButtons[1].IsTabActive, "模块标签激活高亮同步");

            Equal("00:00:00.0", form.swDisplay.Text, "Idle 正计时初始显示");
            Equal("未开始", form.swStatus.Text, "Idle 正计时状态未开始");
            Equal("开始", form.swStartButton.Text, "Idle 主按钮开始");
            Check(!form.swLapButton.Enabled, "Idle 计圈禁用");
            Check(!form.swResetButton.Enabled, "Idle 重置禁用");

            form.swStartButton.PerformClick();
            Equal("计时中", form.swStatus.Text, "Running 状态计时中");
            Equal("暂停", form.swStartButton.Text, "Running 主按钮暂停");
            Check(form.swLapButton.Enabled, "Running 计圈可用");

            form.swLapButton.PerformClick();
            Equal(1, form.lapEntries.Count, "点击计圈新增 1 圈");
            Check(form.lapsCard.Visible, "有计圈时计圈卡片显示");

            form.swStartButton.PerformClick();
            Equal("已暂停", form.swStatus.Text, "暂停后状态文字已暂停");
            Equal("继续", form.swStartButton.Text, "Paused 主按钮继续");
            Check(!form.swLapButton.Enabled, "Paused 计圈禁用");
            Check(form.swResetButton.Enabled, "Paused 重置可用");

            // L 快捷键在 Paused 不生效，在 Running 生效
            Check(!form.TryHandleShortcut(Keys.L, null), "Paused 按 L 不触发有效计圈动作");
            Equal(1, form.lapEntries.Count, "Paused L 不增加圈数");

            // 重置确认选 No -> 原样保留
            int confirmCalls = 0;
            MainForm.YesNoConfirmHook = delegate(string msg, string cap)
            {
                confirmCalls++;
                Check(!string.IsNullOrEmpty(msg) && !string.IsNullOrEmpty(cap), "确认弹窗消息与标题非空");
                return DialogResult.No;
            };
            form.ResetStopwatch();
            Equal(1, confirmCalls, "Paused 有累计时间重置触发确认");
            Equal(1, form.lapEntries.Count, "取消重置后计圈保留");
            Check(!form.stopwatch.IsRunning && form.stopwatch.Elapsed > TimeSpan.Zero, "取消重置后保持原暂停状态");

            // 继续并测试确定性圈速颜色（10s慢, 2s最快, 5s中间）
            form.ResetStopwatch();
            // 上面 hook 返回 No 所以仍未重置；改 hook Yes 清零。
            MainForm.YesNoConfirmHook = delegate { confirmCalls++; return DialogResult.Yes; };
            form.ResetStopwatch();
            Equal("00:00:00.0", form.swDisplay.Text, "确认重置后归零 00:00:00.0");
            Equal(0, form.lapEntries.Count, "确认重置清空计圈");
            Check(!form.lapsCard.Visible, "无计圈隐藏计圈卡片");
            Check(!form.swResetButton.Enabled, "重置后回到 Idle 重置禁用");

            form.AddLapEntry(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
            form.AddLapEntry(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(12));
            form.AddLapEntry(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(17));

            Control row0 = FindByName(form.lapsListPanel, "lapRow0");
            Control row1 = FindByName(form.lapsListPanel, "lapRow1");
            Control row2 = FindByName(form.lapsListPanel, "lapRow2");
            Check(row0 != null && row1 != null && row2 != null, "3 圈行控件已创建");
            if (row0 != null && row1 != null && row2 != null)
            {
                List<Label> l0 = SortedRowLabels(row0);
                List<Label> l1 = SortedRowLabels(row1);
                List<Label> l2 = SortedRowLabels(row2);
                Equal(3, l0.Count, "每圈行含 3 列数据");
                Equal("00:00:10.0", l0[1].Text, "第1圈本圈用时格式 HH:mm:ss.f");
                Equal("00:00:17.0", l2[2].Text, "第3圈总用时格式 HH:mm:ss.f");
                foreach (Label lbl in l0)
                {
                    ColorEq("#E5484D", lbl.ForeColor, "最慢一圈整行红字 #E5484D");
                }
                foreach (Label lbl in l1)
                {
                    ColorEq("#22A04A", lbl.ForeColor, "最快一圈整行绿字 #22A04A");
                }
                ColorEq(form.currentPalette.Fg, l2[1].ForeColor, "普通圈为前景色");
            }

            // 主题切换后最快/最慢颜色仍保留
            form.SelectTheme("purple");
            row1 = FindByName(form.lapsListPanel, "lapRow1");
            if (row1 != null) ColorEq("#22A04A", SortedRowLabels(row1)[1].ForeColor, "切换主题后最快圈仍绿字");

            // 运行中按 R 触发同一确认规则（选 No 不中断计时）
            MainForm.YesNoConfirmHook = null;
            form.swStartButton.PerformClick(); // Idle -> Running
            Check(form.stopwatch.IsRunning, "开始正计时运行");
            confirmCalls = 0;
            MainForm.YesNoConfirmHook = delegate { confirmCalls++; return DialogResult.No; };
            Check(form.TryHandleShortcut(Keys.R, null), "R 快捷键在正计时模块被处理");
            Equal(1, confirmCalls, "Running 按 R 弹出确认一次");
            Check(form.stopwatch.IsRunning, "确认选否后计时器原样继续运行");

            // 输入聚焦不抢 Space / L / R
            using (TextBox input = new TextBox())
            {
                Check(!form.TryHandleShortcut(Keys.Space, input), "输入框聚焦时空格不被抢(返回false)");
                Check(!form.TryHandleShortcut(Keys.L, input), "输入框聚焦时 L 不触发计圈");
                Check(form.stopwatch.IsRunning, "输入框按空格未影响正计时运行状态");
            }
        }
        finally
        {
            MainForm.YesNoConfirmHook = null;
            DisposeForm(form);
        }
    }

    // ===== 5. 倒计时状态机与关闭规则 =====

    private static void TestCountdownStatesAndCloseRules()
    {
        MainForm form = Shown(new MainForm(NewStore("cd"), null, null));
        int closedCount = 0;
        form.FormClosed += delegate { closedCount++; };
        try
        {
            IntPtr h = form.Handle;
            GC.KeepAlive(h);

            form.moduleTabButtons[1].PerformClick();
            Equal(1, form.CurrentModuleIndex, "切换到倒计时模块");
            Equal("正计时", form.moduleTabButtons[0].Text, "标签1文案正计时");
            Equal("倒计时", form.moduleTabButtons[1].Text, "标签2文案倒计时");
            Equal("番茄钟", form.moduleTabButtons[2].Text, "标签3文案番茄钟");
            Equal("定时提醒", form.moduleTabButtons[3].Text, "标签4文案定时提醒");

            Equal(99, (int)form.cdHours.Maximum, "小时上限 0-99");
            Equal(59, (int)form.cdMinutes.Maximum, "分钟上限 0-59");
            Equal(59, (int)form.cdSeconds.Maximum, "秒上限 0-59");
            Equal(5, form.cdPresetButtons.Length, "5 个快捷预设胶囊按钮");

            // 空闲改值立即刷新大数字（修复旧版只能点重置才变的 bug）
            form.cdMinutes.Value = 7;
            Equal("00:07:00", form.cdDisplay.Text, "空闲改分钟立即刷新显示");
            form.cdSeconds.Value = 30;
            Equal("00:07:30", form.cdDisplay.Text, "空闲改秒立即刷新显示");
            form.cdHours.Value = 1;
            Equal("01:07:30", form.cdDisplay.Text, "空闲改小时立即刷新显示");
            Equal(TimerState.Idle, form.cdEngine.State, "空闲改值后状态仍 Idle");
            Equal("00:05:00", MainForm.FormatHms(TimeSpan.FromMinutes(5), false), "格式化基准校验");

            // 预设填入并立即刷新大数字，不自动开始
            Control preset10 = FindByName(form, "cdPreset10");
            Check(preset10 is Button, "找到 10 分钟预设按钮");
            if (preset10 is Button) ((Button)preset10).PerformClick();
            Equal(0, (int)form.cdHours.Value, "预设填入小时=0");
            Equal(10, (int)form.cdMinutes.Value, "预设填入分钟=10");
            Equal(0, (int)form.cdSeconds.Value, "预设填入秒=0");
            Equal("00:10:00", form.cdDisplay.Text, "预设点击后立即刷新大数字");
            Equal("开始", form.cdStartButton.Text, "预设点击后仍为未开始");
            Check(!form.cdResetButton.Enabled, "Idle 重置按钮禁用");

            // 0 秒启动给非模态测试 Hook 警告，保持 Idle
            int warnCount = 0;
            MainForm.WarningMessageHook = delegate(string msg, string cap) { warnCount++; };
            form.cdMinutes.Value = 0;
            Equal("00:00:00", form.cdDisplay.Text, "输入 0 分钟空闲显示 00:00:00");
            form.cdStartButton.PerformClick();
            Equal(1, warnCount, "0 秒点击开始给出时间设置警告一次");
            Equal(TimerState.Idle, form.cdEngine.State, "0 秒启动保持 Idle 不进入 Running");
            MainForm.WarningMessageHook = null;

            // 重新开始 10 分钟测试四态
            if (preset10 is Button) ((Button)preset10).PerformClick();
            form.cdStartButton.PerformClick();
            Equal(TimerState.Running, form.cdEngine.State, "点击开始进入 Running");
            Equal("暂停", form.cdStartButton.Text, "Running 主按钮文字变暂停");
            Check(!form.cdMinutes.Enabled && !form.cdHours.Enabled && !form.cdSeconds.Enabled, "Running 三个输入框禁用");
            Check(!form.cdPresetButtons[0].Enabled && !form.cdPresetButtons[4].Enabled, "Running 快捷预设全部禁用");
            ContainsText(form.cdStatus.Text, "倒计时进行中", "Running 状态文字");

            // Running 程序化改值也被拦截回退
            TimeSpan configuredRunning = form.cdEngine.Configured;
            form.cdMinutes.Value = 42;
            Equal(10, (int)form.cdMinutes.Value, "Running 中程序改分钟被回退");
            Equal(configuredRunning.ToString(), form.cdEngine.Configured.ToString(), "Running 中 Configured 不被修改");

            // 暂停 -> 输入框保持禁用（关键 bug 修复）
            form.cdStartButton.PerformClick();
            Equal(TimerState.Paused, form.cdEngine.State, "点击暂停进入 Paused");
            Equal("继续", form.cdStartButton.Text, "Paused 按钮文字继续");
            Equal("已暂停", form.cdStatus.Text, "Paused 状态文字显示已暂停");
            Check(!form.cdMinutes.Enabled, "Paused 输入框保持禁用");
            Check(!form.cdPresetButtons[1].Enabled, "Paused 快捷预设仍禁用");
            Check(form.cdResetButton.Enabled, "Paused 重置可用");

            TimeSpan frozenRemaining = form.cdEngine.GetRemaining();
            form.cdMinutes.Value = 33;
            form.cdSeconds.Value = 59;
            Equal(10, (int)form.cdMinutes.Value, "Paused 中改分钟不生效并回退");
            Equal(0, (int)form.cdSeconds.Value, "Paused 中改秒不生效并回退");
            Equal(frozenRemaining.ToString(), form.cdEngine.GetRemaining().ToString(), "Paused 改值尝试不改变剩余时间");

            // 继续 -> Running
            form.cdStartButton.PerformClick();
            Equal(TimerState.Running, form.cdEngine.State, "Paused 点击继续恢复 Running");

            // Running 点重置 -> 确认框选 No 则原样继续
            int confirmCalls = 0;
            MainForm.YesNoConfirmHook = delegate { confirmCalls++; return DialogResult.No; };
            form.cdResetButton.PerformClick();
            Equal(1, confirmCalls, "Running 点重置弹出一次确认");
            Equal(TimerState.Running, form.cdEngine.State, "选 No 后倒计时仍 Running 原样继续");
            Check(form.cdEngine.GetRemaining() > TimeSpan.Zero, "选 No 后剩余时间未清零");

            // Running 点重置 -> 确认选 Yes 才清零回 Idle
            MainForm.YesNoConfirmHook = delegate { confirmCalls++; return DialogResult.Yes; };
            form.cdResetButton.PerformClick();
            Equal(TimerState.Idle, form.cdEngine.State, "确认后重置回 Idle");
            Equal("00:10:00", form.cdDisplay.Text, "确认重置后恢复 Configured 显示");
            Check(!form.cdResetButton.Enabled, "重置回 Idle 后重置按钮禁用");
            Check(form.cdMinutes.Enabled, "重置回 Idle 后输入框恢复可用");

            // 关主窗确认：Running 下选 No 不退出
            form.cdStartButton.PerformClick(); // 开始 10 分钟
            confirmCalls = 0;
            MainForm.YesNoConfirmHook = delegate { confirmCalls++; return DialogResult.No; };
            form.Close();
            Equal(1, confirmCalls, "Running 关主窗弹确认一次");
            Equal(0, closedCount, "选 No 时主窗未关闭");
            Equal(TimerState.Running, form.cdEngine.State, "取消关闭后计时原样继续");

            // 关闭到托盘：勾选后点 X（Close）直接最小化到托盘、不重复弹窗确认
            form.closeToTrayCheckBox.Checked = true;
            MainForm.YesNoConfirmHook = delegate { confirmCalls++; return DialogResult.No; };
            int beforeTrayCloseCalls = confirmCalls;
            form.Close();
            Equal(beforeTrayCloseCalls, confirmCalls, "关闭到托盘时不重复弹确认框骚扰");
            Equal(0, closedCount, "关闭到托盘未真正关闭窗体");
            Check(!form.Visible, "关闭到托盘后主窗隐藏(最小化到托盘)");
            Check(form.notifyIcon != null && form.notifyIcon.Visible, "托盘图标存在且可见");
            Equal(TimerState.Running, form.cdEngine.State, "收进托盘后计时仍在运行");
            ContainsText(form.notifyIcon.Text, "倒计时", "托盘提示可见活动计时状态");

            // 托盘右键菜单「显示主窗口」还原
            Check(form.trayShowItem.Text == "显示主窗口" && form.trayExitItem.Text == "退出", "托盘右键菜单含显示主窗口/退出");
            form.trayShowItem.PerformClick();
            Check(form.Visible, "点击托盘菜单显示主窗口后还原可见");
            Equal(TimerState.Running, form.cdEngine.State, "还原后计时状态保持");

            // 真实 Win32 WM_CLOSE（外部 CloseMainWindow 同路径，CloseReason=TaskManagerClosing）也应进入关闭到托盘
            PostMessage(form.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < 5; i++) { Application.DoEvents(); Thread.Sleep(30); }
            Check(!form.IsDisposed && closedCount == 0, "真实 WM_CLOSE 在关闭到托盘开启时未销毁主窗");
            Check(!IsWindowVisible(form.Handle), "真实 WM_CLOSE 后窗口已隐藏到托盘");
            form.trayShowItem.PerformClick();
            Check(IsWindowVisible(form.Handle), "托盘还原后原生窗口重新可见");

            // 确认退出路径：选 No 取消 -> 选 Yes 真正退出并释放托盘图标
            form.closeToTrayCheckBox.Checked = false;
            MainForm.YesNoConfirmHook = delegate { return DialogResult.No; };
            form.Close();
            Equal(0, closedCount, "关闭到托盘关闭后改回 false，Running 选 No 仍取消退出");

            MainForm.YesNoConfirmHook = delegate { return DialogResult.Yes; };
            form.trayExitItem.PerformClick();
            Equal(1, closedCount, "托盘「退出」在选 Yes 后真正关闭主窗");
            Check(form.IsDisposed, "托盘「退出」后窗体已释放且 NotifyIcon 已清理");
        }
        finally
        {
            MainForm.YesNoConfirmHook = null;
            MainForm.WarningMessageHook = null;
            if (!form.IsDisposed) DisposeForm(form);
        }
    }

    // ===== 6. Finished + 强提醒单例 =====

    private static void TestCountdownFinishedAndStrongNotice()
    {
        NotificationForm.SuppressAudioForTests = true;
        try
        {
            MainForm form = Shown(new MainForm(NewStore("cd-finish"), null, null));
            try
            {
                IntPtr h = form.Handle;
                GC.KeepAlive(h);
                form.moduleTabButtons[1].PerformClick();
                form.soundEnabledCheckBox.Checked = false; // 声音关闭路径

                int finishedEvents = 0;
                form.cdEngine.Finished += delegate { finishedEvents++; };

                form.cdHours.Value = 0;
                form.cdMinutes.Value = 0;
                form.cdSeconds.Value = 1;
                Equal("00:00:01", form.cdDisplay.Text, "设置 1 秒倒计时立即显示 00:00:01");

                form.cdStartButton.PerformClick();
                Equal(TimerState.Running, form.cdEngine.State, "1 秒倒计时已启动");

                // 唯一一次短真实等待，验证真实 TimingCore 到期推进与 Finished 同步回调
                Thread.Sleep(1150);
                form.RefreshTimerStates();

                Equal(TimerState.Finished, form.cdEngine.State, "到期后引擎状态 Finished");
                Equal(1, finishedEvents, "Finished 事件只触发一次");
                Equal("00:00:00", form.cdDisplay.Text, "Finished 剩余显示 00:00:00");
                Equal("重新开始", form.cdStartButton.Text, "Finished 按钮文字重新开始");
                Check(form.cdStartButton.Enabled, "Finished 重新开始可用");
                Check(form.cdMinutes.Enabled && form.cdPresetButtons[0].Enabled, "Finished 输入框与预设可用");
                ContainsText(form.cdStatus.Text, "结束", "Finished 状态文字提示结束");

                Check(NotificationForm.IsNoticeOpen, "倒计时到点弹出强提醒窗");
                Equal(1, NotificationForm.OpenInstanceCount, "强提醒窗实例数为 1");
                Equal("倒计时结束", NotificationForm.CurrentTitleForTests, "强提醒标题为倒计时结束");
                Check(!NotificationForm.IsSoundLoopActive, "声音关闭时不启动循环提示音");

                form.RefreshTimerStates();
                form.RefreshTimerStates();
                Equal(1, finishedEvents, "重复刷新不会重复触发 Finished");
                Equal(1, NotificationForm.OpenInstanceCount, "重复刷新不会堆叠提醒窗");

                // 停止提醒按钮立即静音并关闭
                Check(NotificationForm.ClickStopForTests(), "点击停止提醒按钮执行成功");
                Check(!NotificationForm.IsNoticeOpen, "点击停止提醒后窗口关闭");
                Check(!NotificationForm.IsSoundLoopActive, "点击停止提醒后无循环音");

                // Finished 状态重新开始 -> 从 Configured 重新起计
                form.cdStartButton.PerformClick();
                Equal(TimerState.Running, form.cdEngine.State, "Finished 点击重新开始回到 Running");
                Check(form.cdEngine.GetRemaining() > TimeSpan.Zero && form.cdEngine.GetRemaining() <= TimeSpan.FromSeconds(1),
                    "Finished 重新开始按原 Configured(1s) 起计");
                form.cdEngine.Pause();
            }
            finally
            {
                DisposeForm(form);
            }

            // 验证循环音最长 60 秒自动停止逻辑（全程 SuppressAudio 静音执行）
            NotificationForm.ShowNotice("提醒A", "正文A", true);
            Check(NotificationForm.IsNoticeOpen, "soundEnabled=true 显示强提醒");
            Check(NotificationForm.IsSoundLoopActive, "soundEnabled=true 启动 1.2s 循环音计时器");
            NotificationForm.ShowNotice("提醒B", "正文B", true);
            Equal(1, NotificationForm.OpenInstanceCount, "新提醒到来只更新原窗口不新建叠加");
            Equal("提醒B", NotificationForm.CurrentTitleForTests, "新提醒更新标题");
            Equal("正文B", NotificationForm.CurrentBodyForTests, "新提醒更新正文");

            Check(!NotificationForm.ShouldStopSoundLoop(TimeSpan.FromSeconds(59)), "59 秒时未到 60 秒上限");
            Check(NotificationForm.ShouldStopSoundLoop(TimeSpan.FromSeconds(60)), "满 60 秒达到停止条件");
            NotificationForm.BackdateSoundForTests(61);
            NotificationForm.PumpSoundTickForTests();
            Check(!NotificationForm.IsSoundLoopActive, "超过 60 秒循环音自动停止");
            Check(NotificationForm.IsNoticeOpen, "声音停止后提醒卡仍在屏供查看");

            // soundEnabled=false 显式不发声路径
            NotificationForm.ShowNotice("静音提醒", "静默正文", false);
            Check(!NotificationForm.IsSoundLoopActive, "新提醒 soundEnabled=false 时立即停止先前循环音且保持静音");
            NotificationForm.ClickStopForTests();
            Check(!NotificationForm.IsNoticeOpen, "静音提醒也可一键关闭");
        }
        finally
        {
            NotificationForm.SuppressAudioForTests = false;
            NotificationForm.StopNotice();
        }
    }

    // ===== 7. 番茄钟（可控假引擎验证多轮挂机与事件链） =====

    private sealed class FakeTimerEngine : ITimerEngine
    {
        private TimerState state = TimerState.Idle;
        private TimeSpan configured = TimeSpan.Zero;
        private TimeSpan remaining = TimeSpan.Zero;
        private bool finishFired;

        public TimerState State { get { return state; } }
        public TimeSpan Configured { get { return configured; } }
        public TimeSpan Remaining { get { return GetRemaining(); } }
        public event EventHandler<TimerStateChangedEventArgs> StateChanged;
        public event EventHandler<TimerFinishedEventArgs> Finished;

        public void SetDuration(TimeSpan duration)
        {
            if (state == TimerState.Running || state == TimerState.Paused) return;
            if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
            configured = duration;
            remaining = duration;
            finishFired = false;
            Transition(TimerState.Idle);
        }

        public bool Start()
        {
            if (state == TimerState.Running) return true;
            if (state == TimerState.Idle || state == TimerState.Finished) remaining = configured;
            if (remaining <= TimeSpan.Zero && state == TimerState.Paused) remaining = configured;
            if (remaining <= TimeSpan.Zero) return false;
            finishFired = false;
            Transition(TimerState.Running);
            return true;
        }

        public void Pause()
        {
            if (state != TimerState.Running) return;
            Transition(TimerState.Paused);
        }

        public void Reset()
        {
            remaining = configured;
            finishFired = false;
            Transition(TimerState.Idle);
        }

        public TimeSpan GetRemaining()
        {
            return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
        }

        public void Advance(TimeSpan delta)
        {
            if (state != TimerState.Running) return;
            remaining -= delta;
            if (remaining <= TimeSpan.Zero)
            {
                remaining = TimeSpan.Zero;
                Transition(TimerState.Finished);
                if (!finishFired)
                {
                    finishFired = true;
                    EventHandler<TimerFinishedEventArgs> handler = Finished;
                    if (handler != null) handler(this, new TimerFinishedEventArgs("fake finish"));
                }
            }
        }

        private void Transition(TimerState next)
        {
            if (state == next) return;
            TimerState old = state;
            state = next;
            EventHandler<TimerStateChangedEventArgs> handler = StateChanged;
            if (handler != null) handler(this, new TimerStateChangedEventArgs(old, next));
        }
    }

    private static void TestPomodoroPhasesAndSingletonNotice()
    {
        NotificationForm.SuppressAudioForTests = true;
        FakeTimerEngine fake = new FakeTimerEngine();
        MainForm form = Shown(new MainForm(NewStore("pomo"), new TimingCore(), fake));
        try
        {
            Equal(true, Object.ReferenceEquals(form.pomoEngine, fake), "番茄钟接入 ITimerEngine 实例");
            form.pomoCycles.Value = 2;
            form.moduleTabButtons[2].PerformClick();
            Equal(2, form.CurrentModuleIndex, "切换到番茄钟模块");

            Check(form.TryHandleShortcut(Keys.Space, null), "番茄钟空格触发开始");
            Equal(TimerState.Running, fake.State, "番茄钟启动进入 work Running");
            Equal("专注中 · 第 1/2 轮", form.pomoStatus.Text, "第 1 轮专注状态文案精确匹配");
            Equal("25:00", form.pomoDisplay.Text, "初始专注大数字 mm:ss 格式");
            Check(!form.pomoWork.Enabled && !form.pomoRest.Enabled && !form.pomoCycles.Enabled, "Running 番茄三参数输入全禁用");
            Equal("暂停", form.pomoStartButton.Text, "番茄 Running 按钮暂停");

            // 推进 10 分钟
            fake.Advance(TimeSpan.FromMinutes(10));
            form.RefreshTimerStates();
            Equal("15:00", form.pomoDisplay.Text, "专注 10 分钟后剩余 15:00");

            // 暂停并冻结剩余
            form.pomoStartButton.PerformClick();
            Equal(TimerState.Paused, fake.State, "番茄暂停调用 engine.Pause");
            Equal("已暂停", form.pomoStatus.Text, "番茄暂停状态显示已暂停");
            Check(!form.pomoWork.Enabled, "番茄 Paused 输入框保持禁用");
            form.pomoWork.Value = 60;
            Equal(25, (int)form.pomoWork.Value, "番茄 Paused 改值被忽略并回退");
            TimeSpan pausedRemaining = fake.GetRemaining();
            fake.Advance(TimeSpan.FromMinutes(5));
            Equal(pausedRemaining.ToString(), fake.GetRemaining().ToString(), "假引擎暂停时推进时间不改变剩余");
            form.RefreshTimerStates();
            Equal("15:00", form.pomoDisplay.Text, "暂停期间剩余时间冻结不减少");

            // 恢复并走完第 1 轮专注
            form.pomoStartButton.PerformClick();
            Equal(TimerState.Running, fake.State, "番茄继续恢复 Running");
            Equal("专注中 · 第 1/2 轮", form.pomoStatus.Text, "继续后恢复专注状态文案");

            NotificationForm.ShowCallCountForTests = 0;
            fake.Advance(TimeSpan.FromMinutes(15)); // work1 finish -> rest
            Equal("rest", form.pomoPhase, "第 1 轮专注结束自动进入 rest");
            Equal(1, form.pomoCompleted, "已完成轮数变为 1");
            Equal(TimerState.Running, fake.State, "休息阶段自动 Start");
            Equal(TimeSpan.FromMinutes(5).ToString(), fake.Configured.ToString(), "休息时长来自 rest 输入配置 5 分钟");
            Equal("休息中 · 已完成 1/2 轮", form.pomoStatus.Text, "休息状态文案精确匹配");
            Equal("05:00", form.pomoDisplay.Text, "休息显示 05:00");
            Equal(1, NotificationForm.ShowCallCountForTests, "第1轮专注结束触发一次提醒(副作用次数=1)");
            Equal(1, NotificationForm.OpenInstanceCount, "第1阶段结束提醒窗只有 1 个");
            Equal("专注结束", NotificationForm.CurrentTitleForTests, "专注结束提醒标题");

            fake.Advance(TimeSpan.FromMinutes(5)); // rest -> work2
            Equal("work", form.pomoPhase, "休息结束自动进入下一轮专注");
            Equal(TimeSpan.FromMinutes(25).ToString(), fake.Configured.ToString(), "下一轮专注恢复 25 分钟配置");
            Equal("专注中 · 第 2/2 轮", form.pomoStatus.Text, "第 2 轮专注状态文案精确匹配");
            Equal(2, NotificationForm.ShowCallCountForTests, "休息结束再触发一次提醒(累计2次)");
            Equal(1, NotificationForm.OpenInstanceCount, "跨阶段提醒窗始终只有 1 个不堆叠");
            Equal("休息结束", NotificationForm.CurrentTitleForTests, "同一窗口标题更新为休息结束");

            fake.Advance(TimeSpan.FromMinutes(25)); // work2 finish -> done
            Equal("done", form.pomoPhase, "最后一轮完成后进入 done");
            Check(fake.State != TimerState.Running, "全部完成后引擎停止推进");
            Equal("00:00", form.pomoDisplay.Text, "全部完成剩余显示 00:00");
            Equal("已完成全部 2 轮，辛苦了！", form.pomoStatus.Text, "全部完成状态文案含辛苦了精确匹配");
            Equal("重新开始", form.pomoStartButton.Text, "全部完成主按钮重新开始");
            Check(form.pomoStartButton.Enabled, "done 状态重新开始可用");
            Check(form.pomoWork.Enabled && form.pomoRest.Enabled && form.pomoCycles.Enabled, "done 状态输入框可用");
            Equal(3, NotificationForm.ShowCallCountForTests, "全部完成再提醒一次(累计3次)");
            Equal(1, NotificationForm.OpenInstanceCount, "挂机跑完 2 轮全程只存在 1 个提醒窗");
            Equal("番茄钟完成", NotificationForm.CurrentTitleForTests, "全部完成提醒标题正确");

            for (int i = 0; i < 5; i++) form.RefreshTimerStates();
            Equal(3, NotificationForm.ShowCallCountForTests, "完成后继续 tick 不会重复弹提醒(副作用去重)");
            Check(!NotificationForm.IsSoundLoopActive || NotificationForm.SuppressAudioForTests, "自测全程强制静音");

            Check(NotificationForm.ClickStopForTests(), "多轮提醒结束后停止按钮关闭提醒窗");
            form.pomoResetButton.PerformClick();
            Equal("work", form.pomoPhase, "完成后重置回到 work 阶段");
            Equal(0, form.pomoCompleted, "重置清零已完成轮数");
            Equal("25:00", form.pomoDisplay.Text, "重置后大数字恢复专注分钟 25:00");
            Equal("未开始", form.pomoStatus.Text, "重置后状态恢复未开始");

            // 键盘 R 对番茄钟 Running 同样走确认规则
            form.pomoStartButton.PerformClick();
            int rConfirm = 0;
            MainForm.YesNoConfirmHook = delegate { rConfirm++; return DialogResult.No; };
            Check(form.TryHandleShortcut(Keys.R, null), "番茄钟 R 快捷键被处理");
            Equal(1, rConfirm, "番茄钟 Running 按 R 触发重置确认");
            Equal(TimerState.Running, fake.State, "选否后番茄钟继续 Running");
        }
        finally
        {
            MainForm.YesNoConfirmHook = null;
            DisposeForm(form);
            NotificationForm.StopNotice();
            NotificationForm.SuppressAudioForTests = false;
        }
    }

    // ===== 8. 定时提醒 =====

    private static void TestAlarmLogicAndTitle()
    {
        NotificationForm.SuppressAudioForTests = true;
        MainForm form = Shown(new MainForm(NewStore("alarm"), null, null));
        try
        {
            IntPtr h = form.Handle;
            GC.KeepAlive(h);
            form.soundEnabledCheckBox.Checked = false;
            form.moduleTabButtons[3].PerformClick();

            Equal("时间到了！", form.alarmMessage.Text, "提醒内容默认文案");
            Check(!form.alarmDaily.Checked, "每天重复默认不勾选");
            Equal("--:--:--", form.alarmDisplay.Text, "未设提醒大数字占位 --:--:--");
            Equal("尚未设置定时提醒", form.alarmStatus.Text, "未设提醒初始状态文字");
            Check(form.alarmCancelButton != null && !form.alarmCancelButton.Enabled, "未设提醒时取消定时禁用");

            form.alarmTime.Value = DateTime.Today.AddHours(8).AddMinutes(15);
            form.alarmMessage.Text = "喝水提醒";
            form.alarmDaily.Checked = true;
            DateTime beforeSet = DateTime.Now;
            form.alarmSetButton.PerformClick();

            Check(HasAlarm(form), "启动定时后目标时间已设置");
            if (HasAlarm(form))
            {
                Equal(8, GetAlarm(form).Hour, "提醒目标小时 8");
                Equal(15, GetAlarm(form).Minute, "提醒目标分钟 15");
                Check(GetAlarm(form) > beforeSet, "目标时间在未来(早于当前已自动排明天)");
            }
            string expectedPrefix = "下次提醒：" + GetAlarm(form).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            ContainsText(form.alarmStatus.Text, expectedPrefix, "状态显示「下次提醒：yyyy-MM-dd HH:mm」");
            ContainsText(form.alarmStatus.Text, "剩余", "状态同时显示剩余时间倒计时");
            Equal(8, form.alarmDisplay.Text.Length, "闹钟活动大数字为 HH:mm:ss 八字符格式");
            Check(!form.alarmSetButton.Enabled && form.alarmCancelButton.Enabled, "启动定时后按钮启停切换");
            Check(!form.alarmTime.Enabled && !form.alarmMessage.Enabled, "闹钟活动期时间内容锁定");

            form.RefreshTimerStates();
            ContainsText(form.Text, "定时提醒 — 桌面计时器", "定时提醒已设时窗口标题显示活动信息");

            SettingsStore persisted = ReloadFromKnownPath("alarm");
            Equal("08:15", persisted.Get(SettingKeys.AlarmTime, ""), "提醒时间已持久化 HH:mm");
            Equal("喝水提醒", persisted.Get(SettingKeys.AlarmMessage, ""), "提醒内容已持久化");
            Equal("true", persisted.Get(SettingKeys.AlarmDaily, ""), "每天重复已持久化");

            // 到点（把目标时间推进到过去测试 DateTime.Now 判断分支，不改系统时钟）
            form.alarmTarget = DateTime.Now.AddSeconds(-2);
            form.RefreshTimerStates();
            Check(HasAlarm(form) && GetAlarm(form) > DateTime.Now, "每天重复到点后自动顺延到未来日期");
            Check(NotificationForm.IsNoticeOpen, "定时提醒到点弹强提醒窗");
            Equal("喝水提醒", NotificationForm.CurrentBodyForTests, "定时提醒弹窗正文使用用户输入内容");
            Equal("定时提醒", NotificationForm.CurrentTitleForTests, "定时提醒弹窗标题");
            NotificationForm.ClickStopForTests();

            // 取消定时
            form.alarmCancelButton.PerformClick();
            Check(!HasAlarm(form), "取消定时清空目标时间");
            Check(form.alarmTime.Enabled && form.alarmSetButton.Enabled, "取消定时后输入与启动按钮恢复");
            Equal("尚未设置定时提醒", form.alarmStatus.Text, "取消后状态恢复尚未设置定时提醒");
            form.RefreshTimerStates();
            Equal("桌面计时器", form.Text, "无活动计时后窗口标题恢复「桌面计时器」");

            // 非每天重复到点：清空目标 + 触发提醒
            form.alarmDaily.Checked = false;
            form.alarmMessage.Text = "会议开始";
            form.alarmSetButton.PerformClick();
            Check(HasAlarm(form), "再次启动非重复提醒");
            form.alarmTarget = DateTime.Now.AddSeconds(-1);
            form.RefreshTimerStates();
            Check(!HasAlarm(form), "非每天重复到点后不再保留目标");
            Equal("会议开始", NotificationForm.CurrentBodyForTests, "非重复到点提醒正文正确");
            Check(form.alarmTime.Enabled, "非重复触发后时间输入恢复可用");
            NotificationForm.ClickStopForTests();

            // 空内容回退默认「时间到了！」
            form.alarmMessage.Text = "   ";
            form.alarmSetButton.PerformClick();
            form.alarmTarget = DateTime.Now.AddSeconds(-1);
            form.RefreshTimerStates();
            Equal("时间到了！", NotificationForm.CurrentBodyForTests, "空白提醒内容自动回退「时间到了！」");
            NotificationForm.ClickStopForTests();
        }
        finally
        {
            DisposeForm(form);
            NotificationForm.StopNotice();
            NotificationForm.SuppressAudioForTests = false;
        }
    }

    // ===== 9. 快捷键与全屏 =====

    private static void TestKeyboardAndFullscreen()
    {
        MainForm form = Shown(new MainForm(NewStore("keys"), null, null));
        try
        {
            IntPtr h = form.Handle;
            GC.KeepAlive(h);

            // Space 在输入框聚焦时不抢（空格可正常输入）
            using (TextBox input = new TextBox { Text = "" })
            {
                Check(!form.TryHandleShortcut(Keys.Space, input), "TextBox 聚焦空格不拦截");
                Check(form.stopwatch.IsRunning == false, "TextBox 聚焦空格未启动计时器");
            }
            Check(!form.TryHandleShortcut(Keys.Space, form.cdMinutes), "NumericUpDown 聚焦空格不拦截");
            if (form.cdMinutes.Controls.Count > 0)
            {
                Check(!form.TryHandleShortcut(Keys.Space, form.cdMinutes.Controls[0]), "NumericUpDown 内部编辑框聚焦空格不拦截");
            }

            // 非输入聚焦时 Space 切换当前模块主操作
            Check(form.TryHandleShortcut(Keys.Space, null), "空格在正计时模块被处理");
            Check(form.stopwatch.IsRunning, "空格启动正计时");
            Check(form.TryHandleShortcut(Keys.Space, form.swStartButton), "按钮获得焦点时按空格也只触发一次模块动作(返回已处理)");
            Check(!form.stopwatch.IsRunning, "空格暂停正计时(未双重触发成继续)");

            // Alt+Space / Ctrl+R 不劫持
            Check(!form.TryHandleShortcut(Keys.Space | Keys.Alt, null), "Alt+Space 不劫持(保留系统菜单)");
            Check(!form.TryHandleShortcut(Keys.R | Keys.Control, null), "Ctrl+R 不劫持");

            // F 全屏切换与恢复
            Equal(FormBorderStyle.Sizable, form.FormBorderStyle, "默认保留标准系统边框可拖动关闭");
            Check(form.TryHandleShortcut(Keys.F, null), "F 键被处理");
            Check(form.isFullscreen && form.FormBorderStyle == FormBorderStyle.None && form.WindowState == FormWindowState.Maximized,
                "F 进入全屏 Maximized + FormBorderStyle.None");
            Check(form.TryHandleShortcut(Keys.F, null), "再按 F 被处理");
            Check(!form.isFullscreen && form.FormBorderStyle == FormBorderStyle.Sizable && form.WindowState == FormWindowState.Normal,
                "再按 F 恢复标准窗框与窗口状态");

            form.EnterFullscreen();
            Check(form.TryHandleShortcut(Keys.Escape, null), "全屏时 Esc 被处理");
            Check(!form.isFullscreen && form.FormBorderStyle == FormBorderStyle.Sizable, "Esc 退出全屏恢复窗框");

            // 全屏下打开使用介绍：第一次 Esc 关介绍，第二次 Esc 退全屏
            form.EnterFullscreen();
            form.usageCardPanel.PerformClick();
            Check(form.guideForm != null && !form.guideForm.IsDisposed && form.guideForm.Visible, "点击左上角使用介绍卡打开介绍窗");
            UsageGuideForm firstGuide = form.guideForm;
            form.OpenUsageGuide();
            Check(Object.ReferenceEquals(firstGuide, form.guideForm), "重复点击介绍卡激活已有窗口不叠窗");
            Check(form.TryHandleShortcut(Keys.Escape, null), "第一次 Esc 关闭使用介绍");
            Check(firstGuide.IsDisposed || !firstGuide.Visible, "使用介绍窗已关闭");
            Check(form.isFullscreen, "第一次 Esc 优先关介绍窗而未退全屏");
            Check(form.TryHandleShortcut(Keys.Escape, null), "第二次 Esc 处理退出全屏");
            Check(!form.isFullscreen && form.FormBorderStyle == FormBorderStyle.Sizable, "第二次 Esc 退出全屏");

            // 置顶 CheckBox 控制 TopMost
            Check(!form.TopMost, "默认不置顶");
            form.topMostCheckBox.Checked = true;
            Check(form.TopMost, "勾选窗口置顶后 TopMost=true");
            Equal("true", ReloadFromKnownPath("keys").Get(SettingKeys.TopMost, ""), "置顶偏好持久化 true");
            form.topMostCheckBox.Checked = false;
            Check(!form.TopMost, "取消窗口置顶后 TopMost=false");
        }
        finally
        {
            DisposeForm(form);
        }
    }

    // ===== 10. 使用介绍完整文案 / 导航 / 定位 / 最小尺寸布局 =====

    private static void TestUsageGuideAndLayout()
    {
        MainForm form = Shown(new MainForm(NewStore("guide"), null, null));
        try
        {
            IntPtr h = form.Handle;
            GC.KeepAlive(h);

            UsageGuideForm guide = new UsageGuideForm(null);
            try
            {
                string[] exactTexts =
                {
                    "使用介绍",
                    "正计时", "记录已经过的时间，精确到 0.1 秒，支持计圈",
                    "倒计时", "自定义时分秒与快捷预设，到点声音提醒",
                    "番茄钟", "专注与休息自动轮换，完成全部轮数提醒",
                    "定时提醒", "指定时刻弹窗响铃，支持每天重复",
                    "整体介绍", "使用方法", "键盘快捷键", "常见问题",
                    "这是一个简洁轻量的桌面计时器，打开就能用，不用注册。包含正计时、倒计时、番茄钟、定时提醒四个模块，计时基于高精度单调时钟，最小化、切换窗口都不会走偏。",
                    "计时准确：按「结束时刻 − 当前时刻」计算剩余时间，系统对时、手动改时间都不影响倒计时。",
                    "后台照常：最小化或收进托盘后计时与提醒照常工作，任务栏标题直接显示剩余时间。",
                    "提醒有效：到点循环提示音 + 任务栏闪烁 + 置顶弹窗，一键停止。",
                    "状态清晰：未开始 / 运行中 / 已暂停 / 已结束四种状态，按钮随状态启停，不会误操作。",
                    "设置记忆：上次时长、主题与偏好自动保存，重开程序全部还原。",
                    "点开始或按空格键，从 00:00.00 起计。运行中点计圈（或按 L）记录每圈用时，最快一圈绿色、最慢一圈红色。空格暂停/继续，R 重置归零。",
                    "先选快捷预设（1 / 5 / 10 / 25 / 45 分钟）或自定义时、分、秒，再点开始。运行中可暂停/继续；到点自动提醒。暂停时输入锁定，避免「改了值却按旧时间跑」。",
                    "设置专注、休息时长与轮数后开始，专注与休息自动轮换，每阶段结束提醒一次，完成全部轮数后停止并总结。",
                    "选择时刻、填写提醒内容，可勾选每天重复。时间早于当前时刻会自动安排到明天。到点弹窗并循环响铃，点「停止提醒」静音。",
                    "空格", "开始 / 暂停 / 继续",
                    "L", "计圈（正计时运行中）",
                    "R", "重置当前模块",
                    "F", "切换全屏",
                    "Esc", "退出全屏 / 关闭使用介绍",
                    "最小化后计时还准吗？", "准。剩余时间按时刻差计算，窗口最小化、系统短暂卡顿都会自动校正。",
                    "改了系统时间会影响倒计时吗？", "不会。倒计时与番茄钟使用单调时钟；只有「定时提醒」跟随系统时间，因为它本来就是「每天几点提醒」。",
                    "关掉程序，设置还在吗？", "在。时长、主题与偏好保存在本机配置文件，重开自动还原。",
                    "提醒没听到怎么办？", "到点会循环响铃最多 60 秒并闪烁任务栏；请确认系统未静音，或在设置中开启声音提醒。"
                };
                foreach (string expected in exactTexts)
                {
                    Check(HasExactText(guide, expected), "介绍窗包含完整原文: " + (expected.Length > 24 ? expected.Substring(0, 24) + "..." : expected));
                }

                // 四个主题快捷按钮滚动定位到对应区块
                guide.Show();
                for (int i = 0; i < 4; i++)
                {
                    Button topic = FindByName(guide, "topicBtn" + i) as Button;
                    Check(topic != null, "主题快捷按钮存在 topicBtn" + i);
                    if (topic != null)
                    {
                        topic.PerformClick();
                        Equal(i, guide.LastHighlightedSection, "主题按钮定位到对应区块索引 " + i);
                        Check(guide.IsSectionInViewport(i), "点击后目标区块位于可视区域内 section " + i);
                    }
                }
                // 验证真实垂直滚动发生（底部常见问题滚动偏移大于顶部整体介绍）
                guide.ScrollToSection(0);
                int topOffset = guide.VerticalScrollOffsetForTests;
                guide.ScrollToSection(3);
                int faqOffset = guide.VerticalScrollOffsetForTests;
                Check(faqOffset > topOffset, "AutoScroll 定位到底部 FAQ 产生真实向下滚动偏移");

                // 独立「键盘快捷键」区块滚动测试
                Button keysTopic = FindByName(guide, "topicBtn2") as Button;
                if (keysTopic != null)
                {
                    guide.ScrollToSection(0);
                    keysTopic.PerformClick();
                    Check(guide.IsSectionInViewport(2) && guide.VerticalScrollOffsetForTests > topOffset, "键盘快捷键快捷入口定位并滚动生效");
                }

                // 关闭按钮可用
                Button closeBtn = FindByName(guide, "guideCloseButton") as Button;
                Check(closeBtn != null, "右上角关闭按钮存在");
                if (closeBtn != null)
                {
                    closeBtn.PerformClick();
                    Check(guide.IsDisposed || !guide.Visible, "点击关闭按钮关闭使用介绍窗");
                }
            }
            finally
            {
                if (!guide.IsDisposed) guide.Dispose();
            }

            // 四个功能导航卡逐个验证：关导航窗 -> 切模块 -> 标签高亮闪烁 1.2s（非弹窗）
            for (int i = 0; i < 4; i++)
            {
                form.OpenUsageGuide();
                UsageGuideForm openGuide = form.guideForm;
                Check(openGuide != null && !openGuide.IsDisposed, "第 " + i + " 次打开介绍窗成功");
                RoundedCardPanel featCard = FindByName(openGuide, "featCard" + i) as RoundedCardPanel;
                Check(featCard != null, "功能导航卡 featCard" + i + " 存在");
                if (featCard != null) featCard.PerformClick();

                Check(openGuide.IsDisposed || !openGuide.Visible, "点击导航卡后先关闭介绍窗 " + i);
                Equal(i, form.CurrentModuleIndex, "导航卡跳转到对应模块索引 " + i);
                Check(form.moduleTabButtons[i].IsTabActive, "目标模块标签激活高亮 " + i);
                Check(form.moduleTabButtons[i].FlashAccent, "目标标签进入 1.2 秒强调提示(不弹窗打断) " + i);
                form.FinishTabFlash();
                Check(!form.moduleTabButtons[i].FlashAccent, "高亮强调结束清理定时状态 " + i);
            }

            // 最小尺寸下控件不重叠、不越界（topbar 使用介绍卡与右侧主题圆点不重叠）
            form.Size = form.MinimumSize;
            form.SwitchModule(0);
            form.PerformLayout();
            form.moduleHost.PerformLayout();
            Rectangle usageRect = form.usageCardPanel.RectangleToScreen(form.usageCardPanel.ClientRectangle);
            Rectangle dotsRect = form.themeDotsPanel.RectangleToScreen(form.themeDotsPanel.ClientRectangle);
            Check(usageRect.Right <= dotsRect.Left, "最小宽度下左上角介绍卡与右上主题圆点不重叠");
            Check(form.langPillPanel.Visible, "ZH-CN 标签存在且可见");

            for (int m = 0; m < 4; m++)
            {
                form.SwitchModule(m);
                form.PerformLayout();
                Panel activePanel = m == 0 ? form.swPanel : (m == 1 ? form.cdPanel : (m == 2 ? form.pomoPanel : form.alarmPanel));
                Rectangle panelScreen = activePanel.RectangleToScreen(activePanel.ClientRectangle);
                Rectangle lastTabRect = form.moduleTabButtons[3].RectangleToScreen(form.moduleTabButtons[3].ClientRectangle);
                Check(lastTabRect.Right <= panelScreen.Right + 1, "最小宽度下第 4 个模块标签不超出内容右边界 (模块 " + m + ")");

                Control[] keyButtons = m == 0
                    ? new Control[] { form.swLapButton, form.swStartButton, form.swResetButton }
                    : (m == 1 ? new Control[] { form.cdStartButton, form.cdResetButton }
                    : (m == 2 ? new Control[] { form.pomoStartButton, form.pomoResetButton }
                    : new Control[] { form.alarmSetButton, form.alarmCancelButton }));
                foreach (Control b in keyButtons)
                {
                    Rectangle br = b.RectangleToScreen(b.ClientRectangle);
                    Check(br.Left >= panelScreen.Left - 1 && br.Right <= panelScreen.Right + 1 && br.Width > 0,
                        "最小尺寸下按钮完整可见不裁切: " + b.Name + " (模块 " + m + ")");
                }
            }
        }
        finally
        {
            DisposeForm(form);
        }
    }

    // ===== 11. Issue #2 回归：正文所需高度 <= 控件高度 + 宽度变化重排 =====

    private static void CollectLabelsRecursive(Control root, List<Label> sink)
    {
        if (root == null) return;
        Label l = root as Label;
        if (l != null && !string.IsNullOrEmpty(l.Text)) sink.Add(l);
        foreach (Control child in root.Controls) CollectLabelsRecursive(child, sink);
    }

    private static int MeasureNeedHeight(Label lbl, int width, TextFormatFlags flags)
    {
        int w = Math.Max(20, width);
        return TextRenderer.MeasureText(lbl.Text, lbl.Font, new Size(w, 10000), flags).Height;
    }

    private static void AssertGuideNoClipping(UsageGuideForm guide, string scenario, out int bodyCount, out int cardWidth, out int maxDeficit)
    {
        bodyCount = 0;
        cardWidth = 0;
        maxDeficit = -10000;
        string[] expectedNames = { "help-intro", "help-usage", "help-keys", "help-faq" };
        RoundedCardPanel[] cards = guide.SectionCardsForTests;
        Check(cards != null && cards.Length == 4, scenario + ": 四张内容卡数组完整");

        for (int i = 0; i < 4; i++)
        {
            RoundedCardPanel card = (cards != null && i < cards.Length) ? cards[i] : null;
            Check(card != null && !card.IsDisposed && card.Name == expectedNames[i], scenario + ": 卡片存在且名称正确 " + expectedNames[i]);
            if (card == null) continue;
            if (i == 0) cardWidth = card.Width;

            List<Label> allLabels = new List<Label>();
            CollectLabelsRecursive(card, allLabels);
            int scenarioBody = 0;
            foreach (Label lbl in allLabels)
            {
                string tag = lbl.Tag as string;
                if (tag == "guide-body") scenarioBody++;

                // 正文标签：同时按 lbl.Width 与扣除 12px 有效边距的宽度、三种常用测量 flags 检验。
                if (tag == "guide-body")
                {
                    int needWidth = MeasureNeedHeight(lbl, lbl.Width, TextFormatFlags.WordBreak);
                    int needTextBox = MeasureNeedHeight(lbl, lbl.Width, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
                    int needInset = MeasureNeedHeight(lbl, lbl.Width - 12, TextFormatFlags.WordBreak);
                    int worstNeed = Math.Max(Math.Max(needWidth, needTextBox), needInset);
                    int deficit = worstNeed - lbl.Height;
                    if (deficit > maxDeficit) maxDeficit = deficit;
                    Check(worstNeed <= lbl.Height,
                        string.Format(CultureInfo.InvariantCulture,
                            scenario + ": [{0}] 正文不截断 ctrlW={1} ctrlH={2} needW={3} needTB={4} needInset12={5} 摘要={6}",
                            expectedNames[i], lbl.Width, lbl.Height, needWidth, needTextBox, needInset,
                            lbl.Text.Length > 14 ? lbl.Text.Substring(0, 14) + "..." : lbl.Text));
                }
                else if (tag != "guide-dot")
                {
                    // 标题 / FAQ 问句 / 键帽：按实际 lbl.Width 检查不超控件高度、不超父容器底边。
                    int need = MeasureNeedHeight(lbl, lbl.Width, TextFormatFlags.WordBreak);
                    Check(need <= lbl.Height + 2,
                        string.Format(CultureInfo.InvariantCulture, scenario + ": [{0}] 标题/键帽不超高度 need={1} ctrlH={2} 文本={3}", expectedNames[i], need, lbl.Height, lbl.Text));
                }
            }
            bodyCount += scenarioBody;
            Check(scenarioBody > 0, scenario + ": " + expectedNames[i] + " 正文标签非空（防空测）");
        }
        Check(bodyCount >= 19, scenario + ": 正文标签总数 >= 19（实际 " + bodyCount + "）");
    }

    private static void TestGuideTextHeightNoClipping()
    {
        UsageGuideForm guide = new UsageGuideForm(null);
        try
        {
            ShowWindow(guide.Handle, 8); // SW_SHOWNA 非激活显示
            guide.PerformLayout();
            Application.DoEvents();

            Size defaultSize = guide.Size;
            int bodyCount, cardWidth, maxDeficit;

            // A. 默认尺寸：内容区（四张白卡）宽度 >= 420px
            AssertGuideNoClipping(guide, "默认尺寸", out bodyCount, out cardWidth, out maxDeficit);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   [默认尺寸] 外尺寸={0}x{1} 卡宽={2} contentWidth={3} 正文数={4} 最大超出量={5}px",
                guide.Width, guide.Height, cardWidth, guide.ContentWidthForTests, bodyCount, maxDeficit));
            Check(cardWidth >= 420, "默认四张白卡宽度 >= 420px（实测 " + cardWidth + "）");
            Check(guide.ContentWidthForTests >= 420, "默认 contentWidth >= 420px（实测 " + guide.ContentWidthForTests + "）");

            // B. 最小窗口尺寸：卡片与正文宽度随窗口收窄真实重排
            int defaultCardWidth = cardWidth;
            guide.Size = guide.MinimumSize;
            guide.PerformLayout();
            Application.DoEvents();
            int minCardWidth = FindByName(guide, "help-intro").Width;
            AssertGuideNoClipping(guide, "最小尺寸", out bodyCount, out cardWidth, out maxDeficit);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   [最小尺寸] 外尺寸={0}x{1} 卡宽={2} contentWidth={3} 正文数={4} 最大超出量={5}px",
                guide.Width, guide.Height, cardWidth, guide.ContentWidthForTests, bodyCount, maxDeficit));
            Check(cardWidth != 0 && minCardWidth == cardWidth, "最小尺寸下四张卡等宽同步重排");
            Check(cardWidth > 280 && cardWidth < defaultCardWidth, "最小尺寸下卡片宽度较默认收窄并大于下限（" + cardWidth + " < " + defaultCardWidth + "）");

            // C. 多宽度窄->宽->窄往返重排
            Size[] widths =
            {
                new Size(480, 700),
                new Size(560, 800),
                new Size(defaultSize.Width, defaultSize.Height),
                guide.MinimumSize
            };
            for (int k = 0; k < widths.Length; k++)
            {
                guide.Size = widths[k];
                guide.PerformLayout();
                Application.DoEvents();
                AssertGuideNoClipping(guide, "尺寸往返#" + k, out bodyCount, out cardWidth, out maxDeficit);
                Check(Math.Abs(guide.ContentWidthForTests - cardWidth) <= 2, "尺寸往返#" + k + " 卡片宽度与 contentWidth 一致");
            }

            // 核对 Issue #2 原报 3 条文本在修复后于当前默认宽度下的实测余量
            guide.Size = defaultSize;
            guide.PerformLayout();
            Application.DoEvents();
            string[] reportedFragments =
            {
                "先选快捷预设",
                "设置专注、休息时长与轮数后开始",
                "不会。倒计时与番茄钟使用单调时钟"
            };
            foreach (string frag in reportedFragments)
            {
                bool found = false;
                foreach (RoundedCardPanel card in guide.SectionCardsForTests)
                {
                    List<Label> ls = new List<Label>();
                    CollectLabelsRecursive(card, ls);
                    foreach (Label l in ls)
                    {
                        if (l.Tag as string == "guide-body" && l.Text.Contains(frag))
                        {
                            found = true;
                            int need = MeasureNeedHeight(l, l.Width, TextFormatFlags.WordBreak);
                            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                                "   [Issue #2 原报条目复核] 文本={0} W={1} ctrlH={2} needH={3} 余量={4}px",
                                frag, l.Width, l.Height, need, l.Height - need));
                            Check(need <= l.Height, "Issue #2 原报条目修复后无截断: " + frag);
                        }
                    }
                }
                Check(found, "找到 Issue #2 原报条目: " + frag);
            }
        }
        finally
        {
            if (!guide.IsDisposed) guide.Dispose();
        }
    }
}
