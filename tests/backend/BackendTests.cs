using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;

namespace DesktopTimer.BackendTests
{
    internal static class BackendTests
    {
        private static int _passedTests;
        private static int _failedTests;
        private static int _passedAssertions;
        private static string _dataRoot;

        private sealed class FakeClock
        {
            public long NowMs;
            public long Get() { return NowMs; }
            public void AdvanceMs(long ms) { NowMs += ms; }
            public void Advance(TimeSpan ts) { NowMs += (long)(ts.TotalMilliseconds); }
        }

        private static void WithFakeClock(FakeClock clock, Action body)
        {
            Func<long> previous = TimingCore.ClockOverride;
            TimingCore.ClockOverride = new Func<long>(clock.Get);
            try
            {
                body();
            }
            finally
            {
                TimingCore.ClockOverride = previous;
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new Exception("断言失败(应为 true)：" + message);
            _passedAssertions++;
        }

        private static void AssertFalse(bool condition, string message)
        {
            AssertTrue(!condition, message);
        }

        private static void AssertEq<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception("断言失败：" + message + "，期望=[" + Convert.ToString(expected, CultureInfo.InvariantCulture) +
                    "]，实际=[" + Convert.ToString(actual, CultureInfo.InvariantCulture) + "]");
            }
            _passedAssertions++;
        }

        private static void AssertNearMs(TimeSpan expected, TimeSpan actual, double toleranceMs, string message)
        {
            double diffMs = Math.Abs((actual - expected).TotalMilliseconds);
            if (diffMs > toleranceMs)
            {
                throw new Exception("断言失败：" + message + "，期望≈" + expected.TotalMilliseconds + "ms，实际=" +
                    actual.TotalMilliseconds + "ms，误差=" + diffMs.ToString("F2") + "ms > " + toleranceMs + "ms");
            }
            _passedAssertions++;
        }

        private static void AssertNoThrow(Action action, string message)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                throw new Exception("断言失败(不应抛异常)：" + message + "，抛出 " + ex.GetType().FullName + ": " + ex.Message);
            }
            _passedAssertions++;
        }

        private static void RunTest(string name, Action test)
        {
            try
            {
                test();
                _passedTests++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failedTests++;
                Console.WriteLine("[FAIL] " + name);
                Console.WriteLine("       " + ex.Message);
            }
            finally
            {
                TimingCore.ClockOverride = null;
            }
        }

        private static void DeleteDirSafe(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                try { File.SetAttributes(files[i], FileAttributes.Normal); } catch { }
            }
            string[] dirs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories);
            for (int i = 0; i < dirs.Length; i++)
            {
                try { File.SetAttributes(dirs[i], FileAttributes.Normal); } catch { }
            }
            try { File.SetAttributes(dir, FileAttributes.Normal); } catch { }
            Directory.Delete(dir, true);
        }

        private static string NewTempDir(string prefix)
        {
            string path = Path.Combine(_dataRoot, prefix + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            _dataRoot = (args != null && args.Length > 0 && !string.IsNullOrEmpty(args[0]))
                ? args[0]
                : Path.Combine(Path.GetTempPath(), "dt-backend-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dataRoot);

            try
            {
                TimingCore.ClockOverride = null;

                TestTimingStateMatrix();
                TestTimingEdgeCasesAndMonotonicClock();
                TestSettingsStore();
                TestSingleInstance();

                Console.WriteLine("----------------------------------------------------------------");
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "测试结果汇总：通过 {0}/{1} 个测试项；通过 {2} 条断言；失败 {3} 个测试项。",
                    _passedTests, _passedTests + _failedTests, _passedAssertions, _failedTests));

                if (_failedTests == 0 && _passedTests > 0)
                {
                    Console.WriteLine("ALL BACKEND TESTS PASSED");
                    return 0;
                }
                return 1;
            }
            finally
            {
                TimingCore.ClockOverride = null;
            }
        }

        private static void TestTimingStateMatrix()
        {
            TimerState[] states = new TimerState[] { TimerState.Idle, TimerState.Running, TimerState.Paused, TimerState.Finished };
            string[] actions = new string[] { "Start", "Pause", "Reset", "SetDuration", "GetRemaining" };

            for (int si = 0; si < states.Length; si++)
            {
                for (int ai = 0; ai < actions.Length; ai++)
                {
                    TimerState initial = states[si];
                    string action = actions[ai];

                    RunTest("矩阵 " + initial.ToString() + " × " + action, delegate
                    {
                        FakeClock clock = new FakeClock();
                        clock.NowMs = 1000000L;
                        WithFakeClock(clock, delegate
                        {
                            TimingCore engine = new TimingCore();
                            engine.SetDuration(TimeSpan.FromSeconds(10));

                            if (initial == TimerState.Running || initial == TimerState.Paused || initial == TimerState.Finished)
                            {
                                AssertTrue(engine.Start(), "准备状态：Start 应成功");
                            }
                            if (initial == TimerState.Running || initial == TimerState.Paused)
                            {
                                clock.AdvanceMs(4000);
                                if (initial == TimerState.Paused) engine.Pause();
                            }
                            else if (initial == TimerState.Finished)
                            {
                                clock.AdvanceMs(12000);
                                engine.GetRemaining();
                            }

                            AssertEq(initial, engine.State, "前置状态正确");
                            if (initial == TimerState.Running || initial == TimerState.Paused)
                                AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "前置剩余=6s");
                            else if (initial == TimerState.Finished)
                                AssertEq(TimeSpan.Zero, engine.GetRemaining(), "前置 Finished 剩余=0");

                            int stateChangedCount = 0;
                            int finishedCount = 0;
                            bool badSender = false;
                            TimerState lastOld = TimerState.Idle;
                            TimerState lastNew = TimerState.Idle;
                            string lastFinishMessage = null;

                            engine.StateChanged += delegate(object s, TimerStateChangedEventArgs e)
                            {
                                if (!ReferenceEquals(s, engine)) badSender = true;
                                stateChangedCount++;
                                lastOld = e.OldState;
                                lastNew = e.NewState;
                            };
                            engine.Finished += delegate(object s, TimerFinishedEventArgs e)
                            {
                                if (!ReferenceEquals(s, engine)) badSender = true;
                                finishedCount++;
                                lastFinishMessage = e.Message;
                            };

                            if (action == "Start")
                            {
                                bool ok = engine.Start();
                                AssertTrue(ok, "Start 返回 true");
                                AssertEq(TimerState.Running, engine.State, "Start 后状态为 Running");
                                AssertEq(TimeSpan.FromSeconds(10), engine.Configured, "Configured 保持 10s");

                                if (initial == TimerState.Idle || initial == TimerState.Finished)
                                {
                                    AssertEq(TimeSpan.FromSeconds(10), engine.GetRemaining(), "Idle/Finished Start 从 Configured=10s 起计");
                                    AssertEq(1, stateChangedCount, "状态改变恰好触发一次 StateChanged");
                                    AssertEq(initial, lastOld, "OldState 正确");
                                    AssertEq(TimerState.Running, lastNew, "NewState=Running");
                                    clock.AdvanceMs(4000);
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "推进 4s 后剩 6s");
                                }
                                else if (initial == TimerState.Running)
                                {
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "Running 重复 Start 不重置进度(仍 6s)");
                                    AssertEq(0, stateChangedCount, "Running→Running 状态未变，不触发 StateChanged");
                                    clock.AdvanceMs(2000);
                                    AssertEq(TimeSpan.FromSeconds(4), engine.GetRemaining(), "沿原进度再推进 2s 剩 4s");
                                }
                                else if (initial == TimerState.Paused)
                                {
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "Paused Start 从暂停剩余 6s 继续");
                                    AssertEq(1, stateChangedCount, "Paused→Running 触发一次 StateChanged");
                                    AssertEq(TimerState.Paused, lastOld, "OldState=Paused");
                                    clock.AdvanceMs(6000);
                                    AssertEq(TimeSpan.Zero, engine.GetRemaining(), "剩余 6s 推进完毕到期归 0");
                                    AssertEq(TimerState.Finished, engine.State, "到期后进入 Finished");
                                    AssertEq(1, finishedCount, "到期 Finished 触发 1 次");
                                }
                                if (initial != TimerState.Paused)
                                    AssertEq(0, finishedCount, "未推进到期的 Start 调用不触发 Finished");
                            }
                            else if (action == "Pause")
                            {
                                engine.Pause();
                                if (initial == TimerState.Running)
                                {
                                    AssertEq(TimerState.Paused, engine.State, "Running Pause → Paused");
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "冻结剩余 6s");
                                    AssertEq(TimeSpan.FromSeconds(10), engine.Configured, "Configured 不变");
                                    AssertEq(1, stateChangedCount, "Running→Paused 触发一次 StateChanged");
                                    AssertEq(TimerState.Running, lastOld, "OldState=Running");
                                    AssertEq(TimerState.Paused, lastNew, "NewState=Paused");
                                    clock.AdvanceMs(3600000); // 暂停期间跳 1 小时
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "暂停期间跳 1 小时剩余不减少");
                                    AssertEq(0, finishedCount, "暂停期间不触发 Finished");
                                }
                                else
                                {
                                    AssertEq(initial, engine.State, initial.ToString() + " Pause 为无操作，状态不变");
                                    TimeSpan expectedRem = TimeSpan.FromSeconds(10);
                                    if (initial == TimerState.Finished) expectedRem = TimeSpan.Zero;
                                    else if (initial == TimerState.Paused) expectedRem = TimeSpan.FromSeconds(6);
                                    AssertEq(expectedRem, engine.GetRemaining(), "剩余不变");
                                    AssertEq(0, stateChangedCount, "无操作不触发 StateChanged");
                                    AssertEq(0, finishedCount, "不触发 Finished");
                                }
                            }
                            else if (action == "Reset")
                            {
                                engine.Reset();
                                AssertEq(TimerState.Idle, engine.State, "Reset 后 State=Idle");
                                AssertEq(TimeSpan.FromSeconds(10), engine.Configured, "Reset 后 Configured=10s");
                                AssertEq(TimeSpan.FromSeconds(10), engine.GetRemaining(), "Reset 后 Remaining=Configured=10s");
                                AssertEq(0, finishedCount, "Reset 不触发 Finished");
                                AssertEq(initial == TimerState.Idle ? 0 : 1, stateChangedCount,
                                    initial == TimerState.Idle ? "Idle Reset 状态未变不触发 StateChanged" : "状态变化触发一次 StateChanged");
                                clock.AdvanceMs(60000);
                                AssertEq(TimeSpan.FromSeconds(10), engine.GetRemaining(), "Reset 回 Idle 后不再倒计时");
                                AssertEq(0, finishedCount, "Idle 下推进时间也不触发 Finished");
                            }
                            else if (action == "SetDuration")
                            {
                                if (initial == TimerState.Running || initial == TimerState.Paused)
                                {
                                    engine.SetDuration(TimeSpan.FromSeconds(99));
                                    AssertEq(initial, engine.State, "Running/Paused SetDuration 被忽略，状态不变");
                                    AssertEq(TimeSpan.FromSeconds(10), engine.Configured, "Running/Paused SetDuration 被忽略，Configured 不变");
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "Running/Paused SetDuration 被忽略，剩余不变");
                                    AssertEq(0, stateChangedCount, "不触发 StateChanged");
                                    engine.SetDuration(TimeSpan.FromSeconds(-5));
                                    AssertEq(TimeSpan.FromSeconds(10), engine.Configured, "负时长 SetDuration 在活动中同样忽略");
                                    if (initial == TimerState.Running)
                                    {
                                        clock.AdvanceMs(6000);
                                        AssertEq(TimeSpan.Zero, engine.GetRemaining(), "原 10s 时间轴未被改写，推进 6s 后到期");
                                        AssertEq(TimerState.Finished, engine.State, "到期进入 Finished");
                                        AssertEq(1, finishedCount, "到期触发一次 Finished");
                                    }
                                }
                                else
                                {
                                    engine.SetDuration(TimeSpan.FromSeconds(25));
                                    AssertEq(TimerState.Idle, engine.State, "Idle/Finished SetDuration 后 State=Idle");
                                    AssertEq(TimeSpan.FromSeconds(25), engine.Configured, "Configured 更新为 25s");
                                    AssertEq(TimeSpan.FromSeconds(25), engine.GetRemaining(), "Remaining 更新为 25s");
                                    AssertEq(initial == TimerState.Idle ? 0 : 1, stateChangedCount, "StateChanged 仅在状态改变时触发");

                                    engine.SetDuration(TimeSpan.FromSeconds(-3));
                                    AssertEq(TimeSpan.Zero, engine.Configured, "负时长视为 0");
                                    AssertEq(TimeSpan.Zero, engine.GetRemaining(), "负时长 Remaining=0");
                                    AssertEq(TimerState.Idle, engine.State, "负时长仍为 Idle");
                                    AssertFalse(engine.Start(), "Configured=0 时 Start 返回 false 且不启动");
                                    AssertEq(TimerState.Idle, engine.State, "Start 失败后仍保持 Idle");
                                }
                                AssertFalse(badSender, "事件 sender 必须是引擎实例");
                            }
                            else if (action == "GetRemaining")
                            {
                                TimeSpan r = engine.GetRemaining();
                                if (initial == TimerState.Idle)
                                {
                                    AssertEq(TimeSpan.FromSeconds(10), r, "Idle GetRemaining=Configured");
                                    AssertEq(TimerState.Idle, engine.State, "状态仍 Idle");
                                    clock.AdvanceMs(60000);
                                    AssertEq(TimeSpan.FromSeconds(10), engine.Remaining, "Idle 推进时间剩余不变，Remaining 属性一致");
                                }
                                else if (initial == TimerState.Running)
                                {
                                    AssertEq(TimeSpan.FromSeconds(6), r, "Running GetRemaining 返回实时剩余 6s");
                                    clock.AdvanceMs(6000); // 恰好到点
                                    TimeSpan atEnd = engine.GetRemaining();
                                    AssertEq(TimeSpan.Zero, atEnd, "恰好到点 GetRemaining 返回 0（不为负）");
                                    AssertEq(TimerState.Finished, engine.State, "恰好到点状态推进为 Finished");
                                    AssertEq(1, finishedCount, "到点 Finished 仅触发一次");
                                    AssertEq(1, stateChangedCount, "Running→Finished 仅触发一次 StateChanged");
                                    AssertEq(TimerState.Running, lastOld, "OldState=Running");
                                    AssertEq(TimerState.Finished, lastNew, "NewState=Finished");
                                    AssertFalse(string.IsNullOrEmpty(lastFinishMessage), "Finished 消息非空");

                                    clock.AdvanceMs(5000);
                                    for (int k = 0; k < 5; k++)
                                    {
                                        AssertEq(TimeSpan.Zero, engine.GetRemaining(), "重复 GetRemaining 始终返回 0");
                                        AssertEq(TimeSpan.Zero, engine.Remaining, "Remaining 属性同样为 0");
                                    }
                                    AssertEq(1, finishedCount, "重复查询/属性读取不会重复触发 Finished");
                                    AssertEq(1, stateChangedCount, "不会重复触发 StateChanged");
                                }
                                else if (initial == TimerState.Paused)
                                {
                                    AssertEq(TimeSpan.FromSeconds(6), r, "Paused GetRemaining 返回冻结剩余");
                                    clock.AdvanceMs(3600000);
                                    AssertEq(TimeSpan.FromSeconds(6), engine.GetRemaining(), "Paused 跳 1 小时后仍返回冻结剩余");
                                    AssertEq(TimerState.Paused, engine.State, "状态保持 Paused");
                                    AssertEq(0, finishedCount, "不触发 Finished");
                                }
                                else
                                {
                                    AssertEq(TimeSpan.Zero, r, "Finished GetRemaining 返回 0");
                                    AssertEq(TimeSpan.Zero, engine.GetRemaining(), "再次调用仍 0");
                                    AssertEq(TimerState.Finished, engine.State, "状态保持 Finished");
                                    AssertEq(0, finishedCount, "Finished 状态查询不重复触发 Finished");
                                    AssertEq(0, stateChangedCount, "不触发 StateChanged");
                                }
                                AssertFalse(badSender, "事件 sender 必须是引擎实例");
                            }

                            AssertFalse(badSender, "所有事件 sender 必须为引擎实例");
                        });
                    });
                }
            }
        }

        private static void TestTimingEdgeCasesAndMonotonicClock()
        {
            RunTest("默认构造与零/负时长边界", delegate
            {
                TimingCore e = new TimingCore();
                AssertEq(TimerState.Idle, e.State, "默认 State=Idle");
                AssertEq(TimeSpan.Zero, e.Configured, "默认 Configured=0");
                AssertEq(TimeSpan.Zero, e.GetRemaining(), "默认 Remaining=0");
                AssertFalse(e.Start(), "默认未设置时长 Start 返回 false");
                AssertEq(TimerState.Idle, e.State, "Start false 保持 Idle");

                e.SetDuration(TimeSpan.FromSeconds(-100));
                AssertEq(TimeSpan.Zero, e.Configured, "负时长钳制为 0");
                AssertFalse(e.Start(), "负时长 Start 返回 false");

                e.SetDuration(TimeSpan.FromMilliseconds(1));
                AssertTrue(e.Start(), "1ms 正时长可启动");
                AssertEq(TimerState.Running, e.State, "1ms 时长启动后 Running");
            });

            RunTest("假时钟 1 小时单调推进按预期精确减少且不受墙钟/真实 Sleep 干扰", delegate
            {
                FakeClock clock = new FakeClock();
                clock.NowMs = 5000000L;
                WithFakeClock(clock, delegate
                {
                    TimingCore e = new TimingCore();
                    e.SetDuration(TimeSpan.FromHours(2));
                    AssertTrue(e.Start(), "2 小时倒计时启动成功");

                    // 真实线程 Sleep 200ms，但假时钟未推进 → 剩余不得被真实时钟污染
                    Thread.Sleep(200);
                    AssertEq(TimeSpan.FromHours(2), e.GetRemaining(), "假时钟模式下不受真实 Sleep(200) 影响");

                    // 假时钟单调前进 1 小时 → 剩余精确减少 1 小时
                    clock.Advance(TimeSpan.FromHours(1));
                    AssertEq(TimeSpan.FromHours(1), e.GetRemaining(), "假时钟前进 1h 后剩余精确等于 1h");

                    // 暂停后假时钟跳 10 小时 → 剩余仍不变
                    e.Pause();
                    AssertEq(TimerState.Paused, e.State, "已暂停");
                    clock.Advance(TimeSpan.FromHours(10));
                    AssertEq(TimeSpan.FromHours(1), e.GetRemaining(), "暂停期跳 10h 剩余不变");
                    e.Start();
                    clock.Advance(TimeSpan.FromMinutes(30));
                    AssertEq(TimeSpan.FromMinutes(30), e.GetRemaining(), "恢复后推进 30min 剩 30min");
                });
            });

            RunTest("真实 GetTickCount64 路径：Sleep(200) 剩余减少约 200ms(±150ms) 且切换不串用", delegate
            {
                // 1) 先跑一段假时钟（假时间戳刻意远小于真实开机毫秒数，若串用会立即暴露）
                FakeClock fake = new FakeClock();
                fake.NowMs = 1234L;
                WithFakeClock(fake, delegate
                {
                    TimingCore fakeEngine = new TimingCore();
                    fakeEngine.SetDuration(TimeSpan.FromMinutes(10));
                    fakeEngine.Start();
                    fake.AdvanceMs(30000);
                    AssertEq(TimeSpan.FromMinutes(9.5), fakeEngine.GetRemaining(), "假时钟阶段剩余=9.5min");
                });

                AssertEq(null, TimingCore.ClockOverride, "WithFakeClock 退出后 ClockOverride 恢复为 null");

                // 2) 切回真实 GetTickCount64：假时钟再怎么跳都不影响真实引擎
                TimingCore realEngine = new TimingCore();
                realEngine.SetDuration(TimeSpan.FromSeconds(5));
                AssertTrue(realEngine.Start(), "真实引擎启动");
                fake.Advance(TimeSpan.FromHours(1)); // 修改旧假时钟变量，不应影响真实路径
                TimeSpan r1 = realEngine.GetRemaining();
                AssertNearMs(TimeSpan.FromSeconds(5), r1, 150, "真实路径启动后初始剩余约 5s");

                Thread.Sleep(200);
                TimeSpan r2 = realEngine.GetRemaining();
                double decreaseMs = (r1 - r2).TotalMilliseconds;
                AssertTrue(decreaseMs >= 50 && decreaseMs <= 350,
                    "真实 Sleep(200) 剩余减少量应在 200±150ms 内，实测减少=" + decreaseMs.ToString("F1") + "ms");
                AssertEq(TimerState.Running, realEngine.State, "5s 倒计时 200ms 后仍 Running");

                // 3) 再次切回假时钟，两个引擎互不串用
                fake.NowMs = 9999999L;
                WithFakeClock(fake, delegate
                {
                    TimingCore fake2 = new TimingCore();
                    fake2.SetDuration(TimeSpan.FromSeconds(3));
                    fake2.Start();
                    Thread.Sleep(120);
                    AssertEq(TimeSpan.FromSeconds(3), fake2.GetRemaining(), "切回假时钟后再次完全不受真实 Sleep 影响");
                });
                AssertEq(null, TimingCore.ClockOverride, "最终 ClockOverride 为 null（真实路径）");
            });

            RunTest("Finished 重入安全：回调内立即 SetDuration+Start 下一阶段（番茄钟模式）", delegate
            {
                FakeClock clock = new FakeClock();
                clock.NowMs = 10000L;
                WithFakeClock(clock, delegate
                {
                    TimingCore engine = new TimingCore();
                    int finishCalls = 0;
                    int stateChanges = 0;
                    engine.StateChanged += delegate { stateChanges++; };
                    engine.Finished += delegate
                    {
                        finishCalls++;
                        if (finishCalls == 1)
                        {
                            // CONTRACT 第4节：前端在 Finished 事件里用同一实例推进下一阶段
                            engine.SetDuration(TimeSpan.FromSeconds(5));
                            engine.Start();
                        }
                    };

                    engine.SetDuration(TimeSpan.FromSeconds(1));
                    AssertTrue(engine.Start(), "第一阶段 1s 启动");
                    clock.AdvanceMs(1000);

                    TimeSpan atFinish = engine.GetRemaining();
                    AssertEq(TimeSpan.Zero, atFinish, "到期那一次 GetRemaining 返回 0");
                    AssertEq(1, finishCalls, "第一次到点回调执行 1 次");
                    AssertEq(TimerState.Running, engine.State, "回调内已重新启动下一阶段，状态为 Running 不被覆盖");
                    AssertEq(TimeSpan.FromSeconds(5), engine.Configured, "回调内 SetDuration(5s) 生效");
                    AssertEq(TimeSpan.FromSeconds(5), engine.GetRemaining(), "下一阶段剩余为完整 5s");

                    // 回调内多次查询也不重复触发 Finished
                    clock.AdvanceMs(5000);
                    engine.GetRemaining();
                    AssertEq(2, finishCalls, "第二阶段到点再次触发一次 Finished（共 2 次），重新武装生效");
                    AssertEq(TimerState.Finished, engine.State, "第二次结束后状态 Finished");
                    AssertTrue(stateChanges >= 4, "状态迁移序列按预期推进（Idle→Running→Finished→Idle→Running→Finished）");
                });
            });

            RunTest("反射验证内核无墙钟字段、无 Timer、无后台线程", delegate
            {
                FieldInfo[] fields = typeof(TimingCore).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int i = 0; i < fields.Length; i++)
                {
                    Type t = fields[i].FieldType;
                    AssertFalse(t == typeof(DateTime), "不得使用 DateTime 墙钟字段：" + fields[i].Name);
                    AssertFalse(t == typeof(System.Threading.Timer), "不得内置 Timer：" + fields[i].Name);
                    AssertFalse(t == typeof(Thread), "不得内置 Thread：" + fields[i].Name);
                    AssertFalse(t.FullName == "System.Windows.Forms.Timer", "不得内置 WinForms Timer：" + fields[i].Name);
                }
                AssertTrue(typeof(ITimerEngine).IsAssignableFrom(typeof(TimingCore)), "TimingCore 实现 ITimerEngine");
                AssertTrue(fields.Length > 0, "成功枚举到 TimingCore 实例字段");
            });
        }

        private static void TestSettingsStore()
        {
            RunTest("SettingsStore：默认路径正确，缺失文件/空路径回默认且不抛异常", delegate
            {
                string expectedDefault = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "DesktopTimer", "settings.ini");
                AssertEq(expectedDefault, SettingsStore.DefaultPath, "DefaultPath 指向 %AppData%\\DesktopTimer\\settings.ini");

                string dir = NewTempDir("s-missing");
                try
                {
                    string p = Path.Combine(dir, "sub", "not-exist", "settings.ini"); // 目录尚不存在
                    SettingsStore s = null;
                    AssertNoThrow(delegate { s = new SettingsStore(p); }, "目录不存在时构造不抛异常");
                    AssertEq("dark", s.Get(SettingKeys.Theme, "dark"), "缺失键回默认 theme");
                    AssertEq(5, s.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "缺失整数键回默认 5");
                    AssertTrue(s.GetBool(SettingKeys.SoundEnabled, true), "缺失布尔键回默认 true");
                    AssertFalse(s.GetBool(SettingKeys.CloseToTray, false), "缺失布尔键回默认 false");
                    AssertEq("fallback", s.Get(null, "fallback"), "null 键安全回默认");

                    SettingsStore bad = null;
                    AssertNoThrow(delegate { bad = new SettingsStore(""); }, "空路径构造不抛异常");
                    AssertNoThrow(delegate { bad.Set("a", "b"); bad.Save(); }, "空路径 Set/Save 不抛异常");
                    AssertNoThrow(delegate { bad.Load(); }, "空路径 Load 不抛异常");
                    AssertEq("x", bad.Get("a", "x"), "空路径内存键可读或回默认均安全（未落盘）");

                    // 目录不存在时 Set 自动创建目录并落盘，便于首次运行保存
                    SettingsStore autoDir = new SettingsStore(p);
                    autoDir.Set("ui.theme", "blue");
                    AssertTrue(File.Exists(p), "Set 自动创建缺失目录并成功写入");
                    AssertEq("blue", new SettingsStore(p).Get(SettingKeys.Theme, "dark"), "自动建目录后重载可读回");
                }
                finally
                {
                    DeleteDirSafe(dir);
                }
                AssertFalse(Directory.Exists(dir), "临时目录已删除");
            });

            RunTest("SettingsStore：UTF-8 无 BOM 正常回环、含等号值与改值覆盖", delegate
            {
                string dir = NewTempDir("s-roundtrip");
                try
                {
                    string p = Path.Combine(dir, "settings.ini");
                    SettingsStore s = new SettingsStore(p);
                    s.Set(SettingKeys.Theme, "cyan");
                    s.Set(SettingKeys.AlarmMessage, "时间到了！该喝水了");
                    s.Set(SettingKeys.CdMinutes, "15");
                    s.Set(SettingKeys.AlarmDaily, "true");
                    s.Set("custom.eq", "a=b=c==");
                    s.Set("withspace", "  首尾空格保留  ");
                    s.Set("emptyval", "");

                    // Set 已立即落盘（不依赖显式 Save），此处直接用新实例重载验证
                    SettingsStore s2 = new SettingsStore(p);
                    AssertEq("cyan", s2.Get(SettingKeys.Theme, "dark"), "主题回环");
                    AssertEq("时间到了！该喝水了", s2.Get(SettingKeys.AlarmMessage, ""), "中文消息 UTF-8 回环");
                    AssertEq(15, s2.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "整数回环");
                    AssertTrue(s2.GetBool(SettingKeys.AlarmDaily, false), "布尔回环");
                    AssertEq("a=b=c==", s2.Get("custom.eq", ""), "值内包含等号完整保留");
                    AssertEq("  首尾空格保留  ", s2.Get("withspace", ""), "值首尾空格保留且与内存一致");
                    AssertEq("  首尾空格保留  ", s.Get("withspace", ""), "内存值与落盘值一致");
                    AssertEq("", s2.Get("emptyval", "def"), "空字符串值回环");

                    byte[] bytes = File.ReadAllBytes(p);
                    AssertTrue(bytes.Length > 3, "文件非空");
                    AssertFalse(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8 无 BOM（首三字节非 EF BB BF）");

                    // 改值覆盖：旧键值被替换且不产生重复键行
                    s2.Set(SettingKeys.Theme, "purple");
                    s2.Set("custom.eq", "second");
                    SettingsStore s3 = new SettingsStore(p);
                    AssertEq("purple", s3.Get(SettingKeys.Theme, "dark"), "覆盖后新主题生效");
                    AssertEq("second", s3.Get("custom.eq", ""), "覆盖后自定义键生效");
                    AssertEq("时间到了！该喝水了", s3.Get(SettingKeys.AlarmMessage, ""), "其他键不受影响");
                    string[] lines = File.ReadAllLines(p, Encoding.UTF8);
                    int themeLines = 0;
                    for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith("ui.theme=")) themeLines++;
                    AssertEq(1, themeLines, "ui.theme 仅有一行不重复");

                    // 落盘后目录内不残留 .tmp 临时文件
                    string[] tmpFiles = Directory.GetFiles(dir, "*.tmp");
                    AssertEq(0, tmpFiles.Length, "原子替换完成后无 .tmp 残留");
                }
                finally
                {
                    DeleteDirSafe(dir);
                }
                AssertFalse(Directory.Exists(dir), "临时目录已删除");
            });

            RunTest("SettingsStore：二进制垃圾、无等号行、乱码、BOM 文件全部静默回退", delegate
            {
                string dir = NewTempDir("s-corrupt");
                try
                {
                    string p1 = Path.Combine(dir, "garbage.ini");
                    byte[] junk = new byte[4096];
                    Random rng = new Random(12345);
                    rng.NextBytes(junk);
                    File.WriteAllBytes(p1, junk);
                    SettingsStore gs = null;
                    AssertNoThrow(delegate { gs = new SettingsStore(p1); }, "二进制垃圾文件构造不抛异常");
                    AssertEq("dark", gs.Get(SettingKeys.Theme, "dark"), "垃圾文件 theme 回默认");
                    AssertEq(5, gs.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "垃圾文件分钟回默认");
                    AssertNoThrow(delegate { gs.Set("ui.theme", "green"); }, "垃圾文件上 Set 恢复不抛异常");
                    AssertEq("green", new SettingsStore(p1).Get("ui.theme", "dark"), "恢复写入后新键可读回");

                    string p2 = Path.Combine(dir, "lines.ini");
                    File.WriteAllText(p2, "# comment line\r\n; ini comment\r\n\r\nnoequalsline\r\n=novaluekey\r\n   \r\nui.theme=red\r\nui.topMost=TRUE\r\ncd.minutes=abc\r\nui.closeToTray=notabool\r\n", Encoding.UTF8);
                    SettingsStore ls = null;
                    AssertNoThrow(delegate { ls = new SettingsStore(p2); }, "无等号/注释/混排文件不抛异常");
                    AssertEq("red", ls.Get(SettingKeys.Theme, "dark"), "混排中的合法键正常读取");
                    AssertTrue(ls.GetBool(SettingKeys.TopMost, false), "TRUE 大小写不敏感解析为 true");
                    AssertEq(5, ls.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "非数字整数回默认 5");
                    AssertFalse(ls.GetBool(SettingKeys.CloseToTray, false), "非法布尔值回默认 false");
                    AssertEq("dark", ls.Get("noequalsline", "dark"), "无等号行被忽略");

                    // 显式带 BOM 的 UTF-8 文件，首键不能被 BOM 污染
                    string p3 = Path.Combine(dir, "bom.ini");
                    string body = "ui.theme=blue" + Environment.NewLine + "cd.minutes=20" + Environment.NewLine;
                    byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
                    byte[] withBom = new byte[bodyBytes.Length + 3];
                    withBom[0] = 0xEF; withBom[1] = 0xBB; withBom[2] = 0xBF;
                    Array.Copy(bodyBytes, 0, withBom, 3, bodyBytes.Length);
                    File.WriteAllBytes(p3, withBom);
                    SettingsStore bs = new SettingsStore(p3);
                    AssertEq("blue", bs.Get(SettingKeys.Theme, "dark"), "带 BOM 文件首键正确读取不受 BOM 干扰");
                    AssertEq(20, bs.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "带 BOM 文件第二行整数读取正常");
                }
                finally
                {
                    DeleteDirSafe(dir);
                }
                AssertFalse(Directory.Exists(dir), "临时目录已删除");
            });

            RunTest("SettingsStore：GetInt 范围 Clamp 与 GetBool 多格式解析", delegate
            {
                string dir = NewTempDir("s-clamp");
                try
                {
                    string p = Path.Combine(dir, "settings.ini");
                    SettingsStore s = new SettingsStore(p);
                    s.Set(SettingKeys.CdMinutes, "999");
                    AssertEq(59, s.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "超大整数 Clamp 到 max=59");
                    s.Set(SettingKeys.CdMinutes, "-50");
                    AssertEq(0, s.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "负整数 Clamp 到 min=0");
                    s.Set(SettingKeys.CdMinutes, "214748364789"); // int 溢出
                    AssertEq(5, s.GetInt(SettingKeys.CdMinutes, 5, 0, 59), "超出 int 范围溢出回默认");

                    s.Set("b1", "1"); AssertTrue(s.GetBool("b1", false), "1 解析 true");
                    s.Set("b2", "0"); AssertFalse(s.GetBool("b2", true), "0 解析 false");
                    s.Set("b3", "Yes"); AssertTrue(s.GetBool("b3", false), "yes 解析 true");
                    s.Set("b4", "False"); AssertFalse(s.GetBool("b4", true), "False 解析 false");
                }
                finally
                {
                    DeleteDirSafe(dir);
                }
            });

            RunTest("SettingsStore：超长值、换行值与非法键安全处理不破坏 INI 结构", delegate
            {
                string dir = NewTempDir("s-long");
                try
                {
                    string p = Path.Combine(dir, "settings.ini");
                    SettingsStore s = new SettingsStore(p);
                    s.Set(SettingKeys.Theme, "dark");

                    string longVal = new string('中', 30000) + new string('x', 30000); // 6 万字符
                    AssertNoThrow(delegate { s.Set("long.value", longVal); }, "6 万字符超长值写入不抛异常");
                    AssertEq(longVal.Length, s.Get("long.value", "").Length, "超长值内存长度正确");
                    SettingsStore reload1 = new SettingsStore(p);
                    AssertEq(longVal, reload1.Get("long.value", ""), "超长值落盘回环完全一致");
                    AssertEq("dark", reload1.Get(SettingKeys.Theme, ""), "超长值不影响其他键");

                    string multi = "第一行\r\n第二行\n第三行\r末尾";
                    s.Set("multi.line", multi);
                    AssertNoThrow(delegate { s.Set("evil\ninjected.key", "hacked"); }, "键含换行被安全忽略不抛异常");
                    AssertNoThrow(delegate { s.Set("evil=eq", "hacked2"); }, "键含等号被安全忽略不抛异常");

                    SettingsStore reload2 = new SettingsStore(p);
                    AssertEq(s.Get("multi.line", ""), reload2.Get("multi.line", ""), "含换行值内存与落盘重载后完全一致");
                    AssertEq(-1, reload2.Get("multi.line", "").IndexOf('\n'), "落盘后值不含换行符");
                    AssertEq(-1, reload2.Get("multi.line", "").IndexOf('\r'), "落盘后值不含回车符");
                    AssertEq("dark", reload2.Get(SettingKeys.Theme, ""), "换行值未破坏其他键");
                    AssertEq(0, Directory.GetFiles(dir, "*.tmp").Length, "大量写入后无 .tmp 残留");
                }
                finally
                {
                    DeleteDirSafe(dir);
                }
                AssertFalse(Directory.Exists(dir), "临时目录已删除");
            });

            RunTest("SettingsStore：只读文件静默回退不抛异常，坏值不影响已有键", delegate
            {
                string dir = NewTempDir("s-readonly");
                try
                {
                    string p = Path.Combine(dir, "settings.ini");
                    File.WriteAllText(p, "ui.theme=red" + Environment.NewLine, new UTF8Encoding(false));
                    File.SetAttributes(p, FileAttributes.ReadOnly);
                    try
                    {
                        SettingsStore ro = null;
                        AssertNoThrow(delegate { ro = new SettingsStore(p); }, "只读文件读取构造不抛异常");
                        AssertEq("red", ro.Get(SettingKeys.Theme, "dark"), "只读文件已有合法值正常读取");
                        AssertNoThrow(delegate { ro.Set(SettingKeys.Theme, "green"); }, "只读文件 Set 静默处理不抛异常");
                        AssertNoThrow(delegate { ro.Save(); }, "只读文件 Save 静默处理不抛异常");
                        AssertNoThrow(delegate { ro.Load(); }, "只读文件重新 Load 不抛异常");
                        AssertEq("red", ro.Get(SettingKeys.Theme, "dark"), "只读文件 Load 回磁盘原值 red");
                        AssertEq(0, Directory.GetFiles(dir, "*.tmp").Length, "只读写入失败后也不残留 .tmp 文件");
                    }
                    finally
                    {
                        if (File.Exists(p)) File.SetAttributes(p, FileAttributes.Normal);
                    }
                    AssertFalse(File.Exists(p) &&
                        ((File.GetAttributes(p) & FileAttributes.ReadOnly) == FileAttributes.ReadOnly), "只读属性已解除便于清理");
                }
                finally
                {
                    DeleteDirSafe(dir);
                }
                AssertFalse(Directory.Exists(dir), "临时目录已删除");
            });
        }

        private static void TestSingleInstance()
        {
            RunTest("SingleInstance：常量契约可用，SignalExistingInstance 无监听者不抛异常且不创建事件", delegate
            {
                AssertFalse(string.IsNullOrEmpty(SingleInstance.MutexName), "MutexName 非空");
                AssertFalse(string.IsNullOrEmpty(SingleInstance.ActivationEventName), "ActivationEventName 非空");
                AssertTrue(SingleInstance.MutexName != SingleInstance.ActivationEventName, "Mutex 与 Event 名称不同");

                AssertFalse(CanOpenActivationEvent(), "测试前不应存在同名激活事件（避免残留句柄干扰）");
                AssertNoThrow(delegate { SingleInstance.SignalExistingInstance(); }, "无监听者调用 SignalExistingInstance 不抛异常");
                AssertFalse(CanOpenActivationEvent(), "SignalExistingInstance 绝不自行创建命名事件");

                SingleInstance s = new SingleInstance();
                try
                {
                    AssertFalse(CanOpenActivationEvent(), "构造 SingleInstance 也不创建同名激活事件（留给前端监听）");
                }
                finally
                {
                    s.Dispose();
                }
                AssertNoThrow(delegate { SingleInstance.SignalExistingInstance(); }, "Dispose 后 Signal 仍安全不抛异常");
            });

            RunTest("SingleInstance：同进程互斥锁行为、非首实例 Dispose 不抢释放、重复 Dispose 安全", delegate
            {
                SingleInstance s1 = new SingleInstance();
                try
                {
                    AssertTrue(s1.IsFirstInstance, "首实例 IsFirstInstance=true（确认无外部计时器进程占用）");

                    SingleInstance s2 = new SingleInstance();
                    AssertFalse(s2.IsFirstInstance, "同进程第二个实例 IsFirstInstance=false");
                    s2.Dispose();
                    s2.Dispose(); // 重复 Dispose 安全

                    // s2.Dispose 不得把 s1 持有的 Mutex 释放掉
                    SingleInstance s3 = new SingleInstance();
                    AssertFalse(s3.IsFirstInstance, "s2.Dispose 后互斥锁仍由 s1 持有（s3 仍非首实例）");
                    s3.Dispose();

                    // 跨线程新建非首实例并在该线程 Dispose
                    Exception threadEx = null;
                    bool bgFirst = true;
                    Thread t = new Thread(delegate()
                    {
                        try
                        {
                            using (SingleInstance sb = new SingleInstance())
                            {
                                bgFirst = sb.IsFirstInstance;
                            }
                        }
                        catch (Exception ex) { threadEx = ex; }
                    });
                    t.Start();
                    t.Join(5000);
                    AssertFalse(t.IsAlive, "后台线程互斥测试 5s 内完成");
                    AssertEq(null, threadEx, "后台线程互斥/Dispose 不抛异常");
                    AssertFalse(bgFirst, "s1 持有期间后台线程获取互斥锁仍为非首实例");

                    // 非持有线程调用首实例 Dispose 也不抛异常（线程亲和保护），随后原线程重新获取新实例验证
                }
                finally
                {
                    AssertNoThrow(delegate { s1.Dispose(); }, "s1 在持有线程 Dispose 释放锁不抛异常");
                    AssertNoThrow(delegate { s1.Dispose(); }, "s1 重复 Dispose 安全不抛异常");
                }

                SingleInstance afterRelease = new SingleInstance();
                try
                {
                    AssertTrue(afterRelease.IsFirstInstance, "s1 释放互斥锁后新实例重新成为首实例（锁确实被释放）");
                }
                finally
                {
                    afterRelease.Dispose();
                }
            });

            RunTest("SingleInstance：非首实例跨线程 Dispose 不抛异常，首实例跨线程 Dispose 安全降级", delegate
            {
                SingleInstance first = new SingleInstance();
                try
                {
                    AssertTrue(first.IsFirstInstance, "获得首实例锁");
                    Exception ex = null;
                    Thread t = new Thread(delegate()
                    {
                        try
                        {
                            // 非首实例在另一线程 Dispose 绝不调用 ReleaseMutex
                            using (SingleInstance other = new SingleInstance())
                            {
                                AssertFalse(other.IsFirstInstance, "另一实例非首");
                            }
                            // 对首实例在非持有线程 Dispose（测试线程亲和保护）
                            first.Dispose();
                        }
                        catch (Exception e2) { ex = e2; }
                    });
                    t.Start();
                    t.Join(5000);
                    AssertFalse(t.IsAlive, "跨线程 Dispose 线程 5s 内完成");
                    AssertEq(null, ex, "跨线程 Dispose 不向外抛异常");
                }
                finally
                {
                    first.Dispose(); // 重复 Dispose 安全
                }

                AssertNoThrow(delegate { SingleInstance.SignalExistingInstance(); }, "收尾信号调用安全");
            });

            RunTest("SingleInstance：SignalExistingInstance 只通过 OpenExisting+Set 通知前端自建的 AutoReset 事件", delegate
            {
                // 完全模拟 SPEC-frontend 2.2.6 前端 Program.cs 的监听方式
                using (EventWaitHandle activation = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.ActivationEventName))
                {
                    AssertFalse(activation.WaitOne(50), "初始无信号");
                    SingleInstance.SignalExistingInstance();
                    AssertTrue(activation.WaitOne(2000), "前端监听者 2s 内收到激活信号（AutoReset 被 Set）");
                    AssertFalse(activation.WaitOne(50), "AutoReset 信号被消费后不残留第二次信号");

                    // 连续发两次信号与并发调用不抛异常
                    AssertNoThrow(delegate
                    {
                        SingleInstance.SignalExistingInstance();
                        SingleInstance.SignalExistingInstance();
                    }, "连续多次 SignalExistingInstance 不抛异常");
                    AssertTrue(activation.WaitOne(1000), "再次收到信号");
                }

                // 监听者退出并关闭事件后，后端发送信号依然静默安全
                AssertFalse(CanOpenActivationEvent(), "监听者释放后命名事件句柄已关闭");
                AssertNoThrow(delegate { SingleInstance.SignalExistingInstance(); }, "监听者退出后再发信号静默忽略");
            });
        }

        private static bool CanOpenActivationEvent()
        {
            try
            {
                using (EventWaitHandle h = EventWaitHandle.OpenExisting(SingleInstance.ActivationEventName))
                {
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
        }
    }
}
