using System;

namespace DesktopTimer
{
    /// <summary>计时器四态（共享契约，仅主对话可改）。</summary>
    public enum TimerState
    {
        Idle = 0,      // 未开始
        Running = 1,   // 运行中
        Paused = 2,    // 已暂停
        Finished = 3   // 已结束
    }

    public sealed class TimerStateChangedEventArgs : EventArgs
    {
        private readonly TimerState _oldState;
        private readonly TimerState _newState;
        public TimerState OldState { get { return _oldState; } }
        public TimerState NewState { get { return _newState; } }
        public TimerStateChangedEventArgs(TimerState oldState, TimerState newState)
        {
            _oldState = oldState;
            _newState = newState;
        }
    }

    public sealed class TimerFinishedEventArgs : EventArgs
    {
        private readonly string _message;
        public string Message { get { return _message; } }
        public TimerFinishedEventArgs(string message) { _message = message; }
    }

    /// <summary>
    /// 倒计时引擎契约（前端倒计时/番茄钟每个阶段各持有一个实例）。
    /// 线程规则：引擎内部不创建 Timer；状态推进发生在 GetRemaining()/控制方法调用内，
    /// 因此 UI 在自己的 Timer.Tick 里调 GetRemaining() 即在同一线程，Finished 事件同步触发，无需 Invoke。
    /// </summary>
    public interface ITimerEngine
    {
        TimerState State { get; }
        TimeSpan Configured { get; }
        TimeSpan Remaining { get; }
        event EventHandler<TimerStateChangedEventArgs> StateChanged;
        event EventHandler<TimerFinishedEventArgs> Finished;

        /// <summary>Idle / Finished 状态设置时长；Running / Paused 状态忽略。设置后 State 变 Idle、Remaining=Configured。</summary>
        void SetDuration(TimeSpan duration);

        /// <summary>Idle / Finished 从 Configured 起计；Paused 从当前 Remaining 继续。时长小于等于 0 时不启动并返回 false。</summary>
        bool Start();

        void Pause();

        /// <summary>任意状态回到 Idle，Remaining 恢复 Configured。</summary>
        void Reset();

        /// <summary>获取实时剩余时间；若已到期，内部将状态推进为 Finished 并同步触发一次 Finished 事件。返回值永远 >= 0。</summary>
        TimeSpan GetRemaining();
    }

    /// <summary>设置持久化键名（共享契约，settings.ini）。</summary>
    public static class SettingKeys
    {
        public const string Theme = "ui.theme";                     // dark/light/red/cyan/blue/purple/green/slate，默认 dark
        public const string CdHours = "cd.hours";                   // 默认 "0"
        public const string CdMinutes = "cd.minutes";               // 默认 "5"
        public const string CdSeconds = "cd.seconds";               // 默认 "0"
        public const string PomoWorkMinutes = "pomo.workMinutes";   // 默认 "25"
        public const string PomoRestMinutes = "pomo.restMinutes";   // 默认 "5"
        public const string PomoCycles = "pomo.cycles";             // 默认 "4"
        public const string AlarmTime = "alarm.time";               // "HH:mm"，默认 "08:00"
        public const string AlarmMessage = "alarm.message";         // 默认 "时间到了！"
        public const string AlarmDaily = "alarm.daily";             // "true"/"false"
        public const string TopMost = "ui.topMost";                 // "true"/"false"
        public const string CloseToTray = "ui.closeToTray";         // "true"/"false"，默认 "false"
        public const string SoundEnabled = "ui.soundEnabled";       // "true"/"false"，默认 "true"
    }
}
