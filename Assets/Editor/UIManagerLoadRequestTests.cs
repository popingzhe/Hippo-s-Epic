using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;

/// <summary>
/// UIManager 在途请求版本号语义（取消 / 重开 / 再次取消）的回归锁定：
/// · Open = BeginLoad(key) 换版本
/// · Close（窗口尚未打开时）= InvalidateLoad(key) 换版本 → 在途请求立即过期
/// · 旧版本永远过期，连续取消-重开-取消后，旧请求判断仍为 stale，不会影响新请求
/// </summary>
public class UIManagerLoadRequestTests
{
    private UIManager _ui;
    private GameObject _go;
    private const string Key = "UIManagerLoadRequestTests.Window";

    private static readonly MethodInfo BeginLoad =
        typeof(UIManager).GetMethod("BeginLoad", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo InvalidateLoad =
        typeof(UIManager).GetMethod("InvalidateLoad", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo IsLoadStale =
        typeof(UIManager).GetMethod("IsLoadStale", BindingFlags.Instance | BindingFlags.NonPublic);

    [SetUp]
    public void SetUp()
    {
        Assert.IsNotNull(BeginLoad, "UIManager.BeginLoad 不存在");
        Assert.IsNotNull(InvalidateLoad, "UIManager.InvalidateLoad 不存在");
        Assert.IsNotNull(IsLoadStale, "UIManager.IsLoadStale 不存在");
        _go = new GameObject("UIManagerLoadRequestTests");
        _ui = _go.AddComponent<UIManager>();
    }

    [TearDown]
    public void TearDown()
    {
        // 只清理测试自己注册的实例，不要 ManagerRegistry.Clear()（会顺带清掉其它管理器和数据表）
        if (_ui != null && ManagerRegistry.Get<UIManager>() == _ui)
            ManagerRegistry.Unregister<UIManager>();
        if (_go != null) Object.DestroyImmediate(_go);
    }

    private int Begin(string key) => (int)BeginLoad.Invoke(_ui, new object[] { key });
    private void Invalidate(string key) => InvalidateLoad.Invoke(_ui, new object[] { key });
    private bool Stale(string key, int version) => (bool)IsLoadStale.Invoke(_ui, new object[] { key, version });

    [Test]
    public void InvalidateLoad_MakesInFlightVersionStale()
    {
        int v = Begin(Key);
        Assert.IsFalse(Stale(Key, v), "刚 BeginLoad 的请求不应过期");

        Invalidate(Key);   // 相当于 Close<窗口>（窗口尚未打开）
        Assert.IsTrue(Stale(Key, v), "Close 后该在途请求必须过期（版本号改变）");
    }

    [Test]
    public void ReopenAfterCancel_NewVersionIsFresh_OldVersionRemainsStale()
    {
        int vA = Begin(Key);      // 打开 A
        Invalidate(Key);          // 取消 A
        int vB = Begin(Key);      // 重开 B

        Assert.IsTrue(Stale(Key, vA), "旧请求 A 必须一直过期");
        Assert.IsFalse(Stale(Key, vB), "新请求 B 应有效");
    }

    [Test]
    public void DoubleCancelSequence_OldRequestExitCannotReviveNewRequest()
    {
        // 打开 A → 取消 A → 重开 B → 取消 B
        int vA = Begin(Key);
        Invalidate(Key);
        int vB = Begin(Key);
        Invalidate(Key);

        Assert.IsTrue(Stale(Key, vA), "A 过期");
        Assert.IsTrue(Stale(Key, vB), "B 已取消也过期");

        // 旧请求 A 的过期判断/退出之后，B 的过期状态仍然必须保持（不能被 A 的清理恢复成有效）
        bool aStale = Stale(Key, vA);
        Assert.IsTrue(aStale);
        Assert.IsTrue(Stale(Key, vB), "旧请求退出后 B 的取消标记必须仍然有效");

        // 再重开 C：只有 C 有效
        int vC = Begin(Key);
        Assert.IsTrue(Stale(Key, vA));
        Assert.IsTrue(Stale(Key, vB));
        Assert.IsFalse(Stale(Key, vC));
    }

    /// <summary>
    /// G2 双取消回归：真正把旧请求 A 的协程推进到过期退出（不是只重复查询 Stale），
    /// 断言 A 退出后 B 的「已取消」状态仍保持、在途登记归零、新开 C 有效。
    /// </summary>
    [UnityTest]
    public IEnumerator DoubleCancel_OldRequestActuallyExits_DoesNotReviveNewRequest()
    {
        const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
        MethodInfo loadAndOpen = typeof(UIManager).GetMethod("LoadAndOpenCoroutine", priv);
        Assert.IsNotNull(loadAndOpen, "UIManager.LoadAndOpenCoroutine 不存在");
        MethodInfo loadBag = loadAndOpen.MakeGenericMethod(typeof(BagPanel));

        int vA = Begin(typeof(BagPanel).FullName);
        var a = (IEnumerator)loadBag.Invoke(_ui, new object[] { null, null, null, vA });
        Assert.IsTrue(a.MoveNext(), "A 应停在 yield return handle");
        AsyncOperationHandle<GameObject> hA = (AsyncOperationHandle<GameObject>)a.Current;
        Assert.IsTrue(hA.IsValid(), "A 的加载句柄应有效");

        string bagKey = typeof(BagPanel).FullName;
        Invalidate(bagKey);          // 取消 A
        int vB = Begin(bagKey);      // 重开 B
        Invalidate(bagKey);          // 取消 B

        Assert.IsFalse(a.MoveNext(), "A 应走完过期分支并退出（释放自己的句柄）");
        Assert.IsTrue(Stale(bagKey, vB), "A 退出不得撤销 B 的取消：B 仍应过期");
        Assert.AreEqual(0, InflightCount(), "A 退出后应在途登记归零");

        int vC = Begin(bagKey);
        Assert.IsTrue(Stale(bagKey, vA));
        Assert.IsTrue(Stale(bagKey, vB));
        Assert.IsFalse(Stale(bagKey, vC));
        yield return null;
    }

    private int InflightCount()
    {
        FieldInfo field = typeof(UIManager).GetField("_inflightHandles", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, "_inflightHandles field not found");
        var dict = field.GetValue(_ui) as System.Collections.IDictionary;
        Assert.IsNotNull(dict, "_inflightHandles is not a dictionary");
        return dict.Count;
    }
}
