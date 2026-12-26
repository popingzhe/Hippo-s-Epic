using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class EmotionNameMapping
{
    public string animState;   // 现有 dialogcontent 的 statename1 / statename2（idle/talk/angry/think1...）
    public string emotion;     // 对应情绪名（EmotionPresets 里的 name）
}

[Serializable]
public class EmotionSoundOverride
{
    public string emotion;     // 情绪名（愤怒/思考/...）
    public int soundId;        // 该情绪下替换使用的特殊音效编号（0 = 不替换）
}

/// <summary>
/// 角色基础音色配置（P6）：一个角色（或一组复用角色）一份。
/// 内容：基础音效编号列表、默认音量/音调、基础播放间隔、表情→情绪映射、情绪特殊音效替换、是否避免连续重复。
/// </summary>
[CreateAssetMenu(menuName = "Hippo/Audio/Character Sound Profile", fileName = "CharacterSoundProfile")]
public class CharacterSoundProfile : ScriptableObject
{
    public int profileId;
    public string displayName;

    public List<int> baseSoundIds = new List<int>();
    public float defaultVolume = 1f;
    public float defaultPitch = 1f;
    public float baseInterval = 0.08f;

    public List<EmotionNameMapping> emotionMap = new List<EmotionNameMapping>();
    public List<EmotionSoundOverride> specialReplacements = new List<EmotionSoundOverride>();
    public bool avoidConsecutiveRepeat = true;

    /// <summary>表情动画状态 → 情绪名；未配置的一律回落到「普通」。</summary>
    public string ResolveEmotion(string animState)
    {
        if (!string.IsNullOrEmpty(animState) && emotionMap != null)
        {
            for (int i = 0; i < emotionMap.Count; i++)
            {
                var m = emotionMap[i];
                if (m != null && m.animState == animState && !string.IsNullOrEmpty(m.emotion))
                    return m.emotion;
            }
        }
        return EmotionPresets.DefaultEmotion;
    }

    /// <summary>情绪名 → 该情绪要替换的特殊音效编号；0 = 不做替换。</summary>
    public int FindSpecialReplacement(string emotion)
    {
        if (string.IsNullOrEmpty(emotion) || specialReplacements == null) return 0;
        for (int i = 0; i < specialReplacements.Count; i++)
        {
            var r = specialReplacements[i];
            if (r != null && r.emotion == emotion) return r.soundId;
        }
        return 0;
    }

    /// <summary>新建一份带默认表情映射的空白音色（idle/talk/talk2 → 普通，angry → 愤怒，think1 → 思考）。</summary>
    public static CharacterSoundProfile CreateDefault(int profileId = 0)
    {
        var p = CreateInstance<CharacterSoundProfile>();
        p.profileId = profileId;
        p.emotionMap = new List<EmotionNameMapping>
        {
            new EmotionNameMapping { animState = "idle", emotion = EmotionPresets.DefaultEmotion },
            new EmotionNameMapping { animState = "talk", emotion = EmotionPresets.DefaultEmotion },
            new EmotionNameMapping { animState = "talk2", emotion = EmotionPresets.DefaultEmotion },
            new EmotionNameMapping { animState = "angry", emotion = "愤怒" },
            new EmotionNameMapping { animState = "think1", emotion = "思考" },
        };
        return p;
    }
}
