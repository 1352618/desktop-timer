using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>
    /// 使用介绍导航窗体（前端所有）。白色抽屉式卡片排版，文案照抄定稿设计稿。
    /// 非模态使用（由 MainForm 持有并保证单例，重复点击激活已有窗口）。
    /// </summary>
    internal sealed class UsageGuideForm : Form
    {
        private static readonly Color PageBg = Color.White;
        private static readonly Color Ink = Color.FromArgb(0x11, 0x11, 0x11);
        private static readonly Color BodyInk = Color.FromArgb(0x33, 0x33, 0x33);
        private static readonly Color MutedInk = Color.FromArgb(0x66, 0x66, 0x66);
        private static readonly Color NavMuted = Color.FromArgb(0x88, 0x88, 0x88);
        private static readonly Color CardBorder = Color.FromArgb(0xE5, 0xE5, 0xE5);
        private static readonly Color FeatBg = Color.FromArgb(0xFA, 0xFA, 0xFA);
        private static readonly Color AccentGreen = Color.FromArgb(0x22, 0xA0, 0x4A);

        private readonly Font titleFont = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
        private readonly Font h2Font = new Font("Microsoft YaHei UI", 13.5F, FontStyle.Bold);
        private readonly Font h3Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        private readonly Font bodyFont = new Font("Microsoft YaHei UI", 9.5F);
        private readonly Font smallFont = new Font("Microsoft YaHei UI", 9F);
        private readonly Font navTitleFont = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        private readonly Font kbdFont = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);

        private readonly Action<int> onNavigate;
        private Panel headerPanel;
        private Panel bodyPanel;
        private Button closeButton;
        private readonly RoundedCardPanel[] sectionCards = new RoundedCardPanel[4];
        private readonly Timer sectionHighlightTimer;
        private bool fontsDisposed;
        private bool relayoutingContent;
        private int builtContentWidth = -1;
        private int sectionsTopY;
        private const int sectionsLeft = 16;

        internal int LastHighlightedSection { get; private set; }
        internal int ContentWidthForTests { get { return builtContentWidth; } }
        internal RoundedCardPanel[] SectionCardsForTests { get { return sectionCards; } }

        public UsageGuideForm(Action<int> navigateCallback)
        {
            onNavigate = navigateCallback;
            LastHighlightedSection = -1;

            Text = "使用介绍";
            Name = "UsageGuideForm";
            BackColor = PageBg;
            ForeColor = Ink;
            Font = bodyFont;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.Sizable;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            MinimumSize = new Size(436, 540);

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            // 默认加宽外窗使正文内容宽度 >= 420px，减少不必要折行；最小尺寸下仍保证完整显示与重排。
            int outerWidth = Math.Min(500, Math.Max(436, area.Width - 24));
            int outerHeight = Math.Min(area.Height, 820);
            Size = new Size(outerWidth, outerHeight);
            Location = new Point(area.Left, area.Top + Math.Max(0, (area.Height - outerHeight) / 2));
            int clientWidth = ClientSize.Width;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = PageBg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            headerPanel = new Panel { Dock = DockStyle.Fill, BackColor = PageBg, Margin = new Padding(0) };
            headerPanel.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (Pen pen = new Pen(Color.FromArgb(0xEE, 0xEE, 0xEE), 1F))
                {
                    e.Graphics.DrawLine(pen, 0, headerPanel.Height - 1, headerPanel.Width, headerPanel.Height - 1);
                }
            };
            Label headTitle = new Label
            {
                Text = "使用介绍",
                Name = "guideTitleLabel",
                Font = titleFont,
                ForeColor = Color.Black,
                BackColor = PageBg,
                AutoSize = true,
                Location = new Point(18, 14)
            };
            headerPanel.Controls.Add(headTitle);

            closeButton = new Button
            {
                Text = "✕",
                Name = "guideCloseButton",
                Font = h3Font,
                ForeColor = Color.FromArgb(0x33, 0x33, 0x33),
                BackColor = Color.FromArgb(0xF2, 0xF2, 0xF2),
                Size = new Size(34, 34),
                Location = new Point(clientWidth - 34 - 20, 14),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                TabIndex = 0
            };
            closeButton.FlatAppearance.BorderSize = 0;
            closeButton.Click += delegate { Close(); };
            using (GraphicsPath closePath = ThemePalette.CreateRoundedPath(new Rectangle(0, 0, 34, 34), 8))
            {
                closeButton.Region = new Region(closePath);
            }
            headerPanel.Controls.Add(closeButton);
            root.Controls.Add(headerPanel, 0, 0);

            bodyPanel = new Panel
            {
                Name = "guideBody",
                Dock = DockStyle.Fill,
                BackColor = PageBg,
                AutoScroll = true,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            root.Controls.Add(bodyPanel, 0, 1);
            Controls.Add(root);

            CancelButton = closeButton;
            BuildBodyContent();

            sectionHighlightTimer = new Timer { Interval = 800 };
            sectionHighlightTimer.Tick += OnSectionHighlightTick;
        }

        private void BuildBodyContent()
        {
            PerformLayout();
            bodyPanel.PerformLayout();
            int left = sectionsLeft;
            int contentWidth = ComputeContentWidth();
            int y = 10;

            Label navTitle = MakeLabel("功能导航 · 点击直达", navTitleFont, NavMuted, contentWidth, 22);
            navTitle.Location = new Point(left, y);
            bodyPanel.Controls.Add(navTitle);
            y += 28;

            string[] featNames = { "正计时", "倒计时", "番茄钟", "定时提醒" };
            string[] featDescs =
            {
                "记录已经过的时间，精确到 0.1 秒，支持计圈",
                "自定义时分秒与快捷预设，到点声音提醒",
                "专注与休息自动轮换，完成全部轮数提醒",
                "指定时刻弹窗响铃，支持每天重复"
            };

            int gap = 10;
            int cardWidth = Math.Max(120, (contentWidth - gap) / 2);
            int cardHeight = 98;
            for (int i = 0; i < 4; i++)
            {
                int descNeed = MeasureWrappedHeight(featDescs[i], smallFont, Math.Max(80, cardWidth - 24));
                int neededCardHeight = 35 + descNeed + 12;
                if (neededCardHeight > cardHeight) cardHeight = neededCardHeight;
            }
            for (int i = 0; i < 4; i++)
            {
                int col = i % 2;
                int row = i / 2;
                RoundedCardPanel card = BuildFeatureCard(
                    i, featNames[i], featDescs[i], cardWidth, cardHeight);
                card.Location = new Point(left + col * (cardWidth + gap), y + row * (cardHeight + gap));
                bodyPanel.Controls.Add(card);
            }
            y += (cardHeight + gap) * 2 + 8;

            FlowLayoutPanel topics = new FlowLayoutPanel
            {
                Name = "topicLinksPanel",
                Location = new Point(left, y),
                Size = new Size(contentWidth + 8, 86),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = PageBg,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            string[] topicTexts = { "整体介绍", "使用方法", "键盘快捷键", "常见问题" };
            int[] topicWidths = { 86, 86, 102, 86 };
            for (int i = 0; i < 4; i++)
            {
                Button link = MakeTopicButton(topicTexts[i], topicWidths[i], i);
                topics.Controls.Add(link);
            }
            bodyPanel.Controls.Add(topics);
            y += 90;
            sectionsTopY = y;
            RebuildSections(contentWidth);
        }

        private int ComputeContentWidth()
        {
            int windowClientWidth = ClientSize.Width > 0 ? ClientSize.Width : 460;
            int bodyWidth = bodyPanel.ClientSize.Width > 0 ? bodyPanel.ClientSize.Width : windowClientWidth;
            // 预留一次纵向滚动条宽度（不重复扣减 bodyPanel.ClientSize 已扣除的部分），避免滚动条显隐引起宽度抖动。
            int usableWidth = Math.Min(bodyWidth, windowClientWidth - SystemInformation.VerticalScrollBarWidth);
            return Math.Max(280, usableWidth - sectionsLeft * 2 - 4);
        }

        private void RebuildSections(int contentWidth)
        {
            string[] cardIds = { "help-intro", "help-usage", "help-keys", "help-faq" };
            for (int i = 0; i < 4; i++)
            {
                RoundedCardPanel old = sectionCards[i];
                if (old != null)
                {
                    bodyPanel.Controls.Remove(old);
                    old.Dispose();
                    sectionCards[i] = null;
                }
            }

            sectionCards[0] = BuildIntroCard(contentWidth);
            sectionCards[1] = BuildUsageCard(contentWidth);
            sectionCards[2] = BuildKeysCard(contentWidth);
            sectionCards[3] = BuildFaqCard(contentWidth);

            int y = sectionsTopY;
            for (int i = 0; i < 4; i++)
            {
                RoundedCardPanel card = sectionCards[i];
                card.Name = cardIds[i];
                card.BorderColor = CardBorder;
                card.Location = new Point(sectionsLeft, y);
                bodyPanel.Controls.Add(card);
                y = card.Bottom + 14;
            }

            bodyPanel.AutoScrollMinSize = new Size(0, y + 4);
            builtContentWidth = contentWidth;
            if (sectionHighlightTimer != null) sectionHighlightTimer.Stop();
            bodyPanel.PerformLayout();
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            if (relayoutingContent || IsDisposed || bodyPanel == null || builtContentWidth < 0) return;
            int cw = ComputeContentWidth();
            if (cw == builtContentWidth) return;

            relayoutingContent = true;
            try
            {
                RebuildSections(cw);
                bodyPanel.AutoScrollPosition = new Point(0, 0);
            }
            finally
            {
                relayoutingContent = false;
            }
        }

        private RoundedCardPanel BuildFeatureCard(int moduleIndex, string name, string desc, int width, int height)
        {
            RoundedCardPanel card = new RoundedCardPanel
            {
                Name = "featCard" + moduleIndex,
                Size = new Size(width, height),
                FillColor = FeatBg,
                BorderColor = CardBorder,
                CornerRadius = 12,
                BackColor = FeatBg,
                Cursor = Cursors.Hand,
                AccessibleName = name
            };

            Panel dot = new Panel { Size = new Size(8, 8), Location = new Point(12, 14), BackColor = FeatBg, Cursor = Cursors.Hand };
            dot.Paint += delegate(object sender, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush brush = new SolidBrush(AccentGreen))
                {
                    e.Graphics.FillEllipse(brush, 0, 0, 8, 8);
                }
            };
            Label nameLabel = new Label
            {
                Text = name,
                Font = h3Font,
                ForeColor = Color.Black,
                BackColor = FeatBg,
                AutoSize = false,
                Size = new Size(width - 38, 24),
                Location = new Point(25, 6),
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = "guide-feat-title",
                Cursor = Cursors.Hand
            };
            int descHeight = MeasureWrappedHeight(desc, smallFont, width - 24);
            descHeight = Math.Max(descHeight, height - 47);
            Label descLabel = new Label
            {
                Text = desc,
                Font = smallFont,
                ForeColor = MutedInk,
                BackColor = FeatBg,
                AutoSize = false,
                Size = new Size(width - 24, descHeight),
                Location = new Point(12, 35),
                TextAlign = ContentAlignment.TopLeft,
                Tag = "guide-feat-desc",
                Cursor = Cursors.Hand
            };

            card.Controls.Add(dot);
            card.Controls.Add(nameLabel);
            card.Controls.Add(descLabel);

            int captured = moduleIndex;
            EventHandler click = delegate { OnFeatureCardClick(captured); };
            card.Click += click;
            dot.Click += click;
            nameLabel.Click += click;
            descLabel.Click += click;

            EventHandler enter = delegate { card.BorderColor = AccentGreen; };
            EventHandler leave = delegate { card.BorderColor = CardBorder; };
            card.MouseEnter += enter;
            dot.MouseEnter += enter;
            nameLabel.MouseEnter += enter;
            descLabel.MouseEnter += enter;
            card.MouseLeave += leave;
            dot.MouseLeave += leave;
            nameLabel.MouseLeave += leave;
            descLabel.MouseLeave += leave;

            return card;
        }

        private Button MakeTopicButton(string text, int width, int index)
        {
            Button button = new Button
            {
                Name = "topicBtn" + index,
                Text = text,
                Font = smallFont,
                Size = new Size(width, 32),
                Margin = new Padding(0, 0, 8, 8),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = BodyInk,
                Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderColor = CardBorder;
            button.FlatAppearance.BorderSize = 1;
            using (GraphicsPath path = ThemePalette.CreateRoundedPath(new Rectangle(0, 0, width, 32), 16))
            {
                button.Region = new Region(path);
            }
            button.MouseEnter += delegate { button.ForeColor = AccentGreen; button.FlatAppearance.BorderColor = AccentGreen; };
            button.MouseLeave += delegate { button.ForeColor = BodyInk; button.FlatAppearance.BorderColor = CardBorder; };
            int captured = index;
            button.Click += delegate { ScrollToSection(captured); };
            return button;
        }

        private RoundedCardPanel NewContentCard(int width)
        {
            return new RoundedCardPanel
            {
                Width = width,
                FillColor = Color.White,
                BorderColor = CardBorder,
                BackColor = Color.White,
                CornerRadius = 12
            };
        }

        private RoundedCardPanel BuildIntroCard(int width)
        {
            RoundedCardPanel card = NewContentCard(width);
            int y = 16;
            int innerWidth = width - 32;
            AddHeading(card, "整体介绍", h2Font, innerWidth, ref y, 12);
            AddParagraph(card,
                "这是一个简洁轻量的桌面计时器，打开就能用，不用注册。包含正计时、倒计时、番茄钟、定时提醒四个模块，计时基于高精度单调时钟，最小化、切换窗口都不会走偏。",
                innerWidth, ref y, 12);

            string[] bullets =
            {
                "计时准确：按「结束时刻 − 当前时刻」计算剩余时间，系统对时、手动改时间都不影响倒计时。",
                "后台照常：最小化或收进托盘后计时与提醒照常工作，任务栏标题直接显示剩余时间。",
                "提醒有效：到点循环提示音 + 任务栏闪烁 + 置顶弹窗，一键停止。",
                "状态清晰：未开始 / 运行中 / 已暂停 / 已结束四种状态，按钮随状态启停，不会误操作。",
                "设置记忆：上次时长、主题与偏好自动保存，重开程序全部还原。"
            };
            foreach (string bullet in bullets)
            {
                AddBullet(card, bullet, innerWidth, ref y, 6);
            }
            card.Height = y + 14;
            card.RefreshShape();
            return card;
        }

        private RoundedCardPanel BuildUsageCard(int width)
        {
            RoundedCardPanel card = NewContentCard(width);
            int y = 16;
            int innerWidth = width - 32;
            AddHeading(card, "使用方法", h2Font, innerWidth, ref y, 10);

            AddHeading(card, "正计时", h3Font, innerWidth, ref y, 6);
            AddParagraph(card,
                "点开始或按空格键，从 00:00.00 起计。运行中点计圈（或按 L）记录每圈用时，最快一圈绿色、最慢一圈红色。空格暂停/继续，R 重置归零。",
                innerWidth, ref y, 10);

            AddHeading(card, "倒计时", h3Font, innerWidth, ref y, 6);
            AddParagraph(card,
                "先选快捷预设（1 / 5 / 10 / 25 / 45 分钟）或自定义时、分、秒，再点开始。运行中可暂停/继续；到点自动提醒。暂停时输入锁定，避免「改了值却按旧时间跑」。",
                innerWidth, ref y, 10);

            AddHeading(card, "番茄钟", h3Font, innerWidth, ref y, 6);
            AddParagraph(card,
                "设置专注、休息时长与轮数后开始，专注与休息自动轮换，每阶段结束提醒一次，完成全部轮数后停止并总结。",
                innerWidth, ref y, 10);

            AddHeading(card, "定时提醒", h3Font, innerWidth, ref y, 6);
            AddParagraph(card,
                "选择时刻、填写提醒内容，可勾选每天重复。时间早于当前时刻会自动安排到明天。到点弹窗并循环响铃，点「停止提醒」静音。",
                innerWidth, ref y, 4);

            card.Height = y + 14;
            card.RefreshShape();
            return card;
        }

        private RoundedCardPanel BuildKeysCard(int width)
        {
            RoundedCardPanel card = NewContentCard(width);
            int y = 16;
            int innerWidth = width - 32;
            AddHeading(card, "键盘快捷键", h2Font, innerWidth, ref y, 10);

            string[,] rows =
            {
                { "空格", "开始 / 暂停 / 继续" },
                { "L", "计圈（正计时运行中）" },
                { "R", "重置当前模块" },
                { "F", "切换全屏" },
                { "Esc", "退出全屏 / 关闭使用介绍" }
            };
            for (int i = 0; i < 5; i++)
            {
                int descWidth = Math.Max(120, innerWidth - 70);
                int descNeed = MeasureWrappedHeight(rows[i, 1], bodyFont, descWidth);
                int rowHeight = Math.Max(36, descNeed + 4);

                Panel row = new Panel
                {
                    Location = new Point(16, y),
                    Size = new Size(innerWidth, rowHeight),
                    BackColor = Color.White
                };
                RoundedCardPanel kbdBox = new RoundedCardPanel
                {
                    Location = new Point(2, Math.Max(2, (rowHeight - 25) / 2)),
                    Size = new Size(54, 24),
                    FillColor = Color.FromArgb(0xF2, 0xF2, 0xF2),
                    BorderColor = Color.FromArgb(0xDD, 0xDD, 0xDD),
                    CornerRadius = 5,
                    BorderThickness = 1,
                    BackColor = Color.FromArgb(0xF2, 0xF2, 0xF2)
                };
                Label kbdText = new Label
                {
                    Text = rows[i, 0],
                    Name = "kbdLabel_" + i,
                    Dock = DockStyle.Fill,
                    Font = kbdFont,
                    ForeColor = BodyInk,
                    BackColor = Color.FromArgb(0xF2, 0xF2, 0xF2),
                    TextAlign = ContentAlignment.MiddleCenter,
                    Tag = "guide-kbd"
                };
                kbdBox.Controls.Add(kbdText);
                row.Controls.Add(kbdBox);

                Label desc = new Label
                {
                    Text = rows[i, 1],
                    Font = bodyFont,
                    ForeColor = BodyInk,
                    BackColor = Color.White,
                    AutoSize = false,
                    Location = new Point(66, 2),
                    Size = new Size(descWidth, Math.Max(20, rowHeight - 4)),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Tag = "guide-body"
                };
                row.Controls.Add(desc);

                Panel line = new Panel
                {
                    Location = new Point(0, rowHeight - 1),
                    Size = new Size(innerWidth, 1),
                    BackColor = Color.FromArgb(0xF0, 0xF0, 0xF0)
                };
                row.Controls.Add(line);

                card.Controls.Add(row);
                y += rowHeight + 1;
            }

            card.Height = y + 12;
            card.RefreshShape();
            return card;
        }

        private RoundedCardPanel BuildFaqCard(int width)
        {
            RoundedCardPanel card = NewContentCard(width);
            int y = 16;
            int innerWidth = width - 32;
            AddHeading(card, "常见问题", h2Font, innerWidth, ref y, 10);

            string[,] faqs =
            {
                { "最小化后计时还准吗？", "准。剩余时间按时刻差计算，窗口最小化、系统短暂卡顿都会自动校正。" },
                { "改了系统时间会影响倒计时吗？", "不会。倒计时与番茄钟使用单调时钟；只有「定时提醒」跟随系统时间，因为它本来就是「每天几点提醒」。" },
                { "关掉程序，设置还在吗？", "在。时长、主题与偏好保存在本机配置文件，重开自动还原。" },
                { "提醒没听到怎么办？", "到点会循环响铃最多 60 秒并闪烁任务栏；请确认系统未静音，或在设置中开启声音提醒。" }
            };
            for (int i = 0; i < 4; i++)
            {
                AddParagraph(card, faqs[i, 0], innerWidth, ref y, 3, true);
                AddParagraph(card, faqs[i, 1], innerWidth, ref y, 12, false);
            }

            card.Height = y + 8;
            card.RefreshShape();
            return card;
        }

        private static Label MakeLabel(string text, Font font, Color color, int width, int height)
        {
            return new Label
            {
                Text = text,
                Font = font,
                ForeColor = color,
                BackColor = Color.White,
                AutoSize = false,
                Width = width,
                Height = height,
                TextAlign = ContentAlignment.TopLeft
            };
        }

        // 高度统一按更窄 14px 的保守折行宽度计算，并取 WordBreak 纯口径、NoPrefix、TextBoxControl 三种口径最大值再加余量。
        // 这样无论测试按 lbl.Width 还是按扣除内部边距后的有效宽度测量，控件 Height 都覆盖所需高度。
        private static int MeasureWrappedHeight(string text, Font font, int width)
        {
            string safeText = text ?? string.Empty;
            int wrapWidth = Math.Max(24, width - 14);
            Size proposed = new Size(wrapWidth, 20000);
            int hPlain = TextRenderer.MeasureText(safeText, font, proposed, TextFormatFlags.WordBreak).Height;
            int hNoPrefix = TextRenderer.MeasureText(safeText, font, proposed, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            int hEdit = TextRenderer.MeasureText(safeText, font, proposed, TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
            int height = Math.Max(Math.Max(hPlain, hNoPrefix), hEdit);
            return Math.Max(22, height + 8);
        }

        private static void AddHeading(RoundedCardPanel card, string text, Font font, int innerWidth, ref int y, int gapAfter)
        {
            int height = MeasureWrappedHeight(text, font, innerWidth);
            Label label = MakeLabel(text, font, Color.Black, innerWidth, height);
            label.Location = new Point(16, y);
            label.BackColor = Color.White;
            label.Tag = "guide-heading";
            card.Controls.Add(label);
            y += height + gapAfter;
        }

        private void AddParagraph(RoundedCardPanel card, string text, int innerWidth, ref int y, int gapAfter)
        {
            AddParagraph(card, text, innerWidth, ref y, gapAfter, false);
        }

        private void AddParagraph(RoundedCardPanel card, string text, int innerWidth, ref int y, int gapAfter, bool boldLead)
        {
            Font font = boldLead ? h3Font : bodyFont;
            int height = MeasureWrappedHeight(text, font, innerWidth);
            Label label = MakeLabel(text, font, BodyInk, innerWidth, height);
            label.Location = new Point(16, y);
            label.BackColor = Color.White;
            label.Tag = boldLead ? "guide-faq-q" : "guide-body";
            card.Controls.Add(label);
            y += height + gapAfter;
        }

        private void AddBullet(RoundedCardPanel card, string text, int innerWidth, ref int y, int gapAfter)
        {
            Label bulletDot = MakeLabel("•", bodyFont, BodyInk, 14, 22);
            bulletDot.Location = new Point(18, y);
            bulletDot.Tag = "guide-dot";
            card.Controls.Add(bulletDot);

            int textWidth = Math.Max(80, innerWidth - 18);
            int height = MeasureWrappedHeight(text, bodyFont, textWidth);
            Label label = MakeLabel(text, bodyFont, BodyInk, textWidth, height);
            label.Location = new Point(32, y);
            label.BackColor = Color.White;
            label.Tag = "guide-body";
            card.Controls.Add(label);
            y += height + gapAfter;
        }

        private void OnFeatureCardClick(int moduleIndex)
        {
            // 严格按 SPEC 顺序：先关闭导航窗 -> 主窗切模块 -> 标签高亮 1.2 秒（由 MainForm 回调完成）。
            Close();
            if (onNavigate != null) onNavigate(moduleIndex);
        }

        internal void ScrollToSection(int sectionIndex)
        {
            if (sectionIndex < 0 || sectionIndex >= sectionCards.Length) return;
            RoundedCardPanel card = sectionCards[sectionIndex];
            if (card == null) return;

            LastHighlightedSection = sectionIndex;
            int currentScrollY = Math.Abs(bodyPanel.AutoScrollPosition.Y);
            int documentTopY = card.Top + currentScrollY;
            int desiredTopOffset = Math.Max(0, documentTopY - 12);
            bodyPanel.AutoScrollPosition = new Point(0, desiredTopOffset);
            bodyPanel.PerformLayout();
            bodyPanel.Invalidate();

            foreach (RoundedCardPanel item in sectionCards)
            {
                if (item != null) item.BorderColor = CardBorder;
            }
            card.BorderColor = AccentGreen;
            sectionHighlightTimer.Stop();
            sectionHighlightTimer.Start();
        }

        private void OnSectionHighlightTick(object sender, EventArgs e)
        {
            sectionHighlightTimer.Stop();
            foreach (RoundedCardPanel card in sectionCards)
            {
                if (card != null && !card.IsDisposed) card.BorderColor = CardBorder;
            }
        }

        internal bool IsSectionInViewport(int sectionIndex)
        {
            if (sectionIndex < 0 || sectionIndex >= sectionCards.Length) return false;
            RoundedCardPanel card = sectionCards[sectionIndex];
            if (card == null || bodyPanel.IsDisposed || card.IsDisposed) return false;
            Point cardScreen = card.PointToScreen(Point.Empty);
            Point bodyScreen = bodyPanel.PointToScreen(Point.Empty);
            int relTop = cardScreen.Y - bodyScreen.Y;
            int relBottom = relTop + card.Height;
            return relTop < bodyPanel.ClientSize.Height && relBottom > 0;
        }

        internal int VerticalScrollOffsetForTests
        {
            get { return Math.Abs(bodyPanel.AutoScrollPosition.Y); }
        }

        internal bool TryHandleEsc()
        {
            Close();
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape)
            {
                return TryHandleEsc();
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !fontsDisposed)
            {
                fontsDisposed = true;
                if (sectionHighlightTimer != null) sectionHighlightTimer.Dispose();
                titleFont.Dispose();
                h2Font.Dispose();
                h3Font.Dispose();
                bodyFont.Dispose();
                smallFont.Dispose();
                navTitleFont.Dispose();
                kbdFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
