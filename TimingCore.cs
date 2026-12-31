using System;
using System.Runtime.InteropServices;

namespace DesktopTimer
{
    /// <summary>
    /// 倒计时/番茄钟计时内核（v1.1.0 单调时钟版，feat/timing-core）。
    /// 使用 kernel32 GetTickCount64() 单调毫秒时钟（含系统睡眠时长，不受手动改系统时间/网络对时影响）。
    /// 状态推进全部在 Start/Pause/Reset/SetDuration/GetRemaining 调用内同步完成，不创建 Timer、不启后台线程。
    /// </summary>
    public sealed class TimingCore : ITimerEngine
    {
        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        // 测试可注入的单调毫秒时钟源；默认 null 时完全走真实 GetTickCount64()。
        private static Func<long> _clockOverride;

        /// <summary>可注入单调时钟（单位：毫秒）。默认 null 使用真实 GetTickCount64()；自测结束后应恢复为 null。</summary>
        public static Func<long> ClockOverride
        {
            get { return _clockOverride; }
            set { _clockOverride = value; }
        }

        /// <summary>内部测试别名，与 ClockOverride 指向同一后备字段，避免双开关不一致。</summary>
        internal static Func<long> ClockForTests
        {
            get { return _clockOverride; }
            set { _clockOverride = value; }
        }

        private TimerState _state;
        private TimeSpan _configured;
        private TimeSpan _remaining;
        private long _endTick;
        private bool _finishFired;

        public TimerState State { get { return _state; } }
        public TimeSpan Configured { get { return _configured; } }
        public TimeSpan Remaining { get { return GetRemaining(); } }

        public event EventHandler<TimerStateChangedEventArgs> StateChanged;
        public event EventHandler<TimerFinishedEventArgs> Finished;

        public TimingCore()
        {
            _state = TimerState.Idle;
            _configured = TimeSpan.Zero;
            _remaining = TimeSpan.Zero;
            _endTick = 0L;
            _finishFired = false;
        }

        private static long NowTick()
        {
            Func<long> clock = _clockOverride;
            if (clock != null) return clock();
            return (long)GetTickCount64();
        }

        public void SetDuration(TimeSpan duration)
        {
            // Running / Paused 忽略；Idle / Finished 允许并回到 Idle（负时长视为 0）
            if (_state == TimerState.Running || _state == TimerState.Paused) return;
            if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
            _configured = duration;
            _remaining = duration;
            _finishFired = false;
            TransitionTo(TimerState.Idle);
        }

        public bool Start()
        {
            // Running 幂等返回 true，不重置进度
            if (_state == TimerState.Running) return true;

            if (_state == TimerState.Idle || _state == TimerState.Finished)
            {
                _remaining = _configured;
            }
            else if (_state == TimerState.Paused)
            {
                // CONTRACT 第3节：Paused 从暂停剩余继续；若剩余<=0 则从头 Configured 起计；仍<=0 返回 false。
                if (_remaining <= TimeSpan.Zero) _remaining = _configured;
            }

            if (_remaining <= TimeSpan.Zero)
            {
                return false;
            }

            long durationMs = (long)Math.Ceiling(_remaining.TotalMilliseconds);
            if (durationMs <= 0L) durationMs = 1L;
            _endTick = NowTick() + durationMs;
            _finishFired = false;
            TransitionTo(TimerState.Running);
            return true;
        }

        public void Pause()
        {
            if (_state != TimerState.Running) return;
            TimeSpan left = GetRemaining();
            if (_state != TimerState.Running) return; // 若已到期则 GetRemaining 已推进到 Finished 并通知一次
            _remaining = left < TimeSpan.Zero ? TimeSpan.Zero : left;
            TransitionTo(TimerState.Paused);
        }

        public void Reset()
        {
            _remaining = _configured;
            _finishFired = false;
            TransitionTo(TimerState.Idle);
        }

        public TimeSpan GetRemaining()
        {
            if (_state == TimerState.Running)
            {
                long nowTick = NowTick();
                long leftMs = _endTick - nowTick; // 均为 long，避免无符号下溢；<=0 视为到期
                if (leftMs <= 0L)
                {
                    _remaining = TimeSpan.Zero;
                    bool notifyFinish = !_finishFired;
                    _finishFired = true;
                    TransitionTo(TimerState.Finished);
                    if (notifyFinish)
                    {
                        EventHandler<TimerFinishedEventArgs> finishedHandler = Finished;
                        if (finishedHandler != null)
                        {
                            finishedHandler(this, new TimerFinishedEventArgs("设定的时间已经到了。"));
                        }
                    }
                    return TimeSpan.Zero;
                }
                _remaining = TimeSpan.FromMilliseconds(leftMs);
            }
            return _remaining < TimeSpan.Zero ? TimeSpan.Zero : _remaining;
        }

        private void TransitionTo(TimerState next)
        {
            if (_state == next) return;
            TimerState old = _state;
            _state = next;
            EventHandler<TimerStateChangedEventArgs> handler = StateChanged;
            if (handler != null) handler(this, new TimerStateChangedEventArgs(old, next));
        }
    }
}
