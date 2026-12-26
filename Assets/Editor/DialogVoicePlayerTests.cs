using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// P6 对话音效播放核心单测：旁白不响、-1 静音、特殊覆盖一次、无打字机句首一次、
/// 打字机按间隔且不集中补播、跳过不补播、避免连续重复、情绪倍率生效。
/// </summary>
public class DialogVoicePlayerTests
{
    private readonly List<Object> _cleanup = new List<Object>();
    private readonly List<(int id, float vol, float pitch)> _plays = new List<(int, float, float)>();

    private CharacterSoundProfile MakeProfile()
    {
        var p = CharacterSoundProfile.CreateDefault();
        p.baseSoundIds = new List<int> { 50001, 50002 };
        p.baseInterval = 0.1f;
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

        Assert.IsFalse(pl.BeginLine(null, presets, "idle", null, 0, true), "旁白不启用节奏");
        pl.Tick(1f);
        Assert.AreEqual(0, _plays.Count, "旁白不发声");

        Assert.IsFalse(pl.BeginLine(MakeProfile(), presets, "idle", null, -1, true));
        pl.Tick(1f);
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
        pl.Tick(1f);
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
        pl.Tick(1f);
        Assert.AreEqual(1, _plays.Count, "句首一次后不再响");
    }

    [Test]
    public void Typewriter_TicksByInterval_NoBurstOnHugeDelta()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        Assert.IsTrue(pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true));
        Assert.AreEqual(0, _plays.Count, "打字机开启：句首不立刻响（等间隔）");

        pl.Tick(1f);   // 大 delta（比如卡顿/快进）
        Assert.AreEqual(1, _plays.Count, "大 delta 只补一个，不集中补播");
        pl.Tick(0.001f);
        Assert.AreEqual(1, _plays.Count, "刚响过不立刻再响");
    }

    [Test]
    public void FirstVisibleChar_TriggersImmediately_Once_ThenInterval()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var prof = MakeProfile();   // baseInterval 0.1

        Assert.IsTrue(pl.BeginLine(prof, presets, "idle", null, 0, true));
        Assert.AreEqual(0, _plays.Count);

        pl.NotifyFirstVisibleChar();   // 首个有效字出现 → 立即响（短台词不会漏音）
        Assert.AreEqual(1, _plays.Count, "首个有效字出现时立即发声");

        pl.NotifyFirstVisibleChar();   // 重复通知不重复响
        Assert.AreEqual(1, _plays.Count);

        pl.Tick(0.001f);
        Assert.AreEqual(1, _plays.Count, "刚发过声，未到间隔不再响");

        pl.Tick(1f);
        Assert.AreEqual(2, _plays.Count, "之后回到间隔节奏，大 delta 也只补一个");
    }

    [Test]
    public void FirstVisibleChar_AfterSkip_DoesNotPlay()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        pl.OnSkipped();
        pl.NotifyFirstVisibleChar();
        pl.Tick(1f);

        Assert.AreEqual(0, _plays.Count, "跳过不补播（首字也不响）");
        Assert.IsFalse(pl.IsActive);
    }

    [Test]
    public void Skipped_DoesNotCatchUp()
    {
        var presets = MakePresets();
        var pl = MakePlayer();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        pl.Tick(0.05f);             // 没到间隔
        pl.OnSkipped();             // 玩家跳过
        pl.Tick(1f);
        Assert.AreEqual(0, _plays.Count, "跳过不补播");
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
        for (int i = 0; i < 10; i++) pl.Tick(0.01f);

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
        pl.Tick(1f);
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
        pl.Tick(1f);
        Assert.AreEqual(1, _plays.Count, "替换后不再有节奏音");
    }

    [Test]
    public void FirstVisibleCharFrame_SkipsVoiceTick_EvenOnStutterFrame()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var pacing = new TypewriterPacing();
        pacing.Reset();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        char[] chars = { '拳', '王' };

        // 100ms 卡顿帧（10 字/秒 → 本帧预算 1 字）：首字「拳」首次显示，该帧只发首字声，不 Tick
        var step = pacing.Step(0.1f, 10f, 0, chars.Length, chars);
        Assert.AreEqual(1, step.Target);
        Assert.IsTrue(step.FirstVisibleChar, "首字出现帧要触发首字回调");
        Assert.IsFalse(step.TickVoice, "首字出现帧不能同时 Tick 语音");
        if (step.FirstVisibleChar) pl.NotifyFirstVisibleChar();
        if (step.TickVoice) pl.Tick(0.1f);
        Assert.AreEqual(1, _plays.Count, "首字帧即使 delta 很大也只响 1 声");

        // 后续帧恢复按 deltaTime 累计节奏
        step = pacing.Step(0.1f, 10f, step.Target, chars.Length, chars);
        Assert.IsFalse(step.FirstVisibleChar);
        Assert.IsTrue(step.TickVoice);
        if (step.TickVoice) pl.Tick(1f);
        Assert.AreEqual(2, _plays.Count, "之后每帧按间隔触发且大 delta 只补一个");
    }

    [Test]
    public void EllipsisFirstFrame_TruncatesAtPunctuation_Pauses_ThenFirstCharTriggers()
    {
        var presets = MakePresets();
        var pl = MakePlayer();
        var pacing = new TypewriterPacing();
        pacing.Reset();

        pl.BeginLine(MakeProfile(), presets, "idle", null, 0, true);
        char[] chars = { '…', '拳', '王', '…' };

        // 100ms 卡顿首帧：新字符逐个扫描，遇到省略号立即截断，只显示「…」
        var step = pacing.Step(0.1f, 30f, 0, chars.Length, chars);
        Assert.AreEqual(1, step.Target, "首帧必须截断到省略号，不能先显示「…拳王」");
        Assert.IsFalse(step.FirstVisibleChar, "省略号不算首个有效文字");
        Assert.IsFalse(step.TickVoice, "只显示省略号时静音且不累计语音");
        if (step.FirstVisibleChar) pl.NotifyFirstVisibleChar();
        if (step.TickVoice) pl.Tick(0.1f);
        Assert.AreEqual(0, _plays.Count, "首帧只显示省略号时保持静音");

        // 停顿 0.30s 期间：每帧都不推进显示、不 Tick 语音
        int guard = 0;
        while (pacing.IsPaused && guard++ < 10)
        {
            step = pacing.Step(0.1f, 30f, step.Target, chars.Length, chars);
            Assert.AreEqual(1, step.Target, "停顿期间不显示新字符");
            Assert.IsFalse(step.TickVoice, "停顿期间不累计语音");
            if (step.FirstVisibleChar) pl.NotifyFirstVisibleChar();
            if (step.TickVoice) pl.Tick(0.1f);
        }
        Assert.IsFalse(pacing.IsPaused, "0.3s 后停顿应结束");
        Assert.AreEqual(0, _plays.Count, "整个停顿期间保持静音");

        // 停顿结束后下一帧显示「拳」并触发首字声（该帧不 Tick）
        step = pacing.Step(0.04f, 30f, step.Target, chars.Length, chars);
        Assert.AreEqual(2, step.Target, "停顿后下一帧显示「拳」");
        Assert.IsTrue(step.FirstVisibleChar, "「拳」是首个有效文字");
        Assert.IsFalse(step.TickVoice, "首字帧不 Tick");
        if (step.FirstVisibleChar) pl.NotifyFirstVisibleChar();
        if (step.TickVoice) pl.Tick(0.04f);
        Assert.AreEqual(1, _plays.Count, "首字「拳」出现时只响 1 声");
    }
}
