using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

/// <summary>一次音效播放的句柄，可停止单个播放实例。</summary>
public sealed class AudioPlayback
{
    private readonly AudioManager _manager;
    private readonly int _serial;

    internal AudioPlayback(AudioManager manager, int serial)
    {
        _manager = manager;
        _serial = serial;
    }

    public bool IsPlaying => _manager != null && _manager.IsVoicePlaying(_serial);

    public void Stop()
    {
        if (_manager != null) _manager.StopVoice(_serial);
    }
}

[Serializable]
public class AudioEntry
{
    public string key;
    public AudioClip clip;
}

/// <summary>
/// 全局音频管理器（常驻）。
/// 保留旧字符串接口兼容；新逻辑按 AudioCatalog 编号播放：
/// BGM 单轨（当前/待加载状态分离，加载成功才切换）、多路并发音效池、
/// DSP 预调度片段播放（含音调倍率与片段内循环）、AudioMixer 两轨音量与持久化。
/// </summary>
public class AudioManager : MonoBehaviour
{
    [Header("Audio Sources")]
    [SerializeField] private AudioSource bgmSource;
    [SerializeField] private AudioSource sfxSource;
    [SerializeField] private AudioSource uiSource;

    [Header("Audio Catalog")]
    [SerializeField] private AudioCatalog catalog;

    [Header("Common Audio")]
    [Tooltip("通用操作音效编号表（可为空：全部不配置）")]
    [SerializeField] private CommonAudioConfig commonAudioConfig;
    [SerializeField] private CharacterSoundProfile[] dialogVoiceProfiles;   // P6 角色音色（Inspector 配置）
    [SerializeField] private EmotionPresets dialogEmotionPresets;           // P6 情绪预设

    [Header("Mixer")]
    [SerializeField] private AudioMixer audioMixer;

    [Header("BGM")]
    [SerializeField] private AudioEntry[] bgmEntries;

    [Header("SFX")]
    [SerializeField] private AudioEntry[] sfxEntries;

    [Header("UI")]
    [SerializeField] private AudioEntry[] uiEntries;

    [Header("Volume")]
    [SerializeField, Range(0f, 1f)] private float bgmVolume = 1f;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;

    [Header("BGM Fade")]
    [Tooltip("切换 BGM 时旧曲淡出秒数（默认 0.3）")]
    [SerializeField, Range(0f, 2f)] private float bgmFadeOutSeconds = 0.3f;
    [Tooltip("新曲淡入秒数（默认 0.3）")]
    [SerializeField, Range(0f, 2f)] private float bgmFadeInSeconds = 0.3f;

    public float BgmFadeOutSeconds
    {
        get => bgmFadeOutSeconds;
        set => bgmFadeOutSeconds = Mathf.Max(0f, value);
    }

    public float BgmFadeInSeconds
    {
        get => bgmFadeInSeconds;
        set => bgmFadeInSeconds = Mathf.Max(0f, value);
    }

    [Header("SFX Pool")]
    [SerializeField, Range(2, 32)] private int sfxPoolSize = 12;

    public const string BGMVolumePrefKey = "Audio.BGMVolume";
    public const string SFXVolumePrefKey = "Audio.SFXVolume";
    public const string BgmVolumeParam = "BGMVolume";
    public const string SfxVolumeParam = "SFXVolume";
    public const float AmbienceFadeSeconds = 1.5f;

    private readonly Dictionary<string, AudioClip> bgmMap = new Dictionary<string, AudioClip>();
    private readonly Dictionary<string, AudioClip> sfxMap = new Dictionary<string, AudioClip>();
    private readonly Dictionary<string, AudioClip> uiMap = new Dictionary<string, AudioClip>();
    private readonly HashSet<string> _warned = new HashSet<string>();

    private sealed class AudioVoice
    {
        public AudioSource source;       // 主源
        public AudioSource sourceB;      // 循环段落交替调度用的第二路源
        public AudioClip clip;
        public AudioCatalogEntry entry;
        public bool active;
        public bool loading;
        public bool loop;
        public bool paused;
        public bool isBgm;
        public bool holdRef;             // 是否持有该条目的加载引用（停止时归还）
        public float volumeScale = 1f;
        public float pitch = 1f;
        public int startSample;
        public int endSample;
        public double segmentSeconds;
        public double dspEnd;            // 仅非循环：整段结束的 DSP 时间
        public AudioLoopPlan plan;       // 循环：两路源占用/下一段调度表
        public double loopAnchorDsp;     // 循环：相位锚点（对应 startSample 的 DSP 时间）
        public bool simpleLoop;          // 极短循环：内存片段 + AudioSource.loop
        public AudioClip ownedLoopClip;  // 极短循环自建的 AudioClip（停止时销毁）
        public int pausedSample;
        public int serial;
        public bool fadingIn;            // BGM 淡入中
        public double fadeInStartDsp;
        public float fadeInSeconds;
    }

    private sealed class AmbienceSlot
    {
        public AudioSource source;
        public AudioCatalogEntry entry;
        public AudioClip clip;
        public bool active;       // 占用中（持有 clip 与一次 Acquire 引用）
        public bool fadeIn;       // true = 增益趋向 1，false = 趋向 0（淡出后释放）
        public float gain;        // 交叉渐变增益 0..1
    }

    private AmbienceSlot[] _ambienceSlots;
    private int _ambienceTargetId;              // 期望的环境底噪编号（0 = 静音）
    private int _ambienceRequestSerial;         // 作废过期 Acquire 回调
    private int _ambiencePendingId;
    private AudioCatalogEntry _ambiencePendingEntry;
    private AudioClip _ambiencePendingClip;
    private bool _ambiencePendingReady;         // clip 已到，持有引用（可能在等空槽）
    private bool _ambienceInFlight;             // Acquire 已发出、回调未到

    private AudioClipLoader _clipLoader;
    private readonly List<AudioVoice> _sfxVoices = new List<AudioVoice>();
    private AudioVoice _bgmVoice;
    private AudioCatalogEntry _bgmPendingEntry;
    private int _bgmRequestSerial;
    private int _nextSerial;

    // BGM 切换淡出：先淡出旧曲（停掉），再起新曲淡入；不允许两首同时发声
    private bool _bgmSwitchPending;
    private AudioCatalogEntry _queuedBgmEntry;
    private AudioClip _queuedBgmClip;
    private double _queuedBgmStartSeconds;
    private double _fadeOutStartDsp;
    private float _fadeOutSecondsActive;

    public AudioCatalog Catalog => catalog;

    /// <summary>期望的环境底噪编号（0 = 无/静音）。</summary>
    public int AmbienceTargetId => _ambienceTargetId;

    /// <summary>是否有在途或已加载待入槽的环境底噪。</summary>
    public bool HasPendingAmbience => _ambiencePendingId != 0;

    /// <summary>按渐变权重选取的在播环境底噪编号（全部静音返回 0；诊断/测试用）；不代表听感/实际音量，SFX 静音不影响取值。</summary>
    public int CurrentAmbienceId
    {
        get
        {
            if (_ambienceSlots == null) return 0;
            AmbienceSlot best = null;
            for (int i = 0; i < _ambienceSlots.Length; i++)
            {
                AmbienceSlot slot = _ambienceSlots[i];
                if (slot == null || !slot.active || slot.gain <= 0f) continue;
                if (best == null || slot.gain > best.gain ||
                    (slot.gain == best.gain && slot.fadeIn && !best.fadeIn))
                    best = slot;
            }
            return best != null && best.entry != null ? best.entry.id : 0;
        }
    }

    /// <summary>测试/诊断用：环境底噪的两个独立 2D AudioSource（index 0/1）。</summary>
    public AudioSource GetAmbienceSource(int index)
    {
        if (_ambienceSlots == null || index < 0 || index >= _ambienceSlots.Length) return null;
        return _ambienceSlots[index].source;
    }

    /// <summary>通用操作音效编号（未配置返回 0）。</summary>
    public int GetCommonAudioId(CommonAudioEvent evt) =>
        commonAudioConfig != null ? commonAudioConfig.Get(evt) : 0;

    /// <summary>测试/诊断用：当前 BGM 编号（0 = 无）。</summary>
    public int CurrentBgmId =>
        _bgmVoice != null && _bgmVoice.active && _bgmVoice.entry != null ? _bgmVoice.entry.id : 0;

    /// <summary>
    /// 当前 BGM 已播放位置（秒，按原曲时间线，从片段起点算起）。无 BGM 返回 0。
    /// 用于进入战斗时记录进度、返回时恢复。
    /// </summary>
    public double CurrentBgmPositionSeconds => CurrentBgmPositionSecondsAt(AudioSettings.dspTime);

    /// <summary>测试接缝：按给定 DSP 时间计算当前 BGM 进度（原曲时间线秒，从片段起点算）。</summary>
    public double CurrentBgmPositionSecondsAt(double nowDsp)
    {
        AudioVoice v = _bgmVoice;
        if (v == null || !v.active || v.loading || v.clip == null) return 0;

        int freq = v.clip.frequency;
        if (freq <= 0) return 0;

        if (v.paused)
            return Math.Max(0.0, (double)(v.pausedSample - v.startSample) / freq);

        if (v.simpleLoop)
            return Math.Max(0.0, (double)v.source.timeSamples / freq);

        if (v.loop)
        {
            double into = nowDsp - v.loopAnchorDsp;
            double phase = into % v.segmentSeconds;
            if (phase < 0) phase = 0;
            return phase * v.pitch;       // 墙钟秒 → 原曲秒
        }

        double elapsedWall = nowDsp - (v.dspEnd - v.segmentSeconds);
        return Mathf.Clamp((float)(elapsedWall * v.pitch), 0f, (float)(v.segmentSeconds * v.pitch));
    }

    /// <summary>测试/诊断用：是否有在途的 BGM 加载。</summary>
    public bool HasPendingBgm => _bgmPendingEntry != null;

    /// <summary>测试/诊断用：当前加载器。</summary>
    public AudioClipLoader ClipLoader => _clipLoader;

    /// <summary>测试用：注入 AudioClipLoader 工厂（默认使用 Addressables 加载器）。</summary>
    public static Func<AudioCatalog, AudioClipLoader> ClipLoaderFactory;

    private void Awake()
    {
        DialogVoiceService.Configure(dialogVoiceProfiles, dialogEmotionPresets);   // P6 正式注册角色音色/情绪预设
        LoadVolumePrefs();
        EnsureSources();
        BuildLegacyMaps();

        if (catalog != null)
        {
            catalog.RebuildIndex();
            _clipLoader = ClipLoaderFactory != null
                ? ClipLoaderFactory(catalog)
                : new AudioClipLoader(catalog);
            _clipLoader.PreloadAll();
        }
        else
        {
            Debug.LogWarning("[AudioManager] 未配置 AudioCatalog：编号音频不可用（旧字符串接口仍可用）");
        }
    }

    private void Start()
    {
        // 音量写入 Mixer 放到 Start：Awake 阶段 Mixer 尚未完全就绪
        ApplyTrackVolumes();
    }

    private void OnDestroy()
    {
        ReleaseAmbience();
        _clipLoader?.ReleaseAll();
    }

    private void Update()
    {
        UpdateBgmFade();
        TickVoice(_bgmVoice);
        for (int i = 0; i < _sfxVoices.Count; i++)
            TickVoice(_sfxVoices[i]);
        TickAmbience(Time.unscaledDeltaTime);
    }

    // ------------------------------------------------------------------
    // 初始化
    // ------------------------------------------------------------------

    private void LoadVolumePrefs()
    {
        bgmVolume = PlayerPrefs.HasKey(BGMVolumePrefKey)
            ? Mathf.Clamp01(PlayerPrefs.GetFloat(BGMVolumePrefKey))
            : 1f;
        sfxVolume = PlayerPrefs.HasKey(SFXVolumePrefKey)
            ? Mathf.Clamp01(PlayerPrefs.GetFloat(SFXVolumePrefKey))
            : 1f;
    }

    private void EnsureSources()
    {
        if (bgmSource == null) bgmSource = CreateSource("BGM Source");
        if (sfxSource == null) sfxSource = CreateSource("SFX Legacy Source");
        if (uiSource == null) uiSource = CreateSource("UI Legacy Source");

        if (_bgmVoice == null)
            _bgmVoice = new AudioVoice
            {
                source = bgmSource,
                sourceB = CreateSource("BGM Alt Source"),
                plan = new AudioLoopPlan()
            };

        if (_ambienceSlots == null)
        {
            _ambienceSlots = new[]
            {
                new AmbienceSlot { source = CreateAmbienceSource("Ambience Source A") },
                new AmbienceSlot { source = CreateAmbienceSource("Ambience Source B") },
            };
        }

        int target = Mathf.Max(2, sfxPoolSize);
        while (_sfxVoices.Count < target)
        {
            string name = $"SFX Voice {_sfxVoices.Count:00}";
            _sfxVoices.Add(new AudioVoice
            {
                source = CreateSource(name),
                sourceB = CreateSource(name + " B"),
                plan = new AudioLoopPlan()
            });
        }

        AssignMixerGroups();
    }

    private AudioSource CreateSource(string name)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        return source;
    }

    private AudioSource CreateAmbienceSource(string name)
    {
        AudioSource source = CreateSource(name);
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        return source;
    }

    private void AssignMixerGroups()
    {
        if (audioMixer == null) return;

        AudioMixerGroup bgmGroup = FirstGroup(audioMixer, "BGM");
        AudioMixerGroup sfxGroup = FirstGroup(audioMixer, "SFX");

        if (bgmGroup != null)
        {
            if (bgmSource != null) bgmSource.outputAudioMixerGroup = bgmGroup;
            if (_bgmVoice != null)
            {
                if (_bgmVoice.source != null) _bgmVoice.source.outputAudioMixerGroup = bgmGroup;
                if (_bgmVoice.sourceB != null) _bgmVoice.sourceB.outputAudioMixerGroup = bgmGroup;
            }
        }

        if (sfxGroup != null)
        {
            if (sfxSource != null) sfxSource.outputAudioMixerGroup = sfxGroup;
            if (uiSource != null) uiSource.outputAudioMixerGroup = sfxGroup;
            for (int i = 0; i < _sfxVoices.Count; i++)
            {
                AudioVoice voice = _sfxVoices[i];
                if (voice.source != null) voice.source.outputAudioMixerGroup = sfxGroup;
                if (voice.sourceB != null) voice.sourceB.outputAudioMixerGroup = sfxGroup;
            }
            if (_ambienceSlots != null)
            {
                for (int i = 0; i < _ambienceSlots.Length; i++)
                {
                    AmbienceSlot slot = _ambienceSlots[i];
                    if (slot.source != null) slot.source.outputAudioMixerGroup = sfxGroup;
                }
            }
        }
    }

    private static AudioMixerGroup FirstGroup(AudioMixer mixer, string path)
    {
        AudioMixerGroup[] groups = mixer.FindMatchingGroups(path);
        return groups != null && groups.Length > 0 ? groups[0] : null;
    }

    private void BuildLegacyMaps()
    {
        BuildMap(bgmEntries, bgmMap);
        BuildMap(sfxEntries, sfxMap);
        BuildMap(uiEntries, uiMap);
    }

    private static void BuildMap(AudioEntry[] entries, Dictionary<string, AudioClip> map)
    {
        map.Clear();
        if (entries == null) return;
        foreach (AudioEntry entry in entries)
        {
            if (entry == null || string.IsNullOrEmpty(entry.key) || entry.clip == null) continue;
            if (!map.ContainsKey(entry.key)) map.Add(entry.key, entry.clip);
        }
    }

    // ------------------------------------------------------------------
    // 旧字符串接口（保持兼容，迁移调用点前不删除）
    // ------------------------------------------------------------------

    public void PlayBGM(string key)
    {
        if (!bgmMap.TryGetValue(key, out AudioClip clip) || bgmSource == null) return;

        _bgmRequestSerial++;
        _bgmPendingEntry = null;
        StopVoiceInternal(_bgmVoice);
        if (bgmSource.clip == clip && bgmSource.isPlaying) return;

        bgmSource.clip = clip;
        bgmSource.loop = true;
        bgmSource.pitch = 1f;
        bgmSource.volume = audioMixer != null ? 1f : Mathf.Clamp01(bgmVolume);
        bgmSource.Play();
    }

    public void PlaySFX(string key)
    {
        if (!sfxMap.TryGetValue(key, out AudioClip clip) || sfxSource == null) return;
        sfxSource.pitch = 1f;
        sfxSource.PlayOneShot(clip, audioMixer != null ? 1f : Mathf.Clamp01(sfxVolume));
    }

    public void PlayUI(string key)
    {
        if (!uiMap.TryGetValue(key, out AudioClip clip) || uiSource == null) return;
        uiSource.pitch = 1f;
        uiSource.PlayOneShot(clip, audioMixer != null ? 1f : Mathf.Clamp01(sfxVolume));
    }

    // ------------------------------------------------------------------
    // 编号接口：BGM
    // ------------------------------------------------------------------

    public void PlayBGM(int audioId) => PlayBGM(audioId, 0.0);

    /// <summary>
    /// 播放 BGM；startSeconds 为片段内起始偏移（秒，按原曲时间线），用于战斗返回恢复播放进度。
    /// </summary>
    public void PlayBGM(int audioId, double startSeconds)
    {
        if (!TryGetEntryForBgm(audioId, out AudioCatalogEntry entry)) return;

        // 已在播放/暂停同一编号：不重启，并作废其他在途加载（否则它完成会覆盖当前曲）
        if (_bgmVoice.active && _bgmVoice.entry == entry)
        {
            _bgmRequestSerial++;
            _bgmPendingEntry = null;
            if (_bgmSwitchPending)
            {
                // 淡出中途回到当前曲：取消待播新曲，恢复音量
                ClearQueuedBgm(true);
                _bgmSwitchPending = false;
                _bgmVoice.fadingIn = false;
                ApplyVoiceVolume(_bgmVoice, 1f);
            }
            return;
        }
        if (_bgmPendingEntry == entry) return;

        int request = ++_bgmRequestSerial;
        _bgmPendingEntry = entry;

        if (_bgmSwitchPending)
        {
            // 淡出中途又来了新目标：作废刚才排队的曲目，恢复旧曲音量等新请求
            ClearQueuedBgm(true);
            _bgmSwitchPending = false;
            if (_bgmVoice != null && _bgmVoice.active) ApplyVoiceVolume(_bgmVoice, 1f);
        }

        _clipLoader?.Acquire(audioId, clip =>
        {
            if (request != _bgmRequestSerial)
            {
                _clipLoader.Release(audioId);       // 过期请求：归还引用
                return;
            }

            _bgmPendingEntry = null;

            if (clip == null)
            {
                _clipLoader.Release(audioId);
                Debug.LogWarning($"[AudioManager] BGM {audioId} 加载失败，保持当前音乐");
                return;                              // 旧音乐不受影响
            }

            if (!StartBgmFromClip(entry, clip, startSeconds))
            {
                _clipLoader.Release(audioId);        // 非法片段：放弃本次
            }
        });
    }

    private bool StartBgmFromClip(AudioCatalogEntry entry, AudioClip clip, double startSeconds = 0.0)
    {
        // 先验证片段合法性，非法时不打断当前 BGM
        if (!TryResolveSegment(entry, clip, 1f, out _, out _, out _, out _, true)) return false;

        // 已有 BGM 在播且配置了淡出：先淡出旧曲，结束后再起新曲（不允许两首同时发声）
        if (_bgmVoice.active && !_bgmVoice.loading && _bgmVoice.entry != entry && bgmFadeOutSeconds > 0.001f)
        {
            ClearQueuedBgm(true);                    // 之前排队的曲目归还引用
            _bgmSwitchPending = true;
            _queuedBgmEntry = entry;
            _queuedBgmClip = clip;
            _queuedBgmStartSeconds = startSeconds;
            _fadeOutStartDsp = AudioSettings.dspTime;
            _fadeOutSecondsActive = bgmFadeOutSeconds;
            _bgmVoice.fadingIn = false;
            return true;                             // 引用暂由排队持有，切入时转给 voice.holdRef
        }

        return BeginBgmNow(entry, clip, startSeconds);
    }

    private bool BeginBgmNow(AudioCatalogEntry entry, AudioClip clip, double startSeconds)
    {
        _bgmSwitchPending = false;
        _queuedBgmEntry = null;
        _queuedBgmClip = null;

        StopVoiceInternal(_bgmVoice);               // 淡出完成（或无需淡出）后才停旧曲
        if (!FillVoice(_bgmVoice, entry, clip, 1f, 1f, true, startSeconds))
        {
            _clipLoader?.Release(entry.id);
            return false;
        }

        _bgmVoice.active = true;
        _bgmVoice.serial = NextSerial();
        _bgmVoice.holdRef = true;                    // 持有 Acquire 的引用

        if (bgmFadeInSeconds > 0.001f)
        {
            _bgmVoice.fadingIn = true;
            _bgmVoice.fadeInStartDsp = AudioSettings.dspTime;
            _bgmVoice.fadeInSeconds = bgmFadeInSeconds;
            ApplyVoiceVolume(_bgmVoice, 0f);
        }
        return true;
    }

    private void ClearQueuedBgm(bool releaseClipRef)
    {
        if (releaseClipRef && _queuedBgmEntry != null)
            _clipLoader?.Release(_queuedBgmEntry.id);
        _queuedBgmEntry = null;
        _queuedBgmClip = null;
    }

    public void StopBGM()
    {
        _bgmRequestSerial++;
        _bgmPendingEntry = null;
        if (_bgmSwitchPending)
        {
            ClearQueuedBgm(true);
            _bgmSwitchPending = false;
        }
        StopVoiceInternal(_bgmVoice);
    }

    public void PauseBGM()
    {
        PauseVoice(_bgmVoice);
    }

    public void ResumeBGM()
    {
        ResumeVoice(_bgmVoice);
    }

    // ------------------------------------------------------------------
    // 编号接口：SFX / UI
    // ------------------------------------------------------------------

    public AudioPlayback PlaySFX(int audioId)
    {
        return PlaySFX(audioId, 1f, 1f);
    }

    /// <summary>单次音效（忽略素材 loop 配置）：通用事件音效统一走这里。</summary>
    public AudioPlayback PlaySFXOneShot(int audioId, float volumeScale = 1f)
    {
        // 通用事件音效立即起播：不带 50ms 调度 lead，避免叠加延迟
        return PlaySFX(audioId, volumeScale, 1f, true, leadSeconds: 0f);
    }

    public AudioPlayback PlayUI(int audioId)
    {
        return PlaySFX(audioId, 1f, 1f);
    }

    /// <summary>
    /// 按编号播放一个音效实例（可覆盖音量/音调倍率，返回可停止的句柄）。
    /// forceOneShot=true 时忽略素材的 loop 配置，只播一遍（通用事件音效必须用这个，避免误配循环素材一直响）。
    /// </summary>
    // 按编号累计的「播放请求」计数（含被 maxInstances 拒绝的）：验收「一次操作只请求一次音效」用
    private readonly System.Collections.Generic.Dictionary<int, int> _playRequestCounts
        = new System.Collections.Generic.Dictionary<int, int>();

    public int GetPlayRequestCount(int audioId)
        => _playRequestCounts.TryGetValue(audioId, out int count) ? count : 0;

    public AudioPlayback PlaySFX(int audioId, float volumeScale, float pitchScale = 1f, bool forceOneShot = false,
        float leadSeconds = 0.05f)
    {
        _playRequestCounts[audioId] = GetPlayRequestCount(audioId) + 1;

        if (!TryGetEntryForSfx(audioId, out AudioCatalogEntry entry)) return null;

        int maxInstances = Mathf.Max(1, entry.maxInstances);
        if (CountActiveVoices(audioId) >= maxInstances) return null;

        AudioVoice voice = AcquireVoice();
        if (voice == null) return null;

        voice.active = true;
        voice.loading = true;
        voice.loop = entry.loop && !forceOneShot;
        voice.entry = entry;
        voice.holdRef = false;
        voice.serial = NextSerial();
        voice.volumeScale = volumeScale;
        int serial = voice.serial;

        if (_clipLoader == null)
        {
            StopVoiceInternal(voice);
            return null;
        }

        _clipLoader.Acquire(audioId, clip =>
        {
            if (!voice.active || voice.serial != serial)
            {
                _clipLoader.Release(audioId);        // 已被顶掉：归还引用
                return;
            }

            if (clip == null)
            {
                _clipLoader.Release(audioId);
                StopVoiceInternal(voice);
                return;
            }

            if (!FillVoice(voice, entry, clip, volumeScale, pitchScale, false, 0.0, forceOneShot, leadSeconds))
            {
                _clipLoader.Release(audioId);
                StopVoiceInternal(voice);
                return;
            }

            voice.holdRef = true;
        });

        return new AudioPlayback(this, serial);
    }

    // ------------------------------------------------------------------
    // 播放实现：片段解析 / DSP 预调度
    // ------------------------------------------------------------------

    /// <summary>
    /// 片段解析（采样点）：起点越界 / end 超长 / end&lt;=start 均视为非法并返回 false，
    /// 绝不回退到整段播放。编辑器试听与运行时共用这一条规则。
    /// </summary>
    public static bool TryResolveSegmentSamples(AudioClip clip, float startTime, float endTime,
        out int startSample, out int endSample)
    {
        startSample = 0;
        endSample = 0;

        if (clip == null || clip.frequency <= 0 || clip.samples <= 0) return false;

        int samples = clip.samples;
        int start = Mathf.RoundToInt(startTime * clip.frequency);
        int end = endTime > 0f ? Mathf.RoundToInt(endTime * clip.frequency) : samples;

        bool invalid =
            startTime < 0f || endTime < 0f ||
            start >= samples ||
            (endTime > 0f && end > samples) ||
            end <= start;

        if (invalid) return false;
        if (endTime > 0f && endTime > clip.length + 0.0005f) return false;

        startSample = start;
        endSample = end;
        return true;
    }

    private bool TryResolveSegment(AudioCatalogEntry entry, AudioClip clip, float pitchScale,
        out int startSample, out int endSample, out float pitch, out double seconds, bool warn)
    {
        pitch = 1f;
        seconds = 0;

        if (!TryResolveSegmentSamples(clip, entry.startTime, entry.endTime, out startSample, out endSample))
        {
            if (warn) WarnOnce("segment:" + entry.id, $"[AudioManager] 音频 {entry.id} 片段非法（{entry.startTime:0.###}s~{entry.endTime:0.###}s，clip {(clip != null ? clip.length : 0f):0.###}s），跳过播放");
            return false;
        }

        pitch = Mathf.Max(0.01f, entry.pitch * Mathf.Max(0.01f, pitchScale));
        seconds = (endSample - startSample) / ((double)clip.frequency * pitch);
        return true;
    }

    private bool FillVoice(AudioVoice voice, AudioCatalogEntry entry, AudioClip clip,
        float volumeScale, float pitchScale, bool isBgm, double startOffsetSeconds = 0.0,
        bool forceOneShot = false, float leadSeconds = 0.05f)
    {
        if (!TryResolveSegment(entry, clip, pitchScale, out int startSample, out int endSample,
                out float pitch, out double seconds, true))
            return false;

        bool loop = entry.loop && !forceOneShot;

        // 恢复进度：偏移只作用于第一轮，绝不改片段边界（之后照常从段首循环）
        int firstStartSample = startSample;
        double firstSeconds = seconds;
        if (startOffsetSeconds > 0.0)
        {
            int offsetSamples = Mathf.RoundToInt((float)startOffsetSeconds * clip.frequency);
            firstStartSample = Mathf.Min(startSample + offsetSamples, endSample - 1);
            firstSeconds = (endSample - firstStartSample) / ((double)clip.frequency * pitch);
            if (firstSeconds <= 0.0) return false;
        }

        voice.entry = entry;
        voice.clip = clip;
        voice.loading = false;
        voice.loop = loop;
        voice.isBgm = isBgm;
        voice.volumeScale = volumeScale;
        voice.pitch = pitch;
        voice.startSample = startSample;       // 原始片段边界（循环 / 相位基准）
        voice.endSample = endSample;
        voice.segmentSeconds = seconds;
        voice.paused = false;
        voice.simpleLoop = false;
        voice.fadingIn = false;

        // leadSeconds <= 0：立即起播（首字声用，见 DialogVoiceService.HandlePlay）
        double t0 = AudioSettings.dspTime + (leadSeconds > 0f ? (double)leadSeconds : 0.0);

        // 极短循环（< 50ms）：两路源 DSP 预调度在 60FPS 下补不满（会周期性空隙），
        // 改用「内存片段 + AudioSource.loop」独立方案。
        if (ShouldUseSimpleLoop(loop, seconds))
        {
            AudioClip loopClip = TryCreateLoopClip(clip, startSample, endSample);
            if (loopClip != null)
            {
                voice.simpleLoop = true;
                voice.ownedLoopClip = loopClip;
                voice.clip = loopClip;
                voice.startSample = 0;
                voice.endSample = loopClip.samples;

                ConfigureSource(voice.source, loopClip, pitch, BaseVolume(voice));
                voice.source.loop = true;
                voice.source.timeSamples = 0;
                voice.source.Play();
                if (voice.sourceB != null) voice.sourceB.Stop();
                return true;
            }

            // 不静默降级：明确告警后再走两路调度（会有空隙）
            WarnOnce("shortloop:" + entry.id,
                $"[AudioManager] 音频 {entry.id} 是极短循环（<50ms），但无法读取 PCM（流式/压缩加载不支持 AudioClip.GetData），回退两路调度（可能有空隙）");
        }

        ConfigureSource(voice.source, clip, pitch, BaseVolume(voice));
        if (loop && voice.sourceB != null)
            ConfigureSource(voice.sourceB, clip, pitch, BaseVolume(voice));

        voice.source.timeSamples = firstStartSample;
        if (leadSeconds > 0f)
        {
            voice.source.PlayScheduled(t0);
        }
        else
        {
            voice.source.Play();        // 立即起播（首字声）：不等 50ms 的 DSP 调度 lead
            t0 = AudioSettings.dspTime;
        }
        voice.source.SetScheduledEndTime(t0 + firstSeconds);
        voice.dspEnd = t0 + firstSeconds;

        if (loop)
        {
            if (voice.plan == null) voice.plan = new AudioLoopPlan();
            voice.plan.Init(t0, firstSeconds);
            // 相位锚点 = 「段首」对应的 DSP 时间；带偏移时回推，进度读数才是 42.5 而不是 5
            voice.loopAnchorDsp = t0 - (firstStartSample - startSample) / ((double)clip.frequency * pitch);
        }
        return true;
    }

    private const double ShortLoopThresholdSeconds = 0.05;

    /// <summary>极短循环（&lt; 50ms）用独立的内存片段 + AudioSource.loop 方案，不靠增加 DSP 帧调度次数。</summary>
    public static bool ShouldUseSimpleLoop(bool loop, double seconds)
    {
        return loop && seconds < ShortLoopThresholdSeconds;
    }

    /// <summary>把片段采样复制成一段内存 AudioClip，供极短循环用 AudioSource.loop 无缝播放。</summary>
    public static AudioClip TryCreateLoopClip(AudioClip source, int startSample, int endSample)
    {
        try
        {
            int length = endSample - startSample;
            if (length <= 0) return null;

            int channels = Mathf.Max(1, source.channels);
            float[] data = new float[length * channels];
            if (!source.GetData(data, startSample)) return null;

            AudioClip loopClip = AudioClip.Create(source.name + "_loop", length, channels,
                source.frequency, false);
            if (!loopClip.SetData(data, 0))
            {
                DestroyClip(loopClip);
                return null;
            }
            return loopClip;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[AudioManager] 极短循环建内存片段失败: {e.Message}");
            return null;
        }
    }

    private static void DestroyClip(AudioClip clip)
    {
        if (clip == null) return;
        if (Application.isPlaying) Destroy(clip);
        else DestroyImmediate(clip);
    }

    private static void ConfigureSource(AudioSource source, AudioClip clip, float pitch, float volume)
    {
        if (source == null) return;
        source.Stop();
        source.clip = clip;
        source.loop = false;
        source.pitch = pitch;
        source.volume = volume;
    }

    private float BaseVolume(AudioVoice voice)
    {
        if (voice == null || voice.entry == null) return 1f;
        float track = audioMixer != null ? 1f : (voice.isBgm ? bgmVolume : sfxVolume);
        return Mathf.Clamp01(voice.entry.volume * voice.volumeScale * track);
    }

    private const double LoopLeadSeconds = 0.15;

    private void TickVoice(AudioVoice voice)
    {
        if (voice == null || !voice.active || voice.loading || voice.paused) return;
        if (voice.simpleLoop) return;   // AudioSource.loop 自己循环，不需要调度

        double now = AudioSettings.dspTime;

        if (!voice.loop)
        {
            if (now >= voice.dspEnd) StopVoiceInternal(voice);
            return;
        }

        if (voice.sourceB == null || voice.clip == null || voice.plan == null) return;

        // 提前 lead 秒为后续循环段做 DSP 预调度；只用此刻已空闲的那路源（不打断在播源）
        int guard = 0;
        while (guard++ < 64 &&
               voice.plan.TryNext(now, voice.segmentSeconds, LoopLeadSeconds, out int index, out double startAt))
        {
            AudioSource next = index == 0 ? voice.source : voice.sourceB;
            ConfigureSource(next, voice.clip, voice.pitch, BaseVolume(voice) * CurrentFadeFactor(voice));
            next.timeSamples = voice.startSample;
            next.PlayScheduled(startAt);
            next.SetScheduledEndTime(startAt + voice.segmentSeconds);
        }
    }

    // ------------------------------------------------------------------
    // BGM 淡入淡出（0.3s 默认，可配）：旧曲先淡出停掉，再淡入新曲
    // ------------------------------------------------------------------

    private void UpdateBgmFade()
    {
        if (!_bgmSwitchPending && (_bgmVoice == null || !_bgmVoice.fadingIn)) return;
        TickBgmFadeAt(AudioSettings.dspTime);
    }

    /// <summary>按给定 DSP 时间推进淡出/淡入（Update 每帧调用；测试可直接驱动）。</summary>
    public void TickBgmFadeAt(double nowDsp)
    {
        if (_bgmSwitchPending)
        {
            float t = _fadeOutSecondsActive <= 0.0001f
                ? 1f
                : (float)((nowDsp - _fadeOutStartDsp) / _fadeOutSecondsActive);

            if (t < 1f)
            {
                ApplyVoiceVolume(_bgmVoice, 1f - Mathf.Clamp01(t));
                return;
            }

            AudioCatalogEntry entry = _queuedBgmEntry;
            AudioClip clip = _queuedBgmClip;
            double start = _queuedBgmStartSeconds;
            _bgmSwitchPending = false;
            _queuedBgmEntry = null;
            _queuedBgmClip = null;

            if (entry != null && clip != null) BeginBgmNow(entry, clip, start);
            return;     // 新曲淡入从下一帧开始（BeginBgmNow 已把音量置 0）
        }

        if (_bgmVoice != null && _bgmVoice.active && _bgmVoice.fadingIn)
        {
            float t = _bgmVoice.fadeInSeconds <= 0.0001f
                ? 1f
                : (float)((nowDsp - _bgmVoice.fadeInStartDsp) / _bgmVoice.fadeInSeconds);
            ApplyVoiceVolume(_bgmVoice, Mathf.Clamp01(t));
            if (t >= 1f) _bgmVoice.fadingIn = false;
        }
    }

    private float CurrentFadeFactor(AudioVoice voice)
    {
        if (voice == null) return 1f;
        if (_bgmSwitchPending && voice == _bgmVoice)
        {
            float t = _fadeOutSecondsActive <= 0.0001f
                ? 1f
                : (float)((AudioSettings.dspTime - _fadeOutStartDsp) / _fadeOutSecondsActive);
            return 1f - Mathf.Clamp01(t);
        }
        if (voice.fadingIn)
        {
            float t = voice.fadeInSeconds <= 0.0001f
                ? 1f
                : (float)((AudioSettings.dspTime - voice.fadeInStartDsp) / voice.fadeInSeconds);
            return Mathf.Clamp01(t);
        }
        return 1f;
    }

    private void ApplyVoiceVolume(AudioVoice voice, float mul)
    {
        if (voice == null) return;
        float v = BaseVolume(voice) * Mathf.Clamp01(mul);
        if (voice.source != null) voice.source.volume = v;
        if (voice.sourceB != null) voice.sourceB.volume = v;
    }

    private void PauseVoice(AudioVoice voice)
    {
        if (voice == null || !voice.active || voice.loading || voice.paused) return;
        voice.paused = true;

        if (voice.simpleLoop)
        {
            voice.pausedSample = voice.source.timeSamples;   // 单源 loop，直接读
        }
        else if (voice.loop && voice.clip != null && voice.segmentSeconds > 0)
        {
            // 按 DSP 相位算当前采样位置（当前可能播在备用源上，或已预调度多段）
            double into = AudioSettings.dspTime - voice.loopAnchorDsp;
            double phase = into % voice.segmentSeconds;
            if (phase < 0) phase = 0;
            int sample = voice.startSample + (int)(phase * voice.clip.frequency * voice.pitch);
            voice.pausedSample = Mathf.Clamp(sample, voice.startSample,
                Mathf.Max(voice.startSample, voice.endSample - 1));
        }
        else
        {
            voice.pausedSample = voice.source.timeSamples;
        }

        voice.source.Stop();
        if (voice.sourceB != null) voice.sourceB.Stop();
    }

    private void ResumeVoice(AudioVoice voice)
    {
        if (voice == null || !voice.active || voice.loading || !voice.paused) return;
        if (voice.clip == null || voice.source == null) return;

        voice.paused = false;

        if (voice.simpleLoop)
        {
            voice.source.timeSamples = Mathf.Clamp(voice.pausedSample, 0, Mathf.Max(0, voice.clip.samples - 1));
            voice.source.Play();
            return;
        }

        int from = Mathf.Clamp(voice.pausedSample, voice.startSample,
            Mathf.Max(voice.startSample, voice.endSample - 1));
        double remaining = (voice.endSample - from) / ((double)voice.clip.frequency * voice.pitch);
        if (remaining <= 0.0001) remaining = 0.0001;

        ConfigureSource(voice.source, voice.clip, voice.pitch, BaseVolume(voice));
        double t0 = AudioSettings.dspTime + 0.05;
        voice.source.timeSamples = from;
        voice.source.PlayScheduled(t0);
        voice.source.SetScheduledEndTime(t0 + remaining);
        voice.dspEnd = t0 + remaining;

        if (voice.loop && voice.plan != null)
        {
            voice.plan.ResetAfterResume(t0, remaining);
            double elapsedEquiv = (from - voice.startSample) / ((double)voice.clip.frequency * voice.pitch);
            voice.loopAnchorDsp = t0 - elapsedEquiv;
        }
    }

    // ------------------------------------------------------------------
    // 音量（AudioMixer 两轨 + PlayerPrefs 持久化）
    // ------------------------------------------------------------------

    public float GetBGMVolume() => bgmVolume;
    public float GetSFXVolume() => sfxVolume;

    public void SetBGMVolume(float volume)
    {
        bgmVolume = Mathf.Clamp01(volume);
        PlayerPrefs.SetFloat(BGMVolumePrefKey, bgmVolume);
        ApplyTrackVolumes();
    }

    public void SetSFXVolume(float volume)
    {
        sfxVolume = Mathf.Clamp01(volume);
        PlayerPrefs.SetFloat(SFXVolumePrefKey, sfxVolume);
        ApplyTrackVolumes();
    }

    public void SaveVolumeSettings()
    {
        PlayerPrefs.Save();
    }

    public void SetMasterVolume(float volume)
    {
        AudioListener.volume = Mathf.Clamp01(volume);
    }

    public void SetUIVolume(float volume)
    {
        if (uiSource != null) uiSource.volume = Mathf.Clamp01(volume);
    }

    /// <summary>把两轨音量一次性写入（Mixer 参数 或 无 Mixer 时的降级音量）。</summary>
    private void ApplyTrackVolumes()
    {
        if (audioMixer != null)
        {
            bool okBgm = audioMixer.SetFloat(BgmVolumeParam, LinearToDb(bgmVolume));
            bool okSfx = audioMixer.SetFloat(SfxVolumeParam, LinearToDb(sfxVolume));
            if (!okBgm || !okSfx)
                WarnOnce("mixer-param", $"[AudioManager] AudioMixer 缺少已暴露参数 {BgmVolumeParam}={okBgm} / {SfxVolumeParam}={okSfx}");
            return;
        }

        // 无 Mixer 降级：轨道音量直接折算进各 voice 的 AudioSource.volume
        if (bgmSource != null && _bgmVoice != null && _bgmVoice.active && _bgmVoice.entry != null)
            bgmSource.volume = BaseVolume(_bgmVoice);
        else if (bgmSource != null)
            bgmSource.volume = Mathf.Clamp01(bgmVolume);

        for (int i = 0; i < _sfxVoices.Count; i++)
        {
            AudioVoice voice = _sfxVoices[i];
            if (!voice.active || voice.entry == null) continue;
            float v = BaseVolume(voice);
            if (voice.source != null) voice.source.volume = v;
            if (voice.sourceB != null) voice.sourceB.volume = v;
        }

        if (_ambienceSlots != null)
        {
            for (int i = 0; i < _ambienceSlots.Length; i++)
                if (_ambienceSlots[i].active) ApplyAmbienceVolume(_ambienceSlots[i]);
        }
    }

    public static float LinearToDb(float linear)
    {
        return linear <= 0.0001f ? -80f : Mathf.Log10(linear) * 20f;
    }

    // ------------------------------------------------------------------
    // 地图环境底噪（独立两路 2D 循环源，与 BGM 并存、低音量）
    // ------------------------------------------------------------------

    /// <summary>按 场景+地图 解析并应用环境底噪（无配置 / 显式 0 / 未知 → 淡出）。</summary>
    public void ApplyMapAmbience(string sceneName, string mapName)
    {
        int id = commonAudioConfig != null ? commonAudioConfig.GetAmbienceId(sceneName, mapName) : 0;
        SetAmbience(id);
    }

    /// <summary>淡出环境底噪（进主菜单 / 战斗场景等）。</summary>
    public void FadeOutAmbience() => SetAmbience(0);

    /// <summary>测试/诊断用：切换环境底噪编号（0 = 淡出）；同号（含待载）不重启。</summary>
    public void SetAmbience(int audioId)
    {
        if (_ambienceSlots == null) return;
        if (audioId < 0) audioId = 0;
        if (audioId == _ambienceTargetId) return;

        if (audioId == 0)
        {
            SilenceAmbienceTarget();
            return;
        }

        // 已有同 ID 槽位（在播或正在淡出）：不重新加载，平滑折返
        if (FindActiveAmbienceSlot(audioId) != null)
        {
            _ambienceTargetId = audioId;
            CancelPendingAmbience();
            for (int i = 0; i < _ambienceSlots.Length; i++)
            {
                AmbienceSlot slot = _ambienceSlots[i];
                if (slot.active) slot.fadeIn = slot.entry != null && slot.entry.id == audioId;
            }
            return;
        }

        if (_clipLoader == null)
        {
            WarnOnce("ambience-no-loader", "[AudioManager] 环境底噪加载器未就绪，跳过");
            SilenceAmbienceTarget();
            return;
        }
        if (!TryGetEntry(audioId, out AudioCatalogEntry entry))
        {
            SilenceAmbienceTarget();
            return;
        }

        _ambienceTargetId = audioId;
        CancelPendingAmbience();

        _ambiencePendingId = audioId;
        _ambiencePendingEntry = entry;
        _ambiencePendingClip = null;
        _ambiencePendingReady = false;
        _ambienceInFlight = true;
        int serial = ++_ambienceRequestSerial;
        _clipLoader.Acquire(audioId, clip => OnAmbienceLoaded(serial, audioId, clip));
    }

    /// <summary>按 unscaled 秒推进环境底噪线性交叉渐变（Update 每帧调用；测试可直接驱动）。</summary>
    public void TickAmbience(float deltaSeconds)
    {
        if (_ambienceSlots == null || deltaSeconds <= 0f) return;

        float step = deltaSeconds / AmbienceFadeSeconds;
        for (int i = 0; i < _ambienceSlots.Length; i++)
        {
            AmbienceSlot slot = _ambienceSlots[i];
            if (!slot.active) continue;

            slot.gain = Mathf.MoveTowards(slot.gain, slot.fadeIn ? 1f : 0f, step);
            ApplyAmbienceVolume(slot);

            if (!slot.fadeIn && slot.gain <= 0f)
                FreeAmbienceSlot(slot);
        }

        // 旧曲淡出退出后，等待中的第三首进入空槽
        TryPlacePendingAmbience();
    }

    private void SilenceAmbienceTarget()
    {
        _ambienceTargetId = 0;
        CancelPendingAmbience();
        if (_ambienceSlots == null) return;
        for (int i = 0; i < _ambienceSlots.Length; i++)
        {
            AmbienceSlot slot = _ambienceSlots[i];
            if (slot.active) slot.fadeIn = false;
        }
    }

    private AmbienceSlot FindActiveAmbienceSlot(int audioId)
    {
        if (_ambienceSlots == null) return null;
        for (int i = 0; i < _ambienceSlots.Length; i++)
        {
            AmbienceSlot slot = _ambienceSlots[i];
            if (slot.active && slot.entry != null && slot.entry.id == audioId) return slot;
        }
        return null;
    }

    /// <summary>作废在途 / 待入槽的加载；已拿到的引用立即归还，在途的由过期回调归还。</summary>
    private void CancelPendingAmbience()
    {
        _ambienceRequestSerial++;
        if (_ambiencePendingReady && _ambiencePendingEntry != null)
            _clipLoader?.Release(_ambiencePendingEntry.id);

        _ambiencePendingId = 0;
        _ambiencePendingEntry = null;
        _ambiencePendingClip = null;
        _ambiencePendingReady = false;
        _ambienceInFlight = false;
    }

    private void OnAmbienceLoaded(int serial, int audioId, AudioClip clip)
    {
        if (serial != _ambienceRequestSerial || !_ambienceInFlight || audioId != _ambiencePendingId)
        {
            _clipLoader?.Release(audioId);      // 过期 / 已取消：归还本次 Acquire 的引用
            return;
        }

        _ambienceInFlight = false;

        if (clip == null || clip.frequency <= 0 || clip.samples <= 0)
        {
            _clipLoader?.Release(audioId);
            Debug.LogWarning($"[AudioManager] 环境底噪 {audioId} 加载失败，保持当前环境音");
            _ambiencePendingId = 0;
            _ambiencePendingEntry = null;
            _ambiencePendingClip = null;
            _ambiencePendingReady = false;
            _ambienceTargetId = IncomingAmbienceId();   // 允许之后再次请求同一 ID 重试
            return;
        }

        _ambiencePendingClip = clip;
        _ambiencePendingReady = true;
        TryPlacePendingAmbience();
    }

    /// <summary>可保留的当前目标：只有正在淡入/在播槽算；正在淡出的槽不算，避免把淡出中的 ID 当作目标挡住重试。</summary>
    private int IncomingAmbienceId()
    {
        if (_ambienceSlots != null)
        {
            for (int i = 0; i < _ambienceSlots.Length; i++)
            {
                AmbienceSlot slot = _ambienceSlots[i];
                if (slot.active && slot.fadeIn && slot.entry != null) return slot.entry.id;
            }
        }
        return 0;
    }

    private void TryPlacePendingAmbience()
    {
        if (!_ambiencePendingReady) return;
        if (_ambiencePendingId == 0 || _ambienceTargetId != _ambiencePendingId ||
            _ambiencePendingEntry == null || _ambiencePendingClip == null)
        {
            CancelPendingAmbience();
            return;
        }

        AmbienceSlot slot = null;
        for (int i = 0; i < _ambienceSlots.Length; i++)
        {
            if (!_ambienceSlots[i].active) { slot = _ambienceSlots[i]; break; }
        }
        if (slot == null) return;               // 两路都在用（旧曲还在淡出）：等它退出

        for (int i = 0; i < _ambienceSlots.Length; i++)
        {
            AmbienceSlot other = _ambienceSlots[i];
            if (other.active && other.fadeIn) other.fadeIn = false;   // 旧曲同时淡出
        }

        slot.entry = _ambiencePendingEntry;
        slot.clip = _ambiencePendingClip;
        slot.gain = 0f;
        slot.fadeIn = true;
        slot.active = true;

        _ambiencePendingId = 0;
        _ambiencePendingEntry = null;
        _ambiencePendingClip = null;
        _ambiencePendingReady = false;

        AudioSource source = slot.source;
        source.Stop();
        source.clip = slot.clip;
        source.loop = true;
        source.pitch = 1f;
        source.volume = 0f;                     // 起播前先置零，避免首帧满音量
        source.Play();
        ApplyAmbienceVolume(slot);
    }

    private void FreeAmbienceSlot(AmbienceSlot slot)
    {
        if (slot.source != null)
        {
            slot.source.Stop();
            slot.source.clip = null;
            slot.source.volume = 0f;
        }
        if (slot.active && slot.entry != null)
            _clipLoader?.Release(slot.entry.id);

        slot.active = false;
        slot.entry = null;
        slot.clip = null;
        slot.gain = 0f;
        slot.fadeIn = false;
    }

    private void ApplyAmbienceVolume(AmbienceSlot slot)
    {
        if (slot == null || slot.source == null) return;
        // 有 Mixer 时由 SFX 组统一控制；无 Mixer 时在此乘一次 sfxVolume
        float track = audioMixer != null ? 1f : Mathf.Clamp01(sfxVolume);
        float target = slot.entry != null ? Mathf.Clamp01(slot.entry.volume) : 0f;
        slot.source.volume = Mathf.Clamp01(target * Mathf.Clamp01(slot.gain) * track);
    }

    private void ReleaseAmbience()
    {
        CancelPendingAmbience();
        if (_ambienceSlots != null)
        {
            for (int i = 0; i < _ambienceSlots.Length; i++)
            {
                if (_ambienceSlots[i] != null) FreeAmbienceSlot(_ambienceSlots[i]);
            }
        }
        _ambienceTargetId = 0;
    }

    // ------------------------------------------------------------------
    // 内部：查找 / 校验 / 池
    // ------------------------------------------------------------------

    private int NextSerial()
    {
        _nextSerial++;
        if (_nextSerial <= 0) _nextSerial = 1;
        return _nextSerial;
    }

    private bool TryGetEntry(int audioId, out AudioCatalogEntry entry)
    {
        entry = null;
        if (catalog == null)
        {
            WarnOnce("no-catalog:" + audioId, $"[AudioManager] 未配置 AudioCatalog，编号 {audioId} 跳过");
            return false;
        }
        if (!catalog.TryGet(audioId, out entry) || entry == null)
        {
            WarnOnce("missing:" + audioId, $"[AudioManager] 未找到音频编号 {audioId}");
            return false;
        }
        return true;
    }

    private bool TryGetEntryForBgm(int audioId, out AudioCatalogEntry entry)
    {
        if (!TryGetEntry(audioId, out entry)) return false;
        if (entry.category != AudioCategory.BGM)
        {
            WarnOnce("not-bgm:" + audioId, $"[AudioManager] 音频 {audioId} 分类是 {entry.category}，PlayBGM 只接受 BGM 分类");
            return false;
        }
        return true;
    }

    private bool TryGetEntryForSfx(int audioId, out AudioCatalogEntry entry)
    {
        if (!TryGetEntry(audioId, out entry)) return false;
        if (entry.category == AudioCategory.BGM)
        {
            WarnOnce("bgm-as-sfx:" + audioId, $"[AudioManager] 音频 {audioId} 是 BGM 分类，不能用 PlaySFX/PlayUI 播放");
            return false;
        }
        return true;
    }

    private void WarnOnce(string key, string message)
    {
        if (_warned.Add(key)) Debug.LogWarning(message);
    }

    private int CountActiveVoices(int audioId)
    {
        int count = 0;
        for (int i = 0; i < _sfxVoices.Count; i++)
        {
            AudioVoice voice = _sfxVoices[i];
            if (voice.active && voice.entry != null && voice.entry.id == audioId) count++;
        }
        return count;
    }

    private AudioVoice AcquireVoice()
    {
        for (int i = 0; i < _sfxVoices.Count; i++)
            if (!_sfxVoices[i].active) return _sfxVoices[i];

        // 池满：优先顶掉最早的普通（非循环）音效，不抢占 BGM
        AudioVoice oldest = null;
        for (int i = 0; i < _sfxVoices.Count; i++)
        {
            AudioVoice voice = _sfxVoices[i];
            if (voice.active && !voice.loop && (oldest == null || voice.serial < oldest.serial))
                oldest = voice;
        }
        if (oldest == null) return null;

        StopVoiceInternal(oldest);
        return oldest;
    }

    public bool IsVoicePlaying(int serial)
    {
        if (serial == 0) return false;
        if (_bgmVoice != null && _bgmVoice.active && _bgmVoice.serial == serial) return true;
        for (int i = 0; i < _sfxVoices.Count; i++)
            if (_sfxVoices[i].active && _sfxVoices[i].serial == serial) return true;
        return false;
    }

    public void StopVoice(int serial)
    {
        if (_bgmVoice != null && _bgmVoice.serial == serial)
        {
            _bgmRequestSerial++;
            _bgmPendingEntry = null;
            StopVoiceInternal(_bgmVoice);
            return;
        }
        for (int i = 0; i < _sfxVoices.Count; i++)
        {
            if (_sfxVoices[i].active && _sfxVoices[i].serial == serial)
            {
                StopVoiceInternal(_sfxVoices[i]);
                return;
            }
        }
    }

    private void StopVoiceInternal(AudioVoice voice)
    {
        if (voice == null) return;

        if (voice.source != null) { voice.source.Stop(); voice.source.clip = null; }
        if (voice.sourceB != null) { voice.sourceB.Stop(); voice.sourceB.clip = null; }

        if (voice.ownedLoopClip != null)
        {
            DestroyClip(voice.ownedLoopClip);
            voice.ownedLoopClip = null;
        }
        voice.simpleLoop = false;

        if (voice.holdRef && voice.entry != null)
            _clipLoader?.Release(voice.entry.id);

        voice.holdRef = false;
        voice.active = false;
        voice.loading = false;
        voice.paused = false;
        voice.fadingIn = false;
        voice.entry = null;
        voice.clip = null;
        voice.serial = 0;
    }
}
