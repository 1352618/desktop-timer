using System;
using System.Threading;

namespace DesktopTimer
{
    /// <summary>
    /// 单实例助手（后端所有）。IDisposable 释放时关闭 Mutex。
    /// v1.0.1 参考实现：命名 Mutex 尝试获取；前端在 v1.2.0 接入 Program.Main 激活已有窗口。
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        public const string MutexName = "Local\\DesktopTimer.SingleInstance.1352618";
        public const string ActivationEventName = "Local\\DesktopTimer.Activate.1352618";

        private Mutex _mutex;
        private bool _disposed;

        public bool IsFirstInstance { get; private set; }

        public SingleInstance()
        {
            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            IsFirstInstance = createdNew;
        }

        /// <summary>通知已运行实例激活窗口（后端实现信号发送）。</summary>
        public static void SignalExistingInstance()
        {
            try
            {
                using (EventWaitHandle evt = EventWaitHandle.OpenExisting(ActivationEventName))
                {
                    evt.Set();
                }
            }
            catch
            {
                // 无已运行实例时不报错
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_mutex != null && IsFirstInstance) _mutex.ReleaseMutex();
            }
            catch { }
            if (_mutex != null) _mutex.Dispose();
        }
    }
}
