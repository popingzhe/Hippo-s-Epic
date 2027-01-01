using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Audio;

/// <summary>
/// 地图环境底噪（Ambience）EditMode 回归：
/// - CommonAudioConfig.asset 14 地图映射（Behind_Moon 显式 0 静音）与解析规则
/// - 独立两路 2D 循环源、Catalog.volume 低音量、起播前清零、unscaled 1.5s 线性交叉渐变
/// - 同 ID 不重启、A→B→A 折返、第三首等旧曲退出、显式 0/未知淡出
/// - 过期异步 / 失败重试 / 停止 / 销毁释放（每次 Acquire 对应 Release）
/// - SceneBGMController 接线与 BGM/战斗隔离、SFX 音量滑条
/// </summary>
class AmbienceTests
{
    private const string GuidA = "a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1";
    private const string GuidB = "b2b2b2b2b2b2b2b2b2b2b2b2b2b2b2b2";
    private const string GuidC = "c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3c3";
    private const string GuidD = "d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4d4";
    private const string GuidE = "e5e5e5e5e5e5e5e5e5e5e5e5e5e5e5e5";

    private sealed class FakeLoad : IAudioClipLoad
    {
        public bool IsDone { get; private set; }
        public AudioClip Result { get; private set; }
        public bool Released { get; private set; }
        private Action<AudioClip> _callback;

        public void OnCompleted(Action<AudioClip> callback) { _callback = callback; }
        public void Release() { Released = true; }
        public void Complete(AudioClip clip) { IsDone = true; Result = clip; _callback?.Invoke(clip); }
        public void Fail() { IsDone = true; Result = null; _callback?.Invoke(null); }
    }

    private CommonAudioConfig cfg;
    private AudioCatalog catalog;
    private GameObject go;
    private AudioManager manager;
    private readonly List<FakeLoad> loads = new List<FakeLoad>();
    private AudioClip clipA;
    private AudioClip clipB;
    private AudioClip clipC;
    private AudioClip clipD;
    private AudioClip clipE;

    private bool _hadBgm;
    private bool _hadSfx;
    private float _oldBgm;
    private float _oldSfx;
    private AudioManager _prevAudio;

    // 测试隔离：保存/恢复全局静态配置，避免污染其他测试
    private Func<AudioCatalog, AudioClipLoader> _savedClipLoaderFactory;
    private FieldInfo _coordinatorField;
    private object _savedCoordinator;
    private Func<int, CharacterSoundProfile> _savedVoiceResolver;
    private EmotionPresets _savedVoicePresets;
    private Action<int, float, float> _savedVoicePlaySink;
    private float _savedPunctuationScale;
    private Dictionary<int, CharacterSoundProfile> _savedVoiceProfiles;
    private FieldInfo _dialogDefaultPresetsField;
    private object _savedDefaultPresets;

    [SetUp]
    public void Setup()
    {
        loads.Clear();

        _savedClipLoaderFactory = AudioManager.ClipLoaderFactory;

        _coordinatorField = typeof(SceneBGMController).GetField("_coordinator",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(_coordinatorField, "找不到 SceneBGMController._coordinator");
        _savedCoordinator = _coordinatorField.GetValue(null);
        SceneBGMController.ResetState();

        _savedVoiceResolver = DialogVoiceService.ProfileResolver;
        _savedVoicePresets = DialogVoiceService.Presets;
        _savedVoicePlaySink = DialogVoiceService.PlaySink;
        _savedPunctuationScale = DialogVoiceService.CurrentPunctuationPauseScale;
        _savedVoiceProfiles = new Dictionary<int, CharacterSoundProfile>(DialogVoiceService.Profiles);
        _dialogDefaultPresetsField = typeof(DialogVoiceService).GetField("_defaultPresets",
            BindingFlags.Static | BindingFlags.NonPublic);
        _savedDefaultPresets = _dialogDefaultPresetsField != null
            ? _dialogDefaultPresetsField.GetValue(null)
            : null;

        _hadBgm = PlayerPrefs.HasKey(AudioManager.BGMVolumePrefKey);
        _hadSfx = PlayerPrefs.HasKey(AudioManager.SFXVolumePrefKey);
        _oldBgm = _hadBgm ? PlayerPrefs.GetFloat(AudioManager.BGMVolumePrefKey) : 1f;
        _oldSfx = _hadSfx ? PlayerPrefs.GetFloat(AudioManager.SFXVolumePrefKey) : 1f;
        PlayerPrefs.DeleteKey(AudioManager.BGMVolumePrefKey);
        PlayerPrefs.DeleteKey(AudioManager.SFXVolumePrefKey);

        cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Staff_Lounge", mapName = "Staff Lounge", audioId = 60001 });
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Staff_Lounge", mapName = "Underground Boxing Gym", audioId = 60002 });
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Staff_Lounge", mapName = "Out_Side_Gym", audioId = 60004 });
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Outer_City", mapName = "Behind_Moon", audioId = 0 });
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Punk_City", mapName = "Punk_City_Ground", audioId = 60003 });
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Silent", mapName = "SilentMap", audioId = 0 });

        catalog = ScriptableObject.CreateInstance<AudioCatalog>();
        catalog.entries.Add(MakeEntry(60001, "Amb A", GuidA));
        catalog.entries.Add(MakeEntry(60002, "Amb B", GuidB));
        catalog.entries.Add(MakeEntry(60003, "Amb C", GuidC));
        catalog.entries.Add(MakeEntry(60004, "Amb D", GuidD));
        catalog.entries.Add(MakeEntry(60005, "Amb E", GuidE));
        catalog.RebuildIndex();

        clipA = AudioClip.Create("ambClipA", 4410, 1, 44100, false);
        clipB = AudioClip.Create("ambClipB", 4410, 1, 44100, false);
        clipC = AudioClip.Create("ambClipC", 4410, 1, 44100, false);
        clipD = AudioClip.Create("ambClipD", 4410, 1, 44100, false);
        clipE = AudioClip.Create("ambClipE", 4410, 1, 44100, false);

        AudioManager.ClipLoaderFactory = c => new AudioClipLoader(c, r =>
        {
            FakeLoad f = new FakeLoad();
            loads.Add(f);
            return f;
        });

        go = new GameObject("AmbienceTests");
        manager = go.AddComponent<AudioManager>();
        SerializedObject so = new SerializedObject(manager);
        so.FindProperty("catalog").objectReferenceValue = catalog;
        so.FindProperty("commonAudioConfig").objectReferenceValue = cfg;
        so.ApplyModifiedPropertiesWithoutUndo();
        InvokePrivate(manager, "Awake");

        ManagerRegistry.TryGet<AudioManager>(out _prevAudio);
        ManagerRegistry.Register(manager);
    }

    [TearDown]
    public void TearDown()
    {
        SceneBGMController.ResetState();
        if (_coordinatorField != null) _coordinatorField.SetValue(null, _savedCoordinator);

        if (_prevAudio != null) ManagerRegistry.Register(_prevAudio);
        else ManagerRegistry.Unregister<AudioManager>();

        AudioManager.ClipLoaderFactory = _savedClipLoaderFactory;

        DialogVoiceService.ProfileResolver = _savedVoiceResolver;
        DialogVoiceService.Presets = _savedVoicePresets;
        DialogVoiceService.PlaySink = _savedVoicePlaySink;
        DialogVoiceService.CurrentPunctuationPauseScale = _savedPunctuationScale;
        DialogVoiceService.Profiles.Clear();
        if (_savedVoiceProfiles != null)
        {
            foreach (KeyValuePair<int, CharacterSoundProfile> kv in _savedVoiceProfiles)
                DialogVoiceService.Profiles[kv.Key] = kv.Value;
        }
        _dialogDefaultPresetsField?.SetValue(null, _savedDefaultPresets);

        RestoreKey(AudioManager.BGMVolumePrefKey, _hadBgm, _oldBgm);
        RestoreKey(AudioManager.SFXVolumePrefKey, _hadSfx, _oldSfx);

        if (go != null) UnityEngine.Object.DestroyImmediate(go);
        if (catalog != null) UnityEngine.Object.DestroyImmediate(catalog);
        if (cfg != null) UnityEngine.Object.DestroyImmediate(cfg);
        if (clipA != null) UnityEngine.Object.DestroyImmediate(clipA);
        if (clipB != null) UnityEngine.Object.DestroyImmediate(clipB);
        if (clipC != null) UnityEngine.Object.DestroyImmediate(clipC);
        if (clipD != null) UnityEngine.Object.DestroyImmediate(clipD);
        if (clipE != null) UnityEngine.Object.DestroyImmediate(clipE);
        loads.Clear();
    }

    private static AudioCatalogEntry MakeEntry(int id, string name, string guid)
    {
        return new AudioCatalogEntry
        {
            id = id,
            displayName = name,
            category = AudioCategory.Other,
            clip = new AssetReference(guid),
            loop = true,
            volume = 0.06f,
        };
    }

    private static void RestoreKey(string key, bool had, float oldValue)
    {
        if (had) PlayerPrefs.SetFloat(key, oldValue);
        else PlayerPrefs.DeleteKey(key);
    }

    private static void InvokePrivate(object target, string method)
    {
        MethodInfo m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(m, $"找不到方法 {method}");
        m.Invoke(target, null);
    }

    private void Apply(string scene, string map) => manager.ApplyMapAmbience(scene, map);

    private AudioSource SourceWithClip(AudioClip clip)
    {
        for (int i = 0; i < 2; i++)
        {
            AudioSource s = manager.GetAmbienceSource(i);
            if (s != null && s.clip == clip) return s;
        }
        return null;
    }

    private float TotalAmbienceVolume()
    {
        float sum = 0f;
        for (int i = 0; i < 2; i++)
        {
            AudioSource s = manager.GetAmbienceSource(i);
            if (s != null && s.clip != null) sum += s.volume;
        }
        return sum;
    }

    // ------------------------------------------------------------------
    // 配置与解析规则
    // ------------------------------------------------------------------

    [Test]
    public void ConfigAsset_All14Maps_MappedAsSpecified_BehindMoonExplicitZero()
    {
        CommonAudioConfig asset = AssetDatabase.LoadAssetAtPath<CommonAudioConfig>(
            "Assets/Configs/Audio/CommonAudioConfig.asset");
        Assert.IsNotNull(asset, "CommonAudioConfig.asset 必须可加载");
        Assert.IsNotNull(asset.ambienceEntries, "应包含环境底噪配置列表");
        Assert.AreEqual(14, asset.ambienceEntries.Count, "14 个地图各一行配置");

        var expected = new (string scene, string map, int id)[]
        {
            ("Scene_Punks_Shelter", "Punks_Shelter", 60003),
            ("Scene_Doomed_Hospital", "Body_house", 60002),
            ("Scene_Doomed_Hospital", "Inner_hospital", 60002),
            ("Scene_Doomed_Hospital", "Out_hospital", 60004),
            ("Scene_Outer_City", "Behind_Moon", 0),
            ("Scene_Outer_City", "Outer_City_Ground", 60004),
            ("Scene_Punk_City", "Punk_City_Ground", 60005),
            ("Scene_Punk_City", "Punk_City_inmovie", 60001),
            ("Scene_Punk_City", "Punk_City_movie", 60005),
            ("Scene_Sewer", "Sewer_Surface", 60002),
            ("Scene_Staff_Lounge", "Out_Side_Gym", 60004),
            ("Scene_Staff_Lounge", "Staff Lounge", 60001),
            ("Scene_Staff_Lounge", "Underground Boxing Gym", 60002),
            ("Temple", "temple", 60001),
        };

        foreach ((string scene, string map, int id) in expected)
            Assert.AreEqual(id, asset.GetAmbienceId(scene, map), $"{scene}/{map}");

        bool behindMoonRow = false;
        foreach (CommonAudioAmbienceEntry e in asset.ambienceEntries)
        {
            if (e != null && e.sceneName == "Scene_Outer_City" && e.mapName == "Behind_Moon")
            {
                behindMoonRow = true;
                Assert.AreEqual(0, e.audioId, "Behind_Moon 必须显式填 0（淡出环境音，BGM 照旧）");
            }
        }
        Assert.IsTrue(behindMoonRow, "Behind_Moon 仍要保留一条显式 0 的配置行");
        Assert.AreEqual(0, asset.GetAmbienceId("Scene_Unknown", "NoSuchMap"));
    }

    [Test]
    public void Resolve_ExactMapBeatsSceneDefault_AndExplicitZeroOverridesFallback()
    {
        CommonAudioConfig c = ScriptableObject.CreateInstance<CommonAudioConfig>();
        try
        {
            c.ambienceEntries.Add(null);
            c.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = null, mapName = "X", audioId = 60005 });
            c.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_A", mapName = "", audioId = 60001 });
            c.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_A", mapName = "MapX", audioId = 60002 });
            c.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_A", mapName = "Silent", audioId = 0 });
            c.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_B", mapName = "MapY", audioId = 60003 });

            Assert.AreEqual(60002, c.GetAmbienceId("Scene_A", "MapX"), "精确 scene+map 优先于场景默认");
            Assert.AreEqual(60001, c.GetAmbienceId("Scene_A", "OtherMap"), "无精确行时回落到场景默认（空 mapName）");
            Assert.AreEqual(60001, c.GetAmbienceId("Scene_A", ""), "空地图名同样命中场景默认");
            Assert.AreEqual(60001, c.GetAmbienceId("Scene_A", null), "空地图名同样命中场景默认");
            Assert.AreEqual(0, c.GetAmbienceId("Scene_A", "Silent"), "精确行显式 0 覆盖场景默认");
            Assert.AreEqual(60001, c.GetAmbienceId("Scene_A", "mapx"), "地图名精确匹配区分大小写：回落到场景默认");
            Assert.AreEqual(0, c.GetAmbienceId("Scene_B", "mapy"), "场景无默认且精确匹配区分大小写 → 0");
            Assert.AreEqual(0, c.GetAmbienceId("Scene_B", "Other"), "场景无默认且无精确匹配 → 0");
            Assert.AreEqual(60003, c.GetAmbienceId("Scene_B", "MapY"));
            Assert.AreEqual(0, c.GetAmbienceId("Scene_Unknown", "MapX"));
            Assert.AreEqual(0, c.GetAmbienceId(null, "MapX"));

            CommonAudioConfig empty = ScriptableObject.CreateInstance<CommonAudioConfig>();
            Assert.AreEqual(0, empty.GetAmbienceId("Scene_A", "MapX"), "无配置 = 静音");
            UnityEngine.Object.DestroyImmediate(empty);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(c);
        }
    }

    // ------------------------------------------------------------------
    // 起播 / 淡入 / 同 ID
    // ------------------------------------------------------------------

    [Test]
    public void ApplyMapAmbience_StartsAtZero_ThenLinearFadeInOver1_5s()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(1, loads.Count);
        Assert.IsTrue(manager.HasPendingAmbience);

        loads[0].Complete(clipA);

        AudioSource src = SourceWithClip(clipA);
        Assert.IsNotNull(src, "加载完成后应挂到独立环境源");
        Assert.AreEqual(0f, src.volume, 0f, "起播前先置零");
        Assert.IsTrue(src.loop);
        Assert.IsFalse(src.playOnAwake);
        Assert.AreEqual(0f, src.spatialBlend, "2D（spatialBlend=0）");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));

        AudioSource s0 = manager.GetAmbienceSource(0);
        AudioSource s1 = manager.GetAmbienceSource(1);
        Assert.IsNotNull(s0);
        Assert.IsNotNull(s1);
        Assert.AreNotSame(s0, s1, "两个独立 AudioSource");
        Assert.IsTrue(s0.loop && s1.loop);
        Assert.IsFalse(s0.playOnAwake || s1.playOnAwake);

        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.06f * 0.5f, src.volume, 1e-4f, "线性渐变中点应为一半");
        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.06f, src.volume, 1e-4f, "1.5s 后到达 Catalog.volume");
        manager.TickAmbience(2f);
        Assert.AreEqual(0.06f, src.volume, 1e-4f, "不超目标音量");
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
    }

    [Test]
    public void SameId_PendingOrPlaying_DoesNotRestart()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        Assert.AreEqual(1, loads.Count, "待载相同不重复 Acquire");

        loads[0].Complete(clipA);
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        Assert.AreEqual(1, loads.Count, "在播相同不重启");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));

        manager.TickAmbience(1.5f);
        float v = SourceWithClip(clipA).volume;
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        Assert.AreEqual(v, SourceWithClip(clipA).volume, 1e-5f);
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(1, loads.Count);
    }

    // ------------------------------------------------------------------
    // 交叉渐变 / 折返 / 第三首
    // ------------------------------------------------------------------

    [Test]
    public void Crossfade_AtoB_NoVolumeBoost_OldReleasedAfterFadeOut()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);
        AudioSource a = SourceWithClip(clipA);
        Assert.AreEqual(0.06f, a.volume, 1e-4f);

        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");
        Assert.AreEqual(60002, manager.AmbienceTargetId);
        Assert.AreEqual(2, loads.Count);
        loads[1].Complete(clipB);
        AudioSource b = SourceWithClip(clipB);
        Assert.IsNotNull(b);
        Assert.AreEqual(0f, b.volume, 1e-5f, "新曲起播音量为 0");

        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.03f, a.volume, 1e-4f, "旧曲线性减半");
        Assert.AreEqual(0.03f, b.volume, 1e-4f, "新曲线性过半");
        Assert.AreEqual(0.06f, TotalAmbienceVolume(), 1e-4f, "交叉渐变总和不增大");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60002));

        manager.TickAmbience(0.75f);
        Assert.IsNull(a.clip, "淡出完成应清 clip");
        Assert.AreEqual(0f, a.volume, 1e-5f);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001), "淡出完成释放旧引用");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60002));
        Assert.AreEqual(0.06f, b.volume, 1e-4f);
        Assert.AreEqual(60002, manager.CurrentAmbienceId);
        Assert.IsTrue(loads[0].Released, "引用归零后释放底层加载句柄");
    }

    [Test]
    public void FastSwitch_A_B_A_ReversesWithoutReload()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);

        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");
        loads[1].Complete(clipB);
        manager.TickAmbience(0.5f);
        AudioSource a = SourceWithClip(clipA);
        AudioSource b = SourceWithClip(clipB);
        float aMid = a.volume, bMid = b.volume;
        Assert.IsTrue(aMid > 0f && bMid > 0f);
        Assert.AreEqual(0.06f, aMid + bMid, 1e-4f);

        Apply("Scene_Staff_Lounge", "Staff Lounge");     // 折返 A
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(2, loads.Count, "A 仍在播：折返不重新 Acquire");
        manager.TickAmbience(0.1f);
        Assert.Greater(a.volume, aMid, "A 音量回升");
        Assert.Less(b.volume, bMid, "B 音量下降");
        Assert.AreEqual(0.06f, a.volume + b.volume, 1e-4f, "折返也不叠加变大");

        manager.TickAmbience(1.5f);
        Assert.AreEqual(0.06f, a.volume, 1e-4f);
        Assert.IsNull(b.clip);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002));
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
        Assert.AreEqual(2, loads.Count, "全程只有两次加载");
    }

    [Test]
    public void FastSwitch_BackToPlayingWhileNewPending_CancelsPendingAndReleasesLateCallback()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);

        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");   // B 加载中
        Assert.AreEqual(2, loads.Count);
        Assert.AreEqual(60002, manager.AmbienceTargetId);

        Apply("Scene_Staff_Lounge", "Staff Lounge");             // 回 A：作废 B
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.IsFalse(manager.HasPendingAmbience);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);

        loads[1].Complete(clipB);                                // 迟到的 B
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002), "过期回调必须 Release");
        Assert.IsNull(SourceWithClip(clipB), "过期 B 不能起播");
        Assert.AreEqual(2, loads.Count);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);
    }

    [Test]
    public void ThirdTrack_WaitsForOldToExit_ThenCrossfadesToNewest_NoBoost()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");              // A
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);

        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");    // B
        loads[1].Complete(clipB);
        manager.TickAmbience(0.5f);                               // A 淡出中，B 淡入中

        manager.SetAmbience(60003);                               // C：第三首
        Assert.AreEqual(3, loads.Count);
        loads[2].Complete(clipC);                                 // 两槽都占用 → C 等待
        Assert.IsNull(SourceWithClip(clipC), "两路都占用时第三首不能直接抢槽");
        Assert.IsTrue(manager.HasPendingAmbience);
        Assert.AreEqual(60003, manager.AmbienceTargetId);
        Assert.AreEqual(0.06f, TotalAmbienceVolume(), 1e-4f);

        float guard = 0f;
        while (SourceWithClip(clipA) != null && guard < 5f)
        {
            manager.TickAmbience(0.1f);
            guard += 0.1f;
            Assert.LessOrEqual(TotalAmbienceVolume(), 0.06f + 1e-4f, "任何时刻总音量不超过单曲目标");
        }
        Assert.IsNull(SourceWithClip(clipA), "旧曲应先淡出退出");
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));

        AudioSource c = SourceWithClip(clipC);
        Assert.IsNotNull(c, "旧曲退出后第三首进入空槽");
        Assert.AreEqual(0f, c.volume, 1e-5f, "第三首也从 0 开始");
        Assert.IsFalse(manager.HasPendingAmbience);

        manager.TickAmbience(0.75f);
        AudioSource b = SourceWithClip(clipB);
        Assert.IsNotNull(b);
        Assert.Greater(b.volume, 0f);
        Assert.Greater(c.volume, 0f);
        Assert.AreEqual(0.06f, b.volume + c.volume, 1e-4f, "B→C 继续线性交叉渐变");

        manager.TickAmbience(1.5f);
        Assert.AreEqual(0.06f, c.volume, 1e-4f);
        Assert.IsNull(SourceWithClip(clipB));
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002));
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60003));
        Assert.AreEqual(60003, manager.CurrentAmbienceId);
    }

    // ------------------------------------------------------------------
    // 显式 0 / 未知 / 失败 / 过期 / 停止
    // ------------------------------------------------------------------

    [Test]
    public void ExplicitZero_UnknownMap_AndMissingCatalogId_FadeOutAndRelease()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);
        AudioSource a = SourceWithClip(clipA);

        Apply("Scene_Silent", "SilentMap");      // 显式 0
        Assert.AreEqual(0, manager.AmbienceTargetId);
        Assert.IsFalse(manager.HasPendingAmbience);
        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.03f, a.volume, 1e-4f, "淡出线性减半");
        manager.TickAmbience(0.75f);
        Assert.IsNull(a.clip);
        Assert.AreEqual(0f, a.volume, 1e-5f);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(1, loads.Count);

        // 重新回图后恢复
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        Assert.AreEqual(2, loads.Count);
        loads[1].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);

        // 未配置的场景/地图
        Apply("Scene_Nowhere", "Void");
        Assert.AreEqual(0, manager.AmbienceTargetId);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));

        // 配置指向不存在的 Catalog 编号：不崩、按静音淡出、不发起 Acquire
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Bad", mapName = "BadMap", audioId = 69999 });
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Bad", mapName = "GoodMap", audioId = 60001 });
        Apply("Scene_Bad", "GoodMap");
        Assert.AreEqual(3, loads.Count);
        loads[2].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);

        Apply("Scene_Bad", "BadMap");
        Assert.AreEqual(0, manager.AmbienceTargetId);
        Assert.AreEqual(3, loads.Count, "缺编号不应发起 Acquire");
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
    }

    [Test]
    public void LoadFailure_KeepsCurrent_AndAllowsRetrySameId()
    {
        // 无在播时失败：目标归零，可重试
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Fail();
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.AmbienceTargetId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
        Assert.IsFalse(manager.HasPendingAmbience);

        Apply("Scene_Staff_Lounge", "Staff Lounge");     // 重试成功
        Assert.AreEqual(2, loads.Count);
        loads[1].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);

        // 有在播时失败：保持当前，目标回落到当前在播（允许再次请求 B）
        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");
        Assert.AreEqual(3, loads.Count);
        loads[2].Fail();
        Assert.AreEqual(60001, manager.CurrentAmbienceId, "加载失败保持当前环境音");
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002), "失败引用归还");
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.IsFalse(manager.HasPendingAmbience);

        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");   // 重试
        Assert.AreEqual(4, loads.Count, "失败后同 ID 可重试");
        loads[3].Complete(clipB);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60002, manager.CurrentAmbienceId);
        Assert.AreEqual(0.06f, SourceWithClip(clipB).volume, 1e-4f);
        Assert.IsNull(SourceWithClip(clipA));
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
    }

    [Test]
    public void FailureWhileOldIsFadingOut_ResetsTargetToZero_AndReloadsOldAfterFadeOut()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");     // A
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);

        manager.FadeOutAmbience();                       // A 进入淡出
        Assert.AreEqual(0, manager.AmbienceTargetId);
        Apply("Scene_Staff_Lounge", "Underground Boxing Gym"); // B 加载
        Assert.AreEqual(2, loads.Count);
        loads[1].Fail();                                 // B 失败：此时没有 fadeIn 槽

        Assert.AreEqual(0, manager.AmbienceTargetId, "淡出中的 A 不能被当作可保留目标");
        Assert.AreEqual(60001, manager.CurrentAmbienceId, "A 仍在淡出（可听）");

        manager.TickAmbience(1.5f);                      // A 淡出完成并释放
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));

        Apply("Scene_Staff_Lounge", "Staff Lounge");     // 重新请求 A：不能被同号判断挡住
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(3, loads.Count, "淡出完成后重新请求 A 应重新 Acquire");
        loads[2].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
    }

    [Test]
    public void StaleAsync_AfterNewerRequestOrStop_IsReleasedAndIgnored()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);

        manager.SetAmbience(60002);     // B 加载中
        manager.SetAmbience(60003);     // C 覆盖目标
        Assert.AreEqual(60003, manager.AmbienceTargetId);
        loads[1].Complete(clipB);       // B 迟到
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002), "过期 B 的 Acquire 必须 Release");
        Assert.IsNull(SourceWithClip(clipB), "过期 B 不能起播");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001), "A 未受影响");

        manager.FadeOutAmbience();      // 停止：作废在途 C
        Assert.AreEqual(0, manager.AmbienceTargetId);
        loads[2].Complete(clipC);       // C 迟到
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60003));
        Assert.IsNull(SourceWithClip(clipC));
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(3, loads.Count);
    }

    [Test]
    public void SynchronousAcquire_SharedResource_StartsAtZero_AndCrossfades()
    {
        // 60006 与 60001 指向同一资源键：60001 已加载后，60006 的 Acquire 会同步回调
        Assert.IsTrue(catalog.AddEntry(MakeEntry(60006, "Amb sync", GuidA)));
        cfg.ambienceEntries.Add(new CommonAudioAmbienceEntry { sceneName = "Scene_Sync", mapName = "Map", audioId = 60006 });

        Apply("Scene_Staff_Lounge", "Staff Lounge");       // 60001
        Assert.AreEqual(1, loads.Count);
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0.06f, TotalAmbienceVolume(), 1e-4f);

        Apply("Scene_Sync", "Map");                        // 60006：同步命中已加载资源
        Assert.AreEqual(60006, manager.AmbienceTargetId);
        Assert.AreEqual(1, loads.Count, "共享资源不再发起新加载");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60006));
        Assert.AreEqual(0.06f, TotalAmbienceVolume(), 1e-4f, "同步起播的新曲音量为 0，不叠加");

        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.06f, TotalAmbienceVolume(), 1e-4f, "交叉渐变中总和不增大");
        manager.TickAmbience(0.75f);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001), "旧引用释放");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60006));
        Assert.AreEqual(60006, manager.CurrentAmbienceId);
        Assert.AreEqual(0.06f, TotalAmbienceVolume(), 1e-4f);
    }

    // ------------------------------------------------------------------
    // 音量 / Mixer
    // ------------------------------------------------------------------

    [Test]
    public void SfxVolumeSlider_ScalesAmbienceOnce_WithoutMixer()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        AudioSource a = SourceWithClip(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0.06f, a.volume, 1e-4f);

        manager.SetSFXVolume(0.5f);
        Assert.AreEqual(0.03f, a.volume, 1e-4f, "非 Mixer 回退乘 sfxVolume 一次");

        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.03f, a.volume, 1e-4f);

        Apply("Scene_Staff_Lounge", "Underground Boxing Gym");
        loads[1].Complete(clipB);
        manager.TickAmbience(0.75f);
        Assert.AreEqual(0.015f, a.volume, 1e-4f, "淡出时仍乘 sfxVolume");
        Assert.AreEqual(0.015f, SourceWithClip(clipB).volume, 1e-4f);

        manager.SetSFXVolume(0f);
        Assert.AreEqual(0f, a.volume, 1e-5f);
        Assert.AreEqual(0f, SourceWithClip(clipB).volume, 1e-5f);

        manager.SetSFXVolume(1f);
        Assert.AreEqual(0.03f, a.volume, 1e-4f);
        Assert.AreEqual(0.03f, SourceWithClip(clipB).volume, 1e-4f);
    }

    [Test]
    public void WithMixer_SourcesRouteToSfxGroup_AndSfxVolumeNotAppliedTwice()
    {
        AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>("Assets/Audio/Mixer/GameAudio.mixer");
        Assert.IsNotNull(mixer, "GameAudio.mixer 必须存在");
        AudioMixerGroup[] sfxGroups = mixer.FindMatchingGroups("SFX");
        Assert.IsTrue(sfxGroups.Length > 0, "GameAudio.mixer 应有 SFX 组");

        PlayerPrefs.SetFloat(AudioManager.SFXVolumePrefKey, 0.5f);
        GameObject go2 = new GameObject("AmbienceMixerTest");
        AudioManager m2 = go2.AddComponent<AudioManager>();
        SerializedObject so = new SerializedObject(m2);
        so.FindProperty("catalog").objectReferenceValue = catalog;
        so.FindProperty("commonAudioConfig").objectReferenceValue = cfg;
        so.FindProperty("audioMixer").objectReferenceValue = mixer;
        so.ApplyModifiedPropertiesWithoutUndo();
        InvokePrivate(m2, "Awake");
        try
        {
            for (int i = 0; i < 2; i++)
            {
                AudioSource s = m2.GetAmbienceSource(i);
                Assert.IsNotNull(s);
                Assert.AreEqual(sfxGroups[0], s.outputAudioMixerGroup, "环境源必须走 SFX Mixer 组");
            }
            Assert.AreEqual(0.5f, m2.GetSFXVolume(), 1e-5f);

            m2.ApplyMapAmbience("Scene_Staff_Lounge", "Staff Lounge");
            loads[loads.Count - 1].Complete(clipA);
            m2.TickAmbience(1.5f);

            float vol = 0f;
            for (int i = 0; i < 2; i++)
            {
                AudioSource s = m2.GetAmbienceSource(i);
                if (s.clip != null) vol += s.volume;
            }
            Assert.AreEqual(0.06f, vol, 1e-4f, "有 Mixer 时音量交给 SFX 组，不再乘 sfxVolume");
        }
        finally
        {
            InvokePrivate(m2, "OnDestroy");
            UnityEngine.Object.DestroyImmediate(go2);
        }
    }

    // ------------------------------------------------------------------
    // SceneBGMController 接线 & 生命周期
    // ------------------------------------------------------------------

    [Test]
    public void SceneBgmController_MapLoadedAlwaysAppliesAmbience_BattleAndMenuFadeOut()
    {
        SceneBGMController.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(60001, manager.AmbienceTargetId, "OnMapLoaded 应应用地图环境底噪");
        Assert.AreEqual(1, loads.Count);
        loads[0].Complete(clipA);

        SceneBGMController.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", -1);
        Assert.AreEqual(60001, manager.AmbienceTargetId, "BGM 静音覆盖不阻止环境底噪");
        Assert.AreEqual(1, loads.Count, "同 ID 不重启");

        SceneBGMController.OnMapLoaded("Scene_Staff_Lounge", "Underground Boxing Gym", SceneBgmRules.MapMute);
        Assert.AreEqual(60002, manager.AmbienceTargetId, "BGM 覆盖/是否同曲不影响环境底噪切换");
        Assert.AreEqual(2, loads.Count);

        // 主菜单：淡出并作废在途加载
        SceneBGMController.OnSceneEntered("Scene_Init");
        Assert.AreEqual(0, manager.AmbienceTargetId, "OnSceneEntered（主菜单）应淡出环境底噪");
        loads[1].Complete(clipB);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002), "菜单切换作废在途加载并归还引用");
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));

        // 回图恢复
        SceneBGMController.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(3, loads.Count);
        loads[2].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
        float vol = SourceWithClip(clipA).volume;
        Assert.AreEqual(0.06f, vol, 1e-4f);

        // 进入战斗 / 中止战斗：不动环境底噪
        SceneBGMController.OnBattleStarted("Staff Lounge");
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(vol, SourceWithClip(clipA).volume, 1e-5f);

        SceneBGMController.OnBattleAborted();
        Assert.AreEqual(60001, manager.AmbienceTargetId, "OnBattleAborted 不动环境底噪");
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(vol, SourceWithClip(clipA).volume, 1e-5f);

        // 战斗场景就绪：淡出
        SceneBGMController.OnBattleStarted("Staff Lounge");
        SceneBGMController.OnBattleSceneEntered("Scene_Battle");
        Assert.AreEqual(0, manager.AmbienceTargetId, "OnBattleSceneEntered 应淡出环境底噪");
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));

        // 战斗结束：不动环境底噪；回图自然恢复
        int loadsBeforeEnd = loads.Count;
        SceneBGMController.OnBattleEnded();
        Assert.AreEqual(0, manager.AmbienceTargetId, "OnBattleEnded 不动环境底噪");
        Assert.AreEqual(loadsBeforeEnd, loads.Count);

        SceneBGMController.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(60001, manager.AmbienceTargetId, "战后回图自然恢复");
        Assert.AreEqual(loadsBeforeEnd + 1, loads.Count);
        loads[loads.Count - 1].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);

        // 显式 0 的地图（Behind_Moon）：淡出环境音
        SceneBGMController.OnMapLoaded("Scene_Outer_City", "Behind_Moon", -1);
        Assert.AreEqual(0, manager.AmbienceTargetId, "Behind_Moon 显式 0 应淡出环境音");
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
    }

    [Test]
    public void InPlaceBattle_OnBattleEndedRestoresAmbienceWithoutMapLoaded_RepeatedDoesNotReload()
    {
        SceneBGMController.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(1, loads.Count);
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);

        // 原地战斗：无 SceneController 时战斗场景名就是原场景名
        SceneBGMController.OnBattleStarted("Staff Lounge");
        SceneBGMController.OnBattleSceneEntered("Scene_Staff_Lounge");
        Assert.AreEqual(0, manager.AmbienceTargetId, "战斗场景进入后淡出环境底噪");
        manager.TickAmbience(1.5f);
        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));

        // 不调用 OnMapLoaded，直接 OnBattleEnded 恢复环境底噪
        SceneBGMController.OnBattleEnded();
        Assert.AreEqual(60001, manager.AmbienceTargetId, "原地战斗结束应直接恢复环境底噪");
        Assert.AreEqual(2, loads.Count, "淡出释放后恢复需要重新加载");
        loads[1].Complete(clipA);
        manager.TickAmbience(1.5f);
        Assert.AreEqual(60001, manager.CurrentAmbienceId);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));

        // 重复 OnBattleEnded 不再恢复/重载
        SceneBGMController.OnBattleEnded();
        Assert.AreEqual(2, loads.Count, "重复 OnBattleEnded 不应再次加载环境底噪");
        Assert.AreEqual(60001, manager.AmbienceTargetId);
        Assert.AreEqual(0.06f, SourceWithClip(clipA).volume, 1e-4f);
        Assert.AreEqual(1, manager.ClipLoader.GetRefCount(60001));
    }

    [Test]
    public void OnDestroy_StopsAmbience_ReleasesSlotsAndPending_AndLoaderRefs()
    {
        Apply("Scene_Staff_Lounge", "Staff Lounge");
        loads[0].Complete(clipA);
        manager.TickAmbience(1.5f);
        manager.SetAmbience(60002);      // 待载（在途）
        Assert.AreEqual(2, loads.Count);

        InvokePrivate(manager, "OnDestroy");

        Assert.AreEqual(0, manager.CurrentAmbienceId);
        Assert.AreEqual(0, manager.AmbienceTargetId);
        Assert.IsNull(manager.GetAmbienceSource(0).clip, "销毁应停/清 clip");
        Assert.IsNull(manager.GetAmbienceSource(1).clip);
        Assert.AreEqual(0f, manager.GetAmbienceSource(0).volume, 1e-5f);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60001));
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(60002));
        Assert.AreEqual(0, manager.ClipLoader.ResourceCount, "ReleaseAll 清空资源");
        Assert.IsTrue(loads[0].Released, "底层加载句柄被释放");

        // 迟到的在途回调不得复活播放
        loads[1].Complete(clipB);
        Assert.IsNull(SourceWithClip(clipB));
        Assert.AreEqual(0, manager.CurrentAmbienceId);
    }
}
