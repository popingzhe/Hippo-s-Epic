using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// P6 验收用例（真实台词 + 打字机节奏核心 TypewriterPacing 重放）：
/// · 1003004 内容 55（省略号+富文本开头）：首 100ms 帧只显示到「…」且静音，停顿结束后显示「拳」并发声；
/// · 1003004 内容 52 / 58（教练愤怒）：punctuationPauseScale=1.5 时，逗号停顿 0.18s、句号 0.375s。
/// 数据取自 StreamingAssets 的 dialogcontent 表原文（与正式表一致）。
/// </summary>
public class DialogVoiceAcceptanceTests
{
    private const float Cps = 30f;   // DialogManagerUI.typewriterSpeed 默认值

    private const string Content55 = "…<color=red>拳王骨裂</color>在重拳击倒了对手之后，还顺手打废了来拉架的3个裁判和12个粉丝，甚至门口的狗也被打的拉了一地。";
    private const string Content52 = "几年前我就找不到这东西了，我还以为早让人拿去擤鼻涕了。";
    private const string Content58 = "他已经退休了至少有3年，这段时间都够观众们互相打死几茬了，所以识货的粉丝再也找不到了，石头·球儿彻底接替了他的位置。";
    private const string Content40 = "哦哟！";                       // 1003001/40
    private const string Content75 = "好吧。";                       // 1003005/75
    private const string Content4 = "嘿，光屁股，你不是本地人吧。";   // 1001001/4

    private static char[] CharsOf(string raw)
    {
        // 去掉富文本标签，得到 TMP 实际会显示的字（与 characterInfo.character 对应）
        var sb = new System.Text.StringBuilder();
        bool inTag = false;
        foreach (char c in raw)
        {
            if (c == '<') { inTag = true; continue; }
            if (c == '>') { inTag = false; continue; }
            if (!inTag) sb.Append(c);
        }
        return sb.ToString().ToCharArray();
    }

    [TearDown]
    public void TearDown()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1f;
    }

    [Test]
    public void HippoProfile_At30Cps_PlaysEveryOtherCharacter()
    {
        var profile = UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterSoundProfile>(
            "Assets/Configs/Audio/CharacterSoundProfile.asset");
        Assert.IsNotNull(profile);
        var player = new DialogVoicePlayer();
        var starts = new List<int>();
        int index = 0;
        player.PlaySound = (id, volume, pitch) => starts.Add(index);
        Assert.IsTrue(player.BeginLine(profile, null, "talk", null, 0, true));

        for (index = 1; index <= 6; index++)
            player.OnCharactersRevealed(1, index / Cps);

        CollectionAssert.AreEqual(new[] { 1, 3, 5 }, starts);
        Assert.AreEqual(0.06f, profile.baseInterval, 1e-5f);
    }

    [Test]
    public void Content55_First100msFrame_OnlyEllipsis_Silent_ThenQianAndVoice()
    {
        char[] chars = CharsOf(Content55);
        Assert.AreEqual('…', chars[0], "内容 55 首字符应是省略号");
        Assert.AreEqual('拳', chars[1], "省略号后应是「拳」");

        DialogVoiceService.CurrentPunctuationPauseScale = 1f;
        var pacing = new TypewriterPacing();
        pacing.Reset();
        int total = chars.Length;
        int revealed = 0;

        // 第 1 帧 100ms（卡顿帧）：只能显示到「…」，且不得发声
        var s1 = pacing.Step(0.1f, Cps, revealed, total, chars, null);
        Assert.AreEqual(1, s1.Target, "首 100ms 帧只应显示到「…」");
        Assert.IsFalse(s1.FirstVisibleChar, "「…」不算有效文字，不得触发首字声");
        Assert.IsFalse(s1.TickVoice, "首字前不计时");
        Assert.AreEqual(0.30f, pacing.PauseRemaining, 1e-4f, "省略号停顿 0.30s × 1.0");
        revealed = s1.Target;

        // 停顿期间：不显示新字、不 Tick、不响
        int pausedFrames = 0;
        while (pacing.IsPaused)
        {
            var s = pacing.Step(0.1f, Cps, revealed, total, chars, null);
            Assert.AreEqual(revealed, s.Target, "停顿期间不得显示新字符");
            Assert.IsFalse(s.FirstVisibleChar);
            Assert.IsFalse(s.TickVoice, "停顿期间不得累计发声节奏");
            revealed = s.Target;
            pausedFrames++;
            Assert.Less(pausedFrames, 10, "停顿应在 0.30s 左右结束");
        }
        Assert.IsTrue(pausedFrames == 3 || pausedFrames == 4,
            "0.30s 停顿应为 3 个 100ms 帧（浮点残差最多多 1 帧），实际 " + pausedFrames);

        // 停顿结束后的第一帧：显示「拳」并触发首字声（当帧不重复 Tick）
        var s2 = pacing.Step(0.1f, Cps, revealed, total, chars, null);
        Assert.Greater(s2.Target, revealed, "停顿结束后应继续显示");
        Assert.AreEqual('拳', chars[revealed], "恢复显示的第一个字应是「拳」");
        Assert.IsTrue(s2.FirstVisibleChar, "「拳」出现当帧应触发首字声");
        Assert.IsFalse(s2.TickVoice, "首字当帧不得再 Tick（避免同帧响两次）");

        // 下一帧：进入正常节奏
        var s3 = pacing.Step(0.1f, Cps, s2.Target, total, chars, null);
        Assert.IsTrue(s3.TickVoice, "首字之后应开始按 deltaTime 驱动语音");
    }

    [Test]
    public void Content52_58_AngryScale1_5_PausesScaled()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1.5f;
        Assert.AreEqual(0.18f, TypewriterPacing.PunctuationPauseSeconds('，'), 1e-4f,
            "愤怒 1.5 倍率：逗号 0.12×1.5=0.18s");
        Assert.AreEqual(0.375f, TypewriterPacing.PunctuationPauseSeconds('。'), 1e-4f,
            "愤怒 1.5 倍率：句号 0.25×1.5=0.375s");

        foreach (string raw in new[] { Content52, Content58 })
        {
            char[] chars = CharsOf(raw);
            var pacing = new TypewriterPacing();
            pacing.Reset();
            int revealed = 0;
            var pauses = new List<float>();
            bool wasPaused = false;

            for (int guard = 0; guard < 5000 && revealed < chars.Length; guard++)
            {
                var s = pacing.Step(0.1f, Cps, revealed, chars.Length, chars, null);
                revealed = s.Target;
                bool pausedNow = pacing.IsPaused;
                if (pausedNow && !wasPaused) pauses.Add(pacing.PauseRemaining);   // 只记新进的停顿长度
                wasPaused = pausedNow;
            }

            Assert.Greater(pauses.Count, 0, "台词应至少出现一次标点停顿");
            foreach (float p in pauses)
                Assert.IsTrue(System.Math.Abs(p - 0.18f) < 1e-4f || System.Math.Abs(p - 0.375f) < 1e-4f,
                    "愤怒 1.5 倍率下只应出现 0.18s / 0.375s 停顿，实际 " + p);
            Assert.AreEqual(chars.Length, revealed, "整句应能显示完（停顿不会卡死）");
        }

        // 内容 58 同时含逗号与句号 → 两种停顿都应出现
        char[] c58 = CharsOf(Content58);
        var p58 = new TypewriterPacing();
        p58.Reset();
        int r58 = 0;
        bool gotComma = false, gotPeriod = false, wasPaused58 = false;
        for (int guard = 0; guard < 5000 && r58 < c58.Length; guard++)
        {
            var s = p58.Step(0.1f, Cps, r58, c58.Length, c58, null);
            r58 = s.Target;
            bool pausedNow = p58.IsPaused;
            if (pausedNow && !wasPaused58)
            {
                if (System.Math.Abs(p58.PauseRemaining - 0.18f) < 1e-4f) gotComma = true;
                if (System.Math.Abs(p58.PauseRemaining - 0.375f) < 1e-4f) gotPeriod = true;
            }
            wasPaused58 = pausedNow;
        }
        Assert.IsTrue(gotComma, "内容 58 应出现逗号停顿 0.18s");
        Assert.IsTrue(gotPeriod, "内容 58 应出现句号停顿 0.375s");
    }

    [Test]
    public void PauseStartedFlag_OnlyOnPauseEntry_Content52()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1.5f;
        char[] chars = CharsOf(Content52);
        var pacing = new TypewriterPacing();
        pacing.Reset();
        int revealed = 0, pauseStarts = 0, pausedSteps = 0;

        for (int guard = 0; guard < 5000 && revealed < chars.Length; guard++)
        {
            var s = pacing.Step(0.1f, Cps, revealed, chars.Length, chars, null);
            if (s.PauseStarted) pauseStarts++;
            if (pacing.IsPaused) pausedSteps++;
            revealed = s.Target;
        }

        // 内容 52：1 个逗号停顿 + 1 个句末句号停顿 → 只在进入停顿时各报一次
        Assert.AreEqual(2, pauseStarts, "PauseStarted 应只在进入停顿时为 true（逗号 + 句末）");
        Assert.Greater(pausedSteps, pauseStarts, "停顿会持续多帧，但 PauseStarted 只应报一次");
    }

    /// <summary>按 10ms 帧跑一句，返回是否跑完；out 首次显示（Target&gt;0）与每次进入停顿的时刻（秒）。</summary>
    private static bool RunPacing(string text, bool voice, out float tFirstVisible, out List<float> pauseTimes)
    {
        char[] chars = text.ToCharArray();
        var pacing = new TypewriterPacing();
        pacing.Reset();
        int revealed = 0; float t = 0f;
        tFirstVisible = -1f; pauseTimes = new List<float>();
        for (int i = 0; i < 5000; i++)
        {
            var s = pacing.Step(0.01f, Cps, revealed, chars.Length, chars, null, voice);
            t += 0.01f;
            if (tFirstVisible < 0f && s.Target > 0) tFirstVisible = t;
            if (s.PauseStarted) pauseTimes.Add(t);
            revealed = s.Target;
            if (revealed >= chars.Length && !pacing.IsPaused) return true;
        }
        return false;
    }

    [Test]
    public void ShortSegment_MinExpression_HoldsPunctuation_OnlyWhenVoice()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1f;

        Assert.IsTrue(RunPacing("好。", true, out float visOn, out var pauseOn));
        Assert.GreaterOrEqual(pauseOn[0] - visOn, 0.10f - 1e-3f, "有发声：极短段标点要等首字显示后 ≥100ms");

        Assert.IsTrue(RunPacing("好。", false, out float visOff, out var pauseOff));
        Assert.Less(pauseOff[0] - visOff, 0.06f, "无发声（旁白/静音/覆盖）：不套用最小表达时间");
    }

    [Test]
    public void ShortSegment_ThreeCharSegment_HasNoExtraHold()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1f;
        Assert.IsTrue(RunPacing("明白了。", true, out float visOn, out var pauseOn));
        Assert.IsTrue(RunPacing("明白了。", false, out float visOff, out var pauseOff));
        Assert.AreEqual(pauseOff[0] - visOff, pauseOn[0] - visOn, 1e-3f, "3 字段不算极短段，不应额外等待");
    }

    [Test]
    public void ShortSegment_ConsecutivePunctuation_OnlyFirstPunctuationHeld()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1f;
        Assert.IsTrue(RunPacing("什么？！", true, out float visOn, out var pOn));
        Assert.AreEqual(2, pOn.Count, "「？」「！」各一次停顿");
        Assert.GreaterOrEqual(pOn[0] - visOn, 0.10f - 1e-3f, "2 字段的首个标点要等满 100ms");
        Assert.IsTrue(RunPacing("什么？！", false, out float visOff, out var pOff));
        Assert.AreEqual(pOff.Count, pOn.Count);
        Assert.Less(pOn[0] - visOn, (pOff[0] - visOff) + 0.15f, "只多等了这一小段");
        // 连续标点：第二个「！」是空段，不再额外等 100ms（与无发声时同样紧接停顿）
        Assert.AreEqual(pOff[1] - pOff[0], pOn[1] - pOn[0], 1e-3f, "连续标点不能重复延长");
    }

    [Test]
    public void StutterFrame100ms_FirstCharAndPunctuationSameFrame_PunctuationDeferredToNextFrame()
    {
        DialogVoiceService.CurrentPunctuationPauseScale = 1f;

        foreach (var raw in new[] { Content40, Content75, Content4 })
        {
            char[] chars = CharsOf(raw);
            int punctIdx = -1;
            for (int i = 0; i < chars.Length; i++)
            {
                if ("，、,。！？!?….}".IndexOf(chars[i]) >= 0) { punctIdx = i; break; }
            }
            Assert.Greater(punctIdx, 0, raw + " 应有标点");

            var pacing = new TypewriterPacing();
            pacing.Reset();

            // 100ms 卡顿帧：cps=30 → 一帧原本要吃 3 个字，首字与标点同帧
            var s1 = pacing.Step(0.1f, Cps, 0, chars.Length, chars, null);
            Assert.IsTrue(s1.FirstVisibleChar, raw + " 首帧应触发首字");
            Assert.IsFalse(s1.PauseStarted, raw + " 首帧不能同时进入停顿（同帧起播即会被停声吞掉）");
            Assert.IsFalse(pacing.IsPaused, raw + " 首帧不应处于停顿");
            Assert.AreEqual(punctIdx, s1.Target, raw + " 首帧只显示到标点之前（标点推迟一帧）");
            Assert.IsFalse(s1.TickVoice, raw);

            var s2 = pacing.Step(0.1f, Cps, s1.Target, chars.Length, chars, null);
            Assert.IsTrue(s2.PauseStarted, raw + " 下一帧显示标点并进入停顿");
            Assert.AreEqual(punctIdx + 1, s2.Target, raw);
            Assert.IsFalse(s2.FirstVisibleChar, raw + " 首字只触发一次");
            Assert.IsFalse(s2.TickVoice, raw);
            Assert.IsTrue(pacing.IsPaused, raw);

            // 跑完：首字只触发一次、最后能 Complete
            int revealed = s2.Target; bool completed = false;
            for (int guard = 0; guard < 5000 && revealed < chars.Length; guard++)
            {
                var s = pacing.Step(0.1f, Cps, revealed, chars.Length, chars, null);
                Assert.IsFalse(s.FirstVisibleChar, raw + " 首字只触发一次");
                revealed = s.Target;
                if (s.Completed) { completed = true; break; }
            }
            Assert.IsTrue(completed || revealed >= chars.Length, raw + " 应能走完");
        }
    }
}
