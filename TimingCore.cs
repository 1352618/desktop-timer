using System;

namespace DesktopTimer
{
    /// <summary>
    /// v1.0.1 参考实现（后端所有，feat/timing-core 分支将其替换为单调时钟加固版）。
    /// 状态推进全部在方法调用内同步完成，不自带后台 Timer。
    /// </summary>
    public sealed class TimingCore : ITimerEngine
    {
        private TimerState _state = TimerState.Idle;
        private TimeSpan _configured = TimeSpan.Zero;
        private TimeSpan _remaining = TimeSpan.Zero;
        private DateTime _endAt;
        private bool _finishFired;

        public TimerState State { get { return _state; } }
        public TimeSpan Configured { get { return _configured; } }
        public TimeSpan Remaining { get { return GetRemaining(); } }
        public event EventHandler<TimerStateChangedEventArgs> StateChanged;
        public event EventHandler<TimerFinishedEventArgs> Finished;

        public void SetDuration(TimeSpan duration)
        {
            if (_state == TimerState.Running || _state == TimerState.Paused) return;
            if (duration < TimeSpan.Zero) duration = TimeSpan.Zero;
            _configured = duration;
            _remaining = duration;
            _finishFired = false;
            TransitionTo(TimerState.Idle);
        }

        public bool Start()
        {
            if (_state == TimerState.Running) return true;
            if (_state == TimerState.Idle || _state == TimerState.Finished)
            {
                _remaining = _configured;
            }
            if (_remaining <= TimeSpan.Zero) return false;
            _endAt = DateTime.Now + _remaining;
            _finishFired = false;
            TransitionTo(TimerState.Running);
            return true;
        }

        public void Pause()
        {
            if (_state != TimerState.Running) return;
            _remaining = GetRemaining();
            if (_state != TimerState.Running) return;
            if (_remaining < TimeSpan.Zero) _remaining = TimeSpan.Zero;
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
                TimeSpan left = _endAt - DateTime.Now;
                if (left <= TimeSpan.Zero)
                {
                    _remaining = TimeSpan.Zero;
                    TransitionTo(TimerState.Finished);
                    if (!_finishFired)
                    {
                        _finishFired = true;
                        EventHandler<TimerFinishedEventArgs> handler = Finished;
                        if (handler != null) handler(this, new TimerFinishedEventArgs("设定的时间已经到了。"));
                    }
                }
                else
                {
                    _remaining = left;
                }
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
