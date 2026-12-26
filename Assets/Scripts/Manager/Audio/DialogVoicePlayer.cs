using System;
using UnityEngine;

/// <summary>
/// P6 对话音效播放核心（与 UI/打字机解耦，可单测）：
/// · 只有当前说话角色发声，旁白（profile=null）不发声
/// · -1 = 静音；>0 = 特殊音效一次，替代常规节奏
/// · 情绪覆盖/表情映射 → 情绪预设 → 与角色基础参数相乘
/// · 打字机开启时按间隔触发（一次只补一个，不集中补播）；关闭时句首触发一次
/// · 跳过不补播；换句/结束清理状态
/// </summary>
public class DialogVoicePlayer
{
    private CharacterSoundProfile _profile;
    private EmotionPreset _preset;
    private bool _active;
    private float _timer;
    private float _progress;   // 0..1 有效文字显示进度（TypewriterEffect 每帧传入；句末渐变用）
    private float _interval = 0.08f;
    private int _lastSoundId;
    private bool _firstCharPlayed;
    private readonly System.Random _rng;

    /// <summary>(soundId, volumeScale, pitchScale)。由表现层接到 AudioManager（对话专用通道）。</summary>
    public Action<int, float, float> PlaySound;

    public bool IsActive => _active;

    /// <summary>打字机显示进度（0..1）。句末渐变按进度而非 Completed：短句/大帧也生效，不额外补响。</summary>
    public void SetProgress(float progress)
    {
        _progress = Mathf.Clamp01(progress);
    }

    public DialogVoicePlayer(int seed = 0)
    {
        _rng = new System.Random(seed);
    }

    /// <summary>开始一条台词。返回该句是否启用「按间隔」的节奏发声。</summary>
    public bool BeginLine(CharacterSoundProfile profile, EmotionPresets presets,
        string animState, string emotionOverride, int dialogSfxOverride, bool typewriterEnabled)
    {
        // 换句：清理上一句
        _active = false;
        _timer = 0f;
        _lastSoundId = 0;
        _firstCharPlayed = false;
        _profile = profile;
        _preset = null;

        if (dialogSfxOverride < 0) return false;            // 显式静音

        if (dialogSfxOverride > 0)                         // 特殊台词覆盖：先于「有无基础音色」判断，只响这一次
        {
            Play(dialogSfxOverride, 1f, 1f);
            return false;
        }

        if (profile == null) return false;                 // 旁白 / 无音色 → 不发声

        string emotion = !string.IsNullOrEmpty(emotionOverride) ? emotionOverride : profile.ResolveEmotion(animState);
        _preset = presets != null ? presets.Find(emotion) : new EmotionPreset { name = emotion };

        int special = profile.FindSpecialReplacement(emotion);
        if (special > 0)                                   // 情绪特殊替换：只响这一次
        {
            Play(special, 1f, 1f);
            return false;
        }

        if (profile.baseSoundIds == null || profile.baseSoundIds.Count == 0) return false;

        _active = true;
        _timer = 0f;

        // 每次发声后只抽一次间隔（不在 Tick 里每帧重新抽随机）
        _interval = CharacterSoundCalculator.Interval(_profile, _preset, NextRoll());

        if (!typewriterEnabled)
        {
            PlayTick();                                    // 无打字机：句首一次
            _active = false;
            return false;
        }

        return true;
    }

    /// <summary>
    /// 打字机首次显示「有效文字」（非空格/换行/富文本标签）时调用：
    /// 立即触发本句第一次发声，避免短台词（2 个字约 67ms 就显示完）等不到间隔而漏音；
    /// 之后照常按间隔发声。
    /// </summary>
    public void NotifyFirstVisibleChar()
    {
        if (!_active || _profile == null || _firstCharPlayed) return;

        _firstCharPlayed = true;
        _timer = 0f;
        PlayTick();
        _interval = CharacterSoundCalculator.Interval(_profile, _preset, NextRoll());
    }

    /// <summary>打字机每帧调用。累计达到间隔才响一次，且一次只响一个（落下多帧也不集中补播）。</summary>
    public void Tick(float deltaTime)
    {
        if (!_active || _profile == null || deltaTime <= 0f) return;

        _timer += deltaTime;
        if (_timer < _interval) return;

        _timer = 0f;    // 不累积欠账
        PlayTick();
        _interval = CharacterSoundCalculator.Interval(_profile, _preset, NextRoll());   // 下一次间隔发声后抽一次
    }

    /// <summary>打字机被跳过 / 立即显示：不补播，只停本句节奏。</summary>
    public void OnSkipped()
    {
        _active = false;
        _timer = 0f;
    }

    /// <summary>台词结束 / 关闭窗口：清理。</summary>
    public void EndLine()
    {
        _active = false;
        _timer = 0f;
        _progress = 0f;
        _firstCharPlayed = false;
        _profile = null;
        _preset = null;
    }

    private float NextRoll() => (float)_rng.NextDouble();

    private void PlayTick()
    {
        var ids = _profile.baseSoundIds;
        int idx = _rng.Next(ids.Count);

        if (_profile.avoidConsecutiveRepeat && ids.Count > 1)
        {
            for (int i = 0; i < ids.Count; i++)
            {
                int cand = ids[(idx + i) % ids.Count];
                if (cand != _lastSoundId)
                {
                    idx = (idx + i) % ids.Count;
                    break;
                }
            }
        }

        int id = ids[idx];
        _lastSoundId = id;

        float vol = CharacterSoundCalculator.Volume(_profile, _preset, NextRoll());
        float pitch = CharacterSoundCalculator.Pitch(_profile, _preset, NextRoll());

        // 句末渐变：有效文字进度 >=80% 起向句末倍率线性过渡（短句在高帧率下进度一步到位也生效）
        float blend = Mathf.Clamp01((_progress - 0.8f) / 0.2f);
        if (blend > 0f && _preset != null)
        {
            vol = Mathf.Lerp(vol, CharacterSoundCalculator.SentenceEndVolume(_profile, _preset), blend);
            pitch = Mathf.Lerp(pitch, CharacterSoundCalculator.SentenceEndPitch(_profile, _preset), blend);
        }
        Play(id, vol, pitch);
    }

    private void Play(int soundId, float volume, float pitch)
    {
        if (soundId <= 0) return;
        PlaySound?.Invoke(soundId, volume, pitch);
    }
}
