using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;

/// <summary>
/// AudioManager 播放状态机回归（EditMode，假 IAudioClipLoad 驱动）：
/// A→B→A 取消在途请求、加载失败保持旧曲、同号不重启、非法片段跳过、
/// 分类校验、音量 PlayerPrefs 持久化。
/// </summary>
class AudioManagerTests
{
    private const string GuidA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string GuidB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string GuidC = "cccccccccccccccccccccccccccccccc";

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

    private AudioCatalog catalog;
    private GameObject go;
    private AudioManager manager;
    private readonly List<FakeLoad> loads = new List<FakeLoad>();
    private AudioClip clipA;
    private AudioClip clipB;

    // 玩家真实音量设置：测试前备份，测试后恢复（不删用户的 PlayerPrefs）
    private bool _hadBgm;
    private bool _hadSfx;
    private float _oldBgm;
    private float _oldSfx;

    [SetUp]
    public void Setup()
    {
        _hadBgm = PlayerPrefs.HasKey(AudioManager.BGMVolumePrefKey);
        _hadSfx = PlayerPrefs.HasKey(AudioManager.SFXVolumePrefKey);
        _oldBgm = _hadBgm ? PlayerPrefs.GetFloat(AudioManager.BGMVolumePrefKey) : 1f;
        _oldSfx = _hadSfx ? PlayerPrefs.GetFloat(AudioManager.SFXVolumePrefKey) : 1f;

        // 仅在本测试内隔离：临时写好备份值，不删除
        PlayerPrefs.DeleteKey(AudioManager.BGMVolumePrefKey);
        PlayerPrefs.DeleteKey(AudioManager.SFXVolumePrefKey);

        catalog = ScriptableObject.CreateInstance<AudioCatalog>();
        catalog.entries.Add(new AudioCatalogEntry
            { id = 10001, displayName = "BGM A", category = AudioCategory.BGM, clip = new AssetReference(GuidA), loop = true });
        catalog.entries.Add(new AudioCatalogEntry
            { id = 10002, displayName = "BGM B", category = AudioCategory.BGM, clip = new AssetReference(GuidB), loop = true });
        catalog.entries.Add(new AudioCatalogEntry
            { id = 20001, displayName = "UI click", category = AudioCategory.UI, clip = new AssetReference(GuidC) });
        catalog.entries.Add(new AudioCatalogEntry
            { id = 10005, displayName = "BGM bad segment", category = AudioCategory.BGM, clip = new AssetReference(GuidA), startTime = 5f });
        catalog.RebuildIndex();

        clipA = AudioClip.Create("clipA", 4410, 1, 44100, false);   // 0.1s
        clipB = AudioClip.Create("clipB", 4410, 1, 44100, false);

        AudioManager.ClipLoaderFactory = c => new AudioClipLoader(c, r =>
        {
            FakeLoad f = new FakeLoad();
            loads.Add(f);
            return f;
        });

        go = new GameObject("AudioManagerTests");
        manager = go.AddComponent<AudioManager>();
        manager.BgmFadeOutSeconds = 0f;   // 状态机测试默认关闭淡入淡出（切换立即生效）
        manager.BgmFadeInSeconds = 0f;
        SerializedObject so = new SerializedObject(manager);
        so.FindProperty("catalog").objectReferenceValue = catalog;
        so.ApplyModifiedPropertiesWithoutUndo();

        if (manager.ClipLoader == null) InvokeAwake(manager);
    }

    [TearDown]
    public void TearDown()
    {
        AudioManager.ClipLoaderFactory = null;
        RestoreKey(AudioManager.BGMVolumePrefKey, _hadBgm, _oldBgm);
        RestoreKey(AudioManager.SFXVolumePrefKey, _hadSfx, _oldSfx);
        if (go != null) UnityEngine.Object.DestroyImmediate(go);
        if (catalog != null) UnityEngine.Object.DestroyImmediate(catalog);
        if (clipA != null) UnityEngine.Object.DestroyImmediate(clipA);
        if (clipB != null) UnityEngine.Object.DestroyImmediate(clipB);
        loads.Clear();
    }

    private static void RestoreKey(string key, bool had, float oldValue)
    {
        if (had) PlayerPrefs.SetFloat(key, oldValue);
        else PlayerPrefs.DeleteKey(key);
    }

    private static void InvokeAwake(AudioManager target)
    {
        MethodInfo m = typeof(AudioManager).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(m);
        m.Invoke(target, null);
    }

    [Test]
    public void PlayBgm_AfterLoadComplete_SetsCurrentBgm()
    {
        manager.PlayBGM(10001);
        Assert.AreEqual(1, loads.Count);
        Assert.IsTrue(manager.HasPendingBgm);

        loads[0].Complete(clipA);

        Assert.AreEqual(10001, manager.CurrentBgmId);
        Assert.IsFalse(manager.HasPendingBgm);
    }

    [Test]
    public void PlayBgm_A_B_A_BackToCurrentCancelsPending_AndBDoseNotOverride()
    {
        manager.PlayBGM(10001);
        loads[0].Complete(clipA);
        Assert.AreEqual(10001, manager.CurrentBgmId);

        manager.PlayBGM(10002);              // B 开始加载（挂起中）
        Assert.AreEqual(2, loads.Count);
        Assert.IsTrue(manager.HasPendingBgm);

        manager.PlayBGM(10001);              // 回到当前在播的 A
        Assert.IsFalse(manager.HasPendingBgm, "回到当前曲目应取消在途的 B 请求");
        Assert.AreEqual(10001, manager.CurrentBgmId);

        loads[1].Complete(clipB);            // 迟到的 B 不能覆盖 A
        Assert.AreEqual(10001, manager.CurrentBgmId, "被取消的 B 加载完成后不能覆盖 A");
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(10002), "被取消请求的引用应归还");
    }

    [Test]
    public void PlayBgm_LoadFailure_KeepsCurrentMusic()
    {
        manager.PlayBGM(10001);
        loads[0].Complete(clipA);
        Assert.AreEqual(10001, manager.CurrentBgmId);

        manager.PlayBGM(10002);
        loads[1].Fail();

        Assert.AreEqual(10001, manager.CurrentBgmId, "B 加载失败应保持 A 继续播放");
        Assert.IsFalse(manager.HasPendingBgm);
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(10002));
    }

    [Test]
    public void PlayBgm_SameIdWhilePlaying_DoesNotRestart()
    {
        manager.PlayBGM(10001);
        loads[0].Complete(clipA);

        manager.PlayBGM(10001);

        Assert.AreEqual(1, loads.Count, "同编号已播放时不应重新发起加载");
        Assert.AreEqual(10001, manager.CurrentBgmId);
    }

    [Test]
    public void PlayBgm_SameIdWhilePending_DoesNotStartSecondLoad()
    {
        manager.PlayBGM(10001);
        manager.PlayBGM(10001);
        Assert.AreEqual(1, loads.Count);
    }

    [Test]
    public void PlayBgm_InvalidSegment_IsSkipped_NotFallbackToWholeClip()
    {
        manager.PlayBGM(10005);              // startTime 5s，clip 只有 0.1s → 非法
        Assert.AreEqual(1, loads.Count);
        loads[0].Complete(clipA);

        Assert.AreEqual(0, manager.CurrentBgmId, "非法片段应跳过，不能回退播整段");
        Assert.AreEqual(0, manager.ClipLoader.GetRefCount(10005));
    }

    [Test]
    public void CategoryValidation_BlocksBgmAsSfx_AndNonBgmAsBgm()
    {
        Assert.IsNull(manager.PlaySFX(10001), "BGM 分类不能当 SFX 播");
        manager.PlayBGM(20001);              // UI 分类不能当 BGM
        Assert.AreEqual(0, manager.CurrentBgmId);
        Assert.IsFalse(manager.HasPendingBgm);
        Assert.AreEqual(0, loads.Count);
    }

    [Test]
    public void ShouldUseSimpleLoop_OnlyForTinyLoops()
    {
        Assert.IsTrue(AudioManager.ShouldUseSimpleLoop(true, 0.01), "10ms 循环走内存片段 loop 方案");
        Assert.IsTrue(AudioManager.ShouldUseSimpleLoop(true, 0.049));
        Assert.IsFalse(AudioManager.ShouldUseSimpleLoop(true, 0.1), "100ms 仍用两路 DSP 预调度");
        Assert.IsFalse(AudioManager.ShouldUseSimpleLoop(false, 0.01), "非循环不走 loop 方案");
    }

    [Test]
    public void ResolveSegmentSamples_RejectsInvalid_AndAcceptsValid()
    {
        // clipA: 4410 采样 @44100Hz = 0.1s
        Assert.IsTrue(AudioManager.TryResolveSegmentSamples(clipA, 0f, 0f, out int s, out int e));
        Assert.AreEqual(0, s);
        Assert.AreEqual(4410, e);

        Assert.IsTrue(AudioManager.TryResolveSegmentSamples(clipA, 0.01f, 0.05f, out s, out e));
        Assert.AreEqual(441, s, 1);
        Assert.AreEqual(2205, e, 1);

        Assert.IsFalse(AudioManager.TryResolveSegmentSamples(clipA, 0.05f, 0.05f, out _, out _), "end<=start 非法");
        Assert.IsFalse(AudioManager.TryResolveSegmentSamples(clipA, 0.2f, 0f, out _, out _), "起点越界非法");
        Assert.IsFalse(AudioManager.TryResolveSegmentSamples(clipA, 0f, 0.2f, out _, out _), "end 超长非法");
        Assert.IsFalse(AudioManager.TryResolveSegmentSamples(null, 0f, 0f, out _, out _), "无 clip 非法");
    }

    [Test]
    public void VolumeSettings_PersistInPlayerPrefs_AndReloadOnAwake()
    {
        manager.SetBGMVolume(0.25f);
        manager.SetSFXVolume(0.4f);
        Assert.AreEqual(0.25f, PlayerPrefs.GetFloat(AudioManager.BGMVolumePrefKey), 1e-5);
        Assert.AreEqual(0.4f, PlayerPrefs.GetFloat(AudioManager.SFXVolumePrefKey), 1e-5);

        GameObject go2 = new GameObject("AudioManagerTests2");
        AudioManager m2 = go2.AddComponent<AudioManager>();
        SerializedObject so2 = new SerializedObject(m2);
        so2.FindProperty("catalog").objectReferenceValue = catalog;
        so2.ApplyModifiedPropertiesWithoutUndo();
        InvokeAwake(m2);

        Assert.AreEqual(0.25f, m2.GetBGMVolume(), 1e-5);
        Assert.AreEqual(0.4f, m2.GetSFXVolume(), 1e-5);

        UnityEngine.Object.DestroyImmediate(go2);
    }

    [Test]
    public void BgmFade_SwitchesOnlyAfterFadeOut_NotSimultaneous()
    {
        manager.BgmFadeOutSeconds = 0.3f;
        manager.BgmFadeInSeconds = 0.3f;

        manager.PlayBGM(10001);
        loads[loads.Count - 1].Complete(clipA);
        Assert.AreEqual(10001, manager.CurrentBgmId);

        manager.PlayBGM(10002);
        loads[loads.Count - 1].Complete(clipB);

        // 淡出期间：还是旧曲（新曲尚未开始，不允许两首同时发声）
        Assert.AreEqual(10001, manager.CurrentBgmId, "淡出未结束前不应切到新曲");

        double now = AudioSettings.dspTime;
        manager.TickBgmFadeAt(now + 0.10);
        Assert.AreEqual(10001, manager.CurrentBgmId, "淡出 0.3s 中途仍应只放旧曲");

        manager.TickBgmFadeAt(now + 0.35);
        Assert.AreEqual(10002, manager.CurrentBgmId, "淡出结束后才切新曲");

        manager.TickBgmFadeAt(now + 0.70);
        Assert.AreEqual(10002, manager.CurrentBgmId, "淡入完成后仍是新曲");
    }

    [Test]
    public void BgmRestoreOffset_KeepsOriginalSegmentBounds_AndWrapsBackToSegmentStart()
    {
        AudioClip longClip = AudioClip.Create("longBgm", 441000, 1, 44100, false);   // 10s
        try
        {
            const string GuidLong = "dddddddddddddddddddddddddddddddd";
            Assert.IsTrue(catalog.AddEntry(new AudioCatalogEntry
            {
                id = 10003, displayName = "BGM long", category = AudioCategory.BGM,
                clip = new AssetReference(GuidLong), loop = true
            }));

            manager.PlayBGM(10003, 7.5);         // 从 7.5s 恢复
            loads[loads.Count - 1].Complete(longClip);
            Assert.AreEqual(10003, manager.CurrentBgmId);

            object voice = typeof(AudioManager)
                .GetField("_bgmVoice", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(manager);
            Type vt = voice.GetType();
            int startSample = (int)vt.GetField("startSample").GetValue(voice);
            int endSample = (int)vt.GetField("endSample").GetValue(voice);
            double segSeconds = (double)vt.GetField("segmentSeconds").GetValue(voice);
            double anchor = (double)vt.GetField("loopAnchorDsp").GetValue(voice);

            Assert.AreEqual(0, startSample, "片段边界不能因恢复偏移被改掉");
            Assert.AreEqual(longClip.samples, endSample, "片段结尾仍是原段结尾");
            Assert.AreEqual(10.0, segSeconds, 1e-3, "段长仍是完整 10s（不是 2.5s）");

            // 从 7.5 恢复，播 5 秒 = 12.5 → 跨循环边界回到 2.5（不是 5）
            Assert.AreEqual(2.5, manager.CurrentBgmPositionSecondsAt(anchor + 12.5), 1e-3,
                "跨循环边界后的进度应为 (7.5+5)%10 = 2.5");
            // 起点时刻的进度应是 7.5
            Assert.AreEqual(7.5, manager.CurrentBgmPositionSecondsAt(anchor + 7.5), 1e-3,
                "恢复起点进度应为 7.5");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(longClip);
        }
    }
}
