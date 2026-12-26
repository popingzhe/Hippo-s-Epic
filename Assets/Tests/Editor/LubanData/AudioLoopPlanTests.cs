using NUnit.Framework;

/// <summary>
/// 片段循环的 DSP 预调度表回归：
/// 特别是「100ms 短片段 @60FPS」——旧逻辑会在约 100ms 时把还在播的源重新配置/提前停止。
/// </summary>
class AudioLoopPlanTests
{
    [Test]
    public void ShortSegmentLoopAt60Fps_NeverReusesABusySource()
    {
        const double segment = 0.1;      // 100ms 片段
        const double lead = 0.15;
        const double firstStart = 0.05;

        var plan = new AudioLoopPlan();
        plan.Init(firstStart, segment);

        double[] busy = { firstStart + segment, double.NegativeInfinity };
        double prevEnd = firstStart + segment;
        int scheduled = 0;

        for (double now = 0; now < 2.0; now += 1.0 / 60.0)
        {
            int guard = 0;
            while (guard++ < 64 && plan.TryNext(now, segment, lead, out int index, out double startAt))
            {
                Assert.LessOrEqual(busy[index], now + 1e-9,
                    $"now={now:0.000}: 源{index} 还在播（到 {busy[index]:0.000}）就被复用，会提前停止正在播的源");
                Assert.GreaterOrEqual(startAt, prevEnd - 1e-9,
                    $"now={now:0.000}: 新段起点 {startAt:0.000} 早于上一段结尾 {prevEnd:0.000}（重叠）");
                Assert.GreaterOrEqual(startAt, now - 1e-9);

                busy[index] = startAt + segment;
                prevEnd = startAt + segment;
                scheduled++;
            }
        }

        Assert.Greater(scheduled, 10, "2 秒内应至少调度十几次循环段");
        Assert.GreaterOrEqual(plan.End, 2.0, "应提前调度到 2 秒之后");
    }

    [Test]
    public void LongSegment_NotScheduledOutsideLeadWindow()
    {
        var plan = new AudioLoopPlan();
        plan.Init(1.0, 5.0);        // A 播 [1.0, 6.0]

        Assert.IsFalse(plan.TryNext(0.0, 5.0, 0.15, out _, out _), "离结束还早，不该预调度");

        Assert.IsTrue(plan.TryNext(5.9, 5.0, 0.15, out int index, out double startAt));
        Assert.AreEqual(1, index, "A 仍占用到 6.0，只能用空的 B");
        Assert.AreEqual(6.0, startAt, 1e-9);
    }

    [Test]
    public void TryNext_ReturnsFalse_WhenBothSourcesBusy()
    {
        var plan = new AudioLoopPlan();
        plan.Init(0.0, 0.1);       // A busy 到 0.1

        Assert.IsTrue(plan.TryNext(0.0, 0.1, 0.15, out int i1, out double t1));
        Assert.AreEqual(1, i1);    // 用 B，0.1 ~ 0.2
        Assert.AreEqual(0.1, t1, 1e-9);

        // 此刻 A 还在 0.0~0.1 播，B 预调度到 0.2：都不空闲
        Assert.IsFalse(plan.TryNext(0.0, 0.1, 0.15, out _, out _));

        // 到 0.1 A 空闲了 → 可以调度 0.2~0.3
        Assert.IsTrue(plan.TryNext(0.1, 0.1, 0.15, out int i2, out double t2));
        Assert.AreEqual(0, i2);
        Assert.AreEqual(0.2, t2, 1e-9);
    }

    [Test]
    public void ResumeAfterPause_ContinuesFromRemainingThenLoops()
    {
        var plan = new AudioLoopPlan();
        plan.Init(0.05, 0.1);          // A: 0.05~0.15
        plan.ResetAfterResume(1.00, 0.04);  // 从段中恢复：A 1.00~1.04
        Assert.AreEqual(1.04, plan.End, 1e-9);

        // 下一次调度必须至少从 1.04 起，且不能用还在播的 A（A busy 到 1.04）
        Assert.IsTrue(plan.TryNext(0.90, 0.1, 0.15, out int index, out double startAt));
        Assert.GreaterOrEqual(startAt, 1.04 - 1e-9);
        Assert.AreEqual(1, index);
    }
}
