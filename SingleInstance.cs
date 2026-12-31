using System;
using System.Threading;

namespace DesktopTimer
{
    /// <summary>
    /// 单实例助手（v1.1.0 加固版，feat/timing-core）。
    /// 仅负责命名 Mutex 持有/释放与向命名 EventWaitHandle 发送激活信号。
    /// ActivationEventName 事件的创建与监听由前端 Program.cs 负责，本类绝不创建同名事件抢占信号。
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        public const string MutexName = "Local\\DesktopTimer.SingleInstance.1352618";
        public const string ActivationEventName = "Local\\DesktopTimer.Activate.1352618";

        private Mutex _mutex;
        private bool _ownsMutex;
        private readonly int _ownerThreadId;
        private bool _disposed;

        public bool IsFirstInstance { get; private set; }

        public SingleInstance()
        {
            _ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            _mutex = null;
            _ownsMutex = false;
            _disposed = false;
            IsFirstInstance = false;

            try
            {
                bool createdNew;
                Mutex m = new Mutex(true, MutexName, out createdNew);
                _mutex = m;
                IsFirstInstance = createdNew;
                _ownsMutex = createdNew;
            }
            catch
            {
                // 极端权限/ACL 异常时保守视为非首实例并保证对象可安全 Dispose
                _mutex = null;
                _ownsMutex = false;
                IsFirstInstance = false;
            }
        }

        /// <summary>
        /// 通知已运行实例激活窗口：仅 OpenExisting 该命名事件并 Set()，事件不存在时静默忽略。
        /// </summary>
        public static void SignalExistingInstance()
        {
            EventWaitHandle evt = null;
            try
            {
                evt = EventWaitHandle.OpenExisting(ActivationEventName);
                if (evt != null) evt.Set();
            }
            catch
            {
                // 无已运行监听者（WaitHandleCannotBeOpenedException）或发送失败时静默忽略
            }
            finally
            {
                if (evt != null)
                {
                    try { evt.Dispose(); } catch { }
                }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                // Mutex 有线程亲和性：只在持有它的首实例线程上 ReleaseMutex；非首实例绝不 Release
                if (_mutex != null && IsFirstInstance && _ownsMutex &&
                    Thread.CurrentThread.ManagedThreadId == _ownerThreadId)
                {
                    try { _mutex.ReleaseMutex(); }
                    catch { }
                }
                _ownsMutex = false;
            }
            catch { }

            try
            {
                if (_mutex != null) _mutex.Dispose();
            }
            catch { }
            _mutex = null;
        }
    }
}
