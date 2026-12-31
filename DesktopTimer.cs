using System;
using System.Diagnostics;
using System.Drawing;
using System.Media;
using System.Windows.Forms;

namespace DesktopTimer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public sealed class MainForm : Form
    {
        private readonly Timer uiTimer;

        private readonly Stopwatch stopwatch = new Stopwatch();
        private Label swDisplay;

        private NumericUpDown cdHours;
        private NumericUpDown cdMinutes;
        private NumericUpDown cdSeconds;
        private Control[] cdInputs;
        private Label cdDisplay;
        private Label cdStatus;
        private TimeSpan cdRemaining = TimeSpan.Zero;
        private DateTime cdEnd;
        private bool cdRunning;

        private NumericUpDown pomoWork;
        private NumericUpDown pomoRest;
        private NumericUpDown pomoCycles;
        private Control[] pomoInputs;
        private Label pomoDisplay;
        private Label pomoStatus;
        private TimeSpan pomoRemaining = TimeSpan.FromMinutes(25);
        private DateTime pomoEnd;
        private bool pomoRunning;
        private string pomoPhase = "work";
        private int pomoCompleted;
        private int pomoWorkConfig = 25;
        private int pomoRestConfig = 5;
        private int pomoCyclesConfig = 4;

        private DateTimePicker alarmTime;
        private TextBox alarmMessage;
        private CheckBox alarmDaily;
        private Button alarmSetButton;
        private Label alarmStatus;
        private DateTime? alarmTarget;

        public MainForm()
        {
            Text = "简单桌面计时器";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(540, 500);
            MinimumSize = new Size(520, 480);
            Font = new Font("Microsoft YaHei UI", 10F);
            BackColor = Color.White;

            Panel header = new Panel { Dock = DockStyle.Top, Height = 82 };
            Label title = new Label
            {
                Text = "桌面计时器",
                Font = new Font("Microsoft YaHei UI", 20F, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(22, 12)
            };
            Label subtitle = new Label
            {
                Text = "正计时 · 倒计时 · 番茄钟 · 定时提醒",
                ForeColor = Color.FromArgb(100, 116, 139),
                AutoSize = true,
                Location = new Point(25, 53)
            };
            header.Controls.Add(title);
            header.Controls.Add(subtitle);
            Controls.Add(header);

            TabControl tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei UI", 10F),
                Padding = new Point(16, 8)
            };
            Controls.Add(tabs);
            tabs.BringToFront();
            header.BringToFront();

            TabPage swPage = new TabPage("正计时");
            TabPage cdPage = new TabPage("倒计时");
            TabPage pomoPage = new TabPage("番茄钟");
            TabPage alarmPage = new TabPage("定时");
            tabs.TabPages.Add(swPage);
            tabs.TabPages.Add(cdPage);
            tabs.TabPages.Add(pomoPage);
            tabs.TabPages.Add(alarmPage);

            BuildStopwatch(swPage);
            BuildCountdown(cdPage);
            BuildPomodoro(pomoPage);
            BuildAlarm(alarmPage);

            uiTimer = new Timer { Interval = 100 };
            uiTimer.Tick += TickAll;
            uiTimer.Start();
        }

        private static TableLayoutPanel Page(int rowCount)
        {
            TableLayoutPanel page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = rowCount,
                Padding = new Padding(18),
                BackColor = Color.White
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            return page;
        }

        private static Label TextLabel(string text, bool subdued)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.None,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = subdued ? Color.FromArgb(100, 116, 139) : Color.FromArgb(15, 23, 42)
            };
        }

        private static Label DisplayLabel(string text)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Consolas", 30F, FontStyle.Bold),
                AutoSize = true,
                Anchor = AnchorStyles.None,
                ForeColor = Color.FromArgb(15, 23, 42)
            };
        }

        private static FlowLayoutPanel ButtonRow(params Button[] buttons)
        {
            FlowLayoutPanel row = new FlowLayoutPanel
            {
                AutoSize = true,
                Anchor = AnchorStyles.None,
                WrapContents = false
            };
            foreach (Button button in buttons)
            {
                row.Controls.Add(button);
            }
            return row;
        }

        private static Button MakeButton(string text, EventHandler action)
        {
            Button button = new Button
            {
                Text = text,
                Width = 88,
                Height = 36,
                Margin = new Padding(6),
                FlatStyle = FlatStyle.System
            };
            button.Click += action;
            return button;
        }

        private static NumericUpDown Number(int minimum, int maximum, int value)
        {
            return new NumericUpDown
            {
                Minimum = minimum,
                Maximum = maximum,
                Value = value,
                Width = 68,
                TextAlign = HorizontalAlignment.Center,
                Margin = new Padding(5)
            };
        }

        private static FlowLayoutPanel SettingItem(string label, Control editor)
        {
            FlowLayoutPanel item = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Margin = new Padding(5)
            };
            editor.Anchor = AnchorStyles.None;
            Label caption = TextLabel(label, true);
            caption.Anchor = AnchorStyles.None;
            item.Controls.Add(editor);
            item.Controls.Add(caption);
            return item;
        }

        private static FlowLayoutPanel SettingsRow(params Control[] items)
        {
            FlowLayoutPanel row = new FlowLayoutPanel
            {
                AutoSize = true,
                Anchor = AnchorStyles.None,
                WrapContents = true
            };
            foreach (Control item in items)
            {
                row.Controls.Add(item);
            }
            return row;
        }

        private static void SetEnabled(Control[] controls, bool enabled)
        {
            foreach (Control control in controls)
            {
                control.Enabled = enabled;
            }
        }

        private static string FormatHms(TimeSpan value, bool tenths)
        {
            if (value < TimeSpan.Zero) value = TimeSpan.Zero;
            long hours = (long)value.TotalHours;
            string result = string.Format("{0:00}:{1:00}:{2:00}", hours, value.Minutes, value.Seconds);
            return tenths ? result + "." + (value.Milliseconds / 100) : result;
        }

        private static string FormatMs(TimeSpan value)
        {
            long totalSeconds = (long)Math.Ceiling(Math.Max(0, value.TotalSeconds));
            return string.Format("{0:00}:{1:00}", totalSeconds / 60, totalSeconds % 60);
        }

        private void BuildStopwatch(TabPage tab)
        {
            TableLayoutPanel page = Page(4);
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 20F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 35F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 20F));
            tab.Controls.Add(page);

            page.Controls.Add(TextLabel("记录已经过的时间", false), 0, 0);
            swDisplay = DisplayLabel("00:00:00.0");
            page.Controls.Add(swDisplay, 0, 1);
            page.Controls.Add(ButtonRow(
                MakeButton("开始", delegate { stopwatch.Start(); }),
                MakeButton("暂停", delegate { stopwatch.Stop(); }),
                MakeButton("重置", delegate { stopwatch.Reset(); swDisplay.Text = "00:00:00.0"; })
            ), 0, 2);
            page.Controls.Add(TextLabel("暂停后可继续计时，重置会清零。", true), 0, 3);
        }

        private void BuildCountdown(TabPage tab)
        {
            TableLayoutPanel page = Page(5);
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 27F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 27F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 12F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 12F));
            tab.Controls.Add(page);

            cdHours = Number(0, 999, 0);
            cdMinutes = Number(0, 59, 5);
            cdSeconds = Number(0, 59, 0);
            cdInputs = new Control[] { cdHours, cdMinutes, cdSeconds };
            page.Controls.Add(SettingsRow(
                SettingItem("小时", cdHours),
                SettingItem("分钟", cdMinutes),
                SettingItem("秒", cdSeconds)
            ), 0, 0);

            cdDisplay = DisplayLabel("00:05:00");
            page.Controls.Add(cdDisplay, 0, 1);
            page.Controls.Add(ButtonRow(
                MakeButton("开始", CdStart),
                MakeButton("暂停", CdPause),
                MakeButton("重置", CdReset)
            ), 0, 2);
            cdStatus = TextLabel("设置时长后点击开始", true);
            page.Controls.Add(cdStatus, 0, 3);
        }

        private void CdStart(object sender, EventArgs e)
        {
            if (cdRunning) return;
            if (cdRemaining <= TimeSpan.Zero)
            {
                int total = (int)cdHours.Value * 3600 + (int)cdMinutes.Value * 60 + (int)cdSeconds.Value;
                if (total <= 0)
                {
                    MessageBox.Show(this, "倒计时必须大于 0 秒。", "时间设置有误",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                cdRemaining = TimeSpan.FromSeconds(total);
            }
            cdEnd = DateTime.Now + cdRemaining;
            cdRunning = true;
            SetEnabled(cdInputs, false);
            cdStatus.Text = "倒计时进行中";
        }

        private void CdPause(object sender, EventArgs e)
        {
            if (!cdRunning) return;
            cdRemaining = cdEnd - DateTime.Now;
            if (cdRemaining < TimeSpan.Zero) cdRemaining = TimeSpan.Zero;
            cdRunning = false;
            SetEnabled(cdInputs, true);
            cdStatus.Text = "已暂停，可继续计时";
        }

        private void CdReset(object sender, EventArgs e)
        {
            cdRunning = false;
            cdRemaining = TimeSpan.Zero;
            SetEnabled(cdInputs, true);
            int total = (int)cdHours.Value * 3600 + (int)cdMinutes.Value * 60 + (int)cdSeconds.Value;
            cdDisplay.Text = FormatHms(TimeSpan.FromSeconds(total), false);
            cdStatus.Text = "设置时长后点击开始";
        }

        private void BuildPomodoro(TabPage tab)
        {
            TableLayoutPanel page = Page(5);
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 27F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 12F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 22F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 14F));
            tab.Controls.Add(page);

            pomoWork = Number(1, 180, 25);
            pomoRest = Number(1, 60, 5);
            pomoCycles = Number(1, 20, 4);
            pomoInputs = new Control[] { pomoWork, pomoRest, pomoCycles };
            page.Controls.Add(SettingsRow(
                SettingItem("专注（分钟）", pomoWork),
                SettingItem("休息（分钟）", pomoRest),
                SettingItem("轮数", pomoCycles)
            ), 0, 0);

            pomoDisplay = DisplayLabel("25:00");
            page.Controls.Add(pomoDisplay, 0, 1);
            pomoStatus = TextLabel("准备开始第 1 轮专注", false);
            page.Controls.Add(pomoStatus, 0, 2);
            page.Controls.Add(ButtonRow(
                MakeButton("开始", PomoStart),
                MakeButton("暂停", PomoPause),
                MakeButton("重置", PomoReset)
            ), 0, 3);
            page.Controls.Add(TextLabel("专注与休息自动轮换，完成全部轮数后停止。", true), 0, 4);
        }

        private void PomoStart(object sender, EventArgs e)
        {
            if (pomoRunning) return;
            if (pomoPhase == "done")
            {
                pomoPhase = "work";
                pomoCompleted = 0;
                pomoRemaining = TimeSpan.Zero;
            }
            if (pomoRemaining <= TimeSpan.Zero)
            {
                pomoWorkConfig = (int)pomoWork.Value;
                pomoRestConfig = (int)pomoRest.Value;
                pomoCyclesConfig = (int)pomoCycles.Value;
                pomoPhase = "work";
                pomoCompleted = 0;
                pomoRemaining = TimeSpan.FromMinutes(pomoWorkConfig);
            }
            pomoEnd = DateTime.Now + pomoRemaining;
            pomoRunning = true;
            SetEnabled(pomoInputs, false);
            UpdatePomoStatus();
        }

        private void PomoPause(object sender, EventArgs e)
        {
            if (!pomoRunning) return;
            pomoRemaining = pomoEnd - DateTime.Now;
            if (pomoRemaining < TimeSpan.Zero) pomoRemaining = TimeSpan.Zero;
            pomoRunning = false;
            SetEnabled(pomoInputs, true);
            pomoStatus.Text = "已暂停，可继续当前番茄钟";
        }

        private void PomoReset(object sender, EventArgs e)
        {
            pomoRunning = false;
            pomoPhase = "work";
            pomoCompleted = 0;
            pomoWorkConfig = (int)pomoWork.Value;
            pomoRestConfig = (int)pomoRest.Value;
            pomoCyclesConfig = (int)pomoCycles.Value;
            pomoRemaining = TimeSpan.FromMinutes(pomoWorkConfig);
            SetEnabled(pomoInputs, true);
            pomoDisplay.Text = FormatMs(pomoRemaining);
            pomoStatus.Text = "准备开始第 1 轮专注";
        }

        private void UpdatePomoStatus()
        {
            if (pomoPhase == "work")
            {
                int round = Math.Min(pomoCompleted + 1, pomoCyclesConfig);
                pomoStatus.Text = string.Format("专注中 · 第 {0}/{1} 轮", round, pomoCyclesConfig);
            }
            else if (pomoPhase == "rest")
            {
                pomoStatus.Text = string.Format("休息中 · 已完成 {0}/{1} 轮", pomoCompleted, pomoCyclesConfig);
            }
            else
            {
                pomoStatus.Text = string.Format("已完成全部 {0} 轮，辛苦了！", pomoCyclesConfig);
            }
        }

        private void FinishPomoPhase()
        {
            if (pomoPhase == "work")
            {
                pomoCompleted++;
                if (pomoCompleted >= pomoCyclesConfig)
                {
                    pomoPhase = "done";
                    pomoRemaining = TimeSpan.Zero;
                    pomoRunning = false;
                    SetEnabled(pomoInputs, true);
                    UpdatePomoStatus();
                    Notify("番茄钟完成", "已完成全部 " + pomoCyclesConfig + " 轮，辛苦了！");
                    return;
                }
                pomoPhase = "rest";
                pomoRemaining = TimeSpan.FromMinutes(pomoRestConfig);
                Notify("专注结束", "第 " + pomoCompleted + " 轮完成，休息 " + pomoRestConfig + " 分钟。");
            }
            else
            {
                pomoPhase = "work";
                pomoRemaining = TimeSpan.FromMinutes(pomoWorkConfig);
                Notify("休息结束", "开始下一轮专注。");
            }
            pomoEnd = DateTime.Now + pomoRemaining;
            pomoRunning = true;
            UpdatePomoStatus();
        }

        private void BuildAlarm(TabPage tab)
        {
            TableLayoutPanel page = Page(4);
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 42F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 20F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 20F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 18F));
            tab.Controls.Add(page);

            TableLayoutPanel form = new TableLayoutPanel
            {
                AutoSize = true,
                Anchor = AnchorStyles.None,
                ColumnCount = 2,
                RowCount = 3
            };
            form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            form.Controls.Add(TextLabel("提醒时间（24 小时制）", false), 0, 0);
            alarmTime = new DateTimePicker
            {
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "HH:mm",
                ShowUpDown = true,
                Width = 100,
                Value = DateTime.Now.AddMinutes(1),
                Margin = new Padding(14, 6, 6, 6)
            };
            form.Controls.Add(alarmTime, 1, 0);
            form.Controls.Add(TextLabel("提醒内容", false), 0, 1);
            alarmMessage = new TextBox
            {
                Text = "时间到了！",
                Width = 220,
                Margin = new Padding(14, 6, 6, 6)
            };
            form.Controls.Add(alarmMessage, 1, 1);
            alarmDaily = new CheckBox { Text = "每天重复", AutoSize = true };
            form.Controls.Add(alarmDaily, 1, 2);
            page.Controls.Add(form, 0, 0);

            alarmStatus = TextLabel("尚未设置定时提醒", false);
            page.Controls.Add(alarmStatus, 0, 1);
            alarmSetButton = MakeButton("启动定时", AlarmSet);
            page.Controls.Add(ButtonRow(
                alarmSetButton,
                MakeButton("取消定时", AlarmCancel)
            ), 0, 2);
            page.Controls.Add(TextLabel(
                "时间早于当前时间时，将自动安排到明天。\n请保持程序运行，提醒会弹窗并播放提示音。", true), 0, 3);
        }

        private void AlarmSet(object sender, EventArgs e)
        {
            DateTime now = DateTime.Now;
            DateTime target = DateTime.Today + alarmTime.Value.TimeOfDay;
            target = new DateTime(target.Year, target.Month, target.Day, target.Hour, target.Minute, 0);
            if (target <= now) target = target.AddDays(1);
            alarmTarget = target;
            SetAlarmControls(false);
            alarmStatus.Text = "下次提醒：" + target.ToString("yyyy-MM-dd HH:mm");
        }

        private void AlarmCancel(object sender, EventArgs e)
        {
            alarmTarget = null;
            SetAlarmControls(true);
            alarmStatus.Text = "尚未设置定时提醒";
        }

        private void SetAlarmControls(bool enabled)
        {
            alarmTime.Enabled = enabled;
            alarmMessage.Enabled = enabled;
            alarmDaily.Enabled = enabled;
            alarmSetButton.Enabled = enabled;
        }

        private void TickAll(object sender, EventArgs e)
        {
            swDisplay.Text = FormatHms(stopwatch.Elapsed, true);

            if (cdRunning)
            {
                cdRemaining = cdEnd - DateTime.Now;
                if (cdRemaining <= TimeSpan.Zero)
                {
                    cdRemaining = TimeSpan.Zero;
                    cdRunning = false;
                    SetEnabled(cdInputs, true);
                    cdStatus.Text = "倒计时结束";
                    cdDisplay.Text = "00:00:00";
                    Notify("倒计时结束", "设定的时间已经到了。");
                }
                else
                {
                    cdDisplay.Text = FormatHms(TimeSpan.FromSeconds(Math.Ceiling(cdRemaining.TotalSeconds)), false);
                }
            }

            if (pomoRunning)
            {
                pomoRemaining = pomoEnd - DateTime.Now;
                if (pomoRemaining <= TimeSpan.Zero) FinishPomoPhase();
                pomoDisplay.Text = FormatMs(pomoRemaining);
            }

            if (alarmTarget.HasValue)
            {
                DateTime now = DateTime.Now;
                TimeSpan remaining = alarmTarget.Value - now;
                if (remaining.TotalSeconds > 0)
                {
                    alarmStatus.Text = "下次提醒：" + alarmTarget.Value.ToString("yyyy-MM-dd HH:mm") +
                        "\n剩余 " + FormatHms(TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds)), false);
                }
                else
                {
                    string message = string.IsNullOrWhiteSpace(alarmMessage.Text) ? "时间到了！" : alarmMessage.Text.Trim();
                    if (alarmDaily.Checked)
                    {
                        DateTime next = alarmTarget.Value;
                        while (next <= now) next = next.AddDays(1);
                        alarmTarget = next;
                        alarmStatus.Text = "下次提醒：" + next.ToString("yyyy-MM-dd HH:mm");
                    }
                    else
                    {
                        alarmTarget = null;
                        SetAlarmControls(true);
                        alarmStatus.Text = "定时提醒已触发";
                    }
                    Notify("定时提醒", message);
                }
            }
        }

        private static void Notify(string title, string text)
        {
            SystemSounds.Asterisk.Play();
            Form notice = new Form
            {
                Text = title,
                Width = 380,
                Height = 180,
                StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                TopMost = true,
                Font = new Font("Microsoft YaHei UI", 10F)
            };
            Label label = new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(20)
            };
            Button ok = new Button
            {
                Text = "知道了",
                Width = 90,
                Height = 34,
                Dock = DockStyle.Bottom,
                Margin = new Padding(10)
            };
            ok.Click += delegate { notice.Close(); };
            notice.Controls.Add(label);
            notice.Controls.Add(ok);
            notice.AcceptButton = ok;
            notice.Show();
        }
    }
}
