using System;
using System.Globalization;
using System.Windows.Forms;

namespace DesktopTimer
{
    /// <summary>事件、状态机、防误操作、快捷键与计时刷新部分（前端所有）。</summary>
    public sealed partial class MainForm : Form
    {
        // 非交互自测对话框挂钩：默认 null，生产始终走 MessageBox。
        internal static Func<string, string, DialogResult> YesNoConfirmHook = null;
        internal static Action<string, string> WarningMessageHook = null;

        private bool handlingCdStateChanged;
        private bool handlingPomoStateChanged;

        private void WireInputEvents()
        {
            cdHours.ValueChanged += OnCdInputChanged;
            cdMinutes.ValueChanged += OnCdInputChanged;
            cdSeconds.ValueChanged += OnCdInputChanged;

            pomoWork.ValueChanged += OnPomoInputChanged;
            pomoRest.ValueChanged += OnPomoInputChanged;
            pomoCycles.ValueChanged += OnPomoInputChanged;

            alarmTime.ValueChanged += OnAlarmInputChanged;
            alarmMessage.TextChanged += OnAlarmInputChanged;
            alarmDaily.CheckedChanged += OnAlarmInputChanged;
        }

        // ===== 按钮与控件事件入口 =====

        private void TickAll(object sender, EventArgs e)
        {
            RefreshTimerStates();
        }

        private void OnUsageCardClick(object sender, EventArgs e)
        {
            OpenUsageGuide();
        }

        private void OnUsageCardKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                OpenUsageGuide();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void OnThemeDotClick(object sender, EventArgs e)
        {
            ThemeDotButton dot = sender as ThemeDotButton;
            if (dot != null) SelectTheme(dot.ThemeName);
        }

        private void OnModuleTabClick(object sender, EventArgs e)
        {
            Control control = sender as Control;
            if (control == null || !(control.Tag is int)) return;
            SwitchModule((int)control.Tag);
        }

        private void OnStopwatchMainClick(object sender, EventArgs e)
        {
            ToggleStopwatch();
        }

        private void OnStopwatchLapClick(object sender, EventArgs e)
        {
            RecordLap();
        }

        private void OnStopwatchResetClick(object sender, EventArgs e)
        {
            ResetStopwatch();
        }

        private void OnCdStartClick(object sender, EventArgs e)
        {
            ToggleCountdown();
        }

        private void OnCdResetClick(object sender, EventArgs e)
        {
            ResetCountdown();
        }

        private void OnCdPresetClick(object sender, EventArgs e)
        {
            Control senderControl = sender as Control;
            if (senderControl == null || !(senderControl.Tag is int)) return;
            TimerState state = cdEngine.State;
            if (!ArePresetsEnabled(state)) return;

            int minutes = (int)senderControl.Tag;
            syncingCdInputs = true;
            try
            {
                cdHours.Value = 0;
                cdMinutes.Value = ClampInt(minutes, 0, 59);
                cdSeconds.Value = 0;
            }
            finally
            {
                syncingCdInputs = false;
            }

            // 点击填入并立即刷新大数字（不自动启动）。
            TimeSpan duration = TimeSpan.FromMinutes(minutes);
            cdEngine.SetDuration(duration);
            lastCdRemaining = cdEngine.GetRemaining();
            RenderCountdown(lastCdRemaining);
            SaveCdSettings();
            UpdateWindowTitle();
        }

        private void OnCdInputChanged(object sender, EventArgs e)
        {
            if (loadingSettings || syncingCdInputs) return;

            TimerState state = cdEngine.State;
            if (state == TimerState.Running || state == TimerState.Paused)
            {
                // 运行/暂停中保持输入锁定：即使被程序化改写也立即回退到引擎配置值，不动剩余时间。
                long totalSeconds = (long)cdEngine.Configured.TotalSeconds;
                int h = ClampInt((int)(totalSeconds / 3600), 0, 99);
                int m = ClampInt((int)((totalSeconds % 3600) / 60), 0, 59);
                int s = ClampInt((int)(totalSeconds % 60), 0, 59);
                syncingCdInputs = true;
                try
                {
                    cdHours.Value = h;
                    cdMinutes.Value = m;
                    cdSeconds.Value = s;
                }
                finally
                {
                    syncingCdInputs = false;
                }
                lastCdRemaining = cdEngine.GetRemaining();
                RenderCountdown(lastCdRemaining);
                return;
            }

            // 空闲/已结束改值立即联动刷新大数字，无需点重置。
            int seconds = GetCountdownInputSeconds();
            syncingCdInputs = true;
            try
            {
                cdEngine.SetDuration(TimeSpan.FromSeconds(seconds));
            }
            finally
            {
                syncingCdInputs = false;
            }
            lastCdRemaining = cdEngine.GetRemaining();
            RenderCountdown(lastCdRemaining);
            SaveCdSettings();
            UpdateWindowTitle();
        }

        private void OnPomoStartClick(object sender, EventArgs e)
        {
            TogglePomodoro();
        }

        private void OnPomoResetClick(object sender, EventArgs e)
        {
            ResetPomodoro();
        }

        private void OnPomoInputChanged(object sender, EventArgs e)
        {
            if (loadingSettings || syncingPomoInputs) return;

            TimerState state = pomoEngine.State;
            if (state == TimerState.Running || state == TimerState.Paused)
            {
                syncingPomoInputs = true;
                try
                {
                    pomoWork.Value = ClampInt(pomoWorkConfig, (int)pomoWork.Minimum, (int)pomoWork.Maximum);
                    pomoRest.Value = ClampInt(pomoRestConfig, (int)pomoRest.Minimum, (int)pomoRest.Maximum);
                    pomoCycles.Value = ClampInt(pomoCyclesConfig, (int)pomoCycles.Minimum, (int)pomoCycles.Maximum);
                }
                finally
                {
                    syncingPomoInputs = false;
                }
                RenderPomodoro(pomoEngine.GetRemaining());
                return;
            }

            CapturePomodoroConfig();
            if (pomoPhase == "done" || state == TimerState.Finished)
            {
                pomoPhase = "work";
                pomoCompleted = 0;
            }
            pomoEngine.SetDuration(TimeSpan.FromMinutes(pomoWorkConfig));
            lastPomoRemaining = pomoEngine.GetRemaining();
            RenderPomodoro(lastPomoRemaining);
            SavePomodoroSettings();
            UpdateWindowTitle();
        }

        private void AlarmSet(object sender, EventArgs e)
        {
            SetAlarm();
        }

        private void AlarmCancel(object sender, EventArgs e)
        {
            CancelAlarm();
        }

        private void OnAlarmInputChanged(object sender, EventArgs e)
        {
            if (loadingSettings) return;
            SaveAlarmSettings();
            if (!alarmTarget.HasValue) RenderAlarm();
        }

        private void OnGeneralSettingChanged(object sender, EventArgs e)
        {
            if (loadingSettings) return;
            if (ReferenceEquals(sender, topMostCheckBox))
            {
                TopMost = topMostCheckBox.Checked;
                settings.Set(SettingKeys.TopMost, ToBoolText(topMostCheckBox.Checked));
            }
            else if (ReferenceEquals(sender, closeToTrayCheckBox))
            {
                settings.Set(SettingKeys.CloseToTray, ToBoolText(closeToTrayCheckBox.Checked));
            }
            else if (ReferenceEquals(sender, soundEnabledCheckBox))
            {
                settings.Set(SettingKeys.SoundEnabled, ToBoolText(soundEnabledCheckBox.Checked));
            }
        }

        private static string ToBoolText(bool value)
        {
            return value ? "true" : "false";
        }

        private void SaveCdSettings()
        {
            if (loadingSettings) return;
            settings.Set(SettingKeys.CdHours, ((int)cdHours.Value).ToString(CultureInfo.InvariantCulture));
            settings.Set(SettingKeys.CdMinutes, ((int)cdMinutes.Value).ToString(CultureInfo.InvariantCulture));
            settings.Set(SettingKeys.CdSeconds, ((int)cdSeconds.Value).ToString(CultureInfo.InvariantCulture));
        }

        private void SavePomodoroSettings()
        {
            if (loadingSettings) return;
            settings.Set(SettingKeys.PomoWorkMinutes, ((int)pomoWork.Value).ToString(CultureInfo.InvariantCulture));
            settings.Set(SettingKeys.PomoRestMinutes, ((int)pomoRest.Value).ToString(CultureInfo.InvariantCulture));
            settings.Set(SettingKeys.PomoCycles, ((int)pomoCycles.Value).ToString(CultureInfo.InvariantCulture));
        }

        private void SaveAlarmSettings()
        {
            if (loadingSettings) return;
            settings.Set(SettingKeys.AlarmTime, alarmTime.Value.ToString("HH:mm", CultureInfo.InvariantCulture));
            settings.Set(SettingKeys.AlarmMessage, alarmMessage.Text ?? string.Empty);
            settings.Set(SettingKeys.AlarmDaily, ToBoolText(alarmDaily.Checked));
        }

        private int GetCountdownInputSeconds()
        {
            return ComputeCountdownSeconds((int)cdHours.Value, (int)cdMinutes.Value, (int)cdSeconds.Value);
        }

        private void CapturePomodoroConfig()
        {
            pomoWorkConfig = ClampInt((int)pomoWork.Value, 1, 180);
            pomoRestConfig = ClampInt((int)pomoRest.Value, 1, 60);
            pomoCyclesConfig = ClampInt((int)pomoCycles.Value, 1, 20);
        }

        // ===== 引擎事件（UI 线程同步触发） =====

        private void OnCdEngineStateChanged(object sender, TimerStateChangedEventArgs e)
        {
            if (!uiReady || IsDisposed || handlingCdStateChanged) return;
            handlingCdStateChanged = true;
            try
            {
                lastCdRemaining = cdEngine.GetRemaining();
                RenderCountdown(lastCdRemaining);
                UpdateWindowTitle();
            }
            finally
            {
                handlingCdStateChanged = false;
            }
        }

        private void OnCdEngineFinished(object sender, TimerFinishedEventArgs e)
        {
            if (IsDisposed) return;
            lastCdRemaining = TimeSpan.Zero;
            RenderCountdown(TimeSpan.Zero);
            UpdateWindowTitle();
            Notify("倒计时结束", "设定的时间已经到了。");
        }

        private void OnPomoEngineStateChanged(object sender, TimerStateChangedEventArgs e)
        {
            if (!uiReady || IsDisposed || handlingPomoStateChanged || advancingPomoPhase) return;
            handlingPomoStateChanged = true;
            try
            {
                lastPomoRemaining = pomoEngine.GetRemaining();
                RenderPomodoro(lastPomoRemaining);
                UpdateWindowTitle();
            }
            finally
            {
                handlingPomoStateChanged = false;
            }
        }

        private void OnPomoEngineFinished(object sender, TimerFinishedEventArgs e)
        {
            AdvancePomodoroPhase();
        }

        // ===== 模块状态动作 =====

        internal void RefreshAllModuleUi()
        {
            lastCdRemaining = cdEngine.GetRemaining();
            lastPomoRemaining = pomoEngine.GetRemaining();
            RenderStopwatch();
            RenderCountdown(lastCdRemaining);
            RenderPomodoro(lastPomoRemaining);
            RenderAlarm();
            UpdateWindowTitle();
        }

        internal void RefreshTimerStates()
        {
            if (IsDisposed) return;

            // 正计时只用 Stopwatch，四态由 IsRunning/Elapsed 映射。
            RenderStopwatch();

            // 倒计时与番茄钟统一调用 GetRemaining() 推进状态并读取实时剩余，不与 Remaining 属性混用。
            // 第一次调用用于触发到期状态迁移与 Finished 回调；第二次读取回调后（如番茄钟已自动进入下一阶段）的最新剩余。
            cdEngine.GetRemaining();
            lastCdRemaining = cdEngine.GetRemaining();
            RenderCountdown(lastCdRemaining);

            pomoEngine.GetRemaining();
            lastPomoRemaining = pomoEngine.GetRemaining();
            RenderPomodoro(lastPomoRemaining);

            TickAlarm();
            UpdateWindowTitle();
        }

        internal void ToggleStopwatch()
        {
            if (stopwatch.IsRunning) stopwatch.Stop();
            else stopwatch.Start();
            RenderStopwatch();
        }

        internal bool RecordLap()
        {
            TimerState state = GetStopwatchState(stopwatch.IsRunning, stopwatch.Elapsed);
            if (state != TimerState.Running) return false;
            TimeSpan total = stopwatch.Elapsed;
            TimeSpan lap = total - lastLapTotal;
            if (lap < TimeSpan.Zero) lap = TimeSpan.Zero;
            lastLapTotal = total;
            AddLapEntry(lap, total);
            return true;
        }

        internal void AddLapEntry(TimeSpan lap, TimeSpan total)
        {
            lapEntries.Add(new LapEntry(lap, total));
            RenderLaps();
        }

        internal void ResetStopwatch()
        {
            TimerState state = GetStopwatchState(stopwatch.IsRunning, stopwatch.Elapsed);
            if (NeedsResetConfirmation(state, stopwatch.Elapsed) &&
                !AskYesNoConfirm("当前正计时尚未结束，确定要重置并清空计圈吗？", "重置正计时"))
            {
                RenderStopwatch();
                return;
            }
            stopwatch.Reset();
            lastLapTotal = TimeSpan.Zero;
            lapEntries.Clear();
            RenderLaps();
            RenderStopwatch();
        }

        internal void ToggleCountdown()
        {
            TimerState state = cdEngine.State;
            if (state == TimerState.Running)
            {
                cdEngine.Pause();
            }
            else if (state == TimerState.Paused)
            {
                cdEngine.Start();
            }
            else
            {
                int seconds = GetCountdownInputSeconds();
                if (seconds <= 0)
                {
                    ShowWarningMessage("倒计时必须大于 0 秒。", "时间设置有误");
                    RenderCountdown(cdEngine.GetRemaining());
                    return;
                }
                TimeSpan duration = TimeSpan.FromSeconds(seconds);
                if (state == TimerState.Finished || cdEngine.Configured != duration)
                {
                    cdEngine.SetDuration(duration);
                }
                cdEngine.Start();
            }
            lastCdRemaining = cdEngine.GetRemaining();
            RenderCountdown(lastCdRemaining);
            UpdateWindowTitle();
        }

        internal void ResetCountdown()
        {
            TimeSpan remaining = cdEngine.GetRemaining();
            TimerState state = cdEngine.State;
            if (NeedsResetConfirmation(state, remaining) &&
                !AskYesNoConfirm("当前倒计时尚未结束，确定要重置吗？", "重置倒计时"))
            {
                // 选择「否」：原样继续，不改动状态与剩余时间。
                RenderCountdown(cdEngine.GetRemaining());
                return;
            }

            cdEngine.Reset();
            int seconds = GetCountdownInputSeconds();
            cdEngine.SetDuration(TimeSpan.FromSeconds(seconds));
            lastCdRemaining = cdEngine.GetRemaining();
            RenderCountdown(lastCdRemaining);
            UpdateWindowTitle();
        }

        internal void TogglePomodoro()
        {
            TimerState state = pomoEngine.State;
            if (state == TimerState.Running)
            {
                pomoEngine.Pause();
            }
            else if (state == TimerState.Paused)
            {
                pomoEngine.Start();
            }
            else
            {
                CapturePomodoroConfig();
                if (pomoPhase == "done" || state == TimerState.Finished)
                {
                    pomoPhase = "work";
                    pomoCompleted = 0;
                }
                TimeSpan duration = pomoPhase == "rest"
                    ? TimeSpan.FromMinutes(pomoRestConfig)
                    : TimeSpan.FromMinutes(pomoWorkConfig);
                pomoEngine.Reset();
                pomoEngine.SetDuration(duration);
                pomoEngine.Start();
            }
            lastPomoRemaining = pomoEngine.GetRemaining();
            RenderPomodoro(lastPomoRemaining);
            UpdateWindowTitle();
        }

        internal void ResetPomodoro()
        {
            pomoEngine.GetRemaining();
            TimeSpan remaining = pomoEngine.GetRemaining();
            TimerState state = pomoEngine.State;
            if (NeedsResetConfirmation(state, remaining) &&
                !AskYesNoConfirm("当前番茄钟尚未结束，确定要重置吗？", "重置番茄钟"))
            {
                RenderPomodoro(pomoEngine.GetRemaining());
                return;
            }

            CapturePomodoroConfig();
            pomoEngine.Reset();
            pomoPhase = "work";
            pomoCompleted = 0;
            pomoEngine.SetDuration(TimeSpan.FromMinutes(pomoWorkConfig));
            lastPomoRemaining = pomoEngine.GetRemaining();
            RenderPomodoro(lastPomoRemaining);
            UpdateWindowTitle();
        }

        internal void AdvancePomodoroPhase()
        {
            if (advancingPomoPhase || IsDisposed) return;
            advancingPomoPhase = true;
            try
            {
                if (pomoPhase == "work")
                {
                    pomoCompleted++;
                    if (pomoCompleted >= pomoCyclesConfig)
                    {
                        pomoPhase = "done";
                        // 停止推进（若从 Finished 事件进入，引擎已停止；直接调用时先 Reset 确保不继续走时）。
                        if (pomoEngine.State == TimerState.Running || pomoEngine.State == TimerState.Paused)
                        {
                            pomoEngine.Reset();
                        }
                        Notify("番茄钟完成", string.Format(CultureInfo.InvariantCulture, "已完成全部 {0} 轮，辛苦了！", pomoCyclesConfig));
                    }
                    else
                    {
                        pomoPhase = "rest";
                        pomoEngine.Reset();
                        pomoEngine.SetDuration(TimeSpan.FromMinutes(pomoRestConfig));
                        pomoEngine.Start();
                        Notify("专注结束", string.Format(CultureInfo.InvariantCulture, "第 {0} 轮完成，休息 {1} 分钟。", pomoCompleted, pomoRestConfig));
                    }
                }
                else if (pomoPhase == "rest")
                {
                    pomoPhase = "work";
                    pomoEngine.Reset();
                    pomoEngine.SetDuration(TimeSpan.FromMinutes(pomoWorkConfig));
                    pomoEngine.Start();
                    Notify("休息结束", "开始下一轮专注。");
                }
                lastPomoRemaining = pomoEngine.GetRemaining();
                RenderPomodoro(lastPomoRemaining);
                UpdateWindowTitle();
            }
            finally
            {
                advancingPomoPhase = false;
            }
        }

        internal void SetAlarm()
        {
            alarmTarget = ComputeNextAlarmTime(DateTime.Now, alarmTime.Value);
            alarmJustFired = false;
            SaveAlarmSettings();
            RenderAlarm();
            UpdateWindowTitle();
        }

        internal void CancelAlarm()
        {
            alarmTarget = null;
            alarmJustFired = false;
            RenderAlarm();
            UpdateWindowTitle();
        }

        private void TickAlarm()
        {
            if (!alarmTarget.HasValue)
            {
                RenderAlarm();
                return;
            }

            DateTime now = DateTime.Now;
            if (alarmTarget.Value - now > TimeSpan.Zero)
            {
                RenderAlarm();
                return;
            }

            string message = string.IsNullOrWhiteSpace(alarmMessage.Text) ? "时间到了！" : alarmMessage.Text.Trim();
            if (alarmDaily.Checked)
            {
                DateTime next = alarmTarget.Value;
                while (next <= now) next = next.AddDays(1);
                alarmTarget = next;
            }
            else
            {
                alarmTarget = null;
            }
            alarmJustFired = true;
            RenderAlarm();
            UpdateWindowTitle();
            Notify("定时提醒", message);
        }

        // ===== 快捷键、全屏、确认弹窗与关闭/托盘 =====

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (TryHandleShortcut(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        internal bool TryHandleShortcut(Keys keyData)
        {
            return TryHandleShortcut(keyData, ActiveControl);
        }

        internal bool TryHandleShortcut(Keys keyData, Control focusedControl)
        {
            Keys keyCode = keyData & Keys.KeyCode;

            if (keyCode == Keys.Escape)
            {
                if (guideForm != null && !guideForm.IsDisposed && guideForm.Visible)
                {
                    guideForm.TryHandleEsc();
                    return true;
                }
                if (isFullscreen)
                {
                    ExitFullscreen();
                    return true;
                }
                return false;
            }

            // 不拦截 Ctrl/Alt 组合键（如 Alt+Space 系统菜单），不抢输入框按键。
            if ((keyData & (Keys.Alt | Keys.Control)) != 0) return false;
            if (IsTextInputControl(focusedControl)) return false;

            switch (keyCode)
            {
                case Keys.Space:
                    switch (currentModuleIndex)
                    {
                        case 0: ToggleStopwatch(); break;
                        case 1: ToggleCountdown(); break;
                        case 2: TogglePomodoro(); break;
                        case 3: if (alarmSetButton.Enabled) SetAlarm(); break;
                    }
                    return true;
                case Keys.L:
                    if (currentModuleIndex == 0) return RecordLap();
                    return false;
                case Keys.R:
                    switch (currentModuleIndex)
                    {
                        case 0: ResetStopwatch(); break;
                        case 1: ResetCountdown(); break;
                        case 2: ResetPomodoro(); break;
                        case 3: if (alarmTarget.HasValue) CancelAlarm(); break;
                    }
                    return true;
                case Keys.F:
                    ToggleFullscreen();
                    return true;
                default:
                    return false;
            }
        }

        internal void ToggleFullscreen()
        {
            if (isFullscreen) ExitFullscreen();
            else EnterFullscreen();
        }

        internal void EnterFullscreen()
        {
            if (isFullscreen) return;
            savedBorderStyle = FormBorderStyle;
            savedWindowState = WindowState == FormWindowState.Minimized ? FormWindowState.Normal : WindowState;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            isFullscreen = true;
        }

        internal void ExitFullscreen()
        {
            if (!isFullscreen) return;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = savedBorderStyle;
            WindowState = savedWindowState;
            isFullscreen = false;
        }

        private bool AskYesNoConfirm(string message, string caption)
        {
            if (YesNoConfirmHook != null) return YesNoConfirmHook(message, caption) == DialogResult.Yes;
            // SPEC 2.2.3：YesNo 确认框，默认 No（Button2）。
            DialogResult result = MessageBox.Show(
                this, message, caption,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            return result == DialogResult.Yes;
        }

        private void ShowWarningMessage(string message, string caption)
        {
            if (WarningMessageHook != null)
            {
                WarningMessageHook(message, caption);
                return;
            }
            MessageBox.Show(this, message, caption, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private bool HasActiveTimerForClose()
        {
            if (cdEngine != null && (cdEngine.State == TimerState.Running ||
                (cdEngine.State == TimerState.Paused && cdEngine.GetRemaining() > TimeSpan.Zero)))
            {
                return true;
            }
            if (pomoEngine != null && pomoPhase != "done" && (pomoEngine.State == TimerState.Running ||
                (pomoEngine.State == TimerState.Paused && pomoEngine.GetRemaining() > TimeSpan.Zero)))
            {
                return true;
            }
            return alarmTarget.HasValue;
        }

        internal void RequestRealExit()
        {
            if (HasActiveTimerForClose() &&
                !AskYesNoConfirm("当前有计时或提醒正在进行，确定要退出程序吗？", "退出桌面计时器"))
            {
                return;
            }
            allowRealExit = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // TaskManagerClosing 同时覆盖外部 WM_CLOSE（如 CloseMainWindow() 自动化关窗），
            // 同样按「关主窗」规则处理；Windows 关机/会话结束（WindowsShutDown/SessionEnding）绝不拦截。
            bool isUserOrWmClose = e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.TaskManagerClosing;
            if (!allowRealExit && isUserOrWmClose)
            {
                if (closeToTrayCheckBox.Checked)
                {
                    // 关闭到托盘：最小化到托盘不退出，不弹确认骚扰，计时与提醒继续在后台运行。
                    e.Cancel = true;
                    HideToTray();
                    base.OnFormClosing(e);
                    return;
                }
                if (HasActiveTimerForClose() &&
                    !AskYesNoConfirm("当前有计时或提醒正在进行，确定要退出吗？", "退出桌面计时器"))
                {
                    e.Cancel = true;
                    base.OnFormClosing(e);
                    return;
                }
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            CleanupResources();
            base.OnFormClosed(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            try
            {
                if (IsHandleCreated) NotificationForm.StopFlashForHandle(Handle);
            }
            catch
            {
                // 停止闪烁失败不影响窗口激活。
            }
        }

        private void Notify(string title, string text)
        {
            bool sound = soundEnabledCheckBox == null || soundEnabledCheckBox.Checked;
            IntPtr mainHandle = IsHandleCreated ? Handle : IntPtr.Zero;
            NotificationForm.ShowNotice(title, text, sound, mainHandle);
        }
    }
}
