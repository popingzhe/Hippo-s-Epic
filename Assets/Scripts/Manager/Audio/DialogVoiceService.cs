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

    private static readonly DialogVoicePlayer Player = CreatePlayer();

    public static bool IsActive => Player.IsActive;

    private static DialogVoicePlayer CreatePlayer()
    {
        var player = new DialogVoicePlayer();   // 自带 System.Random，不触碰 UnityEngine.Random
        player.PlaySound = HandlePlay;
        // LR 选材：查素材实际时长（未加载 → 0，退回随机选材）
        player.ClipLengthProvider = id =>
        {
            if (ManagerRegistry.TryGet<AudioManager>(out AudioManager audio) && audio != null &&
                audio.ClipLoader != null && audio.ClipLoader.TryGetLoaded(id, out AudioClip clip) && clip != null)
                return clip.length;
            return 0f;
        };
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

    /// <summary>停掉本句已发出的所有对话播放实例（换句 / 跳过 / 关闭 / 标点停顿）。</summary>
    private static void StopLinePlaybacks()
    {
        for (int i = 0; i < _linePlaybacks.Count; i++)
        {
            var pb = _linePlaybacks[i];
            if (pb != null) pb.Stop();
        }
        _linePlaybacks.Clear();
    }

    /// <summary>
    /// 使用 DialogManager 出队时解析好的本句信息开始一条台词。
    /// 每句的两个可配字段（dialogcontent.xlsx，与 DialogVoiceInfo.EmotionOverride / DialogSfxOverride 对应）：
    /// · emotionOverride：情绪覆盖名。空 = 按 statename（statename1/2）查 CharacterSoundProfile.emotionMap，
    ///   查不到 → 普通。可填 EmotionPresets.asset 的 name：普通/愤怒/思考/紧张/疑惑/虚弱/兴奋/悲伤。
    ///   情绪 preset 目前控制 pitchScale / volumeScale / pitchRandom / volumeRandom /
    ///   sentenceEndPitchScale / sentenceEndVolumeScale / punctuationPauseScale / specialReplacements。
    ///   （注意：intervalScale、rhythmRandom 已不再使用——发声间隔固定取 profile.baseInterval）
    /// · dialogSfxOverride：对话音效覆盖 id。0 = 正常按字发声；>0 = 整句只响这一次该 AudioCatalog id
    ///   （替代按字节奏，音量/音高固定 1）；&lt;0 = 本句静音（完全不出声）。
    /// </summary>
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

    /// <summary>
    /// 打字机本帧新显示的有效文字数（TypewriterPacing.NewVoiceCharCount）：
    /// 每字给一次发声机会（Round 39 B 规则）；距上次发声 ≥ 最短间隔才响、不足则作废不补播。
    /// time 只用于比较最短间隔，不自行产生播放请求。
    /// </summary>
    public static void OnCharactersRevealed(int count, float time, float timeToNextPunctuation = float.PositiveInfinity, float realWindow = -1f)
    {
        Player.OnCharactersRevealed(count, time, timeToNextPunctuation, realWindow);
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
    /// 进入标点停顿：LR 起不再停掉本句的对话音效实例（声音自然说完；新声靠 D 规则不追加）。
    /// 只清本句节奏状态；换句 / 跳过 / 关闭窗口仍会停（见 EndLine / OnSkipped）。
    /// </summary>
    public static void OnPunctuationPause()
    {
        Player.OnPunctuationPause();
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
        if (profileId <= 0 && personId <= 0) return null;   // 旁白（无人声）：不发声
        // personId>0 且没配音色（profileId 0）→ 用默认音色 CharacterSoundProfile_Default（profileId 0，50003–50024 路人音）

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

        // 每个短音都随跳字立即起播，避免相邻标点在默认 50ms 调度延迟内将它取消。
        var pb = audio.PlaySFX(soundId, volumeScale, pitchScale, forceOneShot: true, leadSeconds: 0f);
        if (pb != null) _linePlaybacks.Add(pb);
    }
}
