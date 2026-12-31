using System;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>事件与计时刷新部分（前端所有）。v1.0.1 与 v1.0.0 行为完全一致。</summary>
    public sealed partial class MainForm
    {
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
            NotificationForm.ShowNotice(title, text);
        }
    }
}
