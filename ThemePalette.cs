using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>
    /// 8 套定稿配色与主题应用工具（前端所有）。
    /// 色值直接抄自 docs/design/桌面计时器-UI设计稿.html 的 CSS 变量与 themes 圆点数组。
    /// </summary>
    public sealed class ThemePalette
    {
        public string Name { get; private set; }
        public Color Bg { get; private set; }
        public Color Fg { get; private set; }
        public Color Muted { get; private set; }
        public Color Accent { get; private set; }
        public Color Card { get; private set; }
        public Color Border { get; private set; }
        public Color Input { get; private set; }
        public Color Btn2 { get; private set; }
        public Color Btn2Fg { get; private set; }
        public Color DotColor { get; private set; }

        private static readonly Dictionary<string, ThemePalette> Palettes =
            new Dictionary<string, ThemePalette>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] OrderedNames =
            { "dark", "light", "red", "cyan", "blue", "purple", "green", "slate" };

        static ThemePalette()
        {
            // dark 为 body 默认变量；light 未覆盖 --accent，沿用 #22a04a（与设计稿 CSS 继承一致）。
            Add(new ThemePalette("dark", "#000000", "#FFFFFF", "#B0B0B0", "#22A04A", "#111111", "#2E2E2E", "#161616", "#3A3A3A", "#E5E5E5", "#000000"));
            Add(new ThemePalette("light", "#F6F6F6", "#111111", "#666666", "#22A04A", "#FFFFFF", "#E5E5E5", "#FFFFFF", "#E8E8E8", "#333333", "#F6F6F6"));
            Add(new ThemePalette("red", "#FDF3F3", "#201414", "#9A7B7B", "#D9484D", "#FFFFFF", "#F0DCDC", "#FFFFFF", "#F7E6E6", "#5C3A3A", "#FCA5A5"));
            Add(new ThemePalette("cyan", "#EFF9F9", "#0F2225", "#6D8F93", "#0F96A1", "#FFFFFF", "#D5ECEC", "#FFFFFF", "#E2F2F2", "#2F5A5E", "#67E8F9"));
            Add(new ThemePalette("blue", "#F0F5FC", "#131C2E", "#71809C", "#3573E0", "#FFFFFF", "#DBE6F6", "#FFFFFF", "#E4EDFA", "#33507E", "#93C5FD"));
            Add(new ThemePalette("purple", "#F6F2FB", "#1D152B", "#867A9C", "#7C52D8", "#FFFFFF", "#E7DDF4", "#FFFFFF", "#EFE7F9", "#54407C", "#C4B5FD"));
            Add(new ThemePalette("green", "#F1FAF3", "#122417", "#6F9079", "#22964C", "#FFFFFF", "#DCEEDE", "#FFFFFF", "#E3F4E8", "#2F5C3C", "#86EFAC"));
            Add(new ThemePalette("slate", "#F3F5F8", "#1C2530", "#75808F", "#5C7189", "#FFFFFF", "#DFE4EA", "#FFFFFF", "#E8ECF1", "#425062", "#CBD5E1"));
        }

        private ThemePalette(
            string name, string bg, string fg, string muted, string accent,
            string card, string border, string input, string btn2, string btn2fg, string dotColor)
        {
            Name = name;
            Bg = ParseColor(bg);
            Fg = ParseColor(fg);
            Muted = ParseColor(muted);
            Accent = ParseColor(accent);
            Card = ParseColor(card);
            Border = ParseColor(border);
            Input = ParseColor(input);
            Btn2 = ParseColor(btn2);
            Btn2Fg = ParseColor(btn2fg);
            DotColor = ParseColor(dotColor);
        }

        private static Color ParseColor(string html)
        {
            return ColorTranslator.FromHtml(html);
        }

        private static void Add(ThemePalette palette)
        {
            Palettes[palette.Name] = palette;
        }

        public static string[] ThemeNames
        {
            get { return (string[])OrderedNames.Clone(); }
        }

        public static bool IsKnownTheme(string name)
        {
            return !string.IsNullOrEmpty(name) && Palettes.ContainsKey(name);
        }

        public static ThemePalette Get(string themeName)
        {
            if (!string.IsNullOrEmpty(themeName))
            {
                ThemePalette found;
                if (Palettes.TryGetValue(themeName, out found)) return found;
            }
            return Palettes["dark"];
        }

        public static Color GetDotColor(string themeName)
        {
            return Get(themeName).DotColor;
        }

        /// <summary>递归刷新窗体及所有子控件的配色（SPEC 2.1.5 指定入口）。</summary>
        public static void Apply(Form form, string themeName)
        {
            if (form == null) return;
            ThemePalette palette = Get(themeName);
            form.BackColor = palette.Bg;
            form.ForeColor = palette.Fg;
            ApplyChildren(form, palette, palette.Bg);
        }

        internal static void ApplyPalette(Form form, ThemePalette palette)
        {
            if (form == null || palette == null) return;
            form.BackColor = palette.Bg;
            form.ForeColor = palette.Fg;
            ApplyChildren(form, palette, palette.Bg);
        }

        private static void ApplyChildren(Control parent, ThemePalette palette, Color surface)
        {
            foreach (Control control in parent.Controls)
            {
                ApplyControl(control, palette, surface);
            }
        }

        private static void ApplyControl(Control control, ThemePalette palette, Color surface)
        {
            if (control == null) return;
            string tag = control.Tag as string;

            ThemeButton themeButton = control as ThemeButton;
            if (themeButton != null)
            {
                themeButton.ApplyPalette(palette);
                return;
            }

            ThemeDotButton dotButton = control as ThemeDotButton;
            if (dotButton != null)
            {
                dotButton.ApplyPalette(palette);
                return;
            }

            RoundedCardPanel card = control as RoundedCardPanel;
            if (card != null)
            {
                Color cardFill = tag == "lang-pill" ? palette.Bg : palette.Card;
                Color cardBorder = tag == "lang-pill" ? palette.Fg : palette.Border;
                card.FillColor = cardFill;
                card.BorderColor = cardBorder;
                card.BackColor = cardFill;
                card.ForeColor = palette.Fg;
                card.RefreshShape();
                ApplyChildren(card, palette, cardFill);
                return;
            }

            Label label = control as Label;
            if (label != null)
            {
                label.BackColor = surface;
                label.ForeColor = GetLabelColor(tag, palette);
                label.Invalidate();
                return;
            }

            CheckBox check = control as CheckBox;
            if (check != null)
            {
                check.BackColor = surface;
                check.ForeColor = tag == "check-fg" ? palette.Fg : palette.Muted;
                check.Invalidate();
                return;
            }

            NumericUpDown number = control as NumericUpDown;
            if (number != null)
            {
                // 不递归 NumericUpDown 内部按钮子控件，避免覆盖系统微调按钮外观。
                number.BackColor = palette.Input;
                number.ForeColor = palette.Fg;
                number.Invalidate();
                return;
            }

            TextBoxBase textBox = control as TextBoxBase;
            if (textBox != null)
            {
                textBox.BackColor = palette.Input;
                textBox.ForeColor = palette.Fg;
                return;
            }

            DateTimePicker picker = control as DateTimePicker;
            if (picker != null)
            {
                picker.CalendarMonthBackground = palette.Input;
                picker.CalendarForeColor = palette.Fg;
                picker.CalendarTitleBackColor = palette.Card;
                picker.CalendarTitleForeColor = palette.Fg;
                return;
            }

            Button button = control as Button;
            if (button != null)
            {
                button.FlatStyle = FlatStyle.Flat;
                if (tag == "secondary")
                {
                    button.BackColor = palette.Btn2;
                    button.ForeColor = palette.Btn2Fg;
                    button.FlatAppearance.BorderColor = palette.Border;
                }
                else
                {
                    button.BackColor = palette.Accent;
                    button.ForeColor = Color.White;
                    button.FlatAppearance.BorderSize = 0;
                }
                return;
            }

            if (control is Panel || control is TableLayoutPanel || control is FlowLayoutPanel)
            {
                control.BackColor = tag == "border-line" ? palette.Border : surface;
                control.ForeColor = palette.Fg;
                control.Invalidate();
                ApplyChildren(control, palette, surface);
                return;
            }

            ApplyChildren(control, palette, surface);
        }

        private static Color GetLabelColor(string tag, ThemePalette palette)
        {
            switch (tag)
            {
                case "muted": return palette.Muted;
                case "accent": return palette.Accent;
                case "lap-fastest": return Color.FromArgb(0x22, 0xA0, 0x4A);
                case "lap-slowest": return Color.FromArgb(0xE5, 0x48, 0x4D);
                case "lap-normal": return palette.Fg;
                default: return palette.Fg;
            }
        }

        internal static Color AdjustBrightness(Color color, float factor)
        {
            int r = ClampByte((int)Math.Round(color.R * factor));
            int g = ClampByte((int)Math.Round(color.G * factor));
            int b = ClampByte((int)Math.Round(color.B * factor));
            return Color.FromArgb(color.A, r, g, b);
        }

        internal static Color Blend(Color from, Color to, float ratio)
        {
            float r = ClampFloat(ratio, 0F, 1F);
            int red = ClampByte((int)Math.Round(from.R + (to.R - from.R) * r));
            int green = ClampByte((int)Math.Round(from.G + (to.G - from.G) * r));
            int blue = ClampByte((int)Math.Round(from.B + (to.B - from.B) * r));
            return Color.FromArgb(red, green, blue);
        }

        private static float ClampFloat(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int ClampByte(int value)
        {
            if (value < 0) return 0;
            if (value > 255) return 255;
            return value;
        }

        internal static GraphicsPath CreateRoundedPath(Rectangle bounds, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return path;
            }
            int maxRadius = Math.Min(bounds.Width, bounds.Height) / 2;
            int r = radius < 0 ? 0 : (radius > maxRadius ? maxRadius : radius);
            if (r <= 0)
            {
                path.AddRectangle(bounds);
                path.CloseFigure();
                return path;
            }

            int diameter = r * 2;
            Rectangle arc = new Rectangle(bounds.Location, new Size(diameter, diameter));
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    /// <summary>自绘圆角主题按钮：支持 primary / secondary / preset / tab 四种角色与导航高亮描边。</summary>
    internal sealed class ThemeButton : Button
    {
        private bool hover;
        private bool pressed;
        private string role = "secondary";
        private bool isTabActive;
        private bool flashAccent;
        private ThemePalette palette;

        public string Role
        {
            get { return role; }
            set { role = value ?? "secondary"; Invalidate(); }
        }

        public bool IsTabActive
        {
            get { return isTabActive; }
            set { isTabActive = value; Invalidate(); }
        }

        public bool FlashAccent
        {
            get { return flashAccent; }
            set { flashAccent = value; Invalidate(); }
        }

        public ThemePalette Palette
        {
            get { return palette; }
        }

        public ThemeButton()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Color.White;
            palette = ThemePalette.Get("dark");
        }

        internal void ApplyPalette(ThemePalette newPalette)
        {
            palette = newPalette ?? ThemePalette.Get("dark");
            ForeColor = role == "primary" ? Color.White : palette.Fg;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            pressed = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color clearColor = Parent != null ? Parent.BackColor : palette.Bg;
            g.Clear(clearColor);

            bool capsule = role == "preset" || role == "tab";
            bool isTab = role == "tab";
            Rectangle outer = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
            int radius = capsule ? outer.Height / 2 : 6;

            Color fill;
            Color textColor;
            Color borderColor = Color.Empty;
            int borderWidth = 0;

            if (!Enabled)
            {
                if (isTab || role == "preset")
                {
                    fill = role == "preset" ? palette.Btn2 : clearColor;
                    textColor = palette.Muted;
                    borderColor = palette.Border;
                    borderWidth = 1;
                }
                else
                {
                    // 设计稿 .btn:disabled{background:#565656;color:#bcbcbc}
                    fill = Color.FromArgb(0x56, 0x56, 0x56);
                    textColor = Color.FromArgb(0xBC, 0xBC, 0xBC);
                }
            }
            else if (role == "primary")
            {
                fill = palette.Accent;
                if (hover) fill = ThemePalette.AdjustBrightness(fill, 1.1F);
                if (pressed) fill = ThemePalette.AdjustBrightness(fill, 0.9F);
                textColor = Color.White;
            }
            else if (role == "preset")
            {
                fill = palette.Card;
                textColor = palette.Fg;
                borderColor = palette.Border;
                borderWidth = 1;
                if (hover)
                {
                    borderColor = palette.Accent;
                    textColor = palette.Accent;
                }
            }
            else if (isTab)
            {
                if (isTabActive)
                {
                    fill = palette.Fg;
                    textColor = palette.Bg;
                }
                else
                {
                    fill = clearColor;
                    textColor = hover ? palette.Fg : palette.Muted;
                }
            }
            else
            {
                // secondary
                fill = palette.Btn2;
                if (hover) fill = ThemePalette.Blend(fill, palette.Fg, 0.10F);
                if (pressed) fill = ThemePalette.Blend(fill, palette.Fg, 0.18F);
                textColor = palette.Btn2Fg;
            }

            using (GraphicsPath path = ThemePalette.CreateRoundedPath(outer, radius))
            {
                if (fill.A > 0)
                {
                    using (SolidBrush brush = new SolidBrush(fill))
                    {
                        g.FillPath(brush, path);
                    }
                }
                if (borderWidth > 0)
                {
                    using (Pen pen = new Pen(borderColor, borderWidth))
                    {
                        g.DrawPath(pen, path);
                    }
                }
            }

            if (flashAccent)
            {
                Rectangle ringRect = new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3));
                using (GraphicsPath ring = ThemePalette.CreateRoundedPath(ringRect, capsule ? ringRect.Height / 2 : 8))
                using (Pen ringPen = new Pen(palette.Accent, 3F))
                {
                    g.DrawPath(ringPen, ring);
                }
            }
            else if (Focused && Enabled && ShowFocusCues)
            {
                Rectangle focusRect = new Rectangle(4, 4, Math.Max(1, Width - 9), Math.Max(1, Height - 9));
                using (GraphicsPath focusPath = ThemePalette.CreateRoundedPath(focusRect, capsule ? focusRect.Height / 2 : 4))
                using (Pen focusPen = new Pen(palette.Accent, 1F))
                {
                    g.DrawPath(focusPen, focusPath);
                }
            }

            Rectangle textRect = new Rectangle(4, 0, Math.Max(1, Width - 8), Height);
            TextRenderer.DrawText(
                g, Text, Font, textRect, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>18px 主题圆点按钮（外圈 22px 命中区域，选中高亮描边）。</summary>
    internal sealed class ThemeDotButton : Control
    {
        private bool isSelected;
        private ThemePalette palette;

        public string ThemeName { get; private set; }
        public Color DotColor { get; private set; }

        public bool IsSelected
        {
            get { return isSelected; }
            set
            {
                if (isSelected == value) return;
                isSelected = value;
                Invalidate();
            }
        }

        public ThemeDotButton(string themeName)
        {
            ThemeName = themeName;
            palette = ThemePalette.Get(themeName);
            DotColor = ThemePalette.GetDotColor(themeName);
            Size = new Size(22, 22);
            MinimumSize = new Size(22, 22);
            MaximumSize = new Size(22, 22);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleName = themeName + "主题";
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.Selectable, true);
        }

        internal void ApplyPalette(ThemePalette themePalette)
        {
            palette = themePalette ?? ThemePalette.Get("dark");
            Invalidate();
        }

        internal void PerformClick()
        {
            OnClick(EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color clearColor = Parent != null ? Parent.BackColor : palette.Bg;
            g.Clear(clearColor);

            // 18×18 外圆，与定稿 .theme-dot 18px 一致。
            Rectangle circleRect = new Rectangle((Width - 18) / 2, (Height - 18) / 2, 18, 18);
            using (SolidBrush fill = new SolidBrush(DotColor))
            {
                g.FillEllipse(fill, circleRect);
            }

            if (ThemeName == "dark")
            {
                // SPEC：dark 深黑圆 #000000 带白边，保证在黑底上清晰可见。
                Rectangle whiteEdge = Rectangle.Inflate(circleRect, -1, -1);
                using (Pen whitePen = new Pen(Color.White, 1F))
                {
                    g.DrawEllipse(whitePen, whiteEdge);
                }
            }

            if (isSelected)
            {
                Rectangle activeRect = Rectangle.Inflate(circleRect, -2, -2);
                using (Pen activePen = new Pen(palette.Fg, 2F))
                {
                    g.DrawEllipse(activePen, activeRect);
                }
            }

            using (Pen outline = new Pen(Color.FromArgb(130, 140, 140, 140), 1F))
            {
                g.DrawEllipse(outline, circleRect);
            }

            if (Focused && ShowFocusCues)
            {
                Rectangle focusRect = new Rectangle((Width - 20) / 2, (Height - 20) / 2, 20, 20);
                using (Pen focusPen = new Pen(palette.Accent, 1F))
                {
                    g.DrawEllipse(focusPen, focusRect);
                }
            }
        }
    }

    /// <summary>圆角细边卡片 Panel（设计稿 12px 圆角内容卡 / 使用介绍卡）。</summary>
    internal class RoundedCardPanel : Panel
    {
        private Color fillColor = Color.White;
        private Color borderColor = Color.FromArgb(0xE5, 0xE5, 0xE5);
        private int cornerRadius = 12;
        private int borderThickness = 1;

        public Color FillColor
        {
            get { return fillColor; }
            set { fillColor = value; BackColor = value; Invalidate(); }
        }

        public Color BorderColor
        {
            get { return borderColor; }
            set { borderColor = value; Invalidate(); }
        }

        public int CornerRadius
        {
            get { return cornerRadius; }
            set { cornerRadius = Math.Max(0, value); RefreshShape(); Invalidate(); }
        }

        public int BorderThickness
        {
            get { return borderThickness; }
            set { borderThickness = Math.Max(0, value); Invalidate(); }
        }

        public RoundedCardPanel()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = fillColor;
        }

        internal void PerformClick()
        {
            OnClick(EventArgs.Empty);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            RefreshShape();
            base.OnSizeChanged(e);
        }

        internal void RefreshShape()
        {
            try
            {
                using (GraphicsPath path = ThemePalette.CreateRoundedPath(new Rectangle(0, 0, Width, Height), cornerRadius))
                {
                    if (path.PointCount > 0)
                    {
                        Region = new Region(path);
                    }
                    else
                    {
                        Region = null;
                    }
                }
            }
            catch
            {
                // 尺寸尚未就绪时保持原 Region。
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath fillPath = ThemePalette.CreateRoundedPath(new Rectangle(0, 0, Width, Height), cornerRadius))
            using (SolidBrush brush = new SolidBrush(fillColor))
            {
                g.FillPath(brush, fillPath);
            }
            if (borderThickness > 0 && Width > 2 && Height > 2)
            {
                float inset = borderThickness / 2F;
                Rectangle rect = Rectangle.Inflate(
                    new Rectangle(0, 0, Width - 1, Height - 1), (int)-inset, (int)-inset);
                using (GraphicsPath borderPath = ThemePalette.CreateRoundedPath(rect, Math.Max(0, cornerRadius - 1)))
                using (Pen pen = new Pen(borderColor, borderThickness))
                {
                    g.DrawPath(pen, borderPath);
                }
            }
        }
    }
}
