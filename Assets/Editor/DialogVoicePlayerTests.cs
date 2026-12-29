using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// P6 对话音效播放核心单测（Round 39 B 规则：每有效文字一次发声机会 + 最短间隔 80ms）：
/// 旁白不响、-1 静音、特殊覆盖一次、无打字机句首一次、按字给机会且受最短间隔保护、
/// 同帧多字最多响一次、跳过不补播、避免连续重复、情绪倍率生效。
/// </summary>
public class DialogVoicePlayerTests
{
    private readonly List<Object> _cleanup = new List<Object>();
    private readonly List<(int id, float vol, float pitch)> _plays = new List<(int, float, float)>();

    private CharacterSoundProfile MakeProfile()
    {
        var p = CharacterSoundProfile.CreateDefault();
        p.baseSoundIds = new List<int> { 50001, 50002 };
        p.baseInterval = 0.1f;   // Round 39：baseInterval 现在是「最短发声间隔」
        p.defaultVolume = 0.8f;
        p.defaultPitch = 1f;
        _cleanup.Add(p);
        return p;
    }

    private EmotionPresets MakePresets()
    {
        var e = EmotionPresets.CreateDefault();
        _cleanup.Add(e);
        return e;
    }

    private DialogVoicePlayer MakePlayer(int seed = 1)
    {
        var pl = new DialogVoicePlayer(seed);
        pl.PlaySound = (id, vol, pitch) => _plays.Add((id, vol, pitch));
        return pl;
    }

    [SetUp]
    public void SetUp() => _plays.Clear();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in _cleanup) if (o != null) Object.DestroyImmediate(o);
        _cleanup.Clear();
    }

    [Test]
    public void Narrator_AndSilentOverride_DoNotPlay()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        Assert.IsFalse(pl.BeginLine(null, presets, "idle", null, 0, true), "旁白不启用按字发声");
        pl.OnCharactersRevealed(1, 0f);
        Assert.AreEqual(0, _plays.Count, "旁白不发声");

        Assert.IsFalse(pl.BeginLine(MakeProfile(), presets, "idle", null, -1, true));
        pl.OnCharactersRevealed(1, 0f);
        Assert.AreEqual(0, _plays.Count, "-1 静音");
        Assert.IsFalse(pl.IsActive);
    }

    [Test]
    public void SpecialOverride_PlaysEvenWithoutBaseProfile()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        // 无基础音色（旁白）但明确指定特殊音效 → 必须播放一次
        Assert.IsFalse(pl.BeginLine(null, presets, "idle", null, 50099, true));
        Assert.AreEqual(1, _plays.Count, "明确指定的特殊音效不能被「无基础音色」拦截");
        Assert.AreEqual(50099, _plays[0].id);
    }

    [Test]
    public void SpecialOverride_PlaysOnce_AndNoRhythm()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        Assert.IsFalse(pl.BeginLine(MakeProfile(), presets, "idle", null, 50099, true));
        Assert.AreEqual(1, _plays.Count);
        Assert.AreEqual(50099, _plays[0].id);
        pl.OnCharactersRevealed(5, 1f);
        Assert.AreEqual(1, _plays.Count, "特殊覆盖后不再有节奏音");
    }

    [Test]
    public void TypewriterOff_PlaysOnceAtLineStart()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        bool active = pl.BeginLine(MakeProfile(), presets, "idle", null, 0, false);
        Assert.IsFalse(active);
        Assert.AreEqual(1, _plays.Count, "无打字机：句首一次");
        Assert.IsTrue(_plays[0].id == 50001 || _plays[0].id == 50002);
        pl.OnCharactersRevealed(1, 1f);
        Assert.AreEqual(1, _plays.Count, "句首一次后不再响");
    }

    [Test]
    public void PerCharOpportunity_RequiresMinGap()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var prof = MakeProfile();   // baseInterval = 0.1 → 最短间隔 100ms

        Assert.IsTrue(pl.BeginLine(prof, presets, "idle", null, 0, true));
        Assert.AreEqual(0, _plays.Count, "打字机开启：BeginLine 不立刻响（等字出现）");

        pl.OnCharactersRevealed(1, 0.00f);
        Assert.AreEqual(1, _plays.Count, "第一个有效字：立即有机会 → 响");

        pl.OnCharactersRevealed(1, 0.05f);
        Assert.AreEqual(1, _plays.Count, "50ms 内再来字：不足最短间隔，这次机会作废（不补播）");

        pl.OnCharactersRevealed(1, 0.099f);
        Assert.AreEqual(1, _plays.Count, "99ms 仍不足最短间隔");

        pl.OnCharactersRevealed(1, 0.10f);
        Assert.AreEqual(2, _plays.Count, "≥100ms 再给机会 → 响");

        pl.OnCharactersRevealed(0, 5f);
        Assert.AreEqual(2, _plays.Count, "0 个有效字不给机会");
    }

    [Test]
    public void MultiCharFrame_PlaysAtMostOnce()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        pl.OnCharactersRevealed(12, 0f);
        Assert.AreEqual(1, _plays.Count, "同帧新增 12 个有效字也只响 1 声");

        pl.OnCharactersRevealed(12, 0.2f);
        Assert.AreEqual(2, _plays.Count, "下一帧再给机会且超过最短间隔 → 再响 1 声");
    }

    [Test]
    public void SkipBeforeFirstChar_NoPlay()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        pl.OnSkipped();
        pl.OnCharactersRevealed(1, 0f);
        Assert.AreEqual(0, _plays.Count, "跳过不补播（首字也不响）");
        Assert.IsFalse(pl.IsActive);
    }

    [Test]
    public void Skipped_DoesNotCatchUp()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        pl.OnCharactersRevealed(1, 0f);   // 响了一声
        pl.OnSkipped();                   // 玩家跳过
        pl.OnCharactersRevealed(1, 1f);   // 之后即使还有字机会也不响
        Assert.AreEqual(1, _plays.Count, "跳过不补播");
        Assert.IsFalse(pl.IsActive);
    }

    [Test]
    public void AvoidConsecutiveRepeat_WithTwoIds_Alternates()
    {
        var presets = MakePresets();
        var pl = MakePlayer(seed: 7);
        var prof = MakeProfile();
        prof.baseInterval = 0.0001f;

        pl.BeginLine(prof, presets, "idle", null, 0, true);
        for (int i = 0; i < 10; i++) pl.OnCharactersRevealed(1, i * 0.01f);

        Assert.AreEqual(10, _plays.Count);
        for (int i = 1; i < _plays.Count; i++)
            Assert.AreNotEqual(_plays[i - 1].id, _plays[i].id, "开启避免连续重复时相邻两次不能同号");
    }

    [Test]
    public void EmotionOverride_ChangesPitchAndVolume_BaseRemainsPerCharacter()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var prof = MakeProfile();   // defaultVolume 0.8, defaultPitch 1

        pl.BeginLine(prof, presets, "idle", "愤怒", 0, true);
        pl.OnCharactersRevealed(1, 0f);
        Assert.AreEqual(1, _plays.Count);
        // 音量 = 角色基础 0.8 × 愤怒 1.2（±8% 音量随机幅度）
        Assert.GreaterOrEqual(_plays[0].vol, 0.96f * 0.92f - 1e-4f);
        Assert.LessOrEqual(_plays[0].vol, 0.96f * 1.08f + 1e-4f);
        // 音调 = 角色基础 1.0 × 愤怒 1.1（±8% 音调随机幅度）
        Assert.GreaterOrEqual(_plays[0].pitch, 1.1f * 0.92f - 1e-4f);
        Assert.LessOrEqual(_plays[0].pitch, 1.1f * 1.08f + 1e-4f);
    }

    [Test]
    public void EmotionSpecialReplacement_PlaysOnceInsteadOfRhythm()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var prof = MakeProfile();
        prof.specialReplacements = new List<EmotionSoundOverride>
        {
            new EmotionSoundOverride { emotion = "愤怒", soundId = 50088 }
        };

        bool active = pl.BeginLine(prof, presets, "angry", null, 0, true);   // angry → 愤怒 → 替换音
        Assert.IsFalse(active);
        Assert.AreEqual(1, _plays.Count);
        Assert.AreEqual(50088, _plays[0].id);
        pl.OnCharactersRevealed(1, 1f);
        Assert.AreEqual(1, _plays.Count, "替换后不再有节奏音");
    }

    [Test]
    public void SegmentGuard_SkipsNewSoundNearPunctuation_AfterSegmentSounded()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var prof = MakeProfile();   // baseInterval 0.1

        Assert.IsTrue(pl.BeginLine(prof, presets, "idle", null, 0, true));
        pl.OnCharactersRevealed(1, 0.0f, float.PositiveInfinity);   // 本段第一声
        Assert.AreEqual(1, _plays.Count);

        pl.OnCharactersRevealed(1, 0.2f, 0.03f);                   // 本段已响过、距标点 30ms → 不追加
        Assert.AreEqual(1, _plays.Count, "距标点 <50ms 且本段已响过：不追加新声");

        pl.OnPunctuationPause();                                    // 进入下一发声段
        pl.OnCharactersRevealed(1, 0.4f, 0.03f);                   // 新段尚未响过 → 仍要响
        Assert.AreEqual(2, _plays.Count, "新发声段的第一次机会不受 50ms 保护限制");

        pl.OnCharactersRevealed(1, 0.6f, 0.2f);                    // 本段已响过但距标点 200ms → 正常响
        Assert.AreEqual(3, _plays.Count, "距标点 ≥50ms 正常追加");

        pl.OnCharactersRevealed(1, 0.8f, 0.049f);                  // 边界：49ms → 仍不追加
        Assert.AreEqual(3, _plays.Count, "49ms < 50ms 仍不追加");

        pl.OnCharactersRevealed(1, 1.0f, 0.05f);                   // 边界：50ms → 追加
        Assert.AreEqual(4, _plays.Count, "50ms 达到阈值 → 追加");
    }

    [Test]
    public void SegmentGuard_ResetsOnNewLine()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var prof = MakeProfile();
        pl.BeginLine(prof, presets, "idle", null, 0, true);
        pl.OnCharactersRevealed(1, 0f, float.PositiveInfinity);
        Assert.AreEqual(1, _plays.Count);

        pl.EndLine();
        pl.BeginLine(prof, presets, "idle", null, 0, true);
        pl.OnCharactersRevealed(1, 1f, 0.01f);
        Assert.AreEqual(2, _plays.Count, "换句后本段「已响过」清零，新句第一声即使距标点很近也要响");
    }

    [Test]
    public void StutterFirstFrame_NewVoiceCharCountDrivesOneSound()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var pacing = new TypewriterPacing();
        pacing.Reset();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        char[] chars = { '拳', '王' };

        // 100ms 卡顿帧（10 字/秒 → 本帧预算 1 字）：首字「拳」首次显示，NewVoiceCharCount = 1
        var s1 = pacing.Step(0.1f, 10f, 0, chars.Length, chars);
        Assert.AreEqual(1, s1.Target);
        Assert.IsTrue(s1.FirstVisibleChar, "首字出现帧 FirstVisibleChar 仍为 true");
        Assert.AreEqual(1, s1.NewVoiceCharCount, "首字帧 NewVoiceCharCount = 1");
        pl.OnCharactersRevealed(s1.NewVoiceCharCount, 0f);
        Assert.AreEqual(1, _plays.Count, "首字帧只响 1 声");

        // 下一帧：新增 1 个有效字「王」，时间 +0.1s → 超过最短间隔 → 响第 2 声
        var s2 = pacing.Step(0.1f, 10f, s1.Target, chars.Length, chars);
        Assert.AreEqual(2, s2.Target);
        Assert.AreEqual(1, s2.NewVoiceCharCount, "第二帧新增 1 个有效字");
        pl.OnCharactersRevealed(s2.NewVoiceCharCount, 0.1f);
        Assert.AreEqual(2, _plays.Count, "第二个有效字出现 → 响第 2 声");
    }

    [Test]
    public void EllipsisFirst_NewVoiceCharCountZero_ThenFirstCharAfterPause()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var pacing = new TypewriterPacing();
        pacing.Reset();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        char[] chars = { '…', '拳', '王', '…' };

        // 100ms 卡顿首帧：只显示「…」，不算有效文字
        var step = pacing.Step(0.1f, 30f, 0, chars.Length, chars);
        Assert.AreEqual(1, step.Target, "首帧必须截断到省略号，不能先显示「…拳王」");
        Assert.IsFalse(step.FirstVisibleChar, "省略号不算首个有效文字");
        Assert.AreEqual(0, step.NewVoiceCharCount, "只显示省略号时 NewVoiceCharCount = 0");
        Assert.AreEqual(0, _plays.Count, "首帧只显示省略号时保持静音");

        // 停顿 0.30s 期间：每帧都不推进显示、不给发声机会
        int guard = 0;
        while (pacing.IsPaused && guard++ < 10)
        {
            step = pacing.Step(0.1f, 30f, step.Target, chars.Length, chars);
            Assert.AreEqual(1, step.Target, "停顿期间不显示新字符");
            Assert.AreEqual(0, step.NewVoiceCharCount, "停顿期间 NewVoiceCharCount = 0");
        }
        Assert.IsFalse(pacing.IsPaused, "0.3s 后停顿应结束");
        Assert.AreEqual(0, _plays.Count, "整个停顿期间保持静音");

        // 停顿结束后第一帧：显示「拳」→ NewVoiceCharCount = 1
        step = pacing.Step(0.04f, 30f, step.Target, chars.Length, chars);
        Assert.AreEqual(2, step.Target, "停顿后下一帧显示「拳」");
        Assert.IsTrue(step.FirstVisibleChar, "「拳」是首个有效文字");
        Assert.AreEqual(1, step.NewVoiceCharCount, "首字「拳」NewVoiceCharCount = 1");
        pl.OnCharactersRevealed(step.NewVoiceCharCount, 1f);
        Assert.AreEqual(1, _plays.Count, "首字「拳」出现时只响 1 声");
    }
}
