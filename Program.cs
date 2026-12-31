using System;
using System.Threading;
using System.Windows.Forms;

namespace DesktopTimer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            using (SingleInstance singleInstance = new SingleInstance())
            {
                if (!singleInstance.IsFirstInstance)
                {
                    // 非第一实例：通知已有实例激活后退出，不另开窗口。
                    SingleInstance.SignalExistingInstance();
                    return;
                }

                // 第一实例自行监听命名 EventWaitHandle，与后端 SignalExistingInstance() 解耦。
                using (EventWaitHandle activation = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.ActivationEventName))
                using (ManualResetEvent stopEvent = new ManualResetEvent(false))
                using (MainForm form = new MainForm())
                {
                    // 在 UI 线程预建句柄，确保后台线程可随时 BeginInvoke 到 UI 线程。
                    IntPtr preCreatedHandle = form.Handle;
                    GC.KeepAlive(preCreatedHandle);

                    Thread listener = new Thread(delegate()
                    {
                        WaitHandle[] waitHandles = new WaitHandle[] { activation, stopEvent };
                        while (true)
                        {
                            int signaled;
                            try
                            {
                                signaled = WaitHandle.WaitAny(waitHandles);
                            }
                            catch
                            {
                                break;
                            }
                            if (signaled == 1) break;

                            try
                            {
                                if (stopEvent.WaitOne(0)) break;
                                if (!form.IsDisposed && form.IsHandleCreated)
                                {
                                    form.BeginInvoke(new MethodInvoker(delegate
                                    {
                                        if (!form.IsDisposed) form.RestoreMainWindow();
                                    }));
                                }
                            }
                            catch
                            {
                                // 主窗关闭或句柄销毁期间的迟到信号安全忽略。
                            }
                        }
                    });
                    listener.IsBackground = true;
                    listener.Name = "DesktopTimerActivationListener";
                    listener.Start();

                    try
                    {
                        Application.Run(form);
                    }
                    finally
                    {
                        try { stopEvent.Set(); } catch { }
                        try { listener.Join(1000); } catch { }
                    }
                }
            }
        }
    }
}
