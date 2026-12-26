using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class EmotionPreset
{
    public string name;
    public float intervalScale = 1f;   // 播放间隔倍率（×角色基础间隔）
    public float pitchScale = 1f;      // 音调倍率（×角色基础音调）
    public float volumeScale = 1f;     // 音量倍率（×角色基础音量）
    public float rhythmRandom = 0.1f;  // 节奏随机幅度（0..1）
    public float pitchRandom = 0.05f;         // 音调随机幅度（0..1）
    public float volumeRandom = 0.05f;        // 音量随机幅度（0..1）
    public float sentenceEndPitchScale = 1f;  // 句末音调变化（倍率，乘在基础音调上）
    public float sentenceEndVolumeScale = 1f; // 句末音量变化（倍率，乘在基础音量上）
    public float punctuationPauseScale = 1f;  // 标点停顿倍率（×基础间隔）
}

/// <summary>
/// 情绪预设（P6）：首版可调初始值（并非最终听感定稿），倍率一律以角色自身基础参数为基准。
/// 配置化：可在资产里改，不硬编码在播放逻辑。
/// </summary>
[CreateAssetMenu(menuName = "Hippo/Audio/Emotion Presets", fileName = "EmotionPresets")]
public class EmotionPresets : ScriptableObject
{
    public const string DefaultEmotion = "普通";

    public List<EmotionPreset> presets = new List<EmotionPreset>();

    /// <summary>按名字查情绪；找不到回落到「普通」并带上默认 1 倍参数。</summary>
    public EmotionPreset Find(string emotion)
    {
        if (!string.IsNullOrEmpty(emotion) && presets != null)
        {
            for (int i = 0; i < presets.Count; i++)
            {
                var p = presets[i];
                if (p != null && p.name == emotion) return p;
            }
        }
        if (presets != null)
        {
            for (int i = 0; i < presets.Count; i++)
                if (presets[i] != null && presets[i].name == DefaultEmotion) return presets[i];
        }
        return new EmotionPreset { name = DefaultEmotion };
    }

    /// <summary>首版初始值（文档 8.2 表）。</summary>
    public static EmotionPresets CreateDefault()
    {
        var e = CreateInstance<EmotionPresets>();
        e.presets = new List<EmotionPreset>
        {
            new EmotionPreset { name = "普通", intervalScale = 1.0f, pitchScale = 1.0f, volumeScale = 1.0f, rhythmRandom = 0.10f, pitchRandom = 0.05f, volumeRandom = 0.05f, sentenceEndPitchScale = 0.95f, sentenceEndVolumeScale = 0.85f, punctuationPauseScale = 1.0f },
            new EmotionPreset { name = "愤怒", intervalScale = 0.6f, pitchScale = 1.1f, volumeScale = 1.2f, rhythmRandom = 0.05f, pitchRandom = 0.08f, volumeRandom = 0.08f, sentenceEndPitchScale = 1.05f, sentenceEndVolumeScale = 1.1f, punctuationPauseScale = 0.8f },
            new EmotionPreset { name = "思考", intervalScale = 2.0f, pitchScale = 0.85f, volumeScale = 0.8f, rhythmRandom = 0.20f, pitchRandom = 0.06f, volumeRandom = 0.05f, sentenceEndPitchScale = 0.9f, sentenceEndVolumeScale = 0.85f, punctuationPauseScale = 1.2f },
            new EmotionPreset { name = "紧张", intervalScale = 0.8f, pitchScale = 1.15f, volumeScale = 0.9f, rhythmRandom = 0.40f, pitchRandom = 0.1f, volumeRandom = 0.08f, sentenceEndPitchScale = 1.02f, sentenceEndVolumeScale = 0.95f, punctuationPauseScale = 0.7f },
            new EmotionPreset { name = "疑惑", intervalScale = 1.2f, pitchScale = 1.05f, volumeScale = 1.0f, rhythmRandom = 0.15f, pitchRandom = 0.08f, volumeRandom = 0.06f, sentenceEndPitchScale = 1.08f, sentenceEndVolumeScale = 1.0f, punctuationPauseScale = 1.1f },
            new EmotionPreset { name = "虚弱", intervalScale = 1.8f, pitchScale = 0.85f, volumeScale = 0.6f, rhythmRandom = 0.25f, pitchRandom = 0.04f, volumeRandom = 0.04f, sentenceEndPitchScale = 0.85f, sentenceEndVolumeScale = 0.7f, punctuationPauseScale = 1.3f },
            new EmotionPreset { name = "兴奋", intervalScale = 0.7f, pitchScale = 1.2f, volumeScale = 1.1f, rhythmRandom = 0.10f, pitchRandom = 0.08f, volumeRandom = 0.08f, sentenceEndPitchScale = 1.06f, sentenceEndVolumeScale = 1.1f, punctuationPauseScale = 0.7f },
            new EmotionPreset { name = "悲伤", intervalScale = 1.5f, pitchScale = 0.9f, volumeScale = 0.75f, rhythmRandom = 0.15f, pitchRandom = 0.05f, volumeRandom = 0.05f, sentenceEndPitchScale = 0.88f, sentenceEndVolumeScale = 0.8f, punctuationPauseScale = 1.2f },
        };
        return e;
    }
}

/// <summary>把「角色基础参数 × 情绪倍率 × 随机幅度」算成一次对话音效的实际间隔/音调/音量。</summary>
public static class CharacterSoundCalculator
{
    /// <summary>roll01：0..1 的随机数（由调用方自带独立随机源，不污染全局 Unity Random 序列）。</summary>
    public static float Interval(CharacterSoundProfile profile, EmotionPreset preset, float roll01)
    {
        float baseInterval = profile != null ? profile.baseInterval : 0.08f;
        float scale = preset != null ? preset.intervalScale : 1f;
        float rand = preset != null ? preset.rhythmRandom : 0f;
        float jitter = 1f + ((roll01 * 2f) - 1f) * Mathf.Clamp01(rand);
        return Mathf.Max(0.01f, baseInterval * scale * jitter);
    }

    /// <summary>roll01=0.5 时随机幅度不生效（中性）；0..1 由调用方独立随机源提供。</summary>
    public static float Pitch(CharacterSoundProfile profile, EmotionPreset preset, float roll01 = 0.5f)
    {
        float basePitch = (profile != null ? profile.defaultPitch : 1f) * (preset != null ? preset.pitchScale : 1f);
        float rand = preset != null ? preset.pitchRandom : 0f;
        return basePitch * (1f + ((roll01 * 2f) - 1f) * Mathf.Clamp01(rand));
    }

    public static float Volume(CharacterSoundProfile profile, EmotionPreset preset, float roll01 = 0.5f)
    {
        float baseVolume = (profile != null ? profile.defaultVolume : 1f) * (preset != null ? preset.volumeScale : 1f);
        float rand = preset != null ? preset.volumeRandom : 0f;
        return baseVolume * (1f + ((roll01 * 2f) - 1f) * Mathf.Clamp01(rand));
    }

    /// <summary>句末音调/音量（在基础×情绪之上再乘句末变化倍率）。</summary>
    public static float SentenceEndPitch(CharacterSoundProfile profile, EmotionPreset preset)
        => (profile != null ? profile.defaultPitch : 1f) * (preset != null ? preset.pitchScale : 1f)
           * (preset != null ? preset.sentenceEndPitchScale : 1f);

    public static float SentenceEndVolume(CharacterSoundProfile profile, EmotionPreset preset)
        => (profile != null ? profile.defaultVolume : 1f) * (preset != null ? preset.volumeScale : 1f)
           * (preset != null ? preset.sentenceEndVolumeScale : 1f);

    /// <summary>标点处的停顿（×基础间隔）。</summary>
    public static float PunctuationPause(float baseInterval, EmotionPreset preset)
        => Mathf.Max(0f, baseInterval * (preset != null ? preset.punctuationPauseScale : 1f));
}
