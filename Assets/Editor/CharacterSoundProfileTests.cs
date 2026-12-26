using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// P6 对话音色数据层单测：表情→情绪映射、情绪预设初始值、特殊情绪替换、倍率以角色基础为基准。
/// </summary>
public class CharacterSoundProfileTests
{
    private readonly List<Object> _cleanup = new List<Object>();

    [TearDown]
    public void TearDown()
    {
        foreach (Object o in _cleanup) if (o != null) Object.DestroyImmediate(o);
        _cleanup.Clear();
    }

    [Test]
    public void DefaultAssets_Exist_WithEightPresetsAndEmotionMap()
    {
        var e = UnityEditor.AssetDatabase.LoadAssetAtPath<EmotionPresets>("Assets/Configs/Audio/EmotionPresets.asset");
        Assert.IsNotNull(e, "默认 EmotionPresets.asset 应存在");
        Assert.AreEqual(8, e.presets.Count, "八种情绪预设");
        Assert.AreEqual(0.6f, e.Find("愤怒").intervalScale, 1e-4f);
        Assert.AreEqual(0.8f, e.Find("愤怒").punctuationPauseScale, 1e-4f);

        var p = UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterSoundProfile>("Assets/Configs/Audio/CharacterSoundProfile.asset");
        Assert.IsNotNull(p, "默认 CharacterSoundProfile.asset 应存在");
        Assert.AreEqual(1, p.profileId);
        Assert.AreEqual("愤怒", p.ResolveEmotion("angry"), "模板应带默认表情映射");
        Assert.AreEqual("思考", p.ResolveEmotion("think1"));
        Assert.AreEqual("普通", p.ResolveEmotion("talk"));
    }

    [Test]
    public void DefaultEmotionPresets_MatchPlanTable()
    {
        var e = EmotionPresets.CreateDefault();
        _cleanup.Add(e);

        Assert.AreEqual(8, e.presets.Count);
        var angry = e.Find("愤怒");
        Assert.AreEqual(0.6f, angry.intervalScale, 1e-4f);
        Assert.AreEqual(1.1f, angry.pitchScale, 1e-4f);
        Assert.AreEqual(1.2f, angry.volumeScale, 1e-4f);
        Assert.AreEqual(0.05f, angry.rhythmRandom, 1e-4f);

        var think = e.Find("思考");
        Assert.AreEqual(2.0f, think.intervalScale, 1e-4f);

        var normal = e.Find("普通");
        Assert.AreEqual(1.0f, normal.intervalScale, 1e-4f);

        // 未配置的情绪 → 回落「普通」
        var unknown = e.Find("不存在的情绪");
        Assert.AreEqual("普通", unknown.name);
        Assert.AreEqual(1.0f, unknown.intervalScale, 1e-4f);
    }

    [Test]
    public void Profile_AnimStateToEmotion_DefaultsAndFallback()
    {
        var p = CharacterSoundProfile.CreateDefault(7);
        _cleanup.Add(p);

        Assert.AreEqual("普通", p.ResolveEmotion("idle"));
        Assert.AreEqual("普通", p.ResolveEmotion("talk"));
        Assert.AreEqual("普通", p.ResolveEmotion("talk2"));
        Assert.AreEqual("愤怒", p.ResolveEmotion("angry"));
        Assert.AreEqual("思考", p.ResolveEmotion("think1"));
        Assert.AreEqual("普通", p.ResolveEmotion("未配置状态"));
        Assert.AreEqual("普通", p.ResolveEmotion(null));
        Assert.AreEqual(7, p.profileId);
        Assert.IsTrue(p.avoidConsecutiveRepeat);
    }

    [Test]
    public void Profile_SpecialReplacement_Lookup()
    {
        var p = CharacterSoundProfile.CreateDefault();
        _cleanup.Add(p);
        p.specialReplacements = new List<EmotionSoundOverride>
        {
            new EmotionSoundOverride { emotion = "愤怒", soundId = 30010 },
            new EmotionSoundOverride { emotion = "悲伤", soundId = 0 },   // 0 = 不替换
        };

        Assert.AreEqual(30010, p.FindSpecialReplacement("愤怒"));
        Assert.AreEqual(0, p.FindSpecialReplacement("悲伤"));
        Assert.AreEqual(0, p.FindSpecialReplacement("思考"));
        Assert.AreEqual(0, p.FindSpecialReplacement(null));
    }

    [Test]
    public void Calculator_UsesCharacterBaseTimesEmotion_NotGlobalConstants()
    {
        var presets = EmotionPresets.CreateDefault();
        _cleanup.Add(presets);

        var alice = CharacterSoundProfile.CreateDefault();
        alice.baseInterval = 0.05f; alice.defaultPitch = 0.9f; alice.defaultVolume = 0.8f;
        var bob = CharacterSoundProfile.CreateDefault();
        bob.baseInterval = 0.12f; bob.defaultPitch = 1.2f; bob.defaultVolume = 1.0f;
        _cleanup.Add(alice); _cleanup.Add(bob);

        var angry = presets.Find("愤怒");

        // roll=0.5 → jitter 恰好 1 → 间隔 = 角色基础 × 情绪倍率
        Assert.AreEqual(0.05f * 0.6f, CharacterSoundCalculator.Interval(alice, angry, 0.5f), 1e-5f);
        Assert.AreEqual(0.12f * 0.6f, CharacterSoundCalculator.Interval(bob, angry, 0.5f), 1e-5f);
        Assert.AreNotEqual(CharacterSoundCalculator.Interval(alice, angry, 0.5f),
            CharacterSoundCalculator.Interval(bob, angry, 0.5f), "不同角色的节奏必须能区分");

        Assert.AreEqual(0.9f * 1.1f, CharacterSoundCalculator.Pitch(alice, angry), 1e-5f);
        Assert.AreEqual(1.2f * 1.1f, CharacterSoundCalculator.Pitch(bob, angry), 1e-5f);
        Assert.AreEqual(0.8f * 1.2f, CharacterSoundCalculator.Volume(alice, angry), 1e-5f);

        // roll=0..1 的随机幅度范围内（愤怒 rhythmRandom=0.05 → ±5%）
        float lo = CharacterSoundCalculator.Interval(alice, angry, 0f);
        float hi = CharacterSoundCalculator.Interval(alice, angry, 1f);
        Assert.AreEqual(0.05f * 0.6f * 0.95f, lo, 1e-5f);
        Assert.AreEqual(0.05f * 0.6f * 1.05f, hi, 1e-5f);
    }

    [Test]
    public void EmotionExtras_RandomPitchVolume_SentenceEnd_Punctuation()
    {
        var presets = EmotionPresets.CreateDefault();
        _cleanup.Add(presets);
        var angry = presets.Find("愤怒");
        var prof = CharacterSoundProfile.CreateDefault();
        _cleanup.Add(prof);

        // 音调随机幅度 ±8%（愤怒）
        Assert.AreEqual(1.1f * 0.92f, CharacterSoundCalculator.Pitch(prof, angry, 0f), 1e-4f);
        Assert.AreEqual(1.1f * 1.08f, CharacterSoundCalculator.Pitch(prof, angry, 1f), 1e-4f);
        Assert.AreEqual(1.1f, CharacterSoundCalculator.Pitch(prof, angry), 1e-4f, "默认 roll=0.5 为中性值");
        // 音量随机幅度 ±8%
        Assert.AreEqual(1.2f * 0.92f, CharacterSoundCalculator.Volume(prof, angry, 0f), 1e-4f);
        // 句末变化曲线
        Assert.AreEqual(1.1f * 1.05f, CharacterSoundCalculator.SentenceEndPitch(prof, angry), 1e-4f);
        Assert.AreEqual(1.2f * 1.10f, CharacterSoundCalculator.SentenceEndVolume(prof, angry), 1e-4f);
        // 标点停顿倍率（愤怒 0.8）
        Assert.AreEqual(0.1f * 0.8f, CharacterSoundCalculator.PunctuationPause(0.1f, angry), 1e-4f);
    }
}
