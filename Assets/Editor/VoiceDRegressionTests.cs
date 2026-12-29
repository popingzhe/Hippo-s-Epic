using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// D 规则回归（GPT 清单）：1/2/3 字边界、100ms 表达时间边界、首字与标点同帧、跨多字卡顿帧、
/// 连续/纯标点、空文本、富文本/空白/零宽、无标点短/长句、句中变速、
/// 速度×帧率×卡顿矩阵、情绪标点倍率、TimeToNextPunctuation。
/// 只测 TypewriterPacing（无 Unity 生命周期依赖）。
/// </summary>
public class VoiceDRegressionTests
{
    private const float Cps = 30f;

    private sealed class RunResult
    {
        public readonly List<float> PauseTimes = new List<float>();
        public readonly List<float> PauseSeconds = new List<float>();
        public float FirstVisibleTime = -1f;
        public int Frames;
        public int CompletedCount;
        public int FinalTarget;
        public bool Stuck;
    }

    [SetUp]
    public void SetUp() => DialogVoiceService.CurrentPunctuationPauseScale = 1f;

    [TearDown]
    public void TearDown() => DialogVoiceService.CurrentPunctuationPauseScale = 1f;

    private static RunResult Run(string text, float dt, bool voice, float cps = Cps,
        bool[] visible = null, Func<int, float> cpsAt = null)
    {
        char[] chars = text.ToCharArray();
        var pacing = new TypewriterPacing();
        pacing.Reset();
        var r = new RunResult();
        int revealed = 0; float t = 0f;
        for (int i = 0; i < 60000; i++)
        {
            float c = cpsAt != null ? cpsAt(i) : cps;
            var s = pacing.Step(dt, c, revealed, chars.Length, chars, visible, voice);
            t += dt; r.Frames = i + 1;
            if (r.FirstVisibleTime < 0f && s.Target > 0) r.FirstVisibleTime = t;
            if (s.PauseStarted) { r.PauseTimes.Add(t); r.PauseSeconds.Add(pacing.PauseRemaining); }
            if (s.Target < revealed) Assert.Fail("Target 回退: " + text);
            revealed = s.Target; r.FinalTarget = revealed;
            if (s.Completed) r.CompletedCount++;
            if (revealed >= chars.Length && !pacing.IsPaused) break;
        }
        r.Stuck = r.FinalTarget < chars.Length;
        return r;
    }

    [Test]
    public void ShortSegment_Boundaries_1_2_3_Chars()
    {
        foreach (string text in new[] { "好。", "好吧。", "明白了。" })
        {
            bool shouldHold = text.Length - 1 <= 2;   // 有效字数 1/2/3
            var on = Run(text, 0.01f, true);
            var off = Run(text, 0.01f, false);
            Assert.IsFalse(on.Stuck, text);
            float dOn = on.PauseTimes[0] - on.FirstVisibleTime;
            float dOff = off.PauseTimes[0] - off.FirstVisibleTime;
            if (shouldHold)
                Assert.GreaterOrEqual(dOn, 0.10f - 1e-3f, text + " 极短段应 hold 到 ≥100ms");
            else
                Assert.Less(Math.Abs(dOn - dOff), 0.021f, text + " 3 字段不应被额外拖长");
        }
    }

    [Test]
    public void MinExpression_ReleasesRightAfter100ms()
    {
        var r = Run("好。", 0.01f, true);
        float d = r.PauseTimes[0] - r.FirstVisibleTime;
        Assert.GreaterOrEqual(d, 0.10f - 1e-3f);
        Assert.LessOrEqual(d, 0.10f + 0.02f, "放行不应比 100ms 晚太多");
    }

    [Test]
    public void LagFrame100ms_FirstCharAndPunctuationSameFrame_VoiceOn_Holds()
    {
        char[] chars = "好。".ToCharArray();
        var pacing = new TypewriterPacing();
        pacing.Reset();

        var s1 = pacing.Step(0.1f, Cps, 0, chars.Length, chars, null, true);
        Assert.IsTrue(s1.FirstVisibleChar);
        Assert.IsFalse(s1.PauseStarted, "有发声时同帧不能直接进停顿（首字声会被吞）");
        Assert.AreEqual(1, s1.Target, "只显示到标点之前");
        Assert.IsFalse(pacing.IsPaused);

        int revealed = s1.Target; float t = 0.1f; float pauseT = -1f;
        for (int i = 0; i < 200 && pauseT < 0; i++)
        {
            var s = pacing.Step(0.01f, Cps, revealed, chars.Length, chars, null, true);
            t += 0.01f; revealed = s.Target;
            if (s.PauseStarted) pauseT = t;
        }
        Assert.Greater(pauseT, 0f);
        Assert.GreaterOrEqual(pauseT - 0.1f, 0.10f - 1e-3f, "首字显示后仍要等满 100ms 才放行标点");
    }

    [Test]
    public void LagFrames_MultiCharsAndPunctuation_Complete()
    {
        foreach (float dt in new[] { 0.1f, 0.2f })
            foreach (string text in new[] { "一二三，好。", "什么？！", "好，好，我这就走。" })
            {
                var r = Run(text, dt, true);
                Assert.IsFalse(r.Stuck, text + " @dt=" + dt);
                Assert.AreEqual(text.Length, r.FinalTarget, text + " @dt=" + dt);
            }
    }

    [Test]
    public void PunctuationOnly_And_Empty_NoHold_NoHang()
    {
        var on = Run("？！。", 0.01f, true);
        var off = Run("？！。", 0.01f, false);
        Assert.IsFalse(on.Stuck);
        Assert.AreEqual(off.PauseTimes.Count, on.PauseTimes.Count);
        for (int i = 0; i < on.PauseTimes.Count; i++)
            Assert.AreEqual(off.PauseTimes[i], on.PauseTimes[i], 1e-3f, "纯标点段不触发 D");

        var e = Run("", 0.01f, true);
        Assert.IsFalse(e.Stuck);
        Assert.AreEqual(0, e.FinalTarget);
    }

    [Test]
    public void Invisible_Whitespace_ZeroWidth_NotCountedAsVoiceChars()
    {
        // 好\u200B。：零宽字符 visible=false → 有效字仍 1 → 仍按 1 字短段 hold
        string zw = "好\u200B。";
        bool[] zwVis = { true, false, true };
        var a = Run(zw, 0.01f, true, visible: zwVis);
        Assert.IsFalse(a.Stuck);
        Assert.GreaterOrEqual(a.PauseTimes[0] - a.FirstVisibleTime, 0.10f - 1e-3f, "零宽字符不算有效字");

        // 「好 好。」：空格不算有效字 → 2 字短段，仍 hold
        string sp = "好 好。";
        bool[] spVis = { true, false, true, true };
        var b = Run(sp, 0.01f, true, visible: spVis);
        Assert.IsFalse(b.Stuck);
        Assert.GreaterOrEqual(b.PauseTimes[0] - b.FirstVisibleTime, 0.10f - 1e-3f, "空格不算有效字");
    }

    [Test]
    public void NoPunctuation_ShortAndLong_NoExtraWait_CompletesOnce()
    {
        foreach (string text in new[] { "好", "嗯", "什么", "走吧", "一二三四五六七八九十" })
        {
            var on = Run(text, 0.01f, true);
            var off = Run(text, 0.01f, false);
            Assert.IsFalse(on.Stuck, text);
            Assert.AreEqual(text.Length, on.FinalTarget, text);
            Assert.AreEqual(0, on.PauseTimes.Count, text);
            Assert.AreEqual(1, on.CompletedCount, text + " Completed 只触发一次");
            Assert.AreEqual(off.Frames, on.Frames, text + " 无标点句不应因 D 多等");
        }
    }

    [Test]
    public void SpeedChange_MidSentence_HoldUsesRealElapsed()
    {
        var r = Run("好。", 0.01f, true, cpsAt: i => i < 2 ? 30f : 10f);
        Assert.IsFalse(r.Stuck);
        Assert.GreaterOrEqual(r.PauseTimes[0] - r.FirstVisibleTime, 0.10f - 1e-3f,
            "变速后表达时间仍按真实经过时间（首字显示后 ≥100ms）");
    }

    [Test]
    public void Matrix_Speeds_Fps_Stalls_AllComplete()
    {
        float[] speeds = { 8f, 30f, 60f };
        float[] dts = { 1f / 30f, 1f / 60f, 1f / 120f, 0.1f, 0.2f };
        string[] texts =
        {
            "好。", "什么？！", "好，好，我这就走。",
            "先用右手扶住门框，再把左脚慢慢挪进去，最后把门带上。"
        };
        foreach (float sp in speeds)
            foreach (float dt in dts)
                foreach (string text in texts)
                    foreach (bool voice in new[] { true, false })
                    {
                        var r = Run(text, dt, voice, cps: sp);
                        Assert.IsFalse(r.Stuck, text + " sp=" + sp + " dt=" + dt + " voice=" + voice);
                        Assert.AreEqual(text.Length, r.FinalTarget, text + " sp=" + sp + " dt=" + dt);
                        Assert.AreEqual(1, r.CompletedCount, "Completed 只能触发一次: " + text);
                        for (int k = 1; k < r.PauseTimes.Count; k++)
                            Assert.Greater(r.PauseTimes[k], r.PauseTimes[k - 1], "停顿时刻应严格递增");
                    }
    }

    [Test]
    public void EmotionScale_ScalesPause_NotHoldTime()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1.5f;   // 愤怒
        var r = Run("好。", 0.01f, true);
        Assert.GreaterOrEqual(r.PauseTimes[0] - r.FirstVisibleTime, 0.10f - 1e-3f, "标点倍率不应缩短 100ms 表达时间");
        Assert.AreEqual(0.25f * 1.5f, r.PauseSeconds[0], 1e-4f);

        DialogVoiceService.CurrentPunctuationPauseScale = 2.0f;   // 思考
        r = Run("好。", 0.01f, true);
        Assert.AreEqual(0.5f, r.PauseSeconds[0], 1e-4f);
    }

    [Test]
    public void TimeToNextPunctuation_Values()
    {
        char[] chars = "好。".ToCharArray();
        var pacing = new TypewriterPacing();
        pacing.Reset();
        var s1 = pacing.Step(0.04f, Cps, 0, chars.Length, chars, null, false);
        Assert.AreEqual(1, s1.Target);
        float tnext = pacing.TimeToNextPunctuation(Cps, s1.Target, chars.Length, chars);
        Assert.AreEqual((2f - pacing.Timer) / Cps, tnext, 1e-4f);

        var p2 = new TypewriterPacing();
        p2.Reset();
        char[] c2 = "一二三".ToCharArray();
        var s2 = p2.Step(0.04f, Cps, 0, c2.Length, c2, null, false);
        Assert.IsTrue(float.IsPositiveInfinity(p2.TimeToNextPunctuation(Cps, s2.Target, c2.Length, c2)),
            "无标点文本应为 +∞");
    }
}
