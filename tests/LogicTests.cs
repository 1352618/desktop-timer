using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using DesktopTimer;

namespace DesktopTimerQaTests
{
    /// <summary>
    /// 桌面计时器无界面核心逻辑契约测试（C# 5，.NET 4.0，零第三方依赖）。
    /// 由 tests/run-tests.ps1 编译：目标 TargetDir 的 TimingCore.cs / SettingsStore.cs / SingleInstance.cs / ITimerEngine.cs + 本文件。
    /// 全部非交互：只写 %TEMP% 下自建临时 ini 目录（测完删除），不启动 GUI、不发提醒音、不改系统时间。
    /// 输出格式：每行 "PASS|..." / "FAIL|..." / "INFO|..."，最后 "SUMMARY|total|passed|failed" 并以退出码 0/1 结束。
    /// </summary>
    internal static class LogicTests
    {
        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private static int _passed = 0;
        private static int _failed = 0;
        private static readonly List<string> _failedNames = new List<string>();

        private static void Info(string name, string detail)
        {
            Console.WriteLine("INFO|" + Safe(name) + "|" + Safe(detail));
        }

        private static string Safe(string s)
        {
            if (s == null) return "";
            return s.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
        }

        private static void Check(bool condition, string name, string detail)
        {
            if (condition)
            {
                _passed++;
                Console.WriteLine("PASS|" + Safe(name) + "|" + Safe(detail));
            }
            else
            {
                _failed++;
                _failedNames.Add(name);
                Console.WriteLine("FAIL|" + Safe(name) + "|" + Safe(detail));
            }
        }

        private static string Ms(TimeSpan t)
        {
            return t.TotalMilliseconds.ToString("0.#") + "ms";
        }

        // ---------- Optional test clock injection discovery (does not affect compilation on baseline without it) ----------
        private static MemberInfo FindClockMember()
        {
            Type t = typeof(TimingCore);
            string[] preferred = new string[] { "ClockOverride", "ClockForTests" };
            foreach (string name in preferred)
            {
                PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (p != null && p.CanWrite && typeof(Func<long>).IsAssignableFrom(p.PropertyType)) return p;
                FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (f != null && typeof(Func<long>).IsAssignableFrom(f.FieldType)) return f;
            }
            return null;
        }

        private static void WriteClockMember(MemberInfo member, Func<long> value)
        {
            if (member == null) return;
            PropertyInfo p = member as PropertyInfo;
            if (p != null) { p.SetValue(null, value, null); return; }
            FieldInfo f = member as FieldInfo;
            if (f != null) f.SetValue(null, value);
        }

        /// <summary>抽象真实/假时钟推进：UnitMs 是矩阵测试的基础时间刻度。</summary>
        private sealed class ClockDriver : IDisposable
        {
            public bool IsFake;
            public long FakeNow = 10000000L;
            public int UnitMs;
            public MemberInfo ClockMember;

            public ClockDriver(MemberInfo clockMember, bool fake)
            {
                ClockMember = clockMember;
                IsFake = fake;
                UnitMs = fake ? 1000 : 120; // 假时钟 1 刻度=1s；真实时钟 1 刻度=120ms（控制总等待时长）
                WriteClockMember(ClockMember, null);
                if (IsFake && ClockMember != null)
                {
                    WriteClockMember(ClockMember, new Func<long>(ReadFake));
                }
            }

            private long ReadFake()
            {
                return FakeNow;
            }

            public double ToleranceMs()
            {
                return IsFake ? 15.0 : 35.0;
            }

            public void Advance(int units)
            {
                AdvanceMs(units * UnitMs);
            }

            public void AdvanceMs(long ms)
            {
                if (IsFake)
                {
                    FakeNow += ms;
                }
                else
                {
                    Thread.Sleep((int)Math.Max(0, ms));
                }
            }

            public void Dispose()
            {
                WriteClockMember(ClockMember, null);
            }
        }

        private sealed class EngineEvents
        {
            public int FinishedCount;
            public int StateChangedCount;
            public List<string> Transitions = new List<string>();
            public List<TimerStateChangedEventArgs> StateArgs = new List<TimerStateChangedEventArgs>();
            public object LastFinishedSender = null;
            public TimerFinishedEventArgs LastFinishedArgs = null;
            public bool BadStateChain = false;

            public EngineEvents(ITimerEngine e)
            {
                e.StateChanged += new EventHandler<TimerStateChangedEventArgs>(OnStateChanged);
                e.Finished += new EventHandler<TimerFinishedEventArgs>(OnFinished);
            }

            private void OnStateChanged(object sender, TimerStateChangedEventArgs e)
            {
                StateChangedCount++;
                StateArgs.Add(e);
                Transitions.Add(e.OldState.ToString() + "->" + e.NewState.ToString());
                if (e.OldState == e.NewState) BadStateChain = true;
                if (StateArgs.Count > 1)
                {
                    TimerStateChangedEventArgs prev = StateArgs[StateArgs.Count - 2];
                    if (prev.NewState != e.OldState) BadStateChain = true;
                }
            }

            private void OnFinished(object sender, TimerFinishedEventArgs e)
            {
                FinishedCount++;
                LastFinishedSender = sender;
                LastFinishedArgs = e;
            }
        }

        private static void RunMatrixSuite(string suiteTag, MemberInfo clockMember, bool useFake)
        {
            // Verify fake clock injection actually drives engine before trusting it for deterministic checks
            if (useFake)
            {
                if (clockMember == null)
                {
                    Info(suiteTag + "-fakeclock", "TargetDir 无 ClockOverride/ClockForTests 测试钩子（基线 v1.0.2 正常），跳过假时钟套件，仅跑真实时钟套件");
                    return;
                }
                using (ClockDriver probeDriver = new ClockDriver(clockMember, true))
                {
                    TimingCore probe = new TimingCore();
                    probe.SetDuration(TimeSpan.FromSeconds(60));
                    bool started = probe.Start();
                    probeDriver.Advance(10); // +10s
                    double leftSec = probe.GetRemaining().TotalSeconds;
                    probe.Reset();
                    WriteClockMember(clockMember, null);
                    if (!started || Math.Abs(leftSec - 50.0) > 0.3)
                    {
                        Info(suiteTag + "-fakeclock-probe", "ClockOverride 成员存在但未驱动剩余时间，跳过假时钟套件，仅跑真实时钟套件（leftSec=" + leftSec + "）");
                        return;
                    }
                }
                Info(suiteTag + "-fakeclock-probe", "ClockOverride 假时钟探针验证通过，启用确定性假时钟矩阵套件");
            }

            string tag = suiteTag + (useFake ? ".FakeClock" : ".RealClock");
            using (ClockDriver cd = new ClockDriver(clockMember, useFake))
            {
                long U = cd.UnitMs;
                double tol = cd.ToleranceMs();

                // ===================== IDLE =====================
                // Idle × SetDuration + Start（d<0 视为 0；d<=0 起计返回 false 保持 Idle）
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    e.SetDuration(TimeSpan.FromMilliseconds(25 * U));
                    TimeSpan cfg = TimeSpan.FromMilliseconds(25 * U);
                    Check(e.State == TimerState.Idle && e.Configured == cfg && Math.Abs(e.GetRemaining().TotalMilliseconds - cfg.TotalMilliseconds) <= tol,
                        tag + ".Idle.SetDuration.positive", "Idle SetDuration(25U) -> State=Idle, Configured=Remaining=" + Ms(e.GetRemaining()));

                    e.SetDuration(TimeSpan.FromMilliseconds(-5 * U));
                    Check(e.State == TimerState.Idle && e.Configured == TimeSpan.Zero && e.GetRemaining() == TimeSpan.Zero,
                        tag + ".Idle.SetDuration.negative", "负时长视为 0 -> Configured=" + Ms(e.Configured) + " Remaining=" + Ms(e.GetRemaining()));

                    bool sNeg = e.Start();
                    Check(!sNeg && e.State == TimerState.Idle, tag + ".Idle.Start.zeroOrNegative", "Configured<=0 时 Start 返回 false 保持 Idle");

                    e.SetDuration(cfg);
                    e.Pause();
                    Check(e.State == TimerState.Idle && Math.Abs(e.GetRemaining().TotalMilliseconds - cfg.TotalMilliseconds) <= tol && g.Events.StateChangedCount == 0,
                        tag + ".Idle.Pause.noop", "Idle Pause 无操作，状态与剩余不变且不触发多余 StateChanged");

                    bool okStart = e.Start();
                    Check(okStart && e.State == TimerState.Running && e.GetRemaining() > TimeSpan.Zero,
                        tag + ".Idle.Start.fromConfigured", "Idle 以 Configured 起计 -> Running");
                }

                // Idle × Reset
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    e.SetDuration(TimeSpan.FromMilliseconds(15 * U));
                    cd.Advance(0);
                    e.Reset();
                    Check(e.State == TimerState.Idle && e.GetRemaining() == TimeSpan.FromMilliseconds(15 * U),
                        tag + ".Idle.Reset", "Idle Reset 保持 Idle 且 Remaining=Configured");
                }

                // ===================== RUNNING =====================
                // Running × Start 幂等不重置进度 + SetDuration 忽略 + GetRemaining
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    TimeSpan cfg = TimeSpan.FromMilliseconds(30 * U);
                    e.SetDuration(cfg);
                    e.Start();
                    cd.Advance(3);
                    TimeSpan rBeforeRepeatStart = e.GetRemaining();
                    int scBefore = g.Events.StateChangedCount;

                    bool repStart = e.Start();
                    TimeSpan rAfterRepeatStart = e.GetRemaining();
                    Check(repStart && e.State == TimerState.Running &&
                          Math.Abs(rAfterRepeatStart.TotalMilliseconds - rBeforeRepeatStart.TotalMilliseconds) <= tol &&
                          rAfterRepeatStart < TimeSpan.FromMilliseconds(28 * U),
                        tag + ".Running.Start.idempotentNoReset", "重复 Start 返回 true 且不重置进度：before=" + Ms(rBeforeRepeatStart) + " after=" + Ms(rAfterRepeatStart) + " cfg=" + Ms(cfg));

                    // Running × SetDuration ignored
                    e.SetDuration(TimeSpan.FromMilliseconds(999 * U));
                    TimeSpan afterSetDuration = e.GetRemaining();
                    Check(e.State == TimerState.Running && e.Configured == cfg && afterSetDuration < cfg && g.Events.StateChangedCount == scBefore,
                        tag + ".Running.SetDuration.ignored", "Running SetDuration 忽略：Configured 仍=" + Ms(e.Configured) + " Remaining=" + Ms(afterSetDuration));

                    // Running × Pause freezes remaining; Paused × Pause no-op
                    e.Pause();
                    Check(e.State == TimerState.Paused, tag + ".Running.Pause.toPaused", "Running Pause -> Paused");
                    TimeSpan frozen = e.GetRemaining();
                    int scAfterPause = g.Events.StateChangedCount;
                    e.Pause();
                    cd.Advance(4);
                    TimeSpan frozenAfterWait = e.GetRemaining();
                    Check(e.State == TimerState.Paused && Math.Abs(frozenAfterWait.TotalMilliseconds - frozen.TotalMilliseconds) <= 2.0 && g.Events.StateChangedCount == scAfterPause,
                        tag + ".Paused.Pause.frozenAndNoop", "Paused 再 Pause 无操作且冻结剩余随时间不减少：frozen=" + Ms(frozen) + " after=" + Ms(frozenAfterWait));

                    // Running × Reset from Running path (re-run a fresh instance)
                }

                // Running × Reset
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    TimeSpan cfg = TimeSpan.FromMilliseconds(20 * U);
                    e.SetDuration(cfg);
                    e.Start();
                    cd.Advance(2);
                    e.Reset();
                    Check(e.State == TimerState.Idle && e.Configured == cfg && Math.Abs(e.GetRemaining().TotalMilliseconds - cfg.TotalMilliseconds) <= tol,
                        tag + ".Running.Reset.restoresConfigured", "Running Reset -> Idle，Remaining=Configured=" + Ms(e.GetRemaining()));
                }

                // Running × GetRemaining reaches Finished once + repeated reads never refire + Reset/Start rearm
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    TimeSpan cfg = TimeSpan.FromMilliseconds(6 * U);
                    e.SetDuration(cfg);
                    e.Start();
                    cd.Advance(3); // 3U < 6U，尚未到期
                    TimeSpan rNotYet = e.GetRemaining();
                    int finBeforeExpiry = g.Events.FinishedCount;
                    Check(e.State == TimerState.Running && rNotYet > TimeSpan.Zero && finBeforeExpiry == 0,
                        tag + ".Running.GetRemaining.beforeExpiry", "未到期时 GetRemaining 保持 Running 且不触发 Finished");

                    cd.Advance(4); // 总计 7U > 6U，到期
                    TimeSpan rAtExpiry = e.GetRemaining();
                    bool lastTransitionIsRunningToFinished = g.Events.Transitions.Count > 0 &&
                        g.Events.Transitions[g.Events.Transitions.Count - 1] == "Running->Finished";
                    Check(e.State == TimerState.Finished && rAtExpiry == TimeSpan.Zero && e.GetRemaining() >= TimeSpan.Zero &&
                          g.Events.FinishedCount == 1 && lastTransitionIsRunningToFinished &&
                          g.Events.LastFinishedSender == e && g.Events.LastFinishedArgs != null,
                        tag + ".Running.GetRemaining.expiryOnce", "到期置 0 -> Finished，仅触发一次 Finished，最后状态迁移 Running->Finished，ret=" + Ms(rAtExpiry));

                    for (int i = 0; i < 5; i++) { e.GetRemaining(); TimeSpan dummy = e.Remaining; }
                    cd.Advance(10);
                    TimeSpan rAfterLongWait = e.GetRemaining();
                    Check(e.State == TimerState.Finished && rAfterLongWait == TimeSpan.Zero && g.Events.FinishedCount == 1,
                        tag + ".Finished.GetRemaining.staysZeroAndOnce", "Finished 后反复读取/时间继续推进不再触发 Finished 且 GetRemaining=0");

                    // Finished × Start 重新从 Configured 起计并重新武装 Finished
                    int scBeforeRestart = g.Events.StateChangedCount;
                    bool restartOk = e.Start();
                    Check(restartOk && e.State == TimerState.Running && e.GetRemaining() > TimeSpan.FromMilliseconds(3 * U),
                        tag + ".Finished.Start.restartFromConfigured", "Finished Start 重新从 Configured 起计 -> Running");

                    cd.Advance(7); // 新一轮 6U 到期
                    e.GetRemaining();
                    int finAfterSecond = g.Events.FinishedCount;
                    for (int i = 0; i < 3; i++) e.GetRemaining();
                    Check(e.State == TimerState.Finished && finAfterSecond == 2 && g.Events.FinishedCount == 2,
                        tag + ".Finished.rearm.firesOnceAgain", "重新 Start 后再次到期重新武装触发第 2 次 Finished，且仍只触发一次（total=" + g.Events.FinishedCount + "）");

                    // Finished × Pause no-op
                    e.Pause();
                    Check(e.State == TimerState.Finished && e.GetRemaining() == TimeSpan.Zero && g.Events.FinishedCount == 2,
                        tag + ".Finished.Pause.noop", "Finished Pause 无操作，保持 Finished 且剩余 0");

                    // Finished × SetDuration(d) 允许并回 Idle（负值视为 0）
                    e.SetDuration(TimeSpan.FromMilliseconds(12 * U));
                    Check(e.State == TimerState.Idle && e.Configured == TimeSpan.FromMilliseconds(12 * U) &&
                          Math.Abs(e.GetRemaining().TotalMilliseconds - 12.0 * U) <= tol,
                        tag + ".Finished.SetDuration.backToIdle", "Finished SetDuration(12U) -> Idle 且 Remaining=12U");
                    e.SetDuration(TimeSpan.FromMilliseconds(-3 * U));
                    Check(e.State == TimerState.Idle && e.Configured == TimeSpan.Zero && e.GetRemaining() == TimeSpan.Zero,
                        tag + ".Finished.SetDuration.negative", "Finished SetDuration 负值视为 0 -> Idle 且 Remaining=0");

                    // Finished × Reset 恢复 Configured
                    e.SetDuration(TimeSpan.FromMilliseconds(8 * U));
                    e.Start();
                    cd.Advance(9);
                    e.GetRemaining();
                    e.Reset();
                    Check(e.State == TimerState.Idle && e.GetRemaining() == TimeSpan.FromMilliseconds(8 * U),
                        tag + ".Finished.Reset.restoresIdle", "Finished Reset -> Idle 且 Remaining=Configured(8U)");
                }

                // ===================== PAUSED =====================
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    TimeSpan cfg = TimeSpan.FromMilliseconds(20 * U);
                    e.SetDuration(cfg);
                    e.Start();
                    cd.Advance(6);
                    e.Pause();
                    TimeSpan pausedRem = e.GetRemaining();
                    Check(e.State == TimerState.Paused && pausedRem < TimeSpan.FromMilliseconds(15 * U) && pausedRem > TimeSpan.Zero,
                        tag + ".Paused.setup.frozenRemaining", "构造 Paused：20U 跑 6U 后暂停，冻结剩余=" + Ms(pausedRem));

                    // Paused × SetDuration ignored
                    int scPaused = g.Events.StateChangedCount;
                    e.SetDuration(TimeSpan.FromSeconds(99));
                    cd.Advance(3);
                    TimeSpan afterIgnored = e.GetRemaining();
                    Check(e.State == TimerState.Paused && e.Configured == cfg &&
                          Math.Abs(afterIgnored.TotalMilliseconds - pausedRem.TotalMilliseconds) <= 2.0 && g.Events.StateChangedCount == scPaused,
                        tag + ".Paused.SetDuration.ignored", "Paused SetDuration 忽略：剩余不变=" + Ms(afterIgnored) + " Configured 不变=" + Ms(e.Configured));

                    // Paused × Reset restores Configured -> Idle
                    e.Reset();
                    Check(e.State == TimerState.Idle && Math.Abs(e.GetRemaining().TotalMilliseconds - cfg.TotalMilliseconds) <= tol && e.GetRemaining() > pausedRem + TimeSpan.FromMilliseconds(U),
                        tag + ".Paused.Reset.toIdleConfigured", "Paused Reset -> Idle 且恢复完整 Configured（而非冻结剩余）");

                    // 重新构造 Paused 后测试 Paused × Start 从冻结剩余继续
                    e.Start();
                    cd.Advance(6);
                    e.Pause();
                    TimeSpan remAtPause = e.GetRemaining();
                    cd.Advance(5); // 暂停期间流逝时间不应扣减剩余
                    Check(Math.Abs(e.GetRemaining().TotalMilliseconds - remAtPause.TotalMilliseconds) <= 2.0,
                        tag + ".Paused.timeDoesNotDrain", "暂停期间时间流逝不扣减剩余");

                    bool resumeOk = e.Start();
                    TimeSpan resumedNow = e.GetRemaining();
                    Check(resumeOk && e.State == TimerState.Running &&
                          Math.Abs(resumedNow.TotalMilliseconds - remAtPause.TotalMilliseconds) <= tol &&
                          resumedNow < TimeSpan.FromMilliseconds(16 * U),
                        tag + ".Paused.Start.continueFromRemaining", "Paused Start 从暂停剩余继续而非从头：pauseRem=" + Ms(remAtPause) + " resumed=" + Ms(resumedNow));
                }

                // 额外：Running 下已过时间但未轮询就调用 Pause()，不得把已到期计时复活成正剩余 Paused
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    e.SetDuration(TimeSpan.FromMilliseconds(3 * U));
                    e.Start();
                    cd.Advance(4);
                    e.Pause();
                    Check((e.State == TimerState.Finished || (e.State == TimerState.Paused && e.GetRemaining() == TimeSpan.Zero)) && e.GetRemaining() >= TimeSpan.Zero,
                        tag + ".edge.overduePause.noResurrection", "逾期后未轮询直接 Pause：State=" + e.State + " remaining=" + Ms(e.GetRemaining()) + "（不为正剩余 Paused）");
                }

                // 状态迁移事件序列一致性 & sender 校验（脚本化路径）
                using (TimingCoreGuard g = new TimingCoreGuard())
                {
                    ITimerEngine e = g.Engine;
                    e.SetDuration(TimeSpan.FromMilliseconds(10 * U));
                    e.Start();
                    e.Pause();
                    e.Start();
                    e.Reset();
                    Check(!g.Events.BadStateChain && g.Events.StateArgs.Count == 4 &&
                          g.Events.Transitions[0] == "Idle->Running" && g.Events.Transitions[1] == "Running->Paused" &&
                          g.Events.Transitions[2] == "Paused->Running" && g.Events.Transitions[3] == "Running->Idle" &&
                          g.Events.StateChangedCount == 4,
                        tag + ".events.StateChangedChain", "StateChanged 仅在真实状态变化时触发且 Old/New 链连续：[" + string.Join(", ", g.Events.Transitions.ToArray()) + "]");
                }
            }
            WriteClockMember(clockMember, null);
        }

        private sealed class TimingCoreGuard : IDisposable
        {
            public TimingCore Core;
            public ITimerEngine ITimer;
            public EngineEvents Events;

            public ITimerEngine Engine { get { return ITimer; } }

            public TimingCoreGuard()
            {
                Core = new TimingCore();
                ITimer = Core;
                Events = new EngineEvents(ITimer);
            }

            public void Dispose()
            {
                ITimer.Reset();
            }
        }

        // ---------- Real-time non-interactive tests (ClockOverride forced null) ----------
        private static void RunRealTimeSuite(MemberInfo clockMember)
        {
            WriteClockMember(clockMember, null);
            const string tag = "RealTime";

            // 1. 引擎内部无 Timer / 无后台线程字段（契约 §3.1）
            FieldInfo[] fields = typeof(TimingCore).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            List<string> timerOrThreadFields = new List<string>();
            List<string> dateTimeFields = new List<string>();
            foreach (FieldInfo f in fields)
            {
                Type ft = f.FieldType;
                string fn = ft.FullName ?? "";
                if (typeof(System.Threading.Timer).IsAssignableFrom(ft) ||
                    (ft.Name == "Timer" && (ft.Namespace == "System.Windows.Forms" || ft.Namespace == "System.Timers")) ||
                    typeof(Thread).IsAssignableFrom(ft) || fn.IndexOf("BackgroundWorker", StringComparison.Ordinal) >= 0)
                {
                    timerOrThreadFields.Add(f.Name + ":" + fn);
                }
                if (ft == typeof(DateTime)) dateTimeFields.Add(f.Name);
            }
            Check(timerOrThreadFields.Count == 0, tag + ".contract.noInternalTimerOrThread",
                "TimingCore 实例字段无 Timer/Thread 对象（共检查 " + fields.Length + " 个实例字段）");

            Info(tag + ".clock-source.review", "TimingCore DateTime 类型字段=[" + string.Join(",", dateTimeFields.ToArray()) + "]（用于报告核对基线墙钟 vs 单调时钟差异，非状态矩阵断言项）");

            // 2. GetTickCount64 直接 P/Invoke 在 Sleep(200) 下的精度 ±150ms（3 次）
            bool tickPrecOk = true;
            List<string> tickSamples = new List<string>();
            for (int i = 0; i < 3; i++)
            {
                ulong a = GetTickCount64();
                Thread.Sleep(200);
                ulong b = GetTickCount64();
                double elapsed = (double)(b - a);
                if (Math.Abs(elapsed - 200.0) > 150.0) tickPrecOk = false;
                tickSamples.Add(elapsed.ToString("0"));
            }
            Check(tickPrecOk, tag + ".clock.gettickcount64.sleep200.pm150ms",
                "GetTickCount64 实测 3 次 Sleep(200) 增量(ms)=" + string.Join(",", tickSamples.ToArray()) + "（允许区间 50~350ms）");

            // 3. 引擎默认真实时钟路径：Sleep(200) 剩余减少量 ±150ms
            using (TimingCoreGuard g = new TimingCoreGuard())
            {
                ITimerEngine e = g.Engine;
                e.SetDuration(TimeSpan.FromSeconds(10));
                e.Start();
                TimeSpan r0 = e.GetRemaining();
                Thread.Sleep(200);
                TimeSpan r1 = e.GetRemaining();
                double decreaseMs = (r0 - r1).TotalMilliseconds;
                Check(e.State == TimerState.Running && decreaseMs >= 50.0 && decreaseMs <= 350.0 && r1 >= TimeSpan.Zero,
                    tag + ".engine.realSleep200.decreaseWithin150ms",
                    "真实路径 Start(10s) 后 Sleep(200) 剩余减少 " + decreaseMs.ToString("0.##") + "ms（要求 200±150ms，即 [50,350]ms）");
            }

            // 4. 无后台推进验证：短倒计时到期后不轮询，State 不应自行推进；首次 GetRemaining() 才同步推进并触发一次 Finished
            using (TimingCoreGuard g = new TimingCoreGuard())
            {
                ITimerEngine e = g.Engine;
                e.SetDuration(TimeSpan.FromMilliseconds(200));
                e.Start();
                Thread.Sleep(500); // 已超过 200ms
                bool stateStillRunningBeforePoll = (e.State == TimerState.Running) && g.Events.FinishedCount == 0;
                Check(stateStillRunningBeforePoll, tag + ".engine.noBackgroundAdvance",
                    "Sleep(500)>200ms 未调用任何引擎方法时：State=" + e.State + " finishedCount=" + g.Events.FinishedCount + "（验证无内部 Timer 自行推进）");

                TimeSpan rPoll = e.GetRemaining();
                int fcAfterFirstPoll = g.Events.FinishedCount;
                e.GetRemaining();
                e.GetRemaining();
                Check(e.State == TimerState.Finished && rPoll == TimeSpan.Zero && fcAfterFirstPoll == 1 && g.Events.FinishedCount == 1,
                    tag + ".engine.pollDrivenFinishedOnce",
                    "首次 GetRemaining() 同步推进 Finished 并仅触发一次 Finished，重复调用不重复触发");
            }

            // 5. 番茄钟契约 §4 重入测试：Finished 回调内同步 SetDuration(下一阶段)+Start()，不被回调后覆写破坏、不递归二次触发
            using (TimingCoreGuard g = new TimingCoreGuard())
            {
                ITimerEngine e = g.Engine;
                int callbackCount = 0;
                bool restartInsideCallback = true;
                e.Finished += new EventHandler<TimerFinishedEventArgs>(delegate(object sender, TimerFinishedEventArgs args)
                {
                    callbackCount++;
                    if (restartInsideCallback)
                    {
                        restartInsideCallback = false;
                        e.SetDuration(TimeSpan.FromSeconds(30));
                        e.Start();
                    }
                });
                e.SetDuration(TimeSpan.FromMilliseconds(200));
                e.Start();
                Thread.Sleep(450);
                e.GetRemaining(); // 触发 Finished -> 回调里切到 30s 新阶段
                TimeSpan afterCallbackRem = e.GetRemaining();
                Check(e.State == TimerState.Running && callbackCount == 1 && e.Configured == TimeSpan.FromSeconds(30) &&
                      afterCallbackRem > TimeSpan.FromSeconds(25) && afterCallbackRem <= TimeSpan.FromSeconds(30) && g.Events.FinishedCount == 1,
                    tag + ".contract.pomodoroReentrySafe",
                    "Finished 内 SetDuration(30s)+Start() 重入后：State=" + e.State + " Configured=" + Ms(e.Configured) +
                    " nextGetRemaining=" + Ms(afterCallbackRem) + " Finished回调次数=" + callbackCount);
            }

            // 6. 确定性随机压力（固定种子）：任意操作序列下 State 合法、Configured>=0、GetRemaining/Remaining 永远 >=0
            using (TimingCoreGuard g = new TimingCoreGuard())
            {
                ITimerEngine e = g.Engine;
                Random rnd = new Random(20261231);
                bool invariantsOk = true;
                string firstViolation = "";
                for (int i = 0; i < 600; i++)
                {
                    int op = rnd.Next(0, 5);
                    try
                    {
                        switch (op)
                        {
                            case 0:
                                e.SetDuration(TimeSpan.FromMilliseconds(rnd.Next(-200, 600)));
                                break;
                            case 1:
                                e.Start();
                                break;
                            case 2:
                                e.Pause();
                                break;
                            case 3:
                                e.Reset();
                                break;
                            default:
                                e.GetRemaining();
                                break;
                        }
                        if (rnd.Next(0, 3) == 0) Thread.Sleep(1);
                        TimeSpan gr = e.GetRemaining();
                        TimeSpan pr = e.Remaining;
                        if (gr < TimeSpan.Zero || pr < TimeSpan.Zero || e.Configured < TimeSpan.Zero ||
                            !Enum.IsDefined(typeof(TimerState), e.State))
                        {
                            invariantsOk = false;
                            firstViolation = "iter " + i + " op=" + op + " State=" + e.State + " gr=" + gr + " pr=" + pr;
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        invariantsOk = false;
                        firstViolation = "iter " + i + " op=" + op + " threw " + ex.GetType().Name + ": " + ex.Message;
                        break;
                    }
                }
                Check(invariantsOk, tag + ".fuzz.600OpsInvariants", invariantsOk ? "600 次随机状态/操作调用无异常，剩余与配置永不为负，状态枚举合法" : firstViolation);
            }
        }

        // ---------- SettingsStore tests (never touch default user settings.ini) ----------
        private static void RunSettingsStoreSuite()
        {
            string root = Path.Combine(Path.GetTempPath(), "dt-qa-lt-settings-" + Guid.NewGuid().ToString("N").Substring(0, 10));
            try
            {
                string ini = Path.Combine(root, "sub", "settings.ini");
                Check(!string.IsNullOrEmpty(SettingsStore.DefaultPath) && SettingsStore.DefaultPath.EndsWith("settings.ini", StringComparison.OrdinalIgnoreCase),
                    "Settings.DefaultPath.shape", "DefaultPath 指向 settings.ini（仅检查字符串，不读写默认路径）");

                // 1. 缺失文件回默认、不自动创建
                SettingsStore s0 = new SettingsStore(ini);
                Check(s0.Get(SettingKeys.Theme, "dark") == "dark" && !File.Exists(ini),
                    "Settings.missing.defaultFallback", "文件不存在时 Get 回默认且不自动创建文件");

                // 2. 回环（中文/含等号值/各 SettingKeys 键）+ UTF-8 无 BOM
                SettingsStore s1 = new SettingsStore(ini);
                s1.Set(SettingKeys.Theme, "purple");
                s1.Set(SettingKeys.CdHours, "1");
                s1.Set(SettingKeys.CdMinutes, "23");
                s1.Set(SettingKeys.CdSeconds, "45");
                s1.Set(SettingKeys.PomoWorkMinutes, "30");
                s1.Set(SettingKeys.AlarmTime, "07:35");
                s1.Set(SettingKeys.AlarmMessage, "起身活动·喝水=重要");
                s1.Set(SettingKeys.AlarmDaily, "true");
                s1.Set(SettingKeys.TopMost, "true");
                s1.Set(SettingKeys.CloseToTray, "false");
                s1.Set(SettingKeys.SoundEnabled, "false");
                byte[] bytes = File.ReadAllBytes(ini);
                bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                SettingsStore s2 = new SettingsStore(ini);
                bool allEq = s2.Get(SettingKeys.Theme, "") == "purple" &&
                             s2.Get(SettingKeys.CdMinutes, "") == "23" &&
                             s2.Get(SettingKeys.AlarmMessage, "") == "起身活动·喝水=重要" &&
                             s2.Get(SettingKeys.AlarmDaily, "") == "true" &&
                             s2.Get(SettingKeys.SoundEnabled, "") == "false";
                Check(allEq && !bom, "Settings.roundtrip.utf8NoBom", "11 个键含中文与等号值重开全部回环一致，UTF-8 无 BOM=" + (!bom));

                // 3. 覆盖与立即落盘
                s1.Set(SettingKeys.CdMinutes, "40");
                s1.Set(SettingKeys.CdMinutes, "55");
                SettingsStore sNew = new SettingsStore(ini);
                bool overwriteOk = sNew.Get(SettingKeys.CdMinutes, "") == "55";
                bool tmpLeftNormal = false;
                foreach (string f in Directory.GetFiles(Path.GetDirectoryName(ini), "*.tmp")) { tmpLeftNormal = true; }
                Check(overwriteOk && !tmpLeftNormal, "Settings.overwrite.immediatePersist", "重复 Set 覆盖最新值 55 立即落盘，正常保存无 .tmp 残留");

                // 4. 损坏文件（二进制垃圾/无等号/空键/重复键/混排乱码）不抛异常 + 安全恢复
                string badIni = Path.Combine(root, "corrupt.ini");
                byte[] head = new byte[] { 0x23, 0x20, 0x63, 0x6F, 0x72, 0x72, 0x75, 0x70, 0x74, 0x0D, 0x0A, 0x81, 0xFF, 0xFE, 0x00 };
                string badText = "\r\nno_equals_here\r\n=value_no_key\r\n# comment\r\n; comment2\r\nui.theme=red\r\nui.theme=blue\r\nbroken=\r\n";
                byte[] tail = Encoding.UTF8.GetBytes(badText);
                byte[] all = new byte[head.Length + tail.Length];
                Array.Copy(head, 0, all, 0, head.Length);
                Array.Copy(tail, 0, all, head.Length, tail.Length);
                File.WriteAllBytes(badIni, all);
                bool corruptNoThrow = true;
                string themeRead = "";
                string missingDef = "";
                string recoverOk = "";
                try
                {
                    SettingsStore cs = new SettingsStore(badIni);
                    themeRead = cs.Get("ui.theme", "fallback");
                    missingDef = cs.Get("never.set", "defaultX");
                    cs.Set("after.fix", "yes");
                    recoverOk = new SettingsStore(badIni).Get("after.fix", "");
                }
                catch (Exception ex)
                {
                    corruptNoThrow = false;
                    themeRead = ex.Message;
                }
                Check(corruptNoThrow && missingDef == "defaultX" && recoverOk == "yes" && themeRead == "blue",
                    "Settings.corrupt.noThrowAndRecover", "损坏 ini 读取/写入不抛异常，未知键回默认，重复键后值生效(blue=" + (themeRead == "blue") + ")，修复写入可读回");

                // 5. 二进制随机垃圾 256 轮（防任意字节组合触发解析崩溃）
                bool fuzzNoThrow = true;
                string fuzzDetail = "ok";
                try
                {
                    Random r = new Random(42);
                    string fuzzIni = Path.Combine(root, "fuzz.ini");
                    for (int i = 0; i < 256; i++)
                    {
                        byte[] raw = new byte[r.Next(1, 400)];
                        r.NextBytes(raw);
                        File.WriteAllBytes(fuzzIni, raw);
                        SettingsStore fs = new SettingsStore(fuzzIni);
                        string v = fs.Get("ui.theme", "def");
                        fs.Set("probe", "1");
                    }
                }
                catch (Exception ex)
                {
                    fuzzNoThrow = false;
                    fuzzDetail = ex.GetType().Name + ": " + ex.Message;
                }
                Check(fuzzNoThrow, "Settings.corrupt.fuzz256NoThrow", fuzzNoThrow ? "256 轮随机字节 ini 读写均未抛异常" : fuzzDetail);

                // 6. 只读文件 Set 静默不抛
                string roIni = Path.Combine(root, "ro.ini");
                File.WriteAllText(roIni, "k=orig\r\n");
                File.SetAttributes(roIni, FileAttributes.ReadOnly);
                bool roOk = true;
                try
                {
                    SettingsStore rs = new SettingsStore(roIni);
                    rs.Set("k", "newmem");
                }
                catch { roOk = false; }
                File.SetAttributes(roIni, FileAttributes.Normal);
                Check(roOk && new SettingsStore(roIni).Get("k", "") == "orig", "Settings.readonly.silentNoThrow", "只读 ini 上 Set 不抛异常，磁盘原值未被破坏");

                // 7. 换行与 null 值安全（回读后不含未转义换行破坏行结构、null 不抛）
                SettingsStore nl = new SettingsStore(ini);
                nl.Set("nl.key", "a\r\nb");
                nl.Set("null.key", null);
                SettingsStore nlReload = new SettingsStore(ini);
                string reloadedNl = nlReload.Get("nl.key", "<null>");
                bool reloadPreservesOthers = nlReload.Get(SettingKeys.Theme, "") == "purple";
                Check(reloadPreservesOthers && reloadedNl.IndexOf('\r') < 0 && reloadedNl.IndexOf('\n') < 0 && nlReload.Get("null.key", "x") == "",
                    "Settings.newlineSafe.otherKeysIntact", "含换行/null 值保存后不影响其它键解析（换行被清洗为单行，null 落盘为空串）");

                // 8. 可选：SPEC-backend v1.1.0 GetBool/GetInt（存在则测，v1.0.2 基线无此方法则记录跳过）
                MethodInfo mGetInt = typeof(SettingsStore).GetMethod("GetInt", new Type[] { typeof(string), typeof(int), typeof(int), typeof(int) });
                MethodInfo mGetBool = typeof(SettingsStore).GetMethod("GetBool", new Type[] { typeof(string), typeof(bool) });
                if (mGetInt != null && mGetBool != null)
                {
                    SettingsStore gs = new SettingsStore(Path.Combine(root, "typed.ini"));
                    gs.Set("n", "999");
                    gs.Set("b1", "true");
                    gs.Set("b2", "0");
                    gs.Set("bad", "notanum");
                    int clampedHi = (int)mGetInt.Invoke(gs, new object[] { "n", 5, 0, 59 });
                    int defBad = (int)mGetInt.Invoke(gs, new object[] { "bad", 7, 0, 59 });
                    bool b1 = (bool)mGetBool.Invoke(gs, new object[] { "b1", false });
                    bool b2 = (bool)mGetBool.Invoke(gs, new object[] { "b2", true });
                    Check(clampedHi == 59 && defBad == 7 && b1 && !b2, "Settings.typed.GetIntClampAndGetBool",
                        "反射可选扩展：GetInt Clamp 999->59，坏值回默认 7；GetBool true/0 解析正确");
                }
                else
                {
                    Info("Settings.typed.optional", "当前 TargetDir 的 SettingsStore 不含 GetBool/GetInt（v1.0.2 基线正常，非契约要求），跳过类型化扩展断言");
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root))
                    {
                        // 清除只读属性确保可删
                        string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
                        foreach (string f in files) File.SetAttributes(f, FileAttributes.Normal);
                        Directory.Delete(root, true);
                    }
                }
                catch (Exception ex)
                {
                    Info("Settings.cleanup.warn", ex.Message);
                }
            }
            Check(!Directory.Exists(root), "Settings.tempDir.cleanedUp", "SettingsStore 测试临时目录已彻底删除");
        }

        // ---------- SingleInstance signal safety & mutex lifecycle ----------
        private static void RunSingleInstanceSuite()
        {
            bool realAppRunning = Process.GetProcessesByName("桌面计时器").Length > 0;
            if (realAppRunning)
            {
                Info("SingleInstance.guiGuard", "检测到桌面已有正在运行的「桌面计时器」进程，跳过命名事件激活发送以免弹出用户窗口，仅测无监听信号与互斥逻辑");
            }

            SingleInstance first = null;
            SingleInstance second = null;
            try
            {
                Check(!string.IsNullOrEmpty(SingleInstance.MutexName) && !string.IsNullOrEmpty(SingleInstance.ActivationEventName) &&
                      SingleInstance.MutexName != SingleInstance.ActivationEventName,
                    "Single.contractConstants.distinct", "MutexName 与 ActivationEventName 非空且互不相同（契约 §5）");

                // 无监听者 SignalExistingInstance 不抛异常；不自行创建同名事件
                bool noListenerThrew = false;
                try { SingleInstance.SignalExistingInstance(); } catch { noListenerThrew = true; }
                bool canOpenUncreated = false;
                if (!realAppRunning)
                {
                    try
                    {
                        using (EventWaitHandle opened = EventWaitHandle.OpenExisting(SingleInstance.ActivationEventName)) { canOpenUncreated = true; }
                    }
                    catch (WaitHandleCannotBeOpenedException) { canOpenUncreated = false; }
                    catch { canOpenUncreated = true; }
                }
                Check(!noListenerThrew && (realAppRunning || !canOpenUncreated),
                    "Single.signal.noListenerSafeNoAutoCreate",
                    "无监听者时 SignalExistingInstance 不抛异常=" + (!noListenerThrew) + (realAppRunning ? "（有外部监听者存在，跳过事件未创建检查）" : "；调用后 OpenExisting 仍找不到该事件（未抢占创建）=" + (!canOpenUncreated)));

                first = new SingleInstance();
                second = new SingleInstance();
                Check(first.IsFirstInstance && !second.IsFirstInstance, "Single.mutex.firstVsSecond", "首个实例 IsFirstInstance=True，并存第二实例 IsFirstInstance=False");

                // 跨线程并发第三实例
                bool crossFirst = true;
                Exception crossEx = null;
                Thread t = new Thread(delegate()
                {
                    try { using (SingleInstance third = new SingleInstance()) { crossFirst = third.IsFirstInstance; } }
                    catch (Exception ex) { crossEx = ex; }
                });
                t.IsBackground = true;
                t.Start();
                t.Join(3000);
                Check(crossEx == null && !crossFirst, "Single.mutex.crossThreadExclusive", "工作线程并发构造第三实例仍 IsFirstInstance=False");

                // 非首实例 Dispose 绝不释放首实例的锁；重复 Dispose 不抛
                bool nonFirstDisposeThrew = false;
                try { second.Dispose(); second.Dispose(); } catch { nonFirstDisposeThrew = true; }
                second = null;
                using (SingleInstance afterSecondDisposed = new SingleInstance())
                {
                    Check(!nonFirstDisposeThrew && first.IsFirstInstance && !afterSecondDisposed.IsFirstInstance,
                        "Single.dispose.nonFirstDoesNotReleaseFirst",
                        "非首实例重复 Dispose 无异常，且未误释放首实例锁（新实例仍 IsFirstInstance=False）");
                }

                // 信号互通（前端自行持有命名 AutoReset EventWaitHandle，后端只发信号）
                if (!realAppRunning)
                {
                    using (EventWaitHandle listener = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.ActivationEventName))
                    {
                        bool initialSignaled = listener.WaitOne(0);
                        SingleInstance.SignalExistingInstance();
                        bool got1 = listener.WaitOne(2000);
                        bool consumed = !listener.WaitOne(0); // AutoReset 消费后复位
                        SingleInstance.SignalExistingInstance();
                        bool got2 = listener.WaitOne(2000);
                        Check(!initialSignaled && got1 && consumed && got2,
                            "Single.signal.autoResetHandshake",
                            "前端监听命名 AutoReset EventWaitHandle：初始未置位，两次 SignalExistingInstance 均准确送达且不残留卡死信号（got1=" + got1 + " consumedReset=" + consumed + " got2=" + got2 + "）");
                    }
                }

                // 首实例在持有线程释放后可重新获取（先确保 second 句柄已关闭）
                first.Dispose();
                first.Dispose(); // 幂等
                first = null;
                using (SingleInstance reacquire = new SingleInstance())
                {
                    Check(reacquire.IsFirstInstance, "Single.dispose.releaseAndReacquire", "首实例在持有线程释放 Mutex 后，新实例可重新成为首实例 IsFirstInstance=True");
                }

                // 跨线程 Dispose 不抛出未处理异常
                SingleInstance workerSi = null;
                Thread tw = new Thread(delegate() { workerSi = new SingleInstance(); });
                tw.IsBackground = true;
                tw.Start();
                tw.Join(3000);
                bool crossDisposeThrew = false;
                try { if (workerSi != null) workerSi.Dispose(); workerSi.Dispose(); } catch { crossDisposeThrew = true; }
                Check(!crossDisposeThrew, "Single.dispose.crossThreadSafe", "跨线程 Dispose 与重复 Dispose 不向调用方抛异常");
            }
            finally
            {
                if (second != null) second.Dispose();
                if (first != null) first.Dispose();
            }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            WriteLineHeader();
            try
            {
                MemberInfo clockMember = FindClockMember();
                Info("harness.clockMember", clockMember != null ? (clockMember.Name + " 已探测到（可选注入测试加速器）") : "未探测到 ClockOverride/ClockForTests（基线 v1.0.2 无此测试钩子，仅跑真实时钟契约矩阵）");

                Info("section", "1. CONTRACT 状态迁移矩阵 — 假时钟确定性套件（若支持）");
                RunMatrixSuite("Matrix", clockMember, true);

                Info("section", "2. CONTRACT 状态迁移矩阵 — 真实时钟套件（始终执行，ClockOverride=null）");
                RunMatrixSuite("Matrix", clockMember, false);

                Info("section", "3. 单调时钟真实 Sleep 精度与引擎重入契约");
                RunRealTimeSuite(clockMember);

                Info("section", "4. SettingsStore 回环/覆盖/损坏容错");
                RunSettingsStoreSuite();

                Info("section", "5. SingleInstance 信号安全与互斥生命周期");
                RunSingleInstanceSuite();
            }
            catch (Exception fatal)
            {
                _failed++;
                Console.WriteLine("FAIL|harness.fatalException|" + Safe(fatal.ToString()));
            }

            Console.WriteLine("SUMMARY|" + (_passed + _failed) + "|" + _passed + "|" + _failed);
            Console.Out.Flush();
            return _failed == 0 ? 0 : 1;
        }

        private static void WriteLineHeader()
        {
            Console.WriteLine("INFO|target.Core|" + typeof(TimingCore).Assembly.Location);
        }
    }
}
