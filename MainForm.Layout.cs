using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace DesktopTimer
{
    internal sealed class LapEntry
    {
        public TimeSpan Lap { get; private set; }
        public TimeSpan Total { get; private set; }

        public LapEntry(TimeSpan lap, TimeSpan total)
        {
            Lap = lap;
            Total = total;
        }
    }

    /// <summary>主窗布局、主题、托盘与纯状态映射部分（前端所有，按定稿设计稿实现）。</summary>
    public sealed partial class MainForm : Form
    {
        internal SettingsStore settings;
        internal ITimerEngine cdEngine;
        internal ITimerEngine pomoEngine;

        internal Timer uiTimer;
        internal Timer flashTabTimer;
        internal ThemeButton flashingTabButton;
        internal int flashTickCount;

        internal bool loadingSettings;
        internal bool syncingCdInputs;
        internal bool syncingPomoInputs;
        internal bool uiReady;
        internal bool allowRealExit;
        internal bool cleanedUp;
        internal bool isFullscreen;
        internal bool alarmJustFired;
        internal bool advancingPomoPhase;

        internal string currentThemeName = "dark";
        internal ThemePalette currentPalette = ThemePalette.Get("dark");
        internal int currentModuleIndex;

        internal readonly Stopwatch stopwatch = new Stopwatch();
        internal readonly List<LapEntry> lapEntries = new List<LapEntry>();
        internal TimeSpan lastLapTotal = TimeSpan.Zero;
        internal TimeSpan lastCdRemaining = TimeSpan.Zero;
        internal TimeSpan lastPomoRemaining = TimeSpan.FromMinutes(25);

        internal string pomoPhase = "work";
        internal int pomoCompleted;
        internal int pomoWorkConfig = 25;
        internal int pomoRestConfig = 5;
        internal int pomoCyclesConfig = 4;

        internal DateTime? alarmTarget;

        internal FormBorderStyle savedBorderStyle = FormBorderStyle.Sizable;
        internal FormWindowState savedWindowState = FormWindowState.Normal;

        // 顶栏控件
        internal RoundedCardPanel usageCardPanel;
        internal Panel usageIconPanel;
        internal Label usageTitleLabel;
        internal Label usageSubtitleLabel;
        internal Label usageArrowLabel;
        internal RoundedCardPanel langPillPanel;
        internal Label langPillLabel;
        internal FlowLayoutPanel themeDotsPanel;
        internal ThemeDotButton[] themeDots;

        // 模块标签与四个面板
        internal ThemeButton[] moduleTabButtons;
        internal Panel moduleHost;
        internal Panel swPanel;
        internal Panel cdPanel;
        internal Panel pomoPanel;
        internal Panel alarmPanel;

        // 正计时
        internal Label swDisplay;
        internal Label swStatus;
        internal ThemeButton swLapButton;
        internal ThemeButton swStartButton;
        internal ThemeButton swResetButton;
        internal RoundedCardPanel lapsCard;
        internal Label lapsTitleLabel;
        internal Panel lapsListPanel;

        // 倒计时
        internal NumericUpDown cdHours;
        internal NumericUpDown cdMinutes;
        internal NumericUpDown cdSeconds;
        internal Control[] cdInputs;
        internal ThemeButton[] cdPresetButtons;
        internal Label cdDisplay;
        internal Label cdStatus;
        internal ThemeButton cdStartButton;
        internal ThemeButton cdResetButton;

        // 番茄钟
        internal NumericUpDown pomoWork;
        internal NumericUpDown pomoRest;
        internal NumericUpDown pomoCycles;
        internal Control[] pomoInputs;
        internal Label pomoDisplay;
        internal Label pomoStatus;
        internal ThemeButton pomoStartButton;
        internal ThemeButton pomoResetButton;

        // 定时提醒
        internal DateTimePicker alarmTime;
        internal TextBox alarmMessage;
        internal CheckBox alarmDaily;
        internal Label alarmDisplay;
        internal Label alarmStatus;
        internal ThemeButton alarmSetButton;
        internal ThemeButton alarmCancelButton;

        // 通用设置
        internal CheckBox topMostCheckBox;
        internal CheckBox closeToTrayCheckBox;
        internal CheckBox soundEnabledCheckBox;

        // 托盘与使用介绍
        internal NotifyIcon notifyIcon;
        internal ContextMenuStrip trayMenu;
        internal ToolStripMenuItem trayShowItem;
        internal ToolStripMenuItem trayExitItem;
        internal UsageGuideForm guideForm;

        private Icon extractedIcon;
        private Font displayFont;
        private Font monoFont;
        private Font lapFont;
        private Font baseFont;
        private Font boldFont;
        private Font captionFont;
        private Font usageSubFont;
        private Font tabFontRegular;
        private Font tabFontBold;
        private Font arrowFont;
        private Font pillFont;
        private ToolTip dotToolTip;
        private bool ownFontsDisposed;

        internal int CurrentModuleIndex
        {
            get { return currentModuleIndex; }
        }

        public MainForm()
            : this(CreateDefaultSettingsStore(), null, null)
        {
        }

        internal MainForm(SettingsStore settingsStore, ITimerEngine countdownEngine, ITimerEngine pomodoroEngine)
        {
            settings = settingsStore ?? CreateDefaultSettingsStore();
            cdEngine = countdownEngine ?? new TimingCore();
            pomoEngine = pomodoroEngine ?? new TimingCore();

            BuildUiShell();
            LoadSettingsToControls();

            // 初始按读取后的时长同步引擎（不弹窗、不写回设置）。
            syncingCdInputs = true;
            syncingPomoInputs = true;
            cdEngine.SetDuration(TimeSpan.FromSeconds(GetCountdownInputSeconds()));
            pomoPhase = "work";
            pomoCompleted = 0;
            pomoWorkConfig = (int)pomoWork.Value;
            pomoRestConfig = (int)pomoRest.Value;
            pomoCyclesConfig = (int)pomoCycles.Value;
            pomoEngine.SetDuration(TimeSpan.FromMinutes(pomoWorkConfig));
            syncingCdInputs = false;
            syncingPomoInputs = false;

            ApplyTheme(currentThemeName, false);
            uiReady = true;
            SwitchModule(0);
            RefreshAllModuleUi();

            uiTimer.Start();
        }

        private static SettingsStore CreateDefaultSettingsStore()
        {
            // 支持非交互测试通过环境变量隔离配置文件，绝不触碰用户真实 settings.ini。
            string isolated = Environment.GetEnvironmentVariable("DESKTOPTIMER_SETTINGS_FILE");
            if (!string.IsNullOrEmpty(isolated)) return new SettingsStore(isolated);
            return new SettingsStore();
        }

        private void BuildUiShell()
        {
            Text = "桌面计时器";
            Name = "MainForm";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(660, 580);
            MinimumSize = new Size(620, 560);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            KeyPreview = true;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = currentPalette.Bg;
            ForeColor = currentPalette.Fg;

            baseFont = new Font("Microsoft YaHei UI", 9.5F);
            boldFont = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            captionFont = new Font("Microsoft YaHei UI", 8.5F);
            usageSubFont = new Font("Microsoft YaHei UI", 8F);
            tabFontRegular = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
            tabFontBold = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            arrowFont = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
            pillFont = new Font("Microsoft YaHei UI", 8F, FontStyle.Bold);
            displayFont = new Font("Consolas", 44F, FontStyle.Bold);
            monoFont = new Font("Consolas", 11F);
            lapFont = new Font("Consolas", 10F);
            Font = baseFont;

            try
            {
                extractedIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (extractedIcon != null) Icon = extractedIcon;
            }
            catch
            {
                // 保留系统默认图标。
            }

            TableLayoutPanel root = new TableLayoutPanel
            {
                Name = "rootLayout",
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));

            root.Controls.Add(BuildTopBar(), 0, 0);
            root.Controls.Add(BuildModuleTabs(), 0, 1);

            moduleHost = new Panel
            {
                Name = "moduleHost",
                Dock = DockStyle.Fill,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            swPanel = new Panel { Name = "panel-sw", Dock = DockStyle.Fill, BackColor = currentPalette.Bg, Margin = new Padding(0) };
            cdPanel = new Panel { Name = "panel-cd", Dock = DockStyle.Fill, BackColor = currentPalette.Bg, Margin = new Padding(0) };
            pomoPanel = new Panel { Name = "panel-pomo", Dock = DockStyle.Fill, BackColor = currentPalette.Bg, Margin = new Padding(0) };
            alarmPanel = new Panel { Name = "panel-alarm", Dock = DockStyle.Fill, BackColor = currentPalette.Bg, Margin = new Padding(0) };

            BuildStopwatch(swPanel);
            BuildCountdown(cdPanel);
            BuildPomodoro(pomoPanel);
            BuildAlarm(alarmPanel);

            moduleHost.Controls.Add(swPanel);
            moduleHost.Controls.Add(cdPanel);
            moduleHost.Controls.Add(pomoPanel);
            moduleHost.Controls.Add(alarmPanel);
            root.Controls.Add(moduleHost, 0, 2);
            root.Controls.Add(BuildBottomSettingsBar(), 0, 3);

            Controls.Add(root);

            BuildTrayIcon();

            uiTimer = new Timer { Interval = 100 };
            uiTimer.Tick += TickAll;

            flashTabTimer = new Timer { Interval = 200 };
            flashTabTimer.Tick += OnFlashTabTick;

            // 订阅 ITimerEngine 事件（回调全部在 UI 线程同步触发）。
            cdEngine.StateChanged += OnCdEngineStateChanged;
            cdEngine.Finished += OnCdEngineFinished;
            pomoEngine.StateChanged += OnPomoEngineStateChanged;
            pomoEngine.Finished += OnPomoEngineFinished;

            WireInputEvents();
        }

        private Control BuildTopBar()
        {
            TableLayoutPanel top = new TableLayoutPanel
            {
                Name = "topBarPanel",
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = currentPalette.Bg,
                Padding = new Padding(14, 10, 14, 4),
                Margin = new Padding(0)
            };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            usageCardPanel = new RoundedCardPanel
            {
                Name = "usageCardPanel",
                Size = new Size(264, 58),
                Margin = new Padding(0),
                CornerRadius = 12,
                FillColor = currentPalette.Card,
                BorderColor = currentPalette.Border,
                BackColor = currentPalette.Card,
                Cursor = Cursors.Hand,
                AccessibleName = "使用介绍"
            };
            usageIconPanel = new Panel
            {
                Name = "usageIconPanel",
                Size = new Size(34, 34),
                Location = new Point(12, 12),
                BackColor = currentPalette.Card,
                Cursor = Cursors.Hand
            };
            usageIconPanel.Paint += UsageIconPaint;

            usageTitleLabel = new Label
            {
                Name = "usageTitleLabel",
                Text = "使用介绍",
                Font = boldFont,
                AutoSize = false,
                Size = new Size(150, 22),
                Location = new Point(54, 8),
                ForeColor = currentPalette.Fg,
                BackColor = currentPalette.Card,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                Tag = "fg"
            };
            usageSubtitleLabel = new Label
            {
                Name = "usageSubtitleLabel",
                Text = "整体介绍 · 使用说明 · 功能导航",
                Font = usageSubFont,
                AutoSize = false,
                Size = new Size(192, 20),
                Location = new Point(54, 31),
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Card,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand,
                Tag = "muted"
            };
            usageArrowLabel = new Label
            {
                Name = "usageArrowLabel",
                Text = "›",
                Font = arrowFont,
                AutoSize = false,
                Size = new Size(20, 30),
                Location = new Point(236, 14),
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Card,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand,
                Tag = "muted"
            };
            usageCardPanel.Controls.Add(usageIconPanel);
            usageCardPanel.Controls.Add(usageTitleLabel);
            usageCardPanel.Controls.Add(usageSubtitleLabel);
            usageCardPanel.Controls.Add(usageArrowLabel);

            EventHandler usageClick = OnUsageCardClick;
            usageCardPanel.Click += usageClick;
            usageIconPanel.Click += usageClick;
            usageTitleLabel.Click += usageClick;
            usageSubtitleLabel.Click += usageClick;
            usageArrowLabel.Click += usageClick;
            usageCardPanel.KeyDown += OnUsageCardKeyDown;

            top.Controls.Add(usageCardPanel, 0, 0);

            TableLayoutPanel rightGroup = new TableLayoutPanel
            {
                AutoSize = false,
                Size = new Size(268, 32),
                ColumnCount = 2,
                RowCount = 1,
                BackColor = currentPalette.Bg,
                Margin = new Padding(8, 6, 0, 0),
                Padding = new Padding(0)
            };
            rightGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rightGroup.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            rightGroup.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            themeDotsPanel = new FlowLayoutPanel
            {
                Name = "themeDotsPanel",
                Size = new Size(216, 26),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0, 2, 0, 0),
                Padding = new Padding(0)
            };
            string[] names = ThemePalette.ThemeNames;
            themeDots = new ThemeDotButton[names.Length];
            dotToolTip = new ToolTip();
            for (int i = 0; i < names.Length; i++)
            {
                ThemeDotButton dot = new ThemeDotButton(names[i]);
                dot.Margin = new Padding(2, 2, 2, 2);
                dot.Name = "themeDot_" + names[i];
                dot.Click += OnThemeDotClick;
                dotToolTip.SetToolTip(dot, names[i] + " 主题");
                themeDots[i] = dot;
                themeDotsPanel.Controls.Add(dot);
            }
            rightGroup.Controls.Add(themeDotsPanel, 0, 0);

            langPillPanel = new RoundedCardPanel
            {
                Name = "langPill",
                Size = new Size(50, 24),
                Margin = new Padding(10, 3, 0, 0),
                CornerRadius = 6,
                Tag = "lang-pill",
                FillColor = currentPalette.Bg,
                BorderColor = currentPalette.Fg,
                BackColor = currentPalette.Bg
            };
            langPillLabel = new Label
            {
                Text = "ZH-CN",
                Dock = DockStyle.Fill,
                Font = pillFont,
                ForeColor = currentPalette.Fg,
                BackColor = currentPalette.Bg,
                TextAlign = ContentAlignment.MiddleCenter
            };
            langPillPanel.Controls.Add(langPillLabel);
            rightGroup.Controls.Add(langPillPanel, 1, 0);

            top.Controls.Add(rightGroup, 2, 0);
            return top;
        }

        private void UsageIconPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath box = ThemePalette.CreateRoundedPath(new Rectangle(0, 0, 33, 33), 9))
            using (SolidBrush fill = new SolidBrush(currentPalette.Accent))
            {
                g.FillPath(fill, box);
            }
            // 简洁白色书本图标（参考设计稿 SVG 造型）。
            using (Pen pen = new Pen(Color.White, 1.8F))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new Point[] { new Point(8, 9), new Point(14, 9), new Point(16, 11), new Point(16, 24), new Point(14, 22), new Point(8, 22), new Point(8, 9) });
                g.DrawLines(pen, new Point[] { new Point(25, 9), new Point(19, 9), new Point(17, 11), new Point(17, 24), new Point(19, 22), new Point(25, 22), new Point(25, 9) });
            }
        }

        private Control BuildModuleTabs()
        {
            TableLayoutPanel host = CenterHostTable();
            FlowLayoutPanel row = new FlowLayoutPanel
            {
                Name = "moduleTabsRow",
                Size = new Size(484, 40),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            string[] labels = { "正计时", "倒计时", "番茄钟", "定时提醒" };
            moduleTabButtons = new ThemeButton[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                ThemeButton button = new ThemeButton
                {
                    Name = "moduleTab" + i,
                    Role = "tab",
                    Text = labels[i],
                    Size = new Size(112, 36),
                    Margin = new Padding(4, 2, 4, 2),
                    Font = tabFontRegular,
                    Tag = i,
                    AccessibleName = labels[i] + "模块标签"
                };
                button.ApplyPalette(currentPalette);
                button.Click += OnModuleTabClick;
                moduleTabButtons[i] = button;
                row.Controls.Add(button);
            }
            host.Controls.Add(row, 1, 0);
            return host;
        }

        private void BuildStopwatch(Panel tabPanel)
        {
            TableLayoutPanel page = NewModuleTable();
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 84F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            swDisplay = MakeDisplayLabel("swDisplay", "00:00:00.0");
            swStatus = MakeStatusLabel("swStatus", "未开始");
            page.Controls.Add(swDisplay, 0, 1);
            page.Controls.Add(swStatus, 0, 2);

            swLapButton = MakeThemeButton("swLapButton", "计圈", "secondary", new Size(112, 44), OnStopwatchLapClick);
            swStartButton = MakeThemeButton("swStartButton", "开始", "primary", new Size(132, 44), OnStopwatchMainClick);
            swResetButton = MakeThemeButton("swResetButton", "重置", "secondary", new Size(112, 44), OnStopwatchResetClick);
            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Size = new Size(404, 50),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            buttons.Controls.Add(swLapButton);
            buttons.Controls.Add(swStartButton);
            buttons.Controls.Add(swResetButton);
            page.Controls.Add(CenterHost(buttons), 0, 3);

            lapsCard = new RoundedCardPanel
            {
                Name = "lapsCard",
                Dock = DockStyle.Fill,
                Margin = new Padding(24, 6, 24, 14),
                CornerRadius = 12,
                FillColor = currentPalette.Card,
                BorderColor = currentPalette.Border,
                BackColor = currentPalette.Card,
                Visible = false
            };
            TableLayoutPanel lapsLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(14, 10, 14, 8),
                BackColor = currentPalette.Card,
                Tag = "card-inner"
            };
            lapsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            lapsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            lapsLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            lapsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            lapsTitleLabel = new Label
            {
                Text = "计圈记录（最快绿色 · 最慢红色）",
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = captionFont,
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Card,
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = "muted"
            };
            lapsLayout.Controls.Add(lapsTitleLabel, 0, 0);

            TableLayoutPanel headerRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = currentPalette.Card,
                Margin = new Padding(0),
                Tag = "card-inner"
            };
            headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
            headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            headerRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            headerRow.Controls.Add(MakeLapHeaderLabel("圈数"), 0, 0);
            headerRow.Controls.Add(MakeLapHeaderLabel("本圈用时"), 1, 0);
            headerRow.Controls.Add(MakeLapHeaderLabel("总用时"), 2, 0);
            lapsLayout.Controls.Add(headerRow, 0, 1);

            lapsListPanel = new Panel
            {
                Name = "lapsListPanel",
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = currentPalette.Card,
                Margin = new Padding(0),
                Tag = "card-inner"
            };
            lapsListPanel.Resize += delegate { AdjustLapRowWidths(); };
            lapsLayout.Controls.Add(lapsListPanel, 0, 2);

            lapsCard.Controls.Add(lapsLayout);
            page.Controls.Add(lapsCard, 0, 4);
            tabPanel.Controls.Add(page);
        }

        private Label MakeLapHeaderLabel(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = captionFont,
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Card,
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = "muted"
            };
        }

        private void BuildCountdown(Panel tabPanel)
        {
            TableLayoutPanel page = NewModuleTable();
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 84F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 80F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            cdDisplay = MakeDisplayLabel("cdDisplay", "00:05:00");
            cdStatus = MakeStatusLabel("cdStatus", "设置时长后点击开始");
            page.Controls.Add(cdDisplay, 0, 1);
            page.Controls.Add(cdStatus, 0, 2);

            FlowLayoutPanel presets = new FlowLayoutPanel
            {
                Name = "cdPresetsPanel",
                Size = new Size(484, 40),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            int[] minutes = { 1, 5, 10, 25, 45 };
            cdPresetButtons = new ThemeButton[minutes.Length];
            for (int i = 0; i < minutes.Length; i++)
            {
                ThemeButton preset = MakeThemeButton(
                    "cdPreset" + minutes[i], minutes[i] + " 分钟", "preset", new Size(88, 34), OnCdPresetClick);
                preset.Tag = minutes[i];
                preset.Margin = new Padding(4, 3, 4, 0);
                cdPresetButtons[i] = preset;
                presets.Controls.Add(preset);
            }
            page.Controls.Add(CenterHost(presets), 0, 3);

            cdHours = MakeNumber("cdHours", 0, 99, 0);
            cdMinutes = MakeNumber("cdMinutes", 0, 59, 5);
            cdSeconds = MakeNumber("cdSeconds", 0, 59, 0);
            cdInputs = new Control[] { cdHours, cdMinutes, cdSeconds };

            FlowLayoutPanel fields = new FlowLayoutPanel
            {
                Size = new Size(368, 76),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            fields.Controls.Add(MakeFieldCell("小时", cdHours, 100));
            fields.Controls.Add(MakeFieldCell("分钟", cdMinutes, 100));
            fields.Controls.Add(MakeFieldCell("秒", cdSeconds, 100));
            page.Controls.Add(CenterHost(fields), 0, 4);

            cdStartButton = MakeThemeButton("cdStartButton", "开始", "primary", new Size(132, 44), OnCdStartClick);
            cdResetButton = MakeThemeButton("cdResetButton", "重置", "secondary", new Size(112, 44), OnCdResetClick);
            page.Controls.Add(CenterHost(MakeTwoButtonRow(cdStartButton, cdResetButton)), 0, 5);

            Label hint = MakeBottomHint("预设填入即刷新大数字，运行与暂停时锁定输入。");
            page.Controls.Add(hint, 0, 6);
            tabPanel.Controls.Add(page);
        }

        private void BuildPomodoro(Panel tabPanel)
        {
            TableLayoutPanel page = NewModuleTable();
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 84F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 80F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            pomoDisplay = MakeDisplayLabel("pomoDisplay", "25:00");
            pomoStatus = MakeStatusLabel("pomoStatus", "专注中 · 第 1/4 轮");
            page.Controls.Add(pomoDisplay, 0, 1);
            page.Controls.Add(pomoStatus, 0, 2);

            pomoWork = MakeNumber("pomoWork", 1, 180, 25);
            pomoRest = MakeNumber("pomoRest", 1, 60, 5);
            pomoCycles = MakeNumber("pomoCycles", 1, 20, 4);
            pomoInputs = new Control[] { pomoWork, pomoRest, pomoCycles };

            FlowLayoutPanel fields = new FlowLayoutPanel
            {
                Size = new Size(368, 76),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            fields.Controls.Add(MakeFieldCell("专注（分钟）", pomoWork, 100));
            fields.Controls.Add(MakeFieldCell("休息（分钟）", pomoRest, 100));
            fields.Controls.Add(MakeFieldCell("轮数", pomoCycles, 100));
            page.Controls.Add(CenterHost(fields), 0, 3);

            pomoStartButton = MakeThemeButton("pomoStartButton", "开始", "primary", new Size(132, 44), OnPomoStartClick);
            pomoResetButton = MakeThemeButton("pomoResetButton", "重置", "secondary", new Size(112, 44), OnPomoResetClick);
            page.Controls.Add(CenterHost(MakeTwoButtonRow(pomoStartButton, pomoResetButton)), 0, 4);

            page.Controls.Add(MakeBottomHint("专注与休息自动轮换，完成全部轮数后停止。"), 0, 5);
            tabPanel.Controls.Add(page);
        }

        private void BuildAlarm(Panel tabPanel)
        {
            TableLayoutPanel page = NewModuleTable();
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 14F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 84F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 88F));
            page.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));
            page.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            alarmDisplay = MakeDisplayLabel("alarmDisplay", "--:--:--");
            alarmStatus = MakeStatusLabel("alarmStatus", "尚未设置定时提醒");
            page.Controls.Add(alarmDisplay, 0, 1);
            page.Controls.Add(alarmStatus, 0, 2);

            alarmTime = new DateTimePicker
            {
                Name = "alarmTime",
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "HH:mm",
                ShowUpDown = true,
                Width = 120,
                Value = DateTime.Now.AddMinutes(1),
                Margin = new Padding(0, 4, 0, 0),
                Font = monoFont
            };
            alarmMessage = new TextBox
            {
                Name = "alarmMessage",
                Text = "时间到了！",
                Width = 200,
                Margin = new Padding(0, 6, 0, 0),
                Font = baseFont
            };
            alarmDaily = new CheckBox
            {
                Name = "alarmDaily",
                Text = "每天重复",
                AutoSize = true,
                Font = baseFont,
                ForeColor = currentPalette.Fg,
                BackColor = currentPalette.Bg,
                Anchor = AnchorStyles.None,
                Tag = "check-fg"
            };

            FlowLayoutPanel fields = new FlowLayoutPanel
            {
                Size = new Size(492, 84),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            fields.Controls.Add(MakeFieldCell("提醒时间（24小时制）", alarmTime, 136));
            fields.Controls.Add(MakeFieldCell("提醒内容", alarmMessage, 216));

            TableLayoutPanel dailyCell = new TableLayoutPanel
            {
                Width = 96,
                Height = 68,
                RowCount = 2,
                ColumnCount = 1,
                Margin = new Padding(6, 0, 6, 0),
                BackColor = currentPalette.Bg
            };
            dailyCell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            dailyCell.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            dailyCell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            dailyCell.Controls.Add(alarmDaily, 0, 0);
            fields.Controls.Add(dailyCell);

            page.Controls.Add(CenterHost(fields), 0, 3);

            alarmSetButton = MakeThemeButton("alarmSetButton", "启动定时", "primary", new Size(128, 44), AlarmSet);
            alarmCancelButton = MakeThemeButton("alarmCancelButton", "取消定时", "secondary", new Size(128, 44), AlarmCancel);
            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Size = new Size(292, 50),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            alarmSetButton.Margin = new Padding(8, 3, 8, 0);
            alarmCancelButton.Margin = new Padding(8, 3, 8, 0);
            buttons.Controls.Add(alarmSetButton);
            buttons.Controls.Add(alarmCancelButton);
            page.Controls.Add(CenterHost(buttons), 0, 4);

            page.Controls.Add(MakeBottomHint("时间早于当前时刻时自动安排到明天，使用系统时间触发。"), 0, 5);
            tabPanel.Controls.Add(page);
        }

        private Control BuildBottomSettingsBar()
        {
            TableLayoutPanel bar = new TableLayoutPanel
            {
                Name = "bottomSettingsBar",
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bar.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Panel divider = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = currentPalette.Border,
                Tag = "border-line",
                Margin = new Padding(0)
            };
            bar.Controls.Add(divider, 0, 0);

            TableLayoutPanel inner = CenterHostTable();
            FlowLayoutPanel row = new FlowLayoutPanel
            {
                Size = new Size(400, 40),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            topMostCheckBox = MakeCheckBox("topMostCheckBox", "窗口置顶", false);
            closeToTrayCheckBox = MakeCheckBox("closeToTrayCheckBox", "关闭到托盘", false);
            soundEnabledCheckBox = MakeCheckBox("soundEnabledCheckBox", "声音提醒", true);
            row.Controls.Add(topMostCheckBox);
            row.Controls.Add(closeToTrayCheckBox);
            row.Controls.Add(soundEnabledCheckBox);
            inner.Controls.Add(row, 1, 0);
            bar.Controls.Add(inner, 0, 1);
            return bar;
        }

        private CheckBox MakeCheckBox(string name, string text, bool initial)
        {
            CheckBox check = new CheckBox
            {
                Name = name,
                Text = text,
                Checked = initial,
                AutoSize = true,
                Font = baseFont,
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Bg,
                Margin = new Padding(14, 10, 14, 0),
                Tag = "check"
            };
            check.CheckedChanged += OnGeneralSettingChanged;
            return check;
        }

        private void BuildTrayIcon()
        {
            trayMenu = new ContextMenuStrip();
            trayShowItem = new ToolStripMenuItem("显示主窗口");
            trayShowItem.Name = "trayShowItem";
            trayShowItem.Click += delegate { RestoreMainWindow(); };
            trayExitItem = new ToolStripMenuItem("退出");
            trayExitItem.Name = "trayExitItem";
            trayExitItem.Click += delegate { RequestRealExit(); };
            trayMenu.Items.Add(trayShowItem);
            trayMenu.Items.Add(trayExitItem);

            Icon icon = extractedIcon != null ? extractedIcon : (Icon != null ? Icon : SystemIcons.Application);
            notifyIcon = new NotifyIcon
            {
                Text = "桌面计时器",
                Icon = icon,
                ContextMenuStrip = trayMenu,
                Visible = true
            };
            notifyIcon.DoubleClick += delegate { RestoreMainWindow(); };
        }

        private TableLayoutPanel NewModuleTable()
        {
            TableLayoutPanel page = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 1,
                BackColor = currentPalette.Bg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            return page;
        }

        private Label MakeDisplayLabel(string name, string text)
        {
            return new Label
            {
                Name = name,
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = displayFont,
                ForeColor = currentPalette.Fg,
                BackColor = currentPalette.Bg,
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = "display"
            };
        }

        private Label MakeStatusLabel(string name, string text)
        {
            return new Label
            {
                Name = name,
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = baseFont,
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Bg,
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = "muted"
            };
        }

        private Label MakeBottomHint(string text)
        {
            Label label = new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = captionFont,
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Bg,
                TextAlign = ContentAlignment.TopCenter,
                Padding = new Padding(0, 2, 0, 0),
                Tag = "muted"
            };
            return label;
        }

        private ThemeButton MakeThemeButton(string name, string text, string role, Size size, EventHandler handler)
        {
            ThemeButton button = new ThemeButton
            {
                Name = name,
                Role = role,
                Text = text,
                Size = size,
                Margin = new Padding(7, 3, 7, 0),
                Font = baseFont,
                Cursor = Cursors.Hand
            };
            button.ApplyPalette(currentPalette);
            if (handler != null) button.Click += handler;
            return button;
        }

        private NumericUpDown MakeNumber(string name, decimal min, decimal max, decimal value)
        {
            NumericUpDown number = new NumericUpDown
            {
                Name = name,
                Minimum = min,
                Maximum = max,
                Value = value,
                Width = 76,
                TextAlign = HorizontalAlignment.Center,
                Font = monoFont,
                BackColor = currentPalette.Input,
                ForeColor = currentPalette.Fg
            };
            return number;
        }

        private Control MakeFieldCell(string caption, Control editor, int width)
        {
            TableLayoutPanel item = new TableLayoutPanel
            {
                Width = width,
                Height = 68,
                RowCount = 2,
                ColumnCount = 1,
                Margin = new Padding(6, 0, 6, 0),
                BackColor = currentPalette.Bg,
                Padding = new Padding(0)
            };
            item.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            item.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            item.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            editor.Anchor = AnchorStyles.None;
            item.Controls.Add(editor, 0, 0);
            Label label = new Label
            {
                Text = caption,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = captionFont,
                ForeColor = currentPalette.Muted,
                BackColor = currentPalette.Bg,
                TextAlign = ContentAlignment.MiddleCenter,
                Tag = "muted"
            };
            item.Controls.Add(label, 0, 1);
            return item;
        }

        private static TableLayoutPanel CenterHostTable()
        {
            TableLayoutPanel host = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            host.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            return host;
        }

        private static Control CenterHost(Control inner)
        {
            TableLayoutPanel host = CenterHostTable();
            inner.Anchor = AnchorStyles.None;
            host.Controls.Add(inner, 1, 0);
            return host;
        }

        private static FlowLayoutPanel MakeTwoButtonRow(Button first, Button second)
        {
            FlowLayoutPanel row = new FlowLayoutPanel
            {
                Size = new Size(280, 50),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            first.Margin = new Padding(7, 3, 7, 0);
            second.Margin = new Padding(7, 3, 7, 0);
            row.Controls.Add(first);
            row.Controls.Add(second);
            return row;
        }

        private void LoadSettingsToControls()
        {
            loadingSettings = true;
            try
            {
                string savedTheme = settings.Get(SettingKeys.Theme, "dark");
                currentThemeName = ThemePalette.Get(savedTheme).Name;

                cdHours.Value = ParseClampedInt(settings.Get(SettingKeys.CdHours, "0"), 0, 0, 99);
                cdMinutes.Value = ParseClampedInt(settings.Get(SettingKeys.CdMinutes, "5"), 5, 0, 59);
                cdSeconds.Value = ParseClampedInt(settings.Get(SettingKeys.CdSeconds, "0"), 0, 0, 59);

                pomoWork.Value = ParseClampedInt(settings.Get(SettingKeys.PomoWorkMinutes, "25"), 25, 1, 180);
                pomoRest.Value = ParseClampedInt(settings.Get(SettingKeys.PomoRestMinutes, "5"), 5, 1, 60);
                pomoCycles.Value = ParseClampedInt(settings.Get(SettingKeys.PomoCycles, "4"), 4, 1, 20);

                DateTime fallbackAlarm = DateTime.Now.AddMinutes(1);
                string rawAlarm = settings.Get(SettingKeys.AlarmTime, string.Empty);
                DateTime parsedAlarm;
                if (!string.IsNullOrEmpty(rawAlarm) &&
                    DateTime.TryParseExact(rawAlarm, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsedAlarm))
                {
                    alarmTime.Value = DateTime.Today.Add(parsedAlarm.TimeOfDay);
                }
                else
                {
                    alarmTime.Value = fallbackAlarm;
                }
                alarmMessage.Text = settings.Get(SettingKeys.AlarmMessage, "时间到了！");
                alarmDaily.Checked = ParseBoolSetting(settings.Get(SettingKeys.AlarmDaily, "false"), false);

                topMostCheckBox.Checked = ParseBoolSetting(settings.Get(SettingKeys.TopMost, "false"), false);
                TopMost = topMostCheckBox.Checked;
                closeToTrayCheckBox.Checked = ParseBoolSetting(settings.Get(SettingKeys.CloseToTray, "false"), false);
                soundEnabledCheckBox.Checked = ParseBoolSetting(settings.Get(SettingKeys.SoundEnabled, "true"), true);
            }
            catch
            {
                // 设置损坏时绝不影响启动，控件保留安全默认值。
            }
            finally
            {
                loadingSettings = false;
            }
        }

        internal void SelectTheme(string themeName)
        {
            ApplyTheme(themeName, true);
        }

        internal void ApplyTheme(string themeName, bool persist)
        {
            ThemePalette resolved = ThemePalette.Get(themeName);
            currentThemeName = resolved.Name;
            currentPalette = resolved;

            ThemePalette.Apply(this, currentThemeName);
            for (int i = 0; i < themeDots.Length; i++)
            {
                themeDots[i].IsSelected = string.Equals(themeDots[i].ThemeName, currentThemeName, StringComparison.OrdinalIgnoreCase);
            }
            RenderLaps();
            if (uiReady) RefreshAllModuleUi();

            if (persist)
            {
                settings.Set(SettingKeys.Theme, currentThemeName);
            }
        }

        internal void SwitchModule(int index)
        {
            currentModuleIndex = Math.Max(0, Math.Min(3, index));
            Panel[] panels = { swPanel, cdPanel, pomoPanel, alarmPanel };
            for (int i = 0; i < panels.Length; i++)
            {
                bool selected = i == currentModuleIndex;
                panels[i].Visible = selected;
                if (selected) panels[i].BringToFront();
                if (moduleTabButtons != null && i < moduleTabButtons.Length)
                {
                    moduleTabButtons[i].IsTabActive = selected;
                    moduleTabButtons[i].Font = selected ? tabFontBold : tabFontRegular;
                    moduleTabButtons[i].Invalidate();
                }
            }
            UpdateWindowTitle();
        }

        internal void FlashModuleTab(int moduleIndex)
        {
            if (moduleTabButtons == null || moduleIndex < 0 || moduleIndex >= moduleTabButtons.Length) return;
            FinishTabFlash();
            flashingTabButton = moduleTabButtons[moduleIndex];
            flashTickCount = 0;
            flashingTabButton.FlashAccent = true;
            flashTabTimer.Start();
        }

        internal void FinishTabFlash()
        {
            if (flashTabTimer != null) flashTabTimer.Stop();
            if (flashingTabButton != null && !flashingTabButton.IsDisposed)
            {
                flashingTabButton.FlashAccent = false;
                flashingTabButton.Invalidate();
            }
            flashingTabButton = null;
            flashTickCount = 0;
        }

        private void OnFlashTabTick(object sender, EventArgs e)
        {
            flashTickCount++;
            if (flashTickCount >= 6 || flashingTabButton == null)
            {
                FinishTabFlash();
                return;
            }
            if (flashingTabButton != null && !flashingTabButton.IsDisposed)
            {
                flashingTabButton.FlashAccent = !flashingTabButton.FlashAccent;
                flashingTabButton.Invalidate();
            }
        }

        internal void OpenUsageGuide()
        {
            if (guideForm == null || guideForm.IsDisposed)
            {
                guideForm = new UsageGuideForm(new Action<int>(OnGuideNavigate));
            }
            if (guideForm.WindowState == FormWindowState.Minimized)
            {
                guideForm.WindowState = FormWindowState.Normal;
            }
            if (!guideForm.Visible)
            {
                guideForm.Show(this);
            }
            guideForm.BringToFront();
            guideForm.Activate();
        }

        private void OnGuideNavigate(int moduleIndex)
        {
            SwitchModule(moduleIndex);
            FlashModuleTab(moduleIndex);
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            RestoreMainWindow();
        }

        internal void RestoreMainWindow()
        {
            if (IsDisposed) return;
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            UpdateWindowTitle();
        }

        private void HideToTray()
        {
            Hide();
            UpdateWindowTitle();
            try
            {
                string summary = string.Equals(Text, "桌面计时器", StringComparison.Ordinal) ? "后台运行中" : Text.Replace(" — 桌面计时器", "");
                notifyIcon.BalloonTipTitle = "桌面计时器已最小化到托盘";
                notifyIcon.BalloonTipText = summary;
                notifyIcon.ShowBalloonTip(2500);
            }
            catch
            {
                // 系统关闭气泡提示时不影响托盘驻留。
            }
        }

        internal void RenderLaps()
        {
            if (lapsListPanel == null || lapsCard == null) return;
            lapsCard.Visible = lapEntries.Count > 0;

            while (lapsListPanel.Controls.Count > 0)
            {
                Control old = lapsListPanel.Controls[0];
                lapsListPanel.Controls.Remove(old);
                old.Dispose();
            }

            if (lapEntries.Count == 0) return;

            List<TimeSpan> durations = new List<TimeSpan>();
            foreach (LapEntry entry in lapEntries) durations.Add(entry.Lap);
            int fastest;
            int slowest;
            GetLapHighlightIndices(durations, out fastest, out slowest);

            int rowWidth = Math.Max(200, lapsListPanel.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            Color surface = lapsCard.FillColor;
            for (int i = 0; i < lapEntries.Count; i++)
            {
                LapEntry entry = lapEntries[i];
                string tag = i == fastest ? "lap-fastest" : (i == slowest ? "lap-slowest" : "lap-normal");
                Color color = tag == "lap-fastest" ? Color.FromArgb(0x22, 0xA0, 0x4A)
                    : (tag == "lap-slowest" ? Color.FromArgb(0xE5, 0x48, 0x4D) : currentPalette.Fg);

                TableLayoutPanel row = new TableLayoutPanel
                {
                    Name = "lapRow" + i,
                    Location = new Point(0, i * 30),
                    Size = new Size(rowWidth, 28),
                    ColumnCount = 3,
                    RowCount = 1,
                    BackColor = surface,
                    Margin = new Padding(0),
                    Padding = new Padding(0),
                    Tag = "card-inner"
                };
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
                row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

                row.Controls.Add(MakeLapCell((i + 1).ToString(CultureInfo.InvariantCulture), color, surface), 0, 0);
                row.Controls.Add(MakeLapCell(FormatHms(entry.Lap, true), color, surface), 1, 0);
                row.Controls.Add(MakeLapCell(FormatHms(entry.Total, true), color, surface), 2, 0);

                lapsListPanel.Controls.Add(row);

                Panel line = new Panel
                {
                    Location = new Point(0, i * 30 + 28),
                    Size = new Size(rowWidth, 1),
                    BackColor = currentPalette.Border,
                    Tag = "lap-sep"
                };
                lapsListPanel.Controls.Add(line);
            }
            lapsListPanel.AutoScrollMinSize = new Size(0, lapEntries.Count * 30);
        }

        private Label MakeLapCell(string text, Color foreColor, Color backColor)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = lapFont,
                ForeColor = foreColor,
                BackColor = backColor,
                TextAlign = ContentAlignment.MiddleLeft
            };
        }

        private void AdjustLapRowWidths()
        {
            int rowWidth = Math.Max(200, lapsListPanel.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
            foreach (Control c in lapsListPanel.Controls)
            {
                if (c is TableLayoutPanel || c.Tag as string == "lap-sep") c.Width = rowWidth;
            }
        }

        internal void RenderStopwatch()
        {
            TimerState state = GetStopwatchState(stopwatch.IsRunning, stopwatch.Elapsed);
            SetLabelText(swDisplay, FormatHms(stopwatch.Elapsed, true));
            SetLabelText(swStatus, GetStopwatchStatusText(state));
            SetText(swStartButton, GetStopwatchButtonText(state));
            swStartButton.Enabled = IsMainButtonEnabled(state);
            swLapButton.Enabled = IsLapEnabled(state);
            swResetButton.Enabled = IsResetEnabled(state);
        }

        internal void RenderCountdown(TimeSpan remaining)
        {
            TimerState state = cdEngine.State;
            TimeSpan shown = (state == TimerState.Finished) ? TimeSpan.Zero : remaining;
            SetLabelText(cdDisplay, FormatHms(shown, false));
            SetLabelText(cdStatus, GetCountdownStatusText(state));
            SetText(cdStartButton, GetCountdownButtonText(state));
            cdStartButton.Enabled = IsMainButtonEnabled(state);
            cdResetButton.Enabled = IsResetEnabled(state);
            SetEnabledAll(cdInputs, AreTimerInputsEnabled(state));
            SetEnabledAll(cdPresetButtons, ArePresetsEnabled(state));
        }

        internal void RenderPomodoro(TimeSpan remaining)
        {
            TimerState state = pomoEngine.State;
            bool isDone = pomoPhase == "done";
            TimeSpan shown = isDone ? TimeSpan.Zero : remaining;
            SetLabelText(pomoDisplay, FormatMs(shown));
            SetLabelText(pomoStatus, GetPomodoroStatusText(pomoPhase, state, pomoCompleted, pomoCyclesConfig));
            SetText(pomoStartButton, GetPomodoroButtonText(state, pomoPhase));

            bool primaryEnabled = isDone ? true : IsMainButtonEnabled(state);
            pomoStartButton.Enabled = primaryEnabled;
            pomoResetButton.Enabled = isDone ? IsResetEnabled(TimerState.Finished) : IsResetEnabled(state);
            bool inputsEnabled = isDone ? true : AreTimerInputsEnabled(state);
            SetEnabledAll(pomoInputs, inputsEnabled);
        }

        internal void RenderAlarm()
        {
            bool active = alarmTarget.HasValue;
            alarmTime.Enabled = !active;
            alarmMessage.Enabled = !active;
            alarmDaily.Enabled = !active;
            alarmSetButton.Enabled = !active;
            alarmCancelButton.Enabled = active;

            if (active)
            {
                TimeSpan left = alarmTarget.Value - DateTime.Now;
                if (left < TimeSpan.Zero) left = TimeSpan.Zero;
                TimeSpan rounded = TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds));
                string targetText = alarmTarget.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                string dailyText = alarmDaily.Checked ? " · 每天重复" : string.Empty;
                SetLabelText(alarmDisplay, FormatHms(rounded, false));
                SetLabelText(alarmStatus, "下次提醒：" + targetText + dailyText + " · 剩余 " + FormatHms(rounded, false));
            }
            else
            {
                SetLabelText(alarmDisplay, "--:--:--");
                SetLabelText(alarmStatus, alarmJustFired ? "定时提醒已触发" : "尚未设置定时提醒");
            }
        }

        internal void UpdateWindowTitle()
        {
            string title = ResolveActiveTitle();
            SetText(this, title);

            string trayText = "桌面计时器";
            if (!string.Equals(title, "桌面计时器", StringComparison.Ordinal))
            {
                trayText = title.Replace(" — 桌面计时器", string.Empty);
                if (trayText.Length > 63) trayText = trayText.Substring(0, 63);
            }
            try
            {
                if (notifyIcon != null && notifyIcon.Text != trayText) notifyIcon.Text = trayText;
            }
            catch
            {
                // 托盘文本更新失败不影响主窗。
            }
        }

        private string ResolveActiveTitle()
        {
            bool cdActive = cdEngine != null && (cdEngine.State == TimerState.Running || cdEngine.State == TimerState.Paused);
            bool pomoActive = pomoEngine != null && pomoPhase != "done" &&
                              (pomoEngine.State == TimerState.Running || pomoEngine.State == TimerState.Paused);
            bool alarmActive = alarmTarget.HasValue;

            if (currentModuleIndex == 1 && cdActive) return BuildActiveTitle("cd", lastCdRemaining);
            if (currentModuleIndex == 2 && pomoActive) return BuildActiveTitle("pomo", lastPomoRemaining);
            if (currentModuleIndex == 3 && alarmActive) return BuildActiveTitle("alarm", alarmTarget.Value - DateTime.Now);

            if (cdActive) return BuildActiveTitle("cd", lastCdRemaining);
            if (pomoActive) return BuildActiveTitle("pomo", lastPomoRemaining);
            if (alarmActive) return BuildActiveTitle("alarm", alarmTarget.Value - DateTime.Now);
            return BuildActiveTitle("none", TimeSpan.Zero);
        }

        private static void SetLabelText(Label label, string text)
        {
            if (label != null && label.Text != text) label.Text = text;
        }

        private static void SetText(Control control, string text)
        {
            if (control != null && control.Text != text) control.Text = text;
        }

        private static void SetEnabledAll(Control[] controls, bool enabled)
        {
            if (controls == null) return;
            foreach (Control control in controls)
            {
                if (control != null && control.Enabled != enabled) control.Enabled = enabled;
            }
        }

        // ===== SPEC 3.2 要求的可测试 internal static 纯逻辑方法 =====

        internal static string FormatHms(TimeSpan value, bool tenths)
        {
            if (value < TimeSpan.Zero) value = TimeSpan.Zero;
            long hours = (long)value.TotalHours;
            string result = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, value.Minutes, value.Seconds);
            return tenths ? result + "." + (value.Milliseconds / 100).ToString(CultureInfo.InvariantCulture) : result;
        }

        internal static string FormatMs(TimeSpan value)
        {
            long totalSeconds = (long)Math.Ceiling(Math.Max(0.0, value.TotalSeconds));
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", totalSeconds / 60, totalSeconds % 60);
        }

        internal static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        internal static int ParseClampedInt(string raw, int defaultValue, int min, int max)
        {
            int parsed;
            if (string.IsNullOrWhiteSpace(raw) || !int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return ClampInt(defaultValue, min, max);
            }
            return ClampInt(parsed, min, max);
        }

        internal static bool ParseBoolSetting(string raw, bool defaultValue)
        {
            bool value;
            if (!string.IsNullOrWhiteSpace(raw) && bool.TryParse(raw.Trim(), out value)) return value;
            return defaultValue;
        }

        internal static TimerState GetStopwatchState(bool isRunning, TimeSpan elapsed)
        {
            if (isRunning) return TimerState.Running;
            if (elapsed > TimeSpan.Zero) return TimerState.Paused;
            return TimerState.Idle;
        }

        internal static string GetStopwatchStatusText(TimerState state)
        {
            switch (state)
            {
                case TimerState.Running: return "计时中";
                case TimerState.Paused: return "已暂停";
                default: return "未开始";
            }
        }

        internal static string GetStopwatchButtonText(TimerState state)
        {
            switch (state)
            {
                case TimerState.Running: return "暂停";
                case TimerState.Paused: return "继续";
                default: return "开始";
            }
        }

        internal static string GetCountdownButtonText(TimerState state)
        {
            switch (state)
            {
                case TimerState.Running: return "暂停";
                case TimerState.Paused: return "继续";
                case TimerState.Finished: return "重新开始";
                default: return "开始";
            }
        }

        internal static string GetPomodoroButtonText(TimerState state, string phase)
        {
            if (phase == "done" || state == TimerState.Finished) return "重新开始";
            switch (state)
            {
                case TimerState.Running: return "暂停";
                case TimerState.Paused: return "继续";
                default: return "开始";
            }
        }

        internal static bool IsLapEnabled(TimerState state)
        {
            return state == TimerState.Running;
        }

        internal static bool IsMainButtonEnabled(TimerState state)
        {
            return state == TimerState.Idle || state == TimerState.Running ||
                   state == TimerState.Paused || state == TimerState.Finished;
        }

        internal static bool IsResetEnabled(TimerState state)
        {
            // Idle 禁用；Running/Paused/Finished 可用（Running 重置配合 Yes/No 默认否确认防误操作）。
            return state != TimerState.Idle;
        }

        internal static bool AreTimerInputsEnabled(TimerState state)
        {
            return state == TimerState.Idle || state == TimerState.Finished;
        }

        internal static bool ArePresetsEnabled(TimerState state)
        {
            return state == TimerState.Idle || state == TimerState.Finished;
        }

        internal static bool NeedsResetConfirmation(TimerState state, TimeSpan remainingOrElapsed)
        {
            return (state == TimerState.Running || state == TimerState.Paused) && remainingOrElapsed > TimeSpan.Zero;
        }

        internal static int ComputeCountdownSeconds(int hours, int minutes, int seconds)
        {
            int h = ClampInt(hours, 0, 99);
            int m = ClampInt(minutes, 0, 59);
            int s = ClampInt(seconds, 0, 59);
            return h * 3600 + m * 60 + s;
        }

        internal static DateTime ComputeNextAlarmTime(DateTime now, DateTime timeValue)
        {
            DateTime target = new DateTime(now.Year, now.Month, now.Day, timeValue.Hour, timeValue.Minute, 0);
            if (target <= now) target = target.AddDays(1);
            return target;
        }

        internal static string BuildActiveTitle(string kind, TimeSpan remaining)
        {
            if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
            switch (kind)
            {
                case "cd":
                    return FormatMs(remaining) + " · 倒计时 — 桌面计时器";
                case "pomo":
                    return FormatMs(remaining) + " · 番茄钟 — 桌面计时器";
                case "alarm":
                    TimeSpan ceil = TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
                    return FormatHms(ceil, false) + " · 定时提醒 — 桌面计时器";
                default:
                    return "桌面计时器";
            }
        }

        internal static void GetLapHighlightIndices(IList<TimeSpan> lapDurations, out int fastestIndex, out int slowestIndex)
        {
            fastestIndex = -1;
            slowestIndex = -1;
            if (lapDurations == null || lapDurations.Count < 2) return;

            TimeSpan min = lapDurations[0];
            TimeSpan max = lapDurations[0];
            fastestIndex = 0;
            slowestIndex = 0;
            for (int i = 1; i < lapDurations.Count; i++)
            {
                if (lapDurations[i] < min)
                {
                    min = lapDurations[i];
                    fastestIndex = i;
                }
                if (lapDurations[i] > max)
                {
                    max = lapDurations[i];
                    slowestIndex = i;
                }
            }
        }

        internal static string GetPomodoroStatusText(string phase, TimerState state, int completedRounds, int totalCycles)
        {
            int cycles = Math.Max(1, totalCycles);
            if (phase == "done") return string.Format(CultureInfo.InvariantCulture, "已完成全部 {0} 轮，辛苦了！", cycles);
            if (state == TimerState.Idle) return "未开始";
            if (state == TimerState.Paused) return "已暂停";
            if (phase == "rest")
            {
                return string.Format(CultureInfo.InvariantCulture, "休息中 · 已完成 {0}/{1} 轮", completedRounds, cycles);
            }
            int currentRound = ClampInt(completedRounds + 1, 1, cycles);
            return string.Format(CultureInfo.InvariantCulture, "专注中 · 第 {0}/{1} 轮", currentRound, cycles);
        }

        private static string GetCountdownStatusText(TimerState state)
        {
            switch (state)
            {
                case TimerState.Running: return "倒计时进行中";
                case TimerState.Paused: return "已暂停";
                case TimerState.Finished: return "倒计时结束";
                default: return "设置时长后点击开始";
            }
        }

        internal static bool IsTextInputControl(Control control)
        {
            Control current = control;
            while (current != null)
            {
                if (current is TextBoxBase || current is NumericUpDown || current is DateTimePicker || current is ComboBox)
                {
                    return true;
                }
                current = current.Parent;
            }
            return false;
        }

        private void CleanupResources()
        {
            if (cleanedUp) return;
            cleanedUp = true;

            try { if (uiTimer != null) { uiTimer.Stop(); uiTimer.Dispose(); uiTimer = null; } } catch { }
            try { FinishTabFlash(); if (flashTabTimer != null) { flashTabTimer.Dispose(); flashTabTimer = null; } } catch { }

            try { stopwatch.Stop(); } catch { }

            try { NotificationForm.StopNotice(); } catch { }

            try
            {
                if (guideForm != null && !guideForm.IsDisposed) guideForm.Close();
                guideForm = null;
            }
            catch { }

            try
            {
                if (notifyIcon != null)
                {
                    notifyIcon.Visible = false;
                    notifyIcon.Dispose();
                    notifyIcon = null;
                }
            }
            catch { }
            try { if (trayMenu != null) { trayMenu.Dispose(); trayMenu = null; } } catch { }

            if (!ownFontsDisposed)
            {
                ownFontsDisposed = true;
                try
                {
                    if (displayFont != null) displayFont.Dispose();
                    if (monoFont != null) monoFont.Dispose();
                    if (lapFont != null) lapFont.Dispose();
                    if (baseFont != null) baseFont.Dispose();
                    if (boldFont != null) boldFont.Dispose();
                    if (captionFont != null) captionFont.Dispose();
                    if (usageSubFont != null) usageSubFont.Dispose();
                    if (tabFontRegular != null) tabFontRegular.Dispose();
                    if (tabFontBold != null) tabFontBold.Dispose();
                    if (arrowFont != null) arrowFont.Dispose();
                    if (pillFont != null) pillFont.Dispose();
                    if (dotToolTip != null) { dotToolTip.Dispose(); dotToolTip = null; }
                }
                catch { }
            }
            try
            {
                if (extractedIcon != null)
                {
                    extractedIcon.Dispose();
                    extractedIcon = null;
                }
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) CleanupResources();
        }
    }
}
