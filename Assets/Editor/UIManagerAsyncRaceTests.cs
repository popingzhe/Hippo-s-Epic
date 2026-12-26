using System;
using System.Collections;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;

/// <summary>
/// UIManager 异步竞态反例（EditMode 确定性驱动，不依赖 PlayMode 时序）：
/// · 背包取消 → 任务先成功 → 旧背包后成功：旧背包不得关闭新任务面板、不得回调 onReady
/// · 背包取消 → 任务先成功 → 旧背包后失败：旧背包失败不得回调 onFailed（不得恢复输入/改暂停态）
/// · 取消后重开同一面板：只有新请求生效，旧请求不产生任何窗口副作用
/// · LoadingPanel 加载失败：onFailed 恰好一次、onReady 不回调
/// · LoadingState 两条失败路径：回退到原状态、可重试
/// 说明：EditMode 下 Addressables 的加载不会自己完成，测试用 WaitForCompletion() 主动完成底层操作；
/// 场景加载失败（SceneManager.LoadSceneAsync 在 EditMode 抛 InvalidOperationException）只能直接验证 Recover 分支。
/// </summary>
public class UIManagerAsyncRaceTests
{
    private const string BagAddress = "Assets/Prefabs/UI/Bag/BagPanel";
    private const string TaskAddress = "Assets/Prefabs/UI/task/TaskPanel";
    private const string LoadingAddress = "Assets/Prefabs/UI/Global/LoadingPanel";

    private GameObject _go;
    private UIManager _ui;

    private class RecordingState : IGameState
    {
        public int EnterCount;
        public void Enter() { EnterCount++; }
        public void Exit() { }
        public void Update() { }
    }

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("UIManagerAsyncRaceTests");
        var canvasGo = new GameObject("Canvas", typeof(Canvas));
        canvasGo.transform.SetParent(_go.transform, false);
        _ui = _go.AddComponent<UIManager>();
        // EditMode 下 AddComponent 不会跑 Awake，rootCanvas 需要手动注入（PlayMode 由 Awake 自动取子 Canvas）
        typeof(UIManager).GetField("rootCanvas", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(_ui, canvasGo.GetComponent<Canvas>());
        ManagerRegistry.Register(_ui);   // EditMode 下 OnEnable 不跑，手动注册供 LoadingState 等取用
        UIManager.RegisterAddress(typeof(BagPanel), BagAddress);
        UIManager.RegisterAddress(typeof(TaskPanel), TaskAddress);
        UIManager.RegisterAddress(typeof(LoadingPanel), LoadingAddress);
    }

    [TearDown]
    public void TearDown()
    {
        LogAssert.ignoreFailingMessages = false;
        if (_ui != null && ManagerRegistry.Get<UIManager>() == _ui)
            ManagerRegistry.Unregister<UIManager>();
        if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
    }

    /// <summary>EditMode 下 Addressables 操作不会自动推进：主动 WaitForCompletion 让在途请求的 yield 完成。</summary>
    private static void CompleteAsset(string address)
    {
        AsyncOperationHandle<GameObject> h = Addressables.LoadAssetAsync<GameObject>(address);
        h.WaitForCompletion();
        Assert.IsTrue(h.IsDone && h.Status == AsyncOperationStatus.Succeeded, "资源应能加载成功: " + address);
        Addressables.Release(h);
    }

    private static GameApp CreateFakeApp(GameStateMachine machine)
    {
        var app = (GameApp)FormatterServices.GetUninitializedObject(typeof(GameApp));
        FieldInfo f = typeof(GameApp).GetField("<StateMachine>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(f, "GameApp.StateMachine backing field not found");
        f.SetValue(app, machine);
        return app;
    }

    [UnityTest]
    public IEnumerator BagCancelled_TaskSucceeds_OldBagSuccess_DoesNotCloseTask()
    {
        bool bagReady = false, taskReady = false;

        _ui.Open<BagPanel>(null, _ => bagReady = true);
        yield return null;                       // 背包请求在途（停在 yield return handle）
        _ui.Close<BagPanel>();                   // 取消背包
        _ui.Open<TaskPanel>(null, _ => taskReady = true);
        yield return null;

        CompleteAsset(TaskAddress);              // 任务先成功
        yield return null;
        yield return null;
        Assert.IsTrue(taskReady, "任务面板应先打开并回调 onReady");
        Assert.IsTrue(_ui.IsOpen<TaskPanel>(), "任务面板应已打开");

        CompleteAsset(BagAddress);               // 旧背包最后成功
        yield return null;
        yield return null;

        Assert.IsFalse(bagReady, "已取消的背包请求不得回调 onReady");
        Assert.IsFalse(_ui.IsOpen<BagPanel>(), "已取消的背包不得打开");
        Assert.IsTrue(_ui.IsOpen<TaskPanel>(), "旧背包成功不得关闭新任务面板");
    }

    [UnityTest]
    public IEnumerator BagCancelled_TaskSucceeds_OldBagFailure_DoesNotCallback()
    {
        UIManager.RegisterAddress(typeof(BagPanel), "Assets/Prefabs/UI/__MissingBag__.prefab");
        bool bagReady = false, bagFailed = false, taskReady = false;
        LogAssert.ignoreFailingMessages = true;   // 故意触发加载失败：Addressables 的 InvalidKey/Chain 错误日志属预期

        _ui.Open<BagPanel>(null, _ => bagReady = true, () => bagFailed = true);
        _ui.Close<BagPanel>();                   // 取消背包（此时失败句柄已就绪，下一帧才会走失败分支）
        _ui.Open<TaskPanel>(null, _ => taskReady = true);
        yield return null;
        yield return null;

        CompleteAsset(TaskAddress);
        yield return null;
        yield return null;

        Assert.IsTrue(taskReady, "任务面板应先打开");
        Assert.IsTrue(_ui.IsOpen<TaskPanel>(), "任务面板应已打开");
        Assert.IsFalse(bagFailed, "已取消的背包失败不得回调 onFailed");
        Assert.IsFalse(bagReady, "已取消的背包不得回调 onReady");
    }

    private int VersionOf(string key)
    {
        var field = typeof(UIManager).GetField("_loadVersions", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field, "_loadVersions field not found");
        var dict = field.GetValue(_ui) as System.Collections.IDictionary;
        Assert.IsNotNull(dict);
        return dict.Contains(key) ? (int)dict[key] : 0;
    }

    [UnityTest]
    public IEnumerator ExclusiveGroup_LaterRequestWins_EvenIfEarlierLoadCompletesFirst()
    {
        // 互斥资格按「发起顺序」判定，不是「谁先加载完谁赢」：
        // 背包先发、任务后发 → 即使背包先加载完成，也必须让位给后来的任务请求。
        bool bagReady = false, taskReady = false;

        _ui.Open<BagPanel>(null, _ => bagReady = true);
        int vBag = VersionOf(typeof(BagPanel).FullName);
        _ui.Open<TaskPanel>(null, _ => taskReady = true);
        Assert.AreNotEqual(vBag, VersionOf(typeof(BagPanel).FullName),
            "同组后发请求一发起就应作废先发在途请求");

        CompleteAsset(BagAddress);                       // 旧请求先完成
        yield return null;
        yield return null;
        Assert.IsFalse(bagReady, "先发的背包请求不得因先加载完而回调");
        Assert.IsFalse(_ui.IsOpen<BagPanel>(), "先发的背包请求不得先加载完就获胜");

        CompleteAsset(TaskAddress);
        yield return null;
        yield return null;
        Assert.IsTrue(taskReady, "后发的任务请求应打开");
        Assert.IsTrue(_ui.IsOpen<TaskPanel>(), "后发的任务面板应胜出");
    }

    [UnityTest]
    public IEnumerator ExclusiveGroup_LaterRequestWins_ReverseOrder()
    {
        bool bagReady = false, taskReady = false;

        _ui.Open<TaskPanel>(null, _ => taskReady = true);
        _ui.Open<BagPanel>(null, _ => bagReady = true);   // 后发的是背包

        CompleteAsset(TaskAddress);                      // 先发的任务先加载完
        yield return null;
        yield return null;
        Assert.IsFalse(taskReady, "先发的任务请求不得因先加载完而回调");
        Assert.IsFalse(_ui.IsOpen<TaskPanel>(), "先发的任务请求不得先加载完就获胜");

        CompleteAsset(BagAddress);
        yield return null;
        yield return null;
        Assert.IsTrue(bagReady, "后发的背包请求应打开");
        Assert.IsTrue(_ui.IsOpen<BagPanel>(), "后发的背包面板应胜出");
    }

    [UnityTest]
    public IEnumerator ExclusiveGroup_LoadFailure_DoesNotCloseOpenPeer()
    {
        bool taskFailed = false;

        _ui.Open<BagPanel>(null);
        CompleteAsset(BagAddress);
        yield return null;
        yield return null;
        Assert.IsTrue(_ui.IsOpen<BagPanel>(), "背包应已打开");

        UIManager.RegisterAddress(typeof(TaskPanel), "Assets/Prefabs/UI/__MissingTask__.prefab");
        LogAssert.ignoreFailingMessages = true;
        _ui.Open<TaskPanel>(null, null, () => taskFailed = true);
        yield return null;
        yield return null;
        yield return null;

        Assert.IsTrue(taskFailed, "任务加载失败应回调 onFailed");
        Assert.IsTrue(_ui.IsOpen<BagPanel>(), "任务加载失败不得关闭已显示的背包窗口");
        Assert.IsFalse(_ui.IsOpen<TaskPanel>(), "失败的任务不得打开");
    }

    [UnityTest]
    public IEnumerator CancelThenReopen_SamePanel_OnlyNewRequestOpens()
    {
        bool firstReady = false, secondReady = false;

        _ui.Open<BagPanel>(null, _ => firstReady = true);
        yield return null;
        _ui.Close<BagPanel>();
        _ui.Open<BagPanel>(null, _ => secondReady = true);
        yield return null;

        CompleteAsset(BagAddress);
        yield return null;
        yield return null;

        Assert.IsFalse(firstReady, "被取消的旧请求不得回调 onReady");
        Assert.IsTrue(secondReady, "重开的新请求应回调 onReady");
        Assert.IsTrue(_ui.IsOpen<BagPanel>(), "重开后的背包应打开");
        Assert.AreEqual(1, UnityEngine.Object.FindObjectsOfType<BagPanel>(true).Length,
            "只应存在一个背包窗口实例");
    }

    [UnityTest]
    public IEnumerator LoadingPanelLoadFailure_CallsOnFailedOnce_NoOnReady()
    {
        UIManager.RegisterAddress(typeof(LoadingPanel), "Assets/Prefabs/UI/__MissingLoading__.prefab");
        int ready = 0, failed = 0;
        LogAssert.ignoreFailingMessages = true;

        _ui.Open<LoadingPanel>(null, _ => ready++, () => failed++);
        yield return null;
        yield return null;

        Assert.AreEqual(1, failed, "加载失败应回调 onFailed 恰好一次");
        Assert.AreEqual(0, ready, "加载失败不得回调 onReady");
        Assert.IsFalse(_ui.IsOpen<LoadingPanel>(), "加载失败不得打开窗口");
    }

    [UnityTest]
    public IEnumerator LoadingState_LoadingPanelFailure_RecoversToFallback_AndCanRetry()
    {
        UIManager.RegisterAddress(typeof(LoadingPanel), "Assets/Prefabs/UI/__MissingLoading__.prefab");
        LogAssert.ignoreFailingMessages = true;
        var machine = new GameStateMachine();
        var fallback = new RecordingState();
        machine.ChangeState(fallback);
        var app = CreateFakeApp(machine);
        int nextCreated = 0;
        var loading = new LoadingState(app, "Scene_X", () => { nextCreated++; return new RecordingState(); }, null, fallback);

        machine.ChangeState(loading);
        yield return null;
        yield return null;

        Assert.AreSame(fallback, machine.Current, "LoadingPanel 加载失败应回退到原状态");
        Assert.AreEqual(2, fallback.EnterCount, "回退状态应重新进入");
        Assert.AreEqual(0, nextCreated, "失败不得进入目标状态");

        // 可重试：再走一次 LoadingState，仍然回退而不是卡死
        machine.ChangeState(loading);
        yield return null;
        yield return null;

        Assert.AreSame(fallback, machine.Current, "重试失败后仍应回退到原状态");
        Assert.AreEqual(3, fallback.EnterCount, "重试失败后回退状态应再次进入");
        Assert.AreEqual(0, nextCreated, "重试失败仍不得进入目标状态");
    }

    [Test]
    public void LoadingState_SceneLoadFailure_Recover_ReturnsToFallback_AndCanRetry()
    {
        var machine = new GameStateMachine();
        var fallback = new RecordingState();
        machine.ChangeState(fallback);
        var app = CreateFakeApp(machine);
        int nextCreated = 0;
        var loading = new LoadingState(app, "Scene_X", () => { nextCreated++; return new RecordingState(); }, null, fallback);

        MethodInfo recover = typeof(LoadingState).GetMethod("Recover", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(recover, "LoadingState.Recover 不存在");

        LogAssert.Expect(LogType.Error, new Regex(@"\[LoadingState\] 场景加载失败"));
        recover.Invoke(loading, new object[] { "场景加载失败" });

        Assert.AreSame(fallback, machine.Current, "场景加载失败应回退到原状态");
        Assert.AreEqual(2, fallback.EnterCount, "回退状态应重新进入");
        Assert.AreEqual(0, nextCreated, "失败不得进入目标状态");

        LogAssert.Expect(LogType.Error, new Regex(@"\[LoadingState\] 场景加载失败"));
        recover.Invoke(loading, new object[] { "场景加载失败" });

        Assert.AreSame(fallback, machine.Current, "重试失败后仍应回退到原状态");
        Assert.AreEqual(3, fallback.EnterCount, "重试失败后回退状态应再次进入");
        Assert.AreEqual(0, nextCreated, "重试失败仍不得进入目标状态");
    }
}
