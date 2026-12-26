using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;

/// <summary>
/// 红测：同一资源两次 Addressables 加载（A 过期、B 有效）时，A 的过期清理不能把 B 的在途登记也删掉。
/// 期望：A 退出后 _inflightHandles 仍有 B 的 1 条登记、引用数 R+1、B 仍有效；取消 B 清理后引用回 R。
/// 当前实现按窗口名登记（_inflightHandles[key]），两个相等句柄（同一底层操作）会导致 A 清理时把 B 的登记一起删掉
/// → “A 退出后在途登记数量 == 1” 预期失败（实际 0）。
/// </summary>
public class UIManagerSameAssetConcurrentLoadsTests
{
    private const string Address = "Assets/Prefabs/UI/Bag/BagPanel";
    private const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;

    private GameObject _go;
    private UIManager _ui;

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("UIManagerSameAssetConcurrentLoadsTests");
        _ui = _go.AddComponent<UIManager>();
        UIManager.RegisterAddress(typeof(BagPanel), Address);
    }

    [TearDown]
    public void TearDown()
    {
        if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
    }

    private static int RefCount(AsyncOperationHandle<GameObject> handle)
    {
        // AsyncOperationHandle<T>.ReferenceCount 是 internal 属性（Addressables 1.21）
        PropertyInfo p = typeof(AsyncOperationHandle<GameObject>).GetProperty(
            "ReferenceCount", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(p, "AsyncOperationHandle<T>.ReferenceCount not found");
        return (int)p.GetValue(handle);
    }

    private int InflightCount()
    {
        FieldInfo field = typeof(UIManager).GetField("_inflightHandles", Priv);
        Assert.IsNotNull(field, "_inflightHandles field not found");
        var dict = field.GetValue(_ui) as IDictionary;
        Assert.IsNotNull(dict, "_inflightHandles is not a dictionary");
        return dict.Count;
    }

    [UnityTest]
    public IEnumerator SameAssetConcurrentLoads_StaleCleanupPreservesNewRequest()
    {
        string key = typeof(BagPanel).FullName;
        MethodInfo beginLoad = typeof(UIManager).GetMethod("BeginLoad", Priv);
        MethodInfo invalidateLoad = typeof(UIManager).GetMethod("InvalidateLoad", Priv);
        MethodInfo loadAndOpen = typeof(UIManager).GetMethod("LoadAndOpenCoroutine", Priv)
            .MakeGenericMethod(typeof(BagPanel));
        Assert.IsNotNull(beginLoad);
        Assert.IsNotNull(invalidateLoad);
        Assert.IsNotNull(loadAndOpen);

        AsyncOperationHandle<GameObject> baseline = Addressables.LoadAssetAsync<GameObject>(Address);
        IEnumerator a = null, b = null;
        AsyncOperationHandle<GameObject> hA = default(AsyncOperationHandle<GameObject>);
        AsyncOperationHandle<GameObject> hB = default(AsyncOperationHandle<GameObject>);
        bool aCleaned = false, bCleaned = false;

        try
        {
            int r = RefCount(baseline);

            // A：打开（BeginLoad）→ 一次 MoveNext 停在 yield return handle
            int vA = (int)beginLoad.Invoke(_ui, new object[] { key });
            a = (IEnumerator)loadAndOpen.Invoke(_ui, new object[] { null, null, null, vA });
            Assert.IsTrue(a.MoveNext(), "A 应停在 yield return handle");
            hA = (AsyncOperationHandle<GameObject>)a.Current;

            // B：再次 BeginLoad（A 过期）→ 同样停在 yield return handle
            int vB = (int)beginLoad.Invoke(_ui, new object[] { key });
            b = (IEnumerator)loadAndOpen.Invoke(_ui, new object[] { null, null, null, vB });
            Assert.IsTrue(b.MoveNext(), "B 应停在 yield return handle");
            hB = (AsyncOperationHandle<GameObject>)b.Current;

            Assert.AreEqual(hA, hB, "同一资源的两次加载句柄应相等（同一底层操作）");
            Assert.AreEqual(r + 2, RefCount(hA), "A、B 各自持有一份引用 → 基准 R+2");

            // 让已过期的 A 真正走完 yield 之后的清理分支
            aCleaned = !a.MoveNext();
            Assert.IsTrue(aCleaned, "过期请求 A 应直接退出");

            Assert.AreEqual(r + 1, RefCount(hB), "A 清理后资源引用数应为 R+1");
            Assert.IsTrue(hB.IsValid(), "B 仍有效");

            int inflightAfterA = InflightCount();
            Assert.AreEqual(1, inflightAfterA, "A 退出后 B 的在途登记应保留 1 条");

            // 取消 B 并完成它的清理：引用回到基准 R
            invalidateLoad.Invoke(_ui, new object[] { key });
            bCleaned = !b.MoveNext();
            Assert.IsTrue(bCleaned, "取消后的 B 应直接退出");
            Assert.AreEqual(r, RefCount(hB), "B 清理后资源引用数应回到基准 R");
        }
        finally
        {
            // 清理测试自己持有的引用（避免红测本身残留泄漏）
            if (!aCleaned && hA.IsValid()) Addressables.Release(hA);
            if (!bCleaned && hB.IsValid()) Addressables.Release(hB);
            if (baseline.IsValid()) Addressables.Release(baseline);
        }

        yield return null;
    }
}
