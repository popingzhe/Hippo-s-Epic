using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 通用 UI 音效（窗口/背包相关）：BagItem、BattleWindow 属于默认程序集 Assembly-CSharp，
/// LubanData.Editor.Tests 不可引用，因此这组用例放在 Editor 程序集（同 SceneInteractionAudioTests）。
/// 覆盖：背包物品格点选、战斗四操作 Toggle（含发呆）选中/取消、程序复位/不可操作防误响、Esc/右键取消一次退回。
/// </summary>
class CommonAudioWindowTests
{
    private const int UiSelectId = 20014;
    private const int UiBackId = 20015;
    private const int UiItemEmptyId = 20016;
    private const string BattleWindowPrefabPath = "Assets/Prefabs/UI/Battle/BattleWindow.prefab";

    private readonly List<(int id, float vol)> _calls = new List<(int id, float vol)>();
    private readonly List<Object> _cleanup = new List<Object>();
    private AudioManager _audio;
    private AudioManager _prevAudio;
    private CommonAudioConfig _cfg;
    private System.Action<int, float> _savedSink;
    private PropertyInfo _presenterProp;
    private BattlePresenter _prevPresenter;

    [SetUp]
    public void SetUp()
    {
        _calls.Clear();
        _cleanup.Clear();

        _savedSink = CommonAudio.PlaySink;
        CommonAudio.PlaySink = (id, v) => _calls.Add((id, v));

        _cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        _cfg.uiSelect = UiSelectId;
        _cfg.uiBack = UiBackId;

        _audio = new GameObject("AudioManager_CommonAudioWindowTest").AddComponent<AudioManager>();
        SerializedObject so = new SerializedObject(_audio);
        so.FindProperty("commonAudioConfig").objectReferenceValue = _cfg;
        so.ApplyModifiedPropertiesWithoutUndo();

        ManagerRegistry.TryGet<AudioManager>(out _prevAudio);
        ManagerRegistry.Register(_audio);

        // CanOperate() 需要 BattlePresenter.Instance 为空（或未在播放）：测试期间固定为空，结束后恢复
        _presenterProp = typeof(BattlePresenter).GetProperty("Instance",
            BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(_presenterProp, "BattlePresenter.Instance not found");
        _prevPresenter = _presenterProp.GetValue(null) as BattlePresenter;
        _presenterProp.SetValue(null, null);
    }

    [TearDown]
    public void TearDown()
    {
        CommonAudio.PlaySink = _savedSink;
        if (_prevAudio != null) ManagerRegistry.Register(_prevAudio);
        else ManagerRegistry.Unregister<AudioManager>();
        if (_presenterProp != null) _presenterProp.SetValue(null, _prevPresenter);

        foreach (Object o in _cleanup)
            if (o != null) Object.DestroyImmediate(o);
        _cleanup.Clear();
        if (_audio != null) Object.DestroyImmediate(_audio.gameObject);
        _audio = null;
        if (_cfg != null) Object.DestroyImmediate(_cfg);
        _cfg = null;
    }

    // ------------------------------------------------------------------
    // 背包物品格：左键非拖动点选一声；右键/拖拽不出声不改业务
    // ------------------------------------------------------------------

    [Test]
    public void BagItem_LeftClick_PlaysSelectOnce_RightClickStaysSilent()
    {
        var go = new GameObject("bagItem", typeof(RectTransform));
        _cleanup.Add(go);
        BagItem item = go.AddComponent<BagItem>();
        int leftClicks = 0, rightClicks = 0;
        item.onClick = _ => leftClicks++;
        item.onRightClick = _ => rightClicks++;

        LeftClick(go);
        Assert.AreEqual(1, leftClicks);
        CollectionAssert.AreEqual(new[] { UiSelectId }, Ids());

        var right = new PointerEventData(null) { button = PointerEventData.InputButton.Right };
        ExecuteEvents.Execute(go, right, ExecuteEvents.pointerClickHandler);
        Assert.AreEqual(1, rightClicks, "右键业务保持");
        Assert.AreEqual(1, _calls.Count, "右键不播选中音");
    }

    [Test]
    public void BagItem_DraggingClick_DoesNotPlay()
    {
        var go = new GameObject("bagItem", typeof(RectTransform));
        _cleanup.Add(go);
        go.AddComponent<BagItem>();

        var drag = new PointerEventData(null) { button = PointerEventData.InputButton.Left, dragging = true };
        ExecuteEvents.Execute(go, drag, ExecuteEvents.pointerClickHandler);
        Assert.AreEqual(0, _calls.Count);
    }

    // ------------------------------------------------------------------
    // BattleWindow：四操作 Toggle（含发呆）选中/取消、程序复位、不可操作；手动 Esc 取消一次退回
    // ------------------------------------------------------------------

    [Test]
    public void BattleActionToggle_ValidInputSelectCancel_ProgramResetAndInvalidSilent()
    {
        BattleWindow bw = NewBattleWindow();
        SetPrivateField(bw, "_battleManager", new BattleManager());
        SetPrivateField(bw, "_isWaitingForPlayerAction", true);
        Assert.IsNull(BattlePresenter.Instance, "CanOperate mock 前提：无演出播放器");
        AssertCanOperate(bw, true);

        MethodInfo bind = typeof(BattleWindow).GetMethod("BindActionToggle",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(bind, "BattleWindow.BindActionToggle not found");

        Toggle t = NewToggle("action");
        int calls = 0;
        bind.Invoke(bw, new object[] { t, "detail", new System.Action(() => calls++) });

        // 用户点击打开 → 选中音
        LeftClick(t.gameObject);
        Assert.IsTrue(t.isOn);
        Assert.AreEqual(1, calls);
        CollectionAssert.AreEqual(new[] { UiSelectId }, Ids());

        // 再次点击关掉 → 退回音
        LeftClick(t.gameObject);
        Assert.IsFalse(t.isOn);
        CollectionAssert.AreEqual(new[] { UiSelectId, UiBackId }, Ids());

        // 程序复位（SetIsOnWithoutNotify）→ 无声
        _calls.Clear();
        t.SetIsOnWithoutNotify(true);
        t.SetIsOnWithoutNotify(false);
        Assert.AreEqual(0, _calls.Count, "程序复位不能误响");

        // 不可操作时点击 → 无声
        SetPrivateField(bw, "_isWaitingForPlayerAction", false);
        AssertCanOperate(bw, false);
        LeftClick(t.gameObject);
        Assert.AreEqual(0, _calls.Count, "不可操作时点击不能出声");
    }

    [Test]
    public void BattleActionToggle_Idle_ValidInputPlaysSelectOnce_AfterProgramReset()
    {
        BattleWindow bw = NewBattleWindow();
        SetPrivateField(bw, "_battleManager", new BattleManager());
        SetPrivateField(bw, "_isWaitingForPlayerAction", true);
        Assert.IsNull(BattlePresenter.Instance, "CanOperate mock 前提：无演出播放器");
        AssertCanOperate(bw, true);

        Toggle idle = NewToggle("btnIdle");
        SetPrivateField(bw, "btnIdle", idle);
        MethodInfo bind = typeof(BattleWindow).GetMethod("BindActionToggle",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(bind);

        int calls = 0;
        bind.Invoke(bw, new object[]
        {
            idle, "detail", new System.Action(() => { calls++; idle.SetIsOnWithoutNotify(false); })
        });

        LeftClick(idle.gameObject);
        Assert.AreEqual(1, calls);
        Assert.IsFalse(idle.isOn, "发呆执行后被业务复位");
        CollectionAssert.AreEqual(new[] { UiSelectId }, Ids(), "发呆有效输入只播一次选中音");
    }

    [Test]
    public void BattleWindow_ManualCancelTargetSelection_PlaysBackOnce()
    {
        BattleWindow bw = NewBattleWindow();
        SetPrivateField(bw, "_battleManager", new BattleManager());
        SetPrivateField(bw, "_isWaitingForPlayerAction", true);
        Assert.IsNull(BattlePresenter.Instance, "CanOperate mock 前提：无演出播放器");
        AssertCanOperate(bw, true);

        MethodInfo cancel = typeof(BattleWindow).GetMethod("CancelTargetSelectionByUser",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(cancel, "BattleWindow.CancelTargetSelectionByUser not found");

        cancel.Invoke(bw, null);

        CollectionAssert.AreEqual(new[] { UiBackId }, Ids(), "Esc/右键手动取消只响一次退回音");
    }

    // ------------------------------------------------------------------
    // 翻找工具无可用物品：20016 每次一声、按钮不常亮、不可操作静音；
    // 有可用物品仍按旧逻辑播一次 20014（真实 prefab + 真实面板判定）
    // ------------------------------------------------------------------

    [Test]
    public void BattleItemToggle_NoUsableItems_PlaysItemEmptyEachClick_StaysOff_AndSilentWhenCannotOperate()
    {
        _cfg.uiItemEmpty = UiItemEmptyId;
        BattleWindow bw = NewBattleWindowWithBag(0, out Toggle btnItem, out System.Action restore);
        try
        {
            AssertCanOperate(bw, true);
            LeftClick(btnItem.gameObject);
            Assert.IsFalse(btnItem.isOn, "无可用物品时翻找工具按钮必须复位不常亮");
            CollectionAssert.AreEqual(new[] { UiItemEmptyId }, Ids(), "无可用物品左键只播一次 20016");

            _calls.Clear();
            LeftClick(btnItem.gameObject);
            LeftClick(btnItem.gameObject);
            Assert.IsFalse(btnItem.isOn, "连续点击后按钮仍复位不常亮");
            CollectionAssert.AreEqual(new[] { UiItemEmptyId, UiItemEmptyId }, Ids(), "连续点击每次只响一声 20016");

            _calls.Clear();
            SetPrivateField(bw, "_isWaitingForPlayerAction", false);
            AssertCanOperate(bw, false);
            LeftClick(btnItem.gameObject);
            Assert.AreEqual(0, _calls.Count, "不可操作时点击必须静音");
        }
        finally
        {
            restore();
        }
    }

    [Test]
    public void BattleItemToggle_WithUsableItem_StillPlaysSelectOnce()
    {
        _cfg.uiItemEmpty = UiItemEmptyId;
        BattleWindow bw = NewBattleWindowWithBag(12, out Toggle btnItem, out System.Action restore);
        try
        {
            AssertCanOperate(bw, true);
            LeftClick(btnItem.gameObject);
            Assert.IsTrue(btnItem.isOn, "有可用物品时翻找工具按钮按原逻辑保持选中常亮");
            CollectionAssert.AreEqual(new[] { UiSelectId }, Ids(), "有可用物品时仍按旧逻辑只播一次 20014");
        }
        finally
        {
            restore();
        }
    }

    // ------------------------------------------------------------------
    // helpers
    // ------------------------------------------------------------------

    private Toggle NewToggle(string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        _cleanup.Add(go);
        Toggle t = go.AddComponent<Toggle>();
        t.SetIsOnWithoutNotify(false);   // 统一初始态
        return t;
    }

    private BattleWindow NewBattleWindow()
    {
        var go = new GameObject("battleWindow", typeof(RectTransform));
        _cleanup.Add(go);
        return go.AddComponent<BattleWindow>();
    }

    private BattleWindow NewBattleWindowWithBag(int itemId, out Toggle btnItem, out System.Action restore)
    {
        btnItem = null;
        var restores = new List<System.Action>();
        restore = () => { };
        try
        {
            // 隔离单例：BagManager / ConditionSystem
            FieldInfo bagField = typeof(BagManager).GetField("_instance",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(bagField, "BagManager._instance not found");
            object oldBag = bagField.GetValue(null);
            var bag = new BagManager();
            bagField.SetValue(null, bag);
            restores.Add(() => bagField.SetValue(null, oldBag));

            FieldInfo condField = typeof(ConditionSystem).GetField("_instance",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(condField, "ConditionSystem._instance not found");
            object oldCond = condField.GetValue(null);
            condField.SetValue(null, new ConditionSystem());
            restores.Add(() => condField.SetValue(null, oldCond));

            // 真实配置表 + 隔离 DataTableManager
            ManagerRegistry.TryGet<DataTableManager>(out DataTableManager oldDtm);
            object oldTables = ManagerRegistry.GetTables<object>();
            var dtmGo = new GameObject("dtm_CommonAudioWindowTest");
            _cleanup.Add(dtmGo);
            var dtm = dtmGo.AddComponent<DataTableManager>();
            restores.Add(() =>
            {
                ManagerRegistry.SetTables(oldTables);
                if (oldDtm != null) ManagerRegistry.Register(oldDtm);
                else ManagerRegistry.Unregister<DataTableManager>();
            });
            dtm.LoadTables();
            ManagerRegistry.Register(dtm);

            if (itemId > 0) bag.AddItem(itemId, 1);

            // 真实 BattleWindow.prefab：直接走 prefab 上接好的 Toggle 与 BattleItemPanel
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BattleWindowPrefabPath);
            Assert.IsNotNull(prefab, "BattleWindow.prefab missing: " + BattleWindowPrefabPath);
            var root = Object.Instantiate(prefab);
            _cleanup.Add(root);
            BattleWindow bw = root.GetComponent<BattleWindow>();
            Assert.IsNotNull(bw, "BattleWindow component missing");

            btnItem = GetPrivateField<Toggle>(bw, "btnItem");
            Assert.IsNotNull(btnItem, "BattleWindow.btnItem not wired");
            BattleItemPanel itemPanel = GetPrivateField<BattleItemPanel>(bw, "itemPanel");
            Assert.IsNotNull(itemPanel, "BattleWindow.itemPanel not wired");
            if (itemId > 0)
            {
                // 避免 EditMode 触发 Addressables 图标异步加载；HasUsableItems 与物品列表仍由真实面板执行
                SetPrivateField(itemPanel, "itemIconPathFormat", "Assets/__CommonAudioWindowTests_NoIcon__/{0}");
            }

            SetPrivateField(bw, "_battleManager", new BattleManager());
            SetPrivateField(bw, "_isWaitingForPlayerAction", true);

            // 实际 BattleWindow.BindActionToggle + OnItemClicked
            MethodInfo onItemClicked = typeof(BattleWindow).GetMethod("OnItemClicked",
                BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo bindActionToggle = typeof(BattleWindow).GetMethod("BindActionToggle",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(onItemClicked, "BattleWindow.OnItemClicked not found");
            Assert.IsNotNull(bindActionToggle, "BattleWindow.BindActionToggle not found");
            bindActionToggle.Invoke(bw, new object[]
            {
                btnItem, "detail", (System.Action)(() => onItemClicked.Invoke(bw, null))
            });

            var pending = restores;
            restore = () =>
            {
                for (int i = pending.Count - 1; i >= 0; i--) pending[i]();
                pending.Clear();
            };
            return bw;
        }
        catch
        {
            for (int i = restores.Count - 1; i >= 0; i--) restores[i]();
            throw;
        }
    }

    private static T GetPrivateField<T>(object target, string field) where T : class
    {
        FieldInfo f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(f, "field not found: " + field);
        return f.GetValue(target) as T;
    }

    private static void SetPrivateField(object target, string field, object value)
    {
        FieldInfo f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(f, "field not found: " + field);
        f.SetValue(target, value);
    }

    private static void AssertCanOperate(BattleWindow bw, bool expected)
    {
        MethodInfo canOperate = typeof(BattleWindow).GetMethod("CanOperate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(canOperate, "BattleWindow.CanOperate not found");
        Assert.AreEqual(expected, (bool)canOperate.Invoke(bw, null), "BattleWindow.CanOperate mock 状态");
    }

    private int[] Ids()
    {
        var ids = new int[_calls.Count];
        for (int i = 0; i < ids.Length; i++) ids[i] = _calls[i].id;
        return ids;
    }

    private static void LeftClick(GameObject go)
    {
        var ped = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerClickHandler);
    }
}
