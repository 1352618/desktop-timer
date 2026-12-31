using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Windows.Forms;
using DesktopTimer;

namespace DesktopTimerQaTests
{
    /// <summary>
    /// 前端 ThemePalette 静态逻辑与配色检查（C# 5，非交互，窗体只实例化不 Show，测完 Dispose）。
    /// 由 tests/run-tests.ps1 在目标 TargetDir 存在 ThemePalette.cs 时自动编译运行。
    /// 校验：8 主题齐全、SPEC 9 色板色值非空、Fg/Bg 对比度（WCAG AA >=4.0）、浅色 pastel 主题底为浅色、
    /// 圆点色与设计稿 themes 数组一致、Apply(Form, string) 对子控件递归刷新不抛异常。
    /// </summary>
    internal static class ThemePaletteChecks
    {
        private static int _passed = 0;
        private static int _failed = 0;

        private static void Check(bool cond, string name, string detail)
        {
            if (cond) _passed++;
            else _failed++;
            string safe = (detail ?? "").Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
            Console.WriteLine((cond ? "PASS|" : "FAIL|") + name + "|" + safe);
        }

        private static void Info(string name, string detail)
        {
            Console.WriteLine("INFO|" + name + "|" + (detail ?? "").Replace("|", "/"));
        }

        private static double RelLuminance(Color c)
        {
            double[] rgb = new double[] { c.R / 255.0, c.G / 255.0, c.B / 255.0 };
            for (int i = 0; i < 3; i++)
            {
                double v = rgb[i];
                rgb[i] = (v <= 0.03928) ? (v / 12.92) : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
        }

        private static double ContrastRatio(Color a, Color b)
        {
            double l1 = RelLuminance(a);
            double l2 = RelLuminance(b);
            double hi = Math.Max(l1, l2);
            double lo = Math.Min(l1, l2);
            return (hi + 0.05) / (lo + 0.05);
        }

        private static Color Hex(string html)
        {
            return ColorTranslator.FromHtml(html);
        }

        private static string RgbHex(Color c)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        private static Color ReadColorProp(object obj, string name)
        {
            PropertyInfo p = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (p == null || p.PropertyType != typeof(Color)) return Color.Empty;
            return (Color)p.GetValue(obj, null);
        }

        private static string[] RequiredColorProps
        {
            get
            {
                return new string[] { "bg", "fg", "muted", "accent", "card", "border", "input", "btn2", "btn2fg" };
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            Application.EnableVisualStyles();
            string[] expectedNames = new string[] { "dark", "light", "red", "cyan", "blue", "purple", "green", "slate" };
            string[] expectedDots = new string[] { "#000000", "#F6F6F6", "#FCA5A5", "#67E8F9", "#93C5FD", "#C4B5FD", "#86EFAC", "#CBD5E1" };
            try
            {
                Type tp = typeof(ThemePalette);
                Info("ThemePalette.type", tp.FullName + " loaded");

                // 1. ThemeNames 静态属性若存在则必须恰好 8 个且不重复
                PropertyInfo namesProp = tp.GetProperty("ThemeNames", BindingFlags.Public | BindingFlags.Static);
                if (namesProp != null)
                {
                    string[] tn = namesProp.GetValue(null, null) as string[];
                    HashSet<string> distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (tn != null) foreach (string n in tn) distinct.Add(n);
                    bool allPresent = tn != null && tn.Length == 8 && distinct.Count == 8;
                    if (allPresent)
                    {
                        foreach (string ex in expectedNames) if (!distinct.Contains(ex)) allPresent = false;
                    }
                    Check(allPresent, "ThemePalette.ThemeNames.exact8Unique",
                        "ThemeNames=" + (tn != null ? string.Join(",", tn) : "null") + "（要求 dark/light/red/cyan/blue/purple/green/slate 共 8 个）");
                }
                else
                {
                    Info("ThemePalette.ThemeNames", "未提供 ThemeNames 静态属性，改用 Get(name) 逐个验证 8 主题");
                }

                // 2. 静态 Get(string) 获取每个主题色板并检查 9 色板非空 + 对比度 + 圆点色 + pastel 浅底
                MethodInfo getMethod = tp.GetMethod("Get", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(string) }, null);
                Check(getMethod != null, "ThemePalette.GetMethod.exists", "存在 public static Get(string) 入口");

                MethodInfo dotMethod = tp.GetMethod("GetDotColor", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(string) }, null);

                for (int i = 0; i < expectedNames.Length; i++)
                {
                    string name = expectedNames[i];
                    object pal = null;
                    bool gotOk = true;
                    if (getMethod != null)
                    {
                        try { pal = getMethod.Invoke(null, new object[] { name }); }
                        catch (Exception ex) { gotOk = false; Info("ThemePalette.Get.ex", name + ": " + ex.GetType().Name + " " + ex.Message); }
                    }
                    if (!gotOk || pal == null)
                    {
                        Check(false, "ThemePalette." + name + ".getNonNull", "Get('" + name + "') 返回 null 或异常");
                        continue;
                    }

                    // 9 色板非空（大小写不敏感匹配 Bg/bg 等）
                    List<string> emptyProps = new List<string>();
                    foreach (string propName in RequiredColorProps)
                    {
                        Color c = ReadColorProp(pal, propName);
                        if (c == Color.Empty) emptyProps.Add(propName);
                    }
                    // 同时要求 Name 或色调能区分（至少 red 与 dark 的色板不全等，防止所有名字回退同一套色）
                    Check(emptyProps.Count == 0, "ThemePalette." + name + ".9colorsNonEmpty",
                        emptyProps.Count == 0 ? "9 个必需色值(bg/fg/muted/accent/card/border/input/btn2/btn2fg)全部非空" : ("缺失/为空: " + string.Join(",", emptyProps.ToArray())));

                    Color bg = ReadColorProp(pal, "Bg");
                    Color fg = ReadColorProp(pal, "Fg");
                    double ratio = ContrastRatio(bg, fg);
                    Check(ratio >= 4.0, "ThemePalette." + name + ".fgBgContrastAA",
                        string.Format("Fg={0} on Bg={1} WCAG 对比度={2:0.##}:1（要求 >=4.0 保证读数清晰）", RgbHex(fg), RgbHex(bg), ratio));

                    // 圆点色对照设计稿 themes 数组
                    Color dot = dotMethod != null ? (Color)dotMethod.Invoke(null, new object[] { name }) : ReadColorProp(pal, "DotColor");
                    Color expectedDot = Hex(expectedDots[i]);
                    Check(dot.ToArgb() == expectedDot.ToArgb(), "ThemePalette." + name + ".dotColorSpec",
                        "圆点色实测 " + RgbHex(dot) + "，SPEC/设计稿要求 " + RgbHex(expectedDot));

                    // 浅色 pastel 底色校验（dark 为深黑底，其余 7 个为浅色/浅色 pastel 底）
                    double bgLum = RelLuminance(bg);
                    bool bgKindOk = (name == "dark") ? (bgLum < 0.05) : (bgLum > 0.5);
                    Check(bgKindOk, "ThemePalette." + name + ".bgLightOrDarkPolicy",
                        "Bg=" + RgbHex(bg) + " luminance=" + bgLum.ToString("0.###") + (name == "dark" ? "（dark 应深黑底 <0.05）" : "（浅色/pastel 主题应浅底 >0.5）"));
                }

                // dark 与 6 个彩色 pastel 主题色板不得完全相同（防止全部回退 dark）
                if (getMethod != null)
                {
                    Color darkBg = ReadColorProp(getMethod.Invoke(null, new object[] { "dark" }), "Bg");
                    List<string> sameAsDark = new List<string>();
                    string[] pastel = new string[] { "light", "red", "cyan", "blue", "purple", "green", "slate" };
                    foreach (string pn in pastel)
                    {
                        Color pBg = ReadColorProp(getMethod.Invoke(null, new object[] { pn }), "Bg");
                        if (pBg.ToArgb() == darkBg.ToArgb()) sameAsDark.Add(pn);
                    }
                    Check(sameAsDark.Count == 0, "ThemePalette.distinctThemes.noFallbackToDark",
                        sameAsDark.Count == 0 ? "7 个非深色主题 Bg 均与 dark 不同（非统一回退）" : ("以下主题错误回退成 dark 底色: " + string.Join(",", sameAsDark.ToArray())));
                }

                // 3. Apply(Form, string) 对含子控件的 Form 刷新不抛异常、背景色生效（全程不 Show 窗口）
                MethodInfo applyMethod = tp.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null, new Type[] { typeof(Form), typeof(string) }, null);
                Check(applyMethod != null, "ThemePalette.ApplySpec.signature", "存在 public static Apply(Form, string)（SPEC-frontend §2.1.5）");
                if (applyMethod != null)
                {
                    bool applyOk = true;
                    string applyDetail = "";
                    Form form = new Form();
                    try
                    {
                        form.ShowInTaskbar = false;
                        Label lbl = new Label { Text = "时间 00:00:00", AutoSize = true };
                        Button btn = new Button { Text = "开始", Width = 80, Height = 30 };
                        TextBox tb = new TextBox { Text = "12" };
                        Panel pnl = new Panel { Width = 100, Height = 40 };
                        pnl.Controls.Add(lbl);
                        form.Controls.Add(pnl);
                        form.Controls.Add(btn);
                        form.Controls.Add(tb);
                        CheckBox cb = new CheckBox { Text = "窗口置顶" };
                        NumericUpDown nud = new NumericUpDown();
                        form.Controls.Add(cb);
                        form.Controls.Add(nud);

                        foreach (string name in expectedNames)
                        {
                            applyMethod.Invoke(null, new object[] { form, name });
                            Color expectedBg = ReadColorProp(getMethod.Invoke(null, new object[] { name }), "Bg");
                            if (form.BackColor.ToArgb() != expectedBg.ToArgb() || form.BackColor == Color.Empty)
                            {
                                applyOk = false;
                                applyDetail = "Apply 后 form.BackColor 未匹配主题 " + name + " 的 Bg：" + RgbHex(form.BackColor) + " vs " + RgbHex(expectedBg);
                                break;
                            }
                            // 子控件可见文字色也应非 Empty
                            if (lbl.ForeColor == Color.Empty || btn.BackColor == Color.Empty)
                            {
                                applyOk = false;
                                applyDetail = "Apply 后子控件颜色为 Empty：" + name;
                                break;
                            }
                        }
                        if (applyOk) applyDetail = "对含 Label/Button/TextBox/Panel/CheckBox/NumericUpDown 的隐藏测试窗依次 Apply 8 主题全部成功，BackColor/子控件颜色生效";
                    }
                    catch (Exception ex)
                    {
                        applyOk = false;
                        applyDetail = ex.GetType().Name + ": " + ex.Message;
                    }
                    finally
                    {
                        form.Dispose();
                    }
                    Check(applyOk, "ThemePalette.Apply.all8OnSampleControls", applyDetail);
                }
            }
            catch (Exception fatal)
            {
                Check(false, "ThemePalette.fatalException", fatal.ToString());
            }

            Console.WriteLine("SUMMARY|" + (_passed + _failed) + "|" + _passed + "|" + _failed);
            Console.Out.Flush();
            return _failed == 0 ? 0 : 1;
        }
    }
}
