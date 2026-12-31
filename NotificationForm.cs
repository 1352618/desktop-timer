using System;
using System.Drawing;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>
    /// 强提醒窗（前端所有）：全局单例不堆叠、无模态显示、循环提示音最长 60 秒自动停止、
    /// 「停止提醒」立即静音关闭、FlashWindowEx 闪烁主窗任务栏直至主窗激活。
    /// </summary>
    internal sealed class NotificationForm : Form
    {
        private const uint FlashwStop = 0;
        private const uint FlashwCaption = 1;
        private const uint FlashwTray = 2;
        private const uint FlashwAll = FlashwCaption | FlashwTray;
        private const uint FlashwTimerNoFg = 12; // 0x0000000C：持续闪烁直到窗口成为前台窗口
        private const double MaxSoundSeconds = 60.0;

        [StructLayout(LayoutKind.Sequential)]
        private struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        private static NotificationForm currentInstance;
        private static IntPtr mainWindowHandle;
        private static readonly Font TitleFont = new Font("Microsoft YaHei UI", 11.5F, FontStyle.Bold);
        private static readonly Font BodyFont = new Font("Microsoft YaHei UI", 10F);
        private static readonly Font ButtonFont = new Font("Microsoft YaHei UI", 10F);

        // 非交互自测静音开关：默认 false，仅 tests/frontend 在测试期间临时置 true 并 finally 还原。
        internal static bool SuppressAudioForTests = false;
        internal static int ShowCallCountForTests = 0;

        private readonly Label titleLabel;
        private readonly Label bodyLabel;
        private readonly Button stopButton;
        private Timer soundTimer;
        private SoundPlayer soundPlayer;
        private bool usingFallbackSound;
        private DateTime soundStartedAt;
        private bool soundEnabled = true;

        public static void ShowNotice(string title, string text)
        {
            ShowNotice(title, text, true, IntPtr.Zero);
        }

        internal static void ShowNotice(string title, string text, bool soundEnabled)
        {
            ShowNotice(title, text, soundEnabled, IntPtr.Zero);
        }

        internal static void ShowNotice(string title, string text, bool soundEnabled, IntPtr mainWindow)
        {
            if (mainWindow != IntPtr.Zero) mainWindowHandle = mainWindow;

            // 非 UI 线程调用时转交已有窗口或主窗句柄所在 UI 线程。
            if (currentInstance != null && !currentInstance.IsDisposed &&
                currentInstance.IsHandleCreated && currentInstance.InvokeRequired)
            {
                currentInstance.BeginInvoke(new Action<string, string, bool>(ShowNoticeCore), title, text, soundEnabled);
                return;
            }
            ShowNoticeCore(title, text, soundEnabled);
        }

        private static void ShowNoticeCore(string title, string text, bool sound)
        {
            ShowCallCountForTests++;
            bool isNew = currentInstance == null || currentInstance.IsDisposed;
            if (isNew)
            {
                currentInstance = new NotificationForm();
            }
            currentInstance.UpdateNotice(title ?? string.Empty, text ?? string.Empty, sound);
            FlashMainWindow();
        }

        internal static bool IsNoticeOpen
        {
            get { return currentInstance != null && !currentInstance.IsDisposed && !currentInstance.Disposing; }
        }

        internal static int OpenInstanceCount
        {
            get { return IsNoticeOpen ? 1 : 0; }
        }

        internal static bool IsSoundLoopActive
        {
            get
            {
                return currentInstance != null && !currentInstance.IsDisposed &&
                       currentInstance.soundTimer != null && currentInstance.soundTimer.Enabled;
            }
        }

        internal static string CurrentTitleForTests
        {
            get { return currentInstance != null && !currentInstance.IsDisposed ? currentInstance.titleLabel.Text : null; }
        }

        internal static string CurrentBodyForTests
        {
            get { return currentInstance != null && !currentInstance.IsDisposed ? currentInstance.bodyLabel.Text : null; }
        }

        internal static bool ClickStopForTests()
        {
            if (!IsNoticeOpen) return false;
            currentInstance.stopButton.PerformClick();
            return true;
        }

        internal static void BackdateSoundForTests(double seconds)
        {
            if (currentInstance != null && !currentInstance.IsDisposed)
            {
                currentInstance.soundStartedAt = DateTime.Now.AddSeconds(-seconds);
            }
        }

        internal static void PumpSoundTickForTests()
        {
            if (currentInstance != null && !currentInstance.IsDisposed)
            {
                currentInstance.OnSoundTick(currentInstance, EventArgs.Empty);
            }
        }

        internal static void StopNotice()
        {
            NotificationForm instance = currentInstance;
            if (instance != null && !instance.IsDisposed)
            {
                instance.Close();
            }
            currentInstance = null;
            StopFlash();
        }

        internal static void StopFlash()
        {
            if (mainWindowHandle == IntPtr.Zero) return;
            FlashHandle(mainWindowHandle, FlashwStop);
        }

        internal static void StopFlashForHandle(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            FlashHandle(handle, FlashwStop);
        }

        private static void FlashMainWindow()
        {
            if (mainWindowHandle == IntPtr.Zero) return;
            // FLASHW_TIMERNOFG：持续闪烁直至主窗来到前台激活；主窗 Activated 事件也会显式发送 FLASHW_STOP。
            FlashHandle(mainWindowHandle, FlashwAll | FlashwTimerNoFg);
        }

        private static void FlashHandle(IntPtr handle, uint flags)
        {
            try
            {
                FLASHWINFO info = new FLASHWINFO();
                info.cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO));
                info.hwnd = handle;
                info.dwFlags = flags;
                info.uCount = flags == FlashwStop ? 1U : 0U;
                info.dwTimeout = 0U;
                FlashWindowEx(ref info);
            }
            catch
            {
                // 闪烁失败不影响弹窗与提醒主流程。
            }
        }

        internal static bool ShouldStopSoundLoop(TimeSpan elapsed)
        {
            return elapsed.TotalSeconds >= MaxSoundSeconds;
        }

        private NotificationForm()
        {
            Text = "定时提醒";
            Name = "NotificationForm";
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            TopMost = true;
            KeyPreview = true;
            BackColor = Color.White;
            ForeColor = Color.FromArgb(0x11, 0x11, 0x11);
            Font = BodyFont;
            ClientSize = new Size(460, 176);

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2), area.Top + 20);

            TableLayoutPanel layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(20, 16, 20, 16),
                BackColor = Color.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));

            titleLabel = new Label
            {
                Name = "noticeTitleLabel",
                Text = "提醒",
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = TitleFont,
                ForeColor = Color.Black,
                BackColor = Color.White,
                TextAlign = ContentAlignment.MiddleLeft
            };
            layout.Controls.Add(titleLabel, 0, 0);

            bodyLabel = new Label
            {
                Name = "noticeBodyLabel",
                Text = string.Empty,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = BodyFont,
                ForeColor = Color.FromArgb(0x55, 0x55, 0x55),
                BackColor = Color.White,
                TextAlign = ContentAlignment.TopLeft,
                Padding = new Padding(0, 4, 0, 4)
            };
            layout.Controls.Add(bodyLabel, 0, 1);

            TableLayoutPanel stopRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.White,
                Margin = new Padding(0)
            };
            stopRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            stopRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            stopRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            ThemeButton stopThemeButton = new ThemeButton
            {
                Name = "noticeStopButton",
                Role = "primary",
                Text = "停止提醒",
                Size = new Size(124, 40),
                Font = ButtonFont,
                Anchor = AnchorStyles.None
            };
            stopThemeButton.ApplyPalette(ThemePalette.Get("dark"));
            stopThemeButton.Click += OnStopClick;
            stopButton = stopThemeButton;
            stopRow.Controls.Add(stopButton, 1, 0);

            layout.Controls.Add(stopRow, 0, 2);
            Controls.Add(layout);

            AcceptButton = stopButton;
            CancelButton = stopButton;
        }

        private void UpdateNotice(string title, string text, bool sound)
        {
            StopSoundInternal();
            Text = string.IsNullOrEmpty(title) ? "提醒" : title;
            titleLabel.Text = Text;
            bodyLabel.Text = text;
            soundEnabled = sound;

            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            TopMost = true;
            if (!Visible) Show();
            BringToFront();
            Activate();

            // soundEnabled=false 时不创建循环音计时器、不播放任何声音。
            if (!soundEnabled) return;

            soundStartedAt = DateTime.Now;
            usingFallbackSound = false;
            string wavPath = ResolveSystemWavPath();
            if (!string.IsNullOrEmpty(wavPath))
            {
                try
                {
                    soundPlayer = new SoundPlayer(wavPath);
                }
                catch
                {
                    soundPlayer = null;
                }
            }
            usingFallbackSound = soundPlayer == null;

            soundTimer = new Timer { Interval = 1200 };
            soundTimer.Tick += OnSoundTick;
            soundTimer.Start();
            PlayOnceInternal();
        }

        private static string ResolveSystemWavPath()
        {
            try
            {
                string root = Environment.GetEnvironmentVariable("SystemRoot");
                if (string.IsNullOrEmpty(root)) return string.Empty;
                string path = Path.Combine(Path.Combine(root, "Media"), "notify.wav");
                return File.Exists(path) ? path : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private void PlayOnceInternal()
        {
            if (!soundEnabled || SuppressAudioForTests) return;
            try
            {
                if (!usingFallbackSound && soundPlayer != null)
                {
                    soundPlayer.Stop();
                    soundPlayer.Play();
                    return;
                }
            }
            catch
            {
                usingFallbackSound = true;
            }
            try
            {
                SystemSounds.Asterisk.Play();
            }
            catch
            {
                // 无音频设备时静默降级。
            }
        }

        private void OnSoundTick(object sender, EventArgs e)
        {
            if (ShouldStopSoundLoop(DateTime.Now - soundStartedAt))
            {
                // 最长 60 秒自动停止循环音（提醒窗保留供用户查看，点击「停止提醒」即关闭）。
                StopSoundInternal();
                return;
            }
            PlayOnceInternal();
        }

        private void StopSoundInternal()
        {
            if (soundTimer != null)
            {
                soundTimer.Stop();
                soundTimer.Tick -= OnSoundTick;
                soundTimer.Dispose();
                soundTimer = null;
            }
            if (soundPlayer != null)
            {
                try { soundPlayer.Stop(); } catch { }
                try { soundPlayer.Dispose(); } catch { }
                soundPlayer = null;
            }
        }

        private void OnStopClick(object sender, EventArgs e)
        {
            StopSoundInternal();
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                StopSoundInternal();
                Close();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopSoundInternal();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopSoundInternal();
            if (ReferenceEquals(currentInstance, this)) currentInstance = null;
            base.OnFormClosed(e);
        }
    }
}
