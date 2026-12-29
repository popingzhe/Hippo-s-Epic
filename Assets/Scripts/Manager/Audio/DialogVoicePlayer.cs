using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P6 对话音效播放核心（与 UI/打字机解耦，可单测）：
/// · 只有当前说话角色发声，旁白（profile=null）不发声
/// · -1 = 静音；>0 = 特殊音效一次，替代常规节奏
/// · 情绪覆盖/表情映射 → 情绪预设 → 与角色基础参数相乘
/// · 打字机开启时「按字」驱动（Round 39 B 规则）：每个有效文字出现给一次发声机会，
///   距上次发声 ≥ 最短间隔（profile.baseInterval，默认 0.08s）才响；不足则这次机会作废（不排队、不补播）
/// · D 规则：本段已响过且距下一标点 <50ms → 不追加（让上一声自然收尾）
/// · 打字机关闭时句首触发一次；跳过不补播；换句/结束清理状态
/// </summary>
public class DialogVoicePlayer
{
    private CharacterSoundProfile _profile;
    private EmotionPreset _preset;
    private bool _active;
    private float _progress;   // 0..1 有效文字显示进度（TypewriterEffect 每帧传入；句末渐变用）
    private float _minGap = 0.08f;   // 最短发声间隔（= 角色 baseInterval；按字驱动不再乘情绪倍率/抖动）
    private float _lastPlayTime = float.NegativeInfinity;
    private int _lastSoundId;
    private bool _segmentSounded;   // 本发声段（上个标点之后）是否已经响过（D 规则：不追加标点前残声）
    private float _realWindow = float.PositiveInfinity;   // LR：含 D 短句 hold 的真实「到下一个标点」窗口
    private readonly System.Random _rng;

    /// <summary>查对话音素材实际时长（秒）；0 = 未知（退回随机选材）。由 DialogVoiceService 接 AudioClipLoader。</summary>
    public Func<int, float> ClipLengthProvider;

    /// <summary>距下一个标点不足这个秒数时，本段已响过就不再追加新声（让上一声自然收尾）。</summary>
    public const float PrePunctuationGuardSeconds = 0.05f;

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

    /// <summary>开始一条台词。返回该句是否启用「按字」发声（打字机开启且有基础音色）。</summary>
    public bool BeginLine(CharacterSoundProfile profile, EmotionPresets presets,
        string animState, string emotionOverride, int dialogSfxOverride, bool typewriterEnabled)
    {
        // 换句：清理上一句
        _active = false;
        _lastSoundId = 0;
        _lastPlayTime = float.NegativeInfinity;
        _segmentSounded = false;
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
        _minGap = Mathf.Max(0f, profile.baseInterval);      // 最短间隔来自角色基础间隔（不再乘情绪 intervalScale / 抖动）

        if (!typewriterEnabled)
        {
            PlayTick();                                    // 无打字机：句首一次
            _active = false;
            return false;
        }

        return true;
    }

    /// <summary>
    /// 打字机本帧新显示的有效文字数（TypewriterPacing.NewVoiceCharCount）→ 每个有效文字给一次发声机会。
    /// 距上次发声 ≥ 最短间隔才响；不足则这次机会作废（不排队、不补播）。同帧调用一次 → 最多响一次。
    /// time 只用于比较最短间隔，本身不产生播放请求。
    /// timeToNextPunctuation：距下一个标点停顿的估算秒数——本段已响过且不到 PrePunctuationGuardSeconds 时
    /// 不再追加新声（否则新声刚起播就被标点停声截掉，上一声也留不住完整尾巴）。
    /// </summary>
    public void OnCharactersRevealed(int count, float time, float timeToNextPunctuation = float.PositiveInfinity, float realWindow = -1f)
    {
        if (!_active || _profile == null || count <= 0) return;
        _realWindow = realWindow >= 0f ? realWindow : timeToNextPunctuation;
        if (time - _lastPlayTime < _minGap) return;         // 最短间隔保护：合并这次机会，不补播
        if (_segmentSounded && timeToNextPunctuation < PrePunctuationGuardSeconds) return;

        _lastPlayTime = time;
        PlayTick();
        _segmentSounded = true;
    }

    /// <summary>标点停顿开始：进入新的发声段（本段「已响过」清零）。</summary>
    public void OnPunctuationPause()
    {
        _segmentSounded = false;
    }

    /// <summary>打字机被跳过 / 立即显示：不补播，只停本句节奏。</summary>
    public void OnSkipped()
    {
        _active = false;
    }

    /// <summary>台词结束 / 关闭窗口：清理。</summary>
    public void EndLine()
    {
        _active = false;
        _progress = 0f;
        _profile = null;
        _preset = null;
        _lastPlayTime = float.NegativeInfinity;
        _segmentSounded = false;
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

        float vol = CharacterSoundCalculator.Volume(_profile, _preset, NextRoll());
        float pitch = CharacterSoundCalculator.Pitch(_profile, _preset, NextRoll());

        // 句末渐变：有效文字进度 >=80% 起向句末倍率线性过渡（短句在高帧率下进度一步到位也生效）
        float blend = Mathf.Clamp01((_progress - 0.8f) / 0.2f);
        if (blend > 0f && _preset != null)
        {
            vol = Mathf.Lerp(vol, CharacterSoundCalculator.SentenceEndVolume(_profile, _preset), blend);
            pitch = Mathf.Lerp(pitch, CharacterSoundCalculator.SentenceEndPitch(_profile, _preset), blend);
        }

        idx = FitToWindow(ids, idx, pitch);   // LR：放不完就换能放完的；放得完 → 原样保留

        int id = ids[idx];
        _lastSoundId = id;
        Play(id, vol, pitch);
    }

    /// <summary>
    /// LR 选材：随机抽到的素材「时长/pitch ≤ 剩余窗口」→ 原样用；放不完 → 在能放完的里随机选；
    /// 都放不完 → 选最短的。时长未知(0) → 不动。
    /// </summary>
    private int FitToWindow(List<int> ids, int idx, float pitch)
    {
        if (ClipLengthProvider == null) return idx;
        float w = _realWindow;
        if (float.IsInfinity(w)) return idx;
        float p = Mathf.Max(0.5f, pitch);
        float len = ClipLengthProvider(ids[idx]);
        if (len <= 0f) return idx;
        if (len / p <= w) return idx;

        int pick = -1, n = 0;
        for (int i = 0; i < ids.Count; i++)
        {
            if (i == idx || ids[i] == _lastSoundId) continue;
            float l = ClipLengthProvider(ids[i]);
            if (l > 0f && l / p <= w) { n++; if (_rng.Next(n) == 0) pick = i; }
        }
        if (pick >= 0) return pick;

        float best = float.MaxValue;
        for (int i = 0; i < ids.Count; i++)
        {
            if (ids[i] == _lastSoundId) continue;
            float l = ClipLengthProvider(ids[i]);
            if (l > 0f && l < best) best = l;
        }
        if (best == float.MaxValue) return idx;
        n = 0;
        for (int i = 0; i < ids.Count; i++)
        {
            if (ids[i] == _lastSoundId) continue;
            float l = ClipLengthProvider(ids[i]);
            if (l > 0f && l <= best + 1e-4f) { n++; if (_rng.Next(n) == 0) pick = i; }
        }
        return pick >= 0 ? pick : idx;
    }

    private void Play(int soundId, float volume, float pitch)
    {
        if (soundId <= 0) return;
        PlaySound?.Invoke(soundId, volume, pitch);
    }
}
