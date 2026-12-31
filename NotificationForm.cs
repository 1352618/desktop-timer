using System;
using System.Drawing;
using System.Media;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>
    /// 提醒通知模块（前端所有）。v1.0.1 为与 v1.0.0 行为完全一致的参考实现；
    /// 前端分支在此实现单例提醒窗 + 循环提示音 + 可停止 + FlashWindowEx 任务栏闪烁。
    /// </summary>
    internal static class NotificationForm
    {
        public static void ShowNotice(string title, string text)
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
