using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P6 对话音效入口（静态、无场景依赖）：
/// 把 DialogManager 在内容出队时解析好的说话人/表情/音效覆盖信息交给 DialogVoicePlayer，
/// 并把播放回调接到 AudioManager.PlaySFX。资源解析默认返回 null（旁白/未配置角色不发声）。
/// </summary>
public static class DialogVoiceService
{
    /// <summary>按 profileId 解析角色音色（优先于 Profiles 字典）。默认 null。</summary>
    public static Func<int, CharacterSoundProfile> ProfileResolver;

    /// <summary>按 profileId 查角色音色（可配置字典，可多个角色复用同一份）。默认空。</summary>
    public static readonly Dictionary<int, CharacterSoundProfile> Profiles =
        new Dictionary<int, CharacterSoundProfile>();

    /// <summary>情绪预设。为空时使用 EmotionPresets.CreateDefault() 的首版默认值。</summary>
    public static EmotionPresets Presets;

    /// <summary>测试接缝：非空时只记录播放请求 (soundId, volumeScale, pitchScale)，不找 AudioManager。</summary>
    public static Action<int, float, float> PlaySink;

    /// <summary>本句情绪预设的标点停顿倍率（TypewriterPacing 读取；默认 1，无音色/特殊覆盖/静音时回 1）。</summary>
    public static float CurrentPunctuationPauseScale = 1f;

    private static EmotionPresets _defaultPresets;
    private static readonly List<AudioPlayback> _linePlaybacks = new List<AudioPlayback>();
    /// <summary>本句「首字声」的播放实例：停顿停声不取消它（短句首字与停顿同帧/相邻帧时会被吞掉）。</summary>
    private static readonly List<AudioPlayback> _firstCharPlaybacks = new List<AudioPlayback>();
    private static bool _inFirstCharTrigger;

    private static readonly DialogVoicePlayer Player = CreatePlayer();

    public static bool IsActive => Player.IsActive;

    private static DialogVoicePlayer CreatePlayer()
    {
        var player = new DialogVoicePlayer();   // 自带 System.Random，不触碰 UnityEngine.Random
        player.PlaySound = HandlePlay;
        return player;
    }

    public static void RegisterProfile(CharacterSoundProfile profile)
    {
        if (profile != null) Profiles[profile.profileId] = profile;
    }

    /// <summary>正式入口配置（AudioManager 启动时调用）：角色音色列表 + 情绪预设。</summary>
    public static void Configure(CharacterSoundProfile[] profiles, EmotionPresets presets)
    {
        Profiles.Clear();
        if (profiles != null)
            for (int i = 0; i < profiles.Length; i++) RegisterProfile(profiles[i]);
        Presets = presets;
    }

    /// <summary>停掉本句已发出的所有对话播放实例（换句 / 跳过 / 关闭）。</summary>
    private static void StopLinePlaybacks(bool includeFirstChar = true)
    {
        for (int i = 0; i < _linePlaybacks.Count; i++)
        {
            var pb = _linePlaybacks[i];
            if (pb != null) pb.Stop();
        }
        _linePlaybacks.Clear();

        if (includeFirstChar)
        {
            for (int i = 0; i < _firstCharPlaybacks.Count; i++)
            {
                var pb = _firstCharPlaybacks[i];
                if (pb != null) pb.Stop();
            }
            _firstCharPlaybacks.Clear();
        }
    }

    /// <summary>使用 DialogManager 出队时解析好的本句信息开始一条台词。</summary>
    public static bool BeginLine(DialogVoiceInfo info, bool typewriterEnabled)
    {
        StopLinePlaybacks();   // 换句：停上一句还没播完的对话音（不影响其它普通音效）
        CharacterSoundProfile profile = ResolveProfile(info.PersonId, info.ProfileId);

        // 本句情绪的标点停顿倍率（与 DialogVoicePlayer.BeginLine 相同的情绪判定顺序）
        CurrentPunctuationPauseScale = 1f;
        if (profile != null && info.DialogSfxOverride == 0)
        {
            string emotion = !string.IsNullOrEmpty(info.EmotionOverride) ? info.EmotionOverride : profile.ResolveEmotion(info.AnimState);
            if (profile.FindSpecialReplacement(emotion) <= 0)
            {
                var preset = GetPresets().Find(emotion);
                CurrentPunctuationPauseScale = preset != null ? preset.punctuationPauseScale : 1f;
            }
        }

        return Player.BeginLine(profile, GetPresets(), info.AnimState, info.EmotionOverride,
            info.DialogSfxOverride, typewriterEnabled);
    }

    /// <summary>按说话人 personId 解析（personId → TbPerson.DialogSoundProfileId → CharacterSoundProfile）。</summary>
    public static bool BeginLine(int personId, string animState, string emotionOverride,
        int dialogSfxOverride, bool typewriterEnabled)
    {
        return BeginLine(new DialogVoiceInfo
        {
            PersonId = personId,
            ProfileId = ResolveProfileId(personId),
            AnimState = animState,
            EmotionOverride = emotionOverride,
            DialogSfxOverride = dialogSfxOverride,
        }, typewriterEnabled);
    }

    /// <summary>打字机首次显示有效文字时由 TypewriterEffect 回调：立即触发本句第一次发声。</summary>
    public static void NotifyFirstVisibleChar()
    {
        _inFirstCharTrigger = true;
        try { Player.NotifyFirstVisibleChar(); }
        finally { _inFirstCharTrigger = false; }
    }

    /// <summary>打字机每帧推进时调用：按播放间隔触发，不按字符逐个触发。</summary>
    public static void Tick(float deltaTime)
    {
        Player.Tick(deltaTime);
    }

    /// <summary>打字机显示进度（0..1）：句末音调/音量渐变用（按进度，不依赖 Completed）。</summary>
    public static void SetProgress(float progress)
    {
        Player.SetProgress(progress);
    }

    /// <summary>打字机被跳过 / 立即显示：停止后续节奏，不补播。</summary>
    public static void OnSkipped()
    {
        Player.OnSkipped();
        StopLinePlaybacks();
    }

    /// <summary>
    /// 进入标点停顿：停掉本句已发出（含刚排到 DSP、还没起播）的对话音效实例。
    /// 只清播放实例，保留本句节奏状态（不调用 EndLine / OnSkipped），也不影响其它音效。
    /// 本句「首字声」不停：短句首字与停顿同帧/相邻帧时，停了就等于吞音（「哦哟！」）。
    /// </summary>
    public static void OnPunctuationPause()
    {
        StopLinePlaybacks(includeFirstChar: false);
    }

    /// <summary>台词结束 / 切换下一句 / 关闭窗口：清理本句状态并停止未播完的对话音效实例。</summary>
    public static void EndLine()
    {
        Player.EndLine();
        CurrentPunctuationPauseScale = 1f;

        StopLinePlaybacks();
    }

    /// <summary>说话人 personId → TbPerson.DialogSoundProfileId（0 = 无音色）。</summary>
    public static int ResolveProfileId(int personId)
    {
        if (personId <= 0) return 0;

        var tables = ManagerRegistry.GetTables<cfg.Tables>();
        if (tables == null || tables.TbPerson == null) return 0;

        var person = tables.TbPerson.GetOrDefault(personId);
        return person != null ? person.DialogSoundProfileId : 0;
    }

    /// <summary>测试/换配置用：恢复初始空配置并停止当前对话音效。</summary>
    public static void ResetForTests()
    {
        EndLine();
        ProfileResolver = null;
        Profiles.Clear();
        Presets = null;
        PlaySink = null;
        _defaultPresets = null;
        _linePlaybacks.Clear();
    }

    private static CharacterSoundProfile ResolveProfile(int personId, int profileId)
    {
        if (profileId <= 0 && personId > 0) profileId = ResolveProfileId(personId);
        if (profileId <= 0) return null;

        if (ProfileResolver != null)
        {
            var resolved = ProfileResolver(profileId);
            if (resolved != null) return resolved;
        }

        return Profiles.TryGetValue(profileId, out var profile) ? profile : null;
    }

    private static EmotionPresets GetPresets()
    {
        if (Presets != null) return Presets;
        if (_defaultPresets == null) _defaultPresets = EmotionPresets.CreateDefault();
        return _defaultPresets;
    }

    private static void HandlePlay(int soundId, float volumeScale, float pitchScale)
    {
        if (PlaySink != null)
        {
            PlaySink(soundId, volumeScale, pitchScale);
            return;
        }

        if (!ManagerRegistry.TryGet<AudioManager>(out AudioManager audio) || audio == null) return;

        // 首字声：立即起播（lead=0，不走 50ms 的 DSP 调度 lead），并单独记账以便停顿停声时不清它。
        var pb = _inFirstCharTrigger
            ? audio.PlaySFX(soundId, volumeScale, pitchScale, true, 0f)
            : audio.PlaySFX(soundId, volumeScale, pitchScale, true);
        if (pb == null) return;
        if (_inFirstCharTrigger) _firstCharPlaybacks.Add(pb);
        else _linePlaybacks.Add(pb);
    }
}
