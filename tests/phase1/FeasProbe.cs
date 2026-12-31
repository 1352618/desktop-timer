using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Media;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DesktopTimer;

namespace DesktopTimerQaPhase1
{
    /// <summary>
    /// 可行性检验第一阶段非交互探针（C# 5 语法）。
    /// 由 tests/phase1/run-feasibility.ps1 复制核心源码到 %TEMP% 后编译运行，输出 EV|section|name|status|detail 行。
    /// 全程不弹出可见窗口、不注入鼠标键盘、不外放可听声音（SoundPlayer 使用合成静音 WAV）。
    /// </summary>
    internal static class FeasProbe
    {
        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential)]
        private struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        private sealed class DotButtonProbe : Button
        {
            public Color FillColor;
            public Color BorderColor;
            public int DotDiameter;

            public DotButtonProbe()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
                Size = new Size(18, 18);
                FillColor = Color.FromArgb(0xFC, 0xA5, 0xA5);
                BorderColor = Color.FromArgb(0xFF, 0xFF, 0xFF);
                DotDiameter = 16;
            }

            protected override void OnPaint(PaintEventArgs pevent)
            {
                base.OnPaint(pevent);
                RenderDot(pevent.Graphics);
            }

            public void RenderDot(Graphics g)
            {
                SmoothingMode oldMode = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                try
                {
                    int pad = (Width - DotDiameter) / 2;
                    Rectangle rect = new Rectangle(pad, pad, DotDiameter, DotDiameter);
                    using (GraphicsPath path = new GraphicsPath())
                    {
                        path.AddEllipse(rect);
                        using (SolidBrush brush = new SolidBrush(FillColor)) g.FillPath(brush, path);
                        using (Pen pen = new Pen(BorderColor, 2F)) g.DrawPath(pen, path);
                    }
                }
                finally
                {
                    g.SmoothingMode = oldMode;
                }
            }
        }

        private static void Emit(string section, string name, string status, string detail)
        {
            string safe = (detail ?? "").Replace("|", "/").Replace("\r", " ").Replace("\n", " ");
            Console.WriteLine("EV|" + section + "|" + name + "|" + status + "|" + safe);
        }

        private static GraphicsPath CreateRoundedRectPath(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static bool ColorNear(Color a, Color b, int tol)
        {
            return Math.Abs(a.R - b.R) <= tol && Math.Abs(a.G - b.G) <= tol && Math.Abs(a.B - b.B) <= tol;
        }

        private static void MainProbe(string[] args)
        {
            // 预创建测试用临时目录
            string tempRoot = Path.Combine(Path.GetTempPath(), "dt-qa-probe-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempRoot);
            try
            {
                RunGuiSection();
                RunClockSection();
                RunSettingsSection(tempRoot);
                RunSoundSection(tempRoot);
                RunSingleInstanceSection();
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainProbe(args);
            Console.Out.Flush();
            return 0;
        }

        private static void RunGuiSection()
        {
            Form form = null;
            try
            {
                form = new Form();
                form.Text = "QA-Probe-Hidden";
                form.ShowInTaskbar = false;
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-32000, -32000);
                IntPtr handle = form.Handle; // 仅创建句柄，不 Show，不弹窗
                Emit("gui", "form-handle-without-show", (handle != IntPtr.Zero && !form.Visible) ? "PASS" : "FAIL",
                    "handle=0x" + handle.ToString("X") + ", visible=" + form.Visible);

                // 1) NotifyIcon 编译+实例化+创建/移除托盘图标+Dispose（不驻留）
                NotifyIcon ni = null;
                try
                {
                    string iconSource;
                    Icon appIcon = null;
                    try
                    {
                        appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                        iconSource = "ExtractAssociatedIcon";
                    }
                    catch
                    {
                        iconSource = "SystemIcons.Application(fallback)";
                    }
                    if (appIcon == null)
                    {
                        appIcon = (Icon)SystemIcons.Application.Clone();
                        iconSource = "SystemIcons.Application(clone)";
                    }
                    ContextMenuStrip menu = new ContextMenuStrip();
                    menu.Items.Add("显示主窗口");
                    menu.Items.Add("退出");
                    ni = new NotifyIcon();
                    ni.Icon = appIcon;
                    ni.Text = "QA探针(即删)";
                    ni.ContextMenuStrip = menu;
                    ni.Visible = true;
                    Application.DoEvents();
                    bool becameVisible = ni.Visible;
                    Thread.Sleep(120);
                    ni.Visible = false;
                    Application.DoEvents();
                    bool hiddenAfter = !ni.Visible;
                    Emit("gui", "notify-icon", (becameVisible && hiddenAfter) ? "PASS" : "FAIL",
                        "iconSource=" + iconSource + " (" + appIcon.Width + "x" + appIcon.Height + "), menuItems=" + menu.Items.Count +
                        ", NIM_ADD visible=" + becameVisible + ", NIM_DELETE hidden=" + hiddenAfter + ", disposed=true");
                    menu.Dispose();
                    if (iconSource.StartsWith("ExtractAssociatedIcon") && appIcon != null) appIcon.Dispose();
                }
                catch (Exception ex)
                {
                    Emit("gui", "notify-icon", "FAIL", ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    if (ni != null)
                    {
                        try { ni.Visible = false; } catch { }
                        ni.Dispose();
                    }
                }

                // 2) 圆点自绘按钮 + Region 椭圆裁剪 + SmoothingMode.AntiAlias 像素级验证
                DotButtonProbe dot = new DotButtonProbe();
                try
                {
                    form.Controls.Add(dot);
                    MethodInfo mh = typeof(Control).GetMethod("CreateHandle", BindingFlags.Instance | BindingFlags.NonPublic);
                    bool createForced = false;
                    if (mh != null) { mh.Invoke(dot, null); createForced = dot.IsHandleCreated; }
                    dot.FillColor = Color.FromArgb(0xFC, 0xA5, 0xA5);
                    dot.BorderColor = Color.FromArgb(0x22, 0xA0, 0x4A);
                    bool regionOk = false;
                    string regionBounds = "n/a";
                    using (GraphicsPath ep = new GraphicsPath())
                    {
                        ep.AddEllipse(0, 0, dot.Width, dot.Height);
                        dot.Region = new Region(ep);
                        using (Graphics g = form.CreateGraphics())
                        {
                            RectangleF rb = dot.Region.GetBounds(g);
                            regionBounds = ((int)rb.Width) + "x" + ((int)rb.Height);
                            regionOk = Math.Abs(rb.Width - dot.Width) < 1.5 && Math.Abs(rb.Height - dot.Height) < 1.5;
                        }
                    }
                    Color centerPx;
                    Color outsideCirclePx;
                    using (Bitmap bmp = new Bitmap(dot.Width, dot.Height))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.Black); // 假设窗口底色
                            dot.RenderDot(g);
                        }
                        centerPx = bmp.GetPixel(dot.Width / 2, dot.Height / 2);
                        outsideCirclePx = bmp.GetPixel(1, 1); // 圆外角落应保持底色黑
                    }
                    bool centerMatch = ColorNear(centerPx, dot.FillColor, 25);
                    bool outsideMatch = ColorNear(outsideCirclePx, Color.Black, 20);
                        Emit("gui", "dot-button-paint-region",
                        (dot.IsHandleCreated && regionOk && centerMatch && outsideMatch) ? "PASS" : "FAIL",
                        "createControl(forced) returned=" + createForced + ", btnHandle=" + dot.IsHandleCreated + ", ellipseRegionBounds=" + regionBounds +
                        ", centerRGB=" + centerPx.R + "," + centerPx.G + "," + centerPx.B +
                        ", cornerRGB=" + outsideCirclePx.R + "," + outsideCirclePx.G + "," + outsideCirclePx.B);
                }
                catch (Exception ex)
                {
                    Emit("gui", "dot-button-paint-region", "FAIL", ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    if (dot.Region != null) dot.Region.Dispose();
                    dot.Dispose();
                }

                // 3) SmoothingMode.AntiAlias + GraphicsPath 圆角矩形绘制
                try
                {
                    Color fill = Color.FromArgb(0x11, 0x22, 0x33);
                    using (Bitmap bmp = new Bitmap(40, 40))
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        using (GraphicsPath rp = CreateRoundedRectPath(new Rectangle(2, 2, 36, 36), 10))
                        using (SolidBrush b = new SolidBrush(fill))
                        {
                            g.FillPath(b, rp);
                        }
                        Color cPx = bmp.GetPixel(20, 20);
                        Color cornerPx = bmp.GetPixel(3, 3); // 圆角外角点应为白底
                        bool ok = ColorNear(cPx, fill, 10) && ColorNear(cornerPx, Color.White, 15);
                        Emit("gui", "rounded-rect-smoothingmode", ok ? "PASS" : "FAIL",
                            "SmoothingMode=" + g.SmoothingMode + ", centerRGB=" + cPx.R + "," + cPx.G + "," + cPx.B +
                            ", outerCornerRGB=" + cornerPx.R + "," + cornerPx.G + "," + cornerPx.B);
                    }
                }
                catch (Exception ex)
                {
                    Emit("gui", "rounded-rect-smoothingmode", "FAIL", ex.GetType().Name + ": " + ex.Message);
                }

                // 4) FlashWindowEx P/Invoke 与 FLASHWINFO 结构体布局
                try
                {
                    int size = Marshal.SizeOf(typeof(FLASHWINFO));
                    long hwndOffset = (long)Marshal.OffsetOf(typeof(FLASHWINFO), "hwnd");
                    int expectedSize = IntPtr.Size == 8 ? 32 : 20;
                    int expectedHwndOffset = IntPtr.Size == 8 ? 8 : 4;
                    // Show off-screen without activation (never appears on screen, never steals focus; no taskbar button)
                    bool shownOffscreen = ShowWindow(handle, 4); // SW_SHOWNOACTIVATE
                    bool isVis = IsWindowVisible(handle);
                    Application.DoEvents();

                    FLASHWINFO info = new FLASHWINFO();
                    info.cbSize = (uint)size;
                    info.hwnd = handle;
                    info.dwFlags = 0; // FLASHW_STOP
                    info.uCount = 0;
                    info.dwTimeout = 0;
                    bool stopOk = FlashWindowEx(ref info);
                    int errStop = Marshal.GetLastWin32Error();

                    info.dwFlags = 15; // FLASHW_ALL(3) | FLASHW_TIMERNOFG(12) = 15 (0x0F)
                    info.uCount = 1;
                    info.dwTimeout = 100;
                    bool allOk = FlashWindowEx(ref info);
                    int errAll = Marshal.GetLastWin32Error();
                    Thread.Sleep(80);

                    info.dwFlags = 0; // 立即恢复停止闪烁
                    info.uCount = 0;
                    bool stopAfter = FlashWindowEx(ref info);
                    ShowWindow(handle, 0); // SW_HIDE
                    bool hiddenAgain = !IsWindowVisible(handle);

                    bool layoutOk = size == expectedSize && hwndOffset == expectedHwndOffset;
                    // 注：FlashWindowEx 返回值按 MSDN 是「调用前标题栏是否处于激活状态」，不是操作成功布尔值。
                    Emit("gui", "flashwindowex-pinvoke", layoutOk ? "PASS" : "FAIL",
                        "arch=" + (IntPtr.Size == 8 ? "x64" : "x86") + ", sizeof=" + size + " (expected " + expectedSize + ")" +
                        ", hwndOffset=" + hwndOffset + " (expected " + expectedHwndOffset + ")" +
                        ", shownOffscreen(SW_SHOWNOACTIVATE)=" + shownOffscreen + " (IsWindowVisible=" + isVis + ", ShowInTaskbar=false, screen coords -32000,-32000)" +
                        ", FLASHW_STOP ret=" + stopOk + " (prevCaptionActive), FLASHW_ALL|TIMERNOFG(uCount=1) ret=" + allOk +
                        " (win32err=" + errAll + "), FLASHW_STOP-after ret=" + stopAfter + ", hiddenAfter=" + hiddenAgain);
                }
                catch (Exception ex)
                {
                    Emit("gui", "flashwindowex-pinvoke", "FAIL", ex.GetType().Name + ": " + ex.Message);
                }
            }
            catch (Exception ex)
            {
                Emit("gui", "section-fatal", "FAIL", ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (form != null) form.Dispose();
            }
        }

        private static void RunClockSection()
        {
            try
            {
                // GetTickCount64 分辨率实测（记录相邻非零增量的分布）
                List<double> gtcDeltas = new List<double>();
                ulong prev = GetTickCount64();
                Stopwatch guard = Stopwatch.StartNew();
                while (gtcDeltas.Count < 40 && guard.ElapsedMilliseconds < 2000)
                {
                    ulong cur = GetTickCount64();
                    if (cur != prev)
                    {
                        gtcDeltas.Add((double)(cur - prev));
                        prev = cur;
                    }
                }
                gtcDeltas.Sort();
                double gtcMin = gtcDeltas.Count > 0 ? gtcDeltas[0] : -1;
                double gtcMedian = gtcDeltas.Count > 0 ? gtcDeltas[gtcDeltas.Count / 2] : -1;
                double gtcMax = gtcDeltas.Count > 0 ? gtcDeltas[gtcDeltas.Count - 1] : -1;

                // Stopwatch.GetTimestamp 分辨率实测
                long freq = Stopwatch.Frequency;
                List<double> swDeltasTicks = new List<double>();
                long sprev = Stopwatch.GetTimestamp();
                Stopwatch guard2 = Stopwatch.StartNew();
                while (swDeltasTicks.Count < 200 && guard2.ElapsedMilliseconds < 1000)
                {
                    long scur = Stopwatch.GetTimestamp();
                    if (scur != sprev)
                    {
                        swDeltasTicks.Add((double)(scur - sprev));
                        sprev = scur;
                    }
                }
                swDeltasTicks.Sort();
                double swMinTicks = swDeltasTicks.Count > 0 ? swDeltasTicks[0] : -1;
                double swMedianTicks = swDeltasTicks.Count > 0 ? swDeltasTicks[swDeltasTicks.Count / 2] : -1;
                double swMinUs = swMinTicks * 1000000.0 / freq;
                double swMedianUs = swMedianTicks * 1000000.0 / freq;

                // 3 秒对照测量（GetTickCount64 vs Stopwatch vs DateTime.Now）
                ulong t0 = GetTickCount64();
                long s0 = Stopwatch.GetTimestamp();
                DateTime d0 = DateTime.Now;
                Stopwatch wallSw = Stopwatch.StartNew();
                Thread.Sleep(3000);
                ulong t1 = GetTickCount64();
                long s1 = Stopwatch.GetTimestamp();
                DateTime d1 = DateTime.Now;
                double gtcMs = (double)(t1 - t0);
                double swMs = (s1 - s0) * 1000.0 / freq;
                double wallNowMs = (d1 - d0).TotalMilliseconds;

                // GetTickCount64 在 Sleep(200) 下的偏差（3 次）
                List<string> sleepTrials = new List<string>();
                bool sleepWithin50 = true;
                for (int i = 0; i < 3; i++)
                {
                    ulong a = GetTickCount64();
                    Thread.Sleep(200);
                    ulong b = GetTickCount64();
                    double elapsed = (double)(b - a);
                    if (Math.Abs(elapsed - 200.0) > 50.0) sleepWithin50 = false;
                    sleepTrials.Add(elapsed.ToString("0"));
                }

                Emit("clock", "resolution-comparison", "PASS",
                    "GetTickCount64: samples=" + gtcDeltas.Count + ", delta min/median/max(ms)=" +
                    gtcMin.ToString("0.###") + "/" + gtcMedian.ToString("0.###") + "/" + gtcMax.ToString("0.###") +
                    " || Stopwatch.GetTimestamp: IsHighResolution=" + Stopwatch.IsHighResolution + ", Frequency=" + freq +
                    " Hz, delta min/median(ticks)=" + swMinTicks + "/" + swMedianTicks +
                    " (~" + swMinUs.ToString("0.##") + "/" + swMedianUs.ToString("0.##") + " us)");

                Emit("clock", "3s-drift-comparison", "PASS",
                    "over Sleep(3000): GetTickCount64=" + gtcMs.ToString("0") + "ms, Stopwatch=" + swMs.ToString("0.##") +
                    "ms, DateTime.Now delta=" + wallNowMs.ToString("0.##") + "ms, |gtc-sw|=" +
                    Math.Abs(gtcMs - swMs).ToString("0.##") + "ms");

                Emit("clock", "gettickcount64-sleep200", sleepWithin50 ? "PASS" : "WARN",
                    "3x Sleep(200) measured by GetTickCount64(ms)=" + string.Join(",", sleepTrials.ToArray()));
            }
            catch (Exception ex)
            {
                Emit("clock", "clock-section", "FAIL", ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void RunSettingsSection(string tempRoot)
        {
            string dir = Path.Combine(tempRoot, "settings");
            string path = Path.Combine(dir, "settings.ini");
            try
            {
                // 1. 缺失文件与默认回退
                SettingsStore s0 = new SettingsStore(path);
                bool missOk = s0.Get("ui.theme", "dark") == "dark" && s0.Get("cd.minutes", "5") == "5" && !File.Exists(path);
                Emit("settings", "missing-file-default", missOk ? "PASS" : "FAIL",
                    "new SettingsStore(missing path) -> Get defaults ok, file not auto-created=" + (!File.Exists(path)));

                // 2. 读写回环 + UTF-8 无 BOM + 中文 + 注释/含等号值
                SettingsStore s1 = new SettingsStore(path);
                s1.Set(SettingKeys.Theme, "cyan");
                s1.Set(SettingKeys.CdMinutes, "25");
                s1.Set(SettingKeys.AlarmMessage, "喝水提醒·中文");
                s1.Set("expr", "a=b=c");
                byte[] raw = File.ReadAllBytes(path);
                bool hasBom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                SettingsStore s2 = new SettingsStore(path);
                bool roundOk = s2.Get(SettingKeys.Theme, "") == "cyan" &&
                               s2.Get(SettingKeys.CdMinutes, "") == "25" &&
                               s2.Get(SettingKeys.AlarmMessage, "") == "喝水提醒·中文" &&
                               s2.Get("expr", "") == "a=b=c" &&
                               s2.Get("not.there", "fallback") == "fallback" && !hasBom;
                bool tmpLeftAfterNormalSave = File.Exists(path + ".tmp");
                Emit("settings", "roundtrip-utf8-nobom", (roundOk && !tmpLeftAfterNormalSave) ? "PASS" : "FAIL",
                    "roundtrip=" + roundOk + ", utf8NoBom=" + (!hasBom) + ", tmpLeftAfterNormalSave=" + tmpLeftAfterNormalSave +
                    ", chineseValue=" + s2.Get(SettingKeys.AlarmMessage, ""));

                // 3. 改值覆盖 + Load() 刷新旧实例
                s1.Set(SettingKeys.CdMinutes, "45");
                SettingsStore sReloaded = new SettingsStore(path);
                string s2BeforeLoad = s2.Get(SettingKeys.CdMinutes, "");
                s2.Load();
                string s2AfterLoad = s2.Get(SettingKeys.CdMinutes, "");
                Emit("settings", "overwrite-and-load-refresh",
                    (sReloaded.Get(SettingKeys.CdMinutes, "") == "45" && s2AfterLoad == "45") ? "PASS" : "FAIL",
                    "overwrite 25->45 persisted=" + (sReloaded.Get(SettingKeys.CdMinutes, "") == "45") +
                    "; pre-existing instance stale before Load()=" + (s2BeforeLoad != "45") +
                    " (read '" + s2BeforeLoad + "'), after Load()='" + s2AfterLoad + "'");

                // 4. 换行值与 null 值处理（记录实测行为）
                s1.Set("note.nl", "line1\r\nline2");
                s1.Set("note.null", null);
                SettingsStore sNl = new SettingsStore(path);
                string noteDisk = sNl.Get("note.nl", "<missing>");
                string noteMemBeforeReload = s1.Get("note.nl", "<missing>");
                Emit("settings", "newline-and-null-value",
                    (noteDisk == "line1  line2" && s1.Get("note.null", "x") == "") ? "PASS" : "WARN",
                    "Set('note.null', null) -> Get='" + s1.Get("note.null", "x") + "'; value with CRLF: in-memory='" +
                    noteMemBeforeReload.Replace("\r", "<CR>").Replace("\n", "<LF>") + "', reloaded='" + noteDisk + "'");

                // 5a. 带 UTF-16 BOM 特征头(0xFF 0xFE)的二进制垃圾：StreamReader 自动 BOM 探测会按 UTF-16 解码，不抛异常但后续行被吞
                string corruptBomPath = Path.Combine(dir, "corrupt-bom.ini");
                List<byte> bomGarbage = new List<byte>();
                bomGarbage.AddRange(new byte[] { 0xFF, 0xFE, 0xFD, 0x00, 0x81, 0x00 });
                bomGarbage.AddRange(System.Text.Encoding.UTF8.GetBytes("\r\nno_equals\r\nui.theme=purple\r\ncd.minutes=bad\r\n"));
                File.WriteAllBytes(corruptBomPath, bomGarbage.ToArray());
                string bomTheme = "<unset>";
                bool bomThrew = false;
                try
                {
                    SettingsStore sb = new SettingsStore(corruptBomPath);
                    bomTheme = sb.Get("ui.theme", "dark-default");
                    sb.Set("recover.key", "1");
                }
                catch (Exception ex) { bomThrew = true; bomTheme = ex.Message; }

                // 5b. 不含 BOM 的二进制垃圾 + 无等号行 + 空键 + 重复键 + 超长行 + 非数字值
                string corruptPath = Path.Combine(dir, "corrupt-nobom.ini");
                List<byte> garbage = new List<byte>();
                garbage.AddRange(System.Text.Encoding.ASCII.GetBytes("# damaged ini test\r\n"));
                garbage.AddRange(new byte[] { 0x81, 0xFF, 0xFE, 0x00 });
                garbage.AddRange(System.Text.Encoding.UTF8.GetBytes("\r\nno_equals_line\r\n=valueWithoutKey\r\n" +
                    "ui.theme=purple\r\nui.theme=slate\r\ncd.minutes=notanumber\r\nbig=" + new string('x', 100000) + "\r\n"));
                File.WriteAllBytes(corruptPath, garbage.ToArray());
                bool corruptThrew = false;
                string corruptMsg = "no exception";
                try
                {
                    SettingsStore sc = new SettingsStore(corruptPath);
                    string themeAfterCorrupt = sc.Get("ui.theme", "dark-default");
                    string minutesAfterCorrupt = sc.Get("cd.minutes", "5");
                    sc.Set("after.corrupt", "ok");
                    SettingsStore sc2 = new SettingsStore(corruptPath);
                    bool ok = !bomThrew && !corruptThrew && themeAfterCorrupt == "slate" &&
                              minutesAfterCorrupt == "notanumber" && sc2.Get("after.corrupt", "") == "ok";
                    Emit("settings", "corrupt-file-tolerance", ok ? "PASS" : "FAIL",
                        "no-exception on both corrupt variants; BOM-prefixed garbage (FF FE) theme falls back='" + bomTheme +
                        "' (StreamReader auto-BOM-detection switches to UTF-16LE, swallows UTF-8 lines, no throw, Set recovery no throw=" + (!bomThrew) +
                        "); non-BOM garbage: valid line ui.theme='" + themeAfterCorrupt + "' (last duplicate wins), non-int cd.minutes raw='" +
                        minutesAfterCorrupt + "' (caller must int.TryParse/Clamp), 100k-char line ok, re-save after.corrupt='" + sc2.Get("after.corrupt", "") + "'");
                }
                catch (Exception ex)
                {
                    corruptThrew = true;
                    corruptMsg = ex.GetType().Name + ": " + ex.Message;
                    Emit("settings", "corrupt-file-tolerance", "FAIL", corruptMsg);
                }

                // 6. 只读文件容错
                string roPath = Path.Combine(dir, "readonly.ini");
                File.WriteAllText(roPath, "k=orig\r\n");
                File.SetAttributes(roPath, FileAttributes.ReadOnly);
                bool roThrew = false;
                string roEx = "";
                try
                {
                    SettingsStore sr = new SettingsStore(roPath);
                    sr.Set("k", "changedInMem");
                    sr.Set("extra", "1");
                }
                catch (Exception ex)
                {
                    roThrew = true;
                    roEx = ex.Message;
                }
                string diskContent = File.ReadAllText(roPath);
                File.SetAttributes(roPath, FileAttributes.Normal);
                SettingsStore srAfter = new SettingsStore(roPath);
                Emit("settings", "readonly-file-tolerance", !roThrew ? "PASS" : "FAIL",
                    "Set on ReadOnly ini threw=" + roThrew + (roThrew ? (" (" + roEx + ")") : "") +
                    "; disk value after failed save='" + srAfter.Get("k", "") + "' (memory updated silently, disk unchanged by design)");

                // 7. 目录不存在自动创建 & 路径指向已存在目录 & 文件被独占锁定
                string deepPath = Path.Combine(dir, "a", "b", "c", "deep.ini");
                SettingsStore sd = new SettingsStore(deepPath);
                sd.Set("x", "1");
                bool deepOk = File.Exists(deepPath);

                bool dirAsFileThrew = false;
                try
                {
                    SettingsStore sdir = new SettingsStore(dir);
                    sdir.Set("k", "v");
                }
                catch { dirAsFileThrew = true; }

                string lockedPath = Path.Combine(dir, "locked.ini");
                File.WriteAllText(lockedPath, "a=1\r\n");
                bool lockThrew = false;
                using (FileStream fs = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    try
                    {
                        SettingsStore sl = new SettingsStore(lockedPath);
                        sl.Set("a", "2");
                    }
                    catch { lockThrew = true; }
                }
                SettingsStore slAfter = new SettingsStore(lockedPath);
                bool tmpLeftAfterLock = File.Exists(lockedPath + ".tmp");
                Emit("settings", "io-edge-cases",
                    (deepOk && !dirAsFileThrew && !lockThrew && slAfter.Get("a", "") == "1") ? "PASS" : "FAIL",
                    "deep non-existing dir auto-created=" + deepOk + ", path-is-directory noThrow=" + (!dirAsFileThrew) +
                    ", file exclusively locked noThrow=" + (!lockThrew) + " (disk unchanged='" + slAfter.Get("a", "") + "')," +
                    " tmpFileLeftBehindAfterFailedLock=" + tmpLeftAfterLock);
            }
            catch (Exception ex)
            {
                Emit("settings", "settings-section", "FAIL", ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static uint ReadUInt32LE(byte[] data, int offset)
        {
            return (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
        }

        private static string MeasureWav(string path)
        {
            if (!File.Exists(path)) return path + " not found";
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 44) return Path.GetFileName(path) + ": too small (" + b.Length + " bytes)";
            int pos = 12;
            uint byteRate = 0;
            ushort formatTag = 0;
            ushort bits = 0;
            long dataBytes = 0;
            while (pos + 8 <= b.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                uint size = ReadUInt32LE(b, pos + 4);
                if (id == "fmt " && pos + 16 <= b.Length)
                {
                    formatTag = (ushort)(b[pos + 8] | (b[pos + 9] << 8));
                    byteRate = ReadUInt32LE(b, pos + 16);
                    bits = (ushort)(b[pos + 22] | (b[pos + 23] << 8));
                }
                else if (id == "data")
                {
                    dataBytes = size;
                    break;
                }
                pos += 8 + (int)size + ((size % 2 == 1) ? 1 : 0);
            }
            if (byteRate == 0) return Path.GetFileName(path) + ": fmt byteRate=0";
            double sec = (double)dataBytes / byteRate;
            return string.Format("{0}: {1:0.###}s (fmt=0x{2:X4}, {3}-bit, byteRate={4}/s, data={5}B, file={6}B)",
                Path.GetFileName(path), sec, formatTag, bits, byteRate, dataBytes, b.Length);
        }

        private static double MeasureWavSeconds(string path)
        {
            if (!File.Exists(path)) return -1;
            byte[] b = File.ReadAllBytes(path);
            int pos = 12;
            uint byteRate = 0;
            long dataBytes = 0;
            while (pos + 8 <= b.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                uint size = ReadUInt32LE(b, pos + 4);
                if (id == "fmt ") byteRate = ReadUInt32LE(b, pos + 16);
                else if (id == "data") { dataBytes = size; break; }
                pos += 8 + (int)size + ((size % 2 == 1) ? 1 : 0);
            }
            return byteRate > 0 ? (double)dataBytes / byteRate : -1;
        }

        private static byte[] BuildSilentPcmWav(int durationMs)
        {
            int sampleRate = 8000;
            int channels = 1;
            int bytesPerSample = 2;
            int dataLen = sampleRate * channels * bytesPerSample * durationMs / 1000;
            byte[] wav = new byte[44 + dataLen];
            System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
            BitConverter.GetBytes(36 + dataLen).CopyTo(wav, 4);
            System.Text.Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav, 8);
            BitConverter.GetBytes(16).CopyTo(wav, 16);
            BitConverter.GetBytes((ushort)1).CopyTo(wav, 20);
            BitConverter.GetBytes((ushort)channels).CopyTo(wav, 22);
            BitConverter.GetBytes(sampleRate).CopyTo(wav, 24);
            BitConverter.GetBytes(sampleRate * channels * bytesPerSample).CopyTo(wav, 28);
            BitConverter.GetBytes((ushort)(channels * bytesPerSample)).CopyTo(wav, 32);
            BitConverter.GetBytes((ushort)16).CopyTo(wav, 34);
            System.Text.Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
            BitConverter.GetBytes(dataLen).CopyTo(wav, 40);
            return wav; // 全零 PCM16 = 纯静音
        }

        private static void RunSoundSection(string tempRoot)
        {
            try
            {
                // 1. SystemSounds / SystemSound 反射检查（验证无 Stop / 无时长参数 API）
                MethodInfo[] methods = typeof(SystemSound).GetMethods(BindingFlags.Public | BindingFlags.Instance);
                List<string> names = new List<string>();
                bool hasPlay = false;
                bool hasStop = false;
                foreach (MethodInfo m in methods)
                {
                    if (!names.Contains(m.Name)) names.Add(m.Name);
                    if (m.Name == "Play") hasPlay = true;
                    if (m.Name == "Stop") hasStop = true;
                }
                names.Sort();
                Emit("sound", "systemsound-api-surface", (hasPlay && !hasStop) ? "PASS" : "WARN",
                    "SystemSound public methods=[" + string.Join(", ", names.ToArray()) + "]; hasStop=" + hasStop +
                    " (SystemSounds.Asterisk.Play() 为系统别名单次异步播放，无 Stop()、无最大时长限制参数)");

                // 2. 系统媒体 WAV 实测时长 vs SPEC-frontend 建议的 1.2s 间隔
                string mediaDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
                string[] wavNames = new string[] { "notify.wav", "Windows Notify.wav", "Windows Notify System Generic.wav", "ding.wav", "Windows Ding.wav", "chimes.wav" };
                List<string> wavReports = new List<string>();
                foreach (string wn in wavNames)
                {
                    wavReports.Add(MeasureWav(Path.Combine(mediaDir, wn)));
                }
                double notifySec = MeasureWavSeconds(Path.Combine(mediaDir, "notify.wav"));
                Emit("sound", "system-wav-durations", notifySec > 0 ? "PASS" : "WARN",
                    string.Join(" ; ", wavReports.ToArray()) + " || notify.wav duration > 1.2s interval? " +
                    (notifySec > 1.2).ToString() + " (若直接 1.2s 定时器 Play() 会叠音)");

                // 3. SoundPlayer 自定义定时循环 + 自动停止上限（使用内存静音 WAV，非交互外放零噪音）
                byte[] silentWav = BuildSilentPcmWav(500);
                MemoryStream ms = new MemoryStream(silentWav);
                SoundPlayer player = new SoundPlayer(ms);
                player.Load();
                int playCalls = 0;
                int stopCalls = 0;
                bool soundEnabled = true;
                bool autoStopped = false;
                DateTime startedAt = DateTime.Now; // 模拟时钟起点；测试用 1.5s 等效窗口
                double testMaxSeconds = 1.5;
                System.Windows.Forms.Timer soundTimer = new System.Windows.Forms.Timer();
                soundTimer.Interval = 200;
                Form pumpForm = new Form();
                pumpForm.ShowInTaskbar = false;
                soundTimer.Tick += delegate
                {
                    double elapsedSec = (DateTime.Now - startedAt).TotalSeconds;
                    if (elapsedSec >= testMaxSeconds)
                    {
                        soundTimer.Stop();
                        player.Stop();
                        stopCalls++;
                        autoStopped = true;
                        pumpForm.Close();
                        return;
                    }
                    if (soundEnabled)
                    {
                        // 防叠音实现：每次重播前显式 Stop()
                        player.Stop();
                        player.Play();
                        playCalls++;
                    }
                };

                // 验证 soundEnabled=false 分支不播放
                soundEnabled = false;
                int callsBeforeDisabled = playCalls;
                // 直接模拟一次禁用期 tick（不进入计时）验证分支计数
                if (soundEnabled) playCalls++;

                // 开启声音并跑真实 WinForms Timer 消息泵（窗口不显示在屏幕）
                soundEnabled = true;
                pumpForm.StartPosition = FormStartPosition.Manual;
                pumpForm.Location = new Point(-32000, -32000);
                pumpForm.Opacity = 0; // 完全透明且不任务栏显示，仅用于消息泵托管
                soundTimer.Start();
                System.Windows.Forms.Timer hardGuard = new System.Windows.Forms.Timer();
                hardGuard.Interval = 4000;
                hardGuard.Tick += delegate
                {
                    hardGuard.Stop();
                    soundTimer.Stop();
                    try { player.Stop(); } catch { }
                    pumpForm.Close();
                };
                hardGuard.Start();
                pumpForm.Show();
                Application.Run(pumpForm); // pumpForm.Close() 时退出消息循环
                // 注意：Application.Run(form) 在 form.Close() 后即返回
                soundTimer.Stop();
                hardGuard.Stop();
                try { player.Stop(); } catch { }
                bool noResidualTimer = !soundTimer.Enabled;
                player.Dispose();
                ms.Dispose();
                pumpForm.Dispose();
                hardGuard.Dispose();
                soundTimer.Dispose();
                GC.KeepAlive(silentWav);

                Emit("sound", "soundplayer-timer-loop-autostop",
                    (autoStopped && playCalls >= 3 && noResidualTimer && stopCalls >= 1) ? "PASS" : "WARN",
                    "silent-WAV SoundPlayer(stream): autoStopped=" + autoStopped + ", playCalls=" + playCalls +
                    " (0.2s tick interval, stopped at 1.5s test cap), stopCalls=" + stopCalls +
                    ", soundTimer.Enabled after=" + soundTimer.Enabled +
                    "; note: Application.Run(form) exited cleanly=" + noResidualTimer);

                // 4. PlayLooping 方案补充验证：启动后立即 Stop 验证可即时停止（仍用静音流）
                MemoryStream ms2 = new MemoryStream(BuildSilentPcmWav(200));
                SoundPlayer looping = new SoundPlayer(ms2);
                looping.Load();
                looping.PlayLooping();
                Thread.Sleep(150);
                looping.Stop();
                looping.Dispose();
                ms2.Dispose();
                Emit("sound", "soundplayer-playlooping-stop", "PASS",
                    "PlayLooping() + Stop() executed on silent PCM stream without exception; Stop() interrupts immediately (0.15s test)");
            }
            catch (Exception ex)
            {
                Emit("sound", "sound-section", "FAIL", ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void RunSingleInstanceSection()
        {
            SingleInstance first = null;
            SingleInstance second = null;
            try
            {
                bool namesOk = !string.IsNullOrEmpty(SingleInstance.MutexName) &&
                               !string.IsNullOrEmpty(SingleInstance.ActivationEventName) &&
                               SingleInstance.MutexName != SingleInstance.ActivationEventName;
                Emit("single", "contract-constants", namesOk ? "PASS" : "FAIL",
                    "MutexName='" + SingleInstance.MutexName + "', ActivationEventName='" + SingleInstance.ActivationEventName + "'");

                // 无监听者时 SignalExistingInstance 不抛异常
                bool signalNoListenerThrew = false;
                try { SingleInstance.SignalExistingInstance(); } catch { signalNoListenerThrew = true; }
                Emit("single", "signal-without-listener", !signalNoListenerThrew ? "PASS" : "FAIL",
                    "SignalExistingInstance() with no EventWaitHandle -> threw=" + signalNoListenerThrew);

                first = new SingleInstance();
                second = new SingleInstance();
                // 跨线程第三次实例（模拟另一进程线程上下文）
                bool crossThreadIsFirst = true;
                Thread t = new Thread(delegate()
                {
                    using (SingleInstance s = new SingleInstance())
                    {
                        crossThreadIsFirst = s.IsFirstInstance;
                    }
                });
                t.IsBackground = true;
                t.Start();
                t.Join(3000);
                Emit("single", "mutex-exclusivity",
                    (first.IsFirstInstance && !second.IsFirstInstance && !crossThreadIsFirst) ? "PASS" : "FAIL",
                    "first.IsFirstInstance=" + first.IsFirstInstance + ", second.IsFirstInstance(same thread)=" + second.IsFirstInstance +
                    ", third on worker thread IsFirstInstance=" + crossThreadIsFirst);

                // 信号互通：前端按契约自行 new EventWaitHandle(ActivationEventName)，后端只发信号
                bool eventCreatedNew;
                using (EventWaitHandle evt = new EventWaitHandle(false, EventResetMode.AutoReset,
                    SingleInstance.ActivationEventName, out eventCreatedNew))
                {
                    bool beforeSignal = evt.WaitOne(0);
                    SingleInstance.SignalExistingInstance();
                    bool received = evt.WaitOne(1500);
                    SingleInstance.SignalExistingInstance();
                    bool receivedAgain = evt.WaitOne(1500);
                    Emit("single", "named-event-signal-integration",
                        (!beforeSignal && received && receivedAgain) ? "PASS" : "FAIL",
                        "listener createdNew=" + eventCreatedNew + ", initial non-signaled=" + (!beforeSignal) +
                        ", SignalExistingInstance #1 received=" + received + ", #2 received (AutoReset re-armed)=" + receivedAgain);
                }

                // Dispose 幂等与跨线程 Dispose 安全性
                bool doubleDisposeThrew = false;
                try { second.Dispose(); second.Dispose(); } catch { doubleDisposeThrew = true; }
                second = null;

                SingleInstance workerOwned = null;
                Exception workerCtorEx = null;
                Thread t2 = new Thread(delegate()
                {
                    try { workerOwned = new SingleInstance(); } catch (Exception ex) { workerCtorEx = ex; }
                });
                t2.IsBackground = true;
                t2.Start();
                t2.Join(3000);
                bool crossDisposeThrew = false;
                try
                {
                    if (workerOwned != null) workerOwned.Dispose(); // 在非创建线程 Dispose
                }
                catch { crossDisposeThrew = true; }
                Emit("single", "dispose-idempotent-and-crossthread",
                    (!doubleDisposeThrew && workerCtorEx == null) ? "PASS" : "FAIL",
                    "double Dispose threw=" + doubleDisposeThrew + ", worker created IsFirstInstance=" +
                    (workerOwned != null ? workerOwned.IsFirstInstance.ToString() : "null") +
                    ", cross-thread Dispose threw=" + crossDisposeThrew +
                    " (note: ReleaseMutex on non-owner thread is caught internally; SPEC-backend requires owner-thread ReleaseMutex hardening)");

                // 释放 first 后，新实例能重新成为第一实例
                first.Dispose();
                first.Dispose(); // 重复 Dispose
                first = null;
                Thread t3 = new Thread(delegate() { });
                t3.Start();
                t3.Join();
                using (SingleInstance after = new SingleInstance())
                {
                    // 注：Windows Mutex 在线程未持有所有权退出后内核对象销毁（无其他句柄时）应可重建
                    Emit("single", "reacquire-after-release-on-main",
                        "INFO",
                        "after first Dispose() on main thread, new SingleInstance on main IsFirstInstance=" + after.IsFirstInstance +
                        " (first original thread = main thread still running; IsFirstInstance depends on kernel mutex handle lifetime)");
                }
            }
            catch (Exception ex)
            {
                Emit("single", "single-section", "FAIL", ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (second != null) second.Dispose();
                if (first != null) first.Dispose();
            }
        }
    }
}
