using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>界面构建部分（前端所有）。v1.0.1 与 v1.0.0 布局完全一致。</summary>
    public sealed partial class MainForm : Form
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
    }
}
