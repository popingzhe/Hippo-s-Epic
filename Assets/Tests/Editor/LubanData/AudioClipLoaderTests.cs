using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;

/// <summary>
/// AudioClipLoader 的资源复用 / 引用计数 / 异步乱序 / 加载失败 回归。
/// 使用假 IAudioClipLoad 注入，不依赖真实音频素材与 Addressables 构建。
/// </summary>
class AudioClipLoaderTests
{
    private const string GuidA = "11111111111111111111111111111111";
    private const string GuidB = "22222222222222222222222222222222";

    private AudioCatalog catalog;
    private AudioClipLoader loader;
    private readonly List<FakeLoad> loads = new List<FakeLoad>();
    private AudioClip clipA;
    private AudioClip clipB;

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

    [SetUp]
    public void Setup()
    {
        loads.Clear();
        catalog = ScriptableObject.CreateInstance<AudioCatalog>();
        catalog.entries.Add(new AudioCatalogEntry { id = 1001, displayName = "A1", clip = new AssetReference(GuidA) });
        catalog.entries.Add(new AudioCatalogEntry { id = 1002, displayName = "A2", clip = new AssetReference(GuidA) });
        catalog.entries.Add(new AudioCatalogEntry { id = 2001, displayName = "B1", clip = new AssetReference(GuidB) });
        catalog.RebuildIndex();

        loader = new AudioClipLoader(catalog, reference =>
        {
            FakeLoad load = new FakeLoad();
            loads.Add(load);
            return load;
        });

        clipA = AudioClip.Create("clipA", 1000, 1, 44100, false);
        clipB = AudioClip.Create("clipB", 1000, 1, 44100, false);
    }

    [TearDown]
    public void TearDown()
    {
        loader.ReleaseAll();
        UnityEngine.Object.DestroyImmediate(catalog);
        UnityEngine.Object.DestroyImmediate(clipA);
        UnityEngine.Object.DestroyImmediate(clipB);
    }

    [Test]
    public void TwoIdsSameResource_ShareOneLoad_AndCallbackBoth()
    {
        AudioClip got1 = null;
        AudioClip got2 = null;

        loader.Acquire(1001, clip => got1 = clip);
        loader.Acquire(1002, clip => got2 = clip);

        Assert.AreEqual(1, loader.LoadStartCount, "同一资源的两个编号只能发起一次加载");
        Assert.AreEqual(1, loads.Count);

        loads[0].Complete(clipA);

        Assert.AreSame(clipA, got1);
        Assert.AreSame(clipA, got2);
        Assert.AreEqual(2, loader.GetResourceRefCount(GuidA));
        Assert.AreEqual(1, loader.ResourceCount);
    }

    [Test]
    public void LoadFailure_NotifiesAllWaitersNull_AndRemovesResource()
    {
        int calls1 = 0, calls2 = 0;
        AudioClip got1 = clipA, got2 = clipA;

        loader.Acquire(1001, clip => { calls1++; got1 = clip; });
        loader.Acquire(1002, clip => { calls2++; got2 = clip; });

        loads[0].Fail();

        Assert.AreEqual(1, calls1);
        Assert.AreEqual(1, calls2);
        Assert.IsNull(got1);
        Assert.IsNull(got2);
        Assert.AreEqual(0, loader.ResourceCount, "失败后资源状态移除，允许后续重试");
        Assert.IsTrue(loads[0].Released);

        // 再请求会重新发起加载
        loader.Acquire(1001, _ => { });
        Assert.AreEqual(2, loader.LoadStartCount);
    }

    [Test]
    public void AsyncOutOfOrder_TwoResources_EachCallbackGetsOwnClip()
    {
        AudioClip gotA = null, gotB = null;
        loader.Acquire(1001, clip => gotA = clip);
        loader.Acquire(2001, clip => gotB = clip);

        Assert.AreEqual(2, loads.Count);

        // 后发起的 B 先完成
        loads[1].Complete(clipB);
        Assert.AreSame(clipB, gotB);
        Assert.IsNull(gotA);

        loads[0].Complete(clipA);
        Assert.AreSame(clipA, gotA);
    }

    [Test]
    public void AlreadyLoaded_SecondAcquire_ImmediateCallback()
    {
        AudioClip got = null;
        loader.Acquire(1001, clip => got = clip);
        loads[0].Complete(clipA);

        AudioClip got2 = null;
        loader.Acquire(1002, clip => got2 = clip);   // 同资源另一个编号

        Assert.AreSame(clipA, got2);
        Assert.AreEqual(1, loader.LoadStartCount);
        Assert.AreEqual(2, loader.GetResourceRefCount(GuidA));
    }

    [Test]
    public void ReleaseToZero_ReleasesUnusedResource()
    {
        loader.Acquire(1001, _ => { });
        loads[0].Complete(clipA);
        Assert.AreEqual(1, loader.ResourceCount);

        loader.Release(1001);
        Assert.AreEqual(0, loader.ResourceCount, "非常驻资源引用归零后应释放");
        Assert.IsTrue(loads[0].Released);
    }

    [Test]
    public void ReleaseOneOfTwoRefs_KeepsResourceLoaded()
    {
        loader.Acquire(1001, _ => { });
        loader.Acquire(1002, _ => { });
        loads[0].Complete(clipA);

        loader.Release(1001);
        Assert.AreEqual(1, loader.ResourceCount, "仍有另一个编号在用，资源不释放");
        Assert.IsFalse(loads[0].Released);

        loader.Release(1002);
        Assert.AreEqual(0, loader.ResourceCount);
        Assert.IsTrue(loads[0].Released);
    }

    [Test]
    public void ReleaseDuringLoad_CompletesThenReleasesUnusedResource()
    {
        AudioClip got = null;
        loader.Acquire(1001, clip => got = clip);
        loader.Release(1001);           // 加载中引用归零

        loads[0].Complete(clipA);       // 回调仍收到结果

        Assert.AreSame(clipA, got);
        Assert.AreEqual(0, loader.ResourceCount, "回调完成后没有引用，应释放");
        Assert.IsTrue(loads[0].Released);
    }

    [Test]
    public void Preload_IsResident_NotReleasedAtZeroRefs()
    {
        AudioCatalogEntry entry = catalog.Find(2001);
        loader.Preload(entry);
        Assert.AreEqual(1, loader.LoadStartCount);
        loads[0].Complete(clipB);

        loader.Acquire(2001, _ => { });
        loader.Release(2001);

        Assert.AreEqual(1, loader.ResourceCount, "preload 条目常驻，不因引用归零释放");
        Assert.IsFalse(loads[0].Released);
    }

    [Test]
    public void SameIdReacquire_TracksRefCount()
    {
        loader.Acquire(1001, _ => { });
        loads[0].Complete(clipA);
        loader.Acquire(1001, _ => { });

        Assert.AreEqual(2, loader.GetRefCount(1001));
        Assert.AreEqual(2, loader.GetResourceRefCount(GuidA));

        loader.Release(1001);
        Assert.AreEqual(1, loader.ResourceCount);
        loader.Release(1001);
        Assert.AreEqual(0, loader.ResourceCount);
    }
}
