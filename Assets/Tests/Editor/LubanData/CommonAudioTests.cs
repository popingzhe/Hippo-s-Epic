using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// P5.1 通用 UI 音效：CommonAudioConfig 映射、UIAudioTrigger 幂等、
/// 以及通过 ExecuteEvents 走真实 Button 分发的点击音效反例。
/// 编号用合法 UI 区间（20001/20002）——AudioCatalog 的 UI 编号段是 20001–29999。
/// </summary>
class CommonAudioTests
{
    private const int UiClickId = 20001;
    private const int UiClickOverrideId = 20002;

    private readonly List<(int id, float vol)> _calls = new List<(int id, float vol)>();
    private readonly List<Object> _cleanup = new List<Object>();
    private AudioManager _audio;
    private AudioManager _prevAudio;
    private CommonAudioConfig _cfg;
    private System.Action<int, float> _savedSink;
    private List<string> _savedBattleLoggerEntries;

    [SetUp]
    public void SetUp()
    {
        _calls.Clear();
        _cleanup.Clear();

        _savedSink = CommonAudio.PlaySink;
        CommonAudio.PlaySink = (id, v) => _calls.Add((id, v));

        _savedBattleLoggerEntries = BattleLogger.Entries;
        BattleLogger.Entries = new List<string>();

        // 默认路径靠 AudioManager 上的 CommonAudioConfig 解析：测试配置 buttonClick = 20001
        _cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        _cfg.buttonClick = UiClickId;
        _audio = new GameObject("AudioManager_CommonAudioTest").AddComponent<AudioManager>();
        SerializedObject so = new SerializedObject(_audio);
        so.FindProperty("commonAudioConfig").objectReferenceValue = _cfg;
        so.ApplyModifiedPropertiesWithoutUndo();
        ManagerRegistry.TryGet<AudioManager>(out _prevAudio);
        ManagerRegistry.Register(_audio);
    }

    [TearDown]
    public void TearDown()
    {
        CommonAudio.PlaySink = _savedSink;
        BattleLogger.Entries = _savedBattleLoggerEntries;
        if (_prevAudio != null) ManagerRegistry.Register(_prevAudio);
        else ManagerRegistry.Unregister<AudioManager>();
        foreach (Object o in _cleanup)
            if (o != null) Object.DestroyImmediate(o);
        _cleanup.Clear();
        if (_audio != null) Object.DestroyImmediate(_audio.gameObject);
        _audio = null;
        if (_cfg != null) Object.DestroyImmediate(_cfg);
        _cfg = null;
    }

    // ------------------------------------------------------------------
    // 配置与幂等
    // ------------------------------------------------------------------

    [Test]
    public void Config_Get_MapsAllEvents_AndDefaultsToZero()
    {
        CommonAudioConfig cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        cfg.buttonClick = 101;
        cfg.panelOpen = 102;
        cfg.panelClose = 103;
        cfg.interact = 104;
        cfg.pickup = 105;
        cfg.gainBuff = 106;
        cfg.consume = 107;
        cfg.teleport = 108;
        cfg.battleAttack = 109;
        cfg.battleHit = 110;
        cfg.battleWin = 111;
        cfg.battleLose = 112;

        Assert.AreEqual(101, cfg.Get(CommonAudioEvent.ButtonClick));
        Assert.AreEqual(102, cfg.Get(CommonAudioEvent.PanelOpen));
        Assert.AreEqual(103, cfg.Get(CommonAudioEvent.PanelClose));
        Assert.AreEqual(104, cfg.Get(CommonAudioEvent.Interact));
        Assert.AreEqual(105, cfg.Get(CommonAudioEvent.Pickup));
        Assert.AreEqual(106, cfg.Get(CommonAudioEvent.GainBuff));
        Assert.AreEqual(107, cfg.Get(CommonAudioEvent.Consume));
        Assert.AreEqual(108, cfg.Get(CommonAudioEvent.Teleport));
        Assert.AreEqual(109, cfg.Get(CommonAudioEvent.BattleAttack));
        Assert.AreEqual(110, cfg.Get(CommonAudioEvent.BattleHit));
        Assert.AreEqual(111, cfg.Get(CommonAudioEvent.BattleWin));
        Assert.AreEqual(112, cfg.Get(CommonAudioEvent.BattleLose));

        CommonAudioConfig empty = ScriptableObject.CreateInstance<CommonAudioConfig>();
        Assert.AreEqual(0, empty.Get(CommonAudioEvent.BattleHit), "未配置 = 0");
        Object.DestroyImmediate(empty);
        Object.DestroyImmediate(cfg);
    }

    [Test]
    public void Trigger_Ensure_IsIdempotent()
    {
        GameObject go = NewButton();
        Button btn = go.GetComponent<Button>();

        UIAudioTrigger.Ensure(btn);
        UIAudioTrigger.Ensure(btn);
        UIAudioTrigger.Attach(go);
        UIAudioTrigger.Attach(go);

        Assert.AreEqual(1, go.GetComponents<UIAudioButton>().Length, "重复 Attach/Ensure 不能重复挂");

        LeftClick(go);
        Assert.AreEqual(1, _calls.Count, "重复 Ensure 不能重复挂监听器（否则一次点击响多次）");
    }

    // ------------------------------------------------------------------
    // 真实分发（ExecuteEvents）：左键 / 键盘 → 各 1
    // ------------------------------------------------------------------

    [Test]
    public void LeftClick_PlaysOnce_ThroughPointerDownAndClick()
    {
        GameObject go = NewButton();
        LeftClick(go);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(UiClickId, _calls[0].id, "默认用 CommonAudioConfig.buttonClick（测试配置 20001）");
    }

    [Test]
    public void KeyboardSubmit_PlaysOnce()
    {
        GameObject go = NewButton();

        ExecuteEvents.Execute(go, new BaseEventData(null), ExecuteEvents.submitHandler);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(UiClickId, _calls[0].id);
    }

    // ------------------------------------------------------------------
    // 反例：右键 / 中键 / 不可用 / 拖出取消 → 0
    // ------------------------------------------------------------------

    [TestCase(PointerEventData.InputButton.Right)]
    [TestCase(PointerEventData.InputButton.Middle)]
    public void NonLeftButton_DoesNotPlay(PointerEventData.InputButton button)
    {
        GameObject go = NewButton();
        var ped = new PointerEventData(null) { button = button };
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerClickHandler);

        Assert.AreEqual(0, _calls.Count, button + " 不应播点击音");
    }

    [Test]
    public void NonInteractableButton_DoesNotPlay()
    {
        GameObject go = NewButton();
        go.GetComponent<Button>().interactable = false;

        LeftClick(go);
        ExecuteEvents.Execute(go, new BaseEventData(null), ExecuteEvents.submitHandler);

        Assert.AreEqual(0, _calls.Count);
    }

    [Test]
    public void PressThenDragOut_NoClickEvent_DoesNotPlay()
    {
        GameObject go = NewButton();
        var ped = new PointerEventData(null) { button = PointerEventData.InputButton.Left };

        // 只按下、没有 Click（拖出按钮后松开，EventSystem 不会派发 pointerClick）
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);

        Assert.AreEqual(0, _calls.Count, "按下本身不能出声");
    }

    [Test]
    public void PressedThenDisabledBeforeClick_DoesNotPlay()
    {
        // 按下时可用 → 松手前变灰：Button 自己会拒绝这次点击，业务不执行，音效也不能响
        GameObject go = NewButton();
        var ped = new PointerEventData(null) { button = PointerEventData.InputButton.Left };

        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);
        go.GetComponent<Button>().interactable = false;
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerClickHandler);

        Assert.AreEqual(0, _calls.Count, "按钮最终拒绝了点击，就不该播点击音");
    }

    [Test]
    public void KeyboardSubmit_AfterSameFrameDisable_DoesNotPlay()
    {
        GameObject go = NewButton();
        Button btn = go.GetComponent<Button>();
        btn.interactable = true;
        btn.interactable = false;   // 同帧切换可用性

        ExecuteEvents.Execute(go, new BaseEventData(null), ExecuteEvents.submitHandler);

        Assert.AreEqual(0, _calls.Count, "键盘确认时按钮已不可用 → Button 拒绝 → 不播");
    }

    [Test]
    public void LeftPressedThenRightPressed_LeftClickStillPlays()
    {
        // 右键按下不能把还没松开的左键点击状态冲掉
        GameObject go = NewButton();
        var left = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
        var right = new PointerEventData(null) { button = PointerEventData.InputButton.Right };

        ExecuteEvents.Execute(go, left, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(go, right, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(go, left, ExecuteEvents.pointerClickHandler);

        Assert.AreEqual(1, _calls.Count);
    }

    // ------------------------------------------------------------------
    // 点击后立即隐藏 / 销毁自身 → 1，无异常
    // ------------------------------------------------------------------

    [Test]
    public void ClickThatHidesItself_StillPlaysOnce()
    {
        GameObject go = NewButton();
        Button btn = go.GetComponent<Button>();
        UIAudioTrigger.ClearListeners(btn);
        btn.onClick.AddListener(() => go.SetActive(false));

        LeftClick(go);

        Assert.AreEqual(1, _calls.Count, "业务回调先隐藏按钮，点击音仍要出");
    }

    [Test]
    public void ClickThatDestroysItself_StillPlaysOnce_NoException()
    {
        GameObject go = NewButton();
        Button btn = go.GetComponent<Button>();
        // 业务监听器在清空后重新注册——真实脚本就是这种顺序；ClearListeners 把点击音监听器放在最前
        UIAudioTrigger.ClearListeners(btn);
        btn.onClick.AddListener(() => Object.DestroyImmediate(go));

        Assert.DoesNotThrow(() => LeftClick(go));
        Assert.AreEqual(1, _calls.Count, "业务回调销毁按钮后不能丢音，也不能抛 MissingReference");
    }

    // ------------------------------------------------------------------
    // 动态创建 / 重复打开重绑监听器 → 1
    // ------------------------------------------------------------------

    [Test]
    public void DynamicallyCreatedButton_PlaysOnFirstClick()
    {
        GameObject go = new GameObject("dynBtn", typeof(RectTransform));
        _cleanup.Add(go);
        Button btn = go.AddComponent<Button>();
        UIAudioTrigger.Ensure(btn);         // 动态创建点立即挂

        LeftClick(go);

        Assert.AreEqual(1, _calls.Count);
    }

    [Test]
    public void RepeatedOpenAndRebind_StillPlaysOncePerClick()
    {
        GameObject go = NewButton();
        Button btn = go.GetComponent<Button>();

        for (int i = 0; i < 3; i++)
        {
            UIAudioTrigger.ClearListeners(btn);   // 业务重绑：清空后把点击音监听补回最前
            btn.onClick.AddListener(() => { });
        }

        LeftClick(go);
        LeftClick(go);

        Assert.AreEqual(2, _calls.Count, "每次点击各 1 次，不多不少");
        Assert.AreEqual(1, go.GetComponents<UIAudioButton>().Length, "重复打开不重复挂");
    }

    // ------------------------------------------------------------------
    // 交互专用按钮（disableDefault）→ 0，由交互成功出口负责
    // ------------------------------------------------------------------

    [Test]
    public void InteractButton_DefaultClickDisabled_DoesNotPlay()
    {
        GameObject go = NewButton();
        go.GetComponent<UIAudioButton>().disableDefault = true;

        LeftClick(go);
        ExecuteEvents.Execute(go, new BaseEventData(null), ExecuteEvents.submitHandler);

        Assert.AreEqual(0, _calls.Count);
    }

    // ------------------------------------------------------------------
    // 覆盖编号
    // ------------------------------------------------------------------

    [Test]
    public void SfxOverrideId_PlaysOverrideNumber()
    {
        GameObject go = NewButton();
        go.GetComponent<UIAudioButton>().sfxOverrideId = UiClickOverrideId;

        LeftClick(go);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(UiClickOverrideId, _calls[0].id);
    }

    // ------------------------------------------------------------------
    // 面板音：PlaysPanelSound=false 的窗口（如悬浮提示框）不播
    // ------------------------------------------------------------------

    [Test]
    public void PanelSound_RespectsPlaysPanelSoundFlag()
    {
        _cfg.panelOpen = 20003;

        GameObject loudGo = new GameObject("loudWindow");
        _cleanup.Add(loudGo);
        UIWindow loud = loudGo.AddComponent<LoudWindow>();

        GameObject quietGo = new GameObject("quietWindow");
        _cleanup.Add(quietGo);
        UIWindow quiet = quietGo.AddComponent<QuietWindow>();

        var mi = typeof(UIManager).GetMethod("PlayPanelSound",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.IsNotNull(mi, "UIManager.PlayPanelSound not found");

        mi.Invoke(null, new object[] { quiet, CommonAudioEvent.PanelOpen });
        Assert.AreEqual(0, _calls.Count, "PlaysPanelSound=false 的窗口不播面板音");

        mi.Invoke(null, new object[] { loud, CommonAudioEvent.PanelOpen });
        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(20003, _calls[0].id);
    }

    private sealed class LoudWindow : UIWindow { }

    private sealed class QuietWindow : UIWindow
    {
        public override bool PlaysPanelSound => false;
    }

    // ------------------------------------------------------------------
    // 新增事件：UISelect / UIBack / BattleHeavyHit / BattleQuip / BattleSting
    // ------------------------------------------------------------------

    [Test]
    public void Config_Get_MapsAppendedEvents_AndDefaultsToZero()
    {
        CommonAudioConfig cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        cfg.uiSelect = 20014;
        cfg.uiBack = 20015;
        cfg.battleHeavyHit = 40001;
        cfg.battleQuip = 40002;
        cfg.battleSting = 40003;

        Assert.AreEqual(20014, cfg.Get(CommonAudioEvent.UISelect));
        Assert.AreEqual(20015, cfg.Get(CommonAudioEvent.UIBack));
        Assert.AreEqual(40001, cfg.Get(CommonAudioEvent.BattleHeavyHit));
        Assert.AreEqual(40002, cfg.Get(CommonAudioEvent.BattleQuip));
        Assert.AreEqual(40003, cfg.Get(CommonAudioEvent.BattleSting));

        Assert.AreEqual(11, (int)CommonAudioEvent.BattleLose);
        Assert.AreEqual(12, (int)CommonAudioEvent.UISelect);
        Assert.AreEqual(16, (int)CommonAudioEvent.BattleSting);

        CommonAudioConfig empty = ScriptableObject.CreateInstance<CommonAudioConfig>();
        Assert.AreEqual(0, empty.Get(CommonAudioEvent.UISelect));
        Assert.AreEqual(0, empty.Get(CommonAudioEvent.BattleSting));
        Object.DestroyImmediate(empty);
        Object.DestroyImmediate(cfg);
    }

    [Test]
    public void Config_Get_MapsItemEmpty_AndDefaultsToZero()
    {
        CommonAudioConfig cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        cfg.uiItemEmpty = 20016;

        Assert.AreEqual(20016, cfg.Get(CommonAudioEvent.UIItemEmpty));
        Assert.AreEqual(17, (int)CommonAudioEvent.UIItemEmpty);

        CommonAudioConfig empty = ScriptableObject.CreateInstance<CommonAudioConfig>();
        Assert.AreEqual(0, empty.Get(CommonAudioEvent.UIItemEmpty));
        Object.DestroyImmediate(empty);
        Object.DestroyImmediate(cfg);
    }

    // ------------------------------------------------------------------
    // Toggle 用户输入音（真实 UGUI 分发）
    // ------------------------------------------------------------------

    [Test]
    public void Toggle_LeftClick_SelectThenBack_EachOnce()
    {
        _cfg.uiSelect = 20014;
        _cfg.uiBack = 20015;
        Toggle t = NewToggle();

        LeftClick(t.gameObject);
        Assert.IsTrue(t.isOn);
        CollectionAssert.AreEqual(new[] { 20014 }, Ids());

        LeftClick(t.gameObject);
        Assert.IsFalse(t.isOn);
        CollectionAssert.AreEqual(new[] { 20014, 20015 }, Ids());
    }

    [Test]
    public void Toggle_RightMiddleDraggingDisabled_DoNotPlay()
    {
        _cfg.uiSelect = 20014;
        _cfg.uiBack = 20015;
        Toggle t = NewToggle();

        foreach (var btn in new[] { PointerEventData.InputButton.Right, PointerEventData.InputButton.Middle })
        {
            var ped = new PointerEventData(null) { button = btn };
            ExecuteEvents.Execute(t.gameObject, ped, ExecuteEvents.pointerClickHandler);
        }
        Assert.AreEqual(0, _calls.Count, "右键/中键不出声");
        Assert.IsFalse(t.isOn, "右键/中键不应切换");

        // 拖动中的 pointerClick（EventSystem 正常不会派发，这里直接注入反例）
        var drag = new PointerEventData(null) { button = PointerEventData.InputButton.Left, dragging = true };
        ExecuteEvents.Execute(t.gameObject, drag, ExecuteEvents.pointerClickHandler);
        Assert.AreEqual(0, _calls.Count, "dragging 状态不响");
        t.SetIsOnWithoutNotify(false);

        t.interactable = false;
        LeftClick(t.gameObject);
        ExecuteEvents.Execute(t.gameObject, new BaseEventData(null), ExecuteEvents.submitHandler);
        Assert.AreEqual(0, _calls.Count, "禁用 Toggle 不出声");
        Assert.IsFalse(t.isOn);
    }

    [Test]
    public void Toggle_KeyboardSubmit_PlaysSelectAndBack()
    {
        _cfg.uiSelect = 20014;
        _cfg.uiBack = 20015;
        Toggle t = NewToggle();

        ExecuteEvents.Execute(t.gameObject, new BaseEventData(null), ExecuteEvents.submitHandler);
        Assert.IsTrue(t.isOn);
        CollectionAssert.AreEqual(new[] { 20014 }, Ids());

        ExecuteEvents.Execute(t.gameObject, new BaseEventData(null), ExecuteEvents.submitHandler);
        Assert.IsFalse(t.isOn);
        CollectionAssert.AreEqual(new[] { 20014, 20015 }, Ids());
    }

    [Test]
    public void Toggle_ProgrammaticIsOn_DoesNotPlay()
    {
        _cfg.uiSelect = 20014;
        _cfg.uiBack = 20015;
        Toggle t = NewToggle();

        t.SetIsOnWithoutNotify(true);
        t.SetIsOnWithoutNotify(false);
        // 直接写 isOn 会触发 onValueChanged，但本组件只认用户输入，不能只听 onValueChanged
        t.isOn = true;
        t.isOn = false;

        Assert.AreEqual(0, _calls.Count, "程序设 isOn 不应出声");
    }

    [Test]
    public void ToggleGroup_MutualExclusion_OnlyClickedTogglePlays()
    {
        _cfg.uiSelect = 20014;
        _cfg.uiBack = 20015;
        var groupGo = new GameObject("toggleGroup");
        _cleanup.Add(groupGo);
        ToggleGroup group = groupGo.AddComponent<ToggleGroup>();
        group.allowSwitchOff = true;

        Toggle a = NewToggle("a");
        Toggle b = NewToggle("b");
        a.group = group;
        b.group = group;

        LeftClick(a.gameObject);
        Assert.IsTrue(a.isOn);
        CollectionAssert.AreEqual(new[] { 20014 }, Ids());

        LeftClick(b.gameObject);   // 互斥把 a 关掉
        Assert.IsTrue(b.isOn);
        Assert.IsFalse(a.isOn);
        CollectionAssert.AreEqual(new[] { 20014, 20014 }, Ids(), "互斥关旧项不能播退回音");

        LeftClick(b.gameObject);   // 再点 b 取消
        Assert.IsFalse(b.isOn);
        CollectionAssert.AreEqual(new[] { 20014, 20014, 20015 }, Ids());
    }

    [Test]
    public void Toggle_Ensure_IsIdempotent_AndSingleSound()
    {
        _cfg.uiSelect = 20014;
        Toggle t = NewToggle("toggle", withAudio: false);

        UIAudioTrigger.EnsureToggle(t);
        UIAudioTrigger.EnsureToggle(t);
        UIAudioTrigger.EnsureToggle(t);

        Assert.AreEqual(1, t.GetComponents<UIToggleAudio>().Length);
        LeftClick(t.gameObject);
        Assert.AreEqual(1, _calls.Count);
    }

    // ------------------------------------------------------------------
    // 战斗辅助：起手音选择（按已加载技能配置，不按 id/名字特判）
    // ------------------------------------------------------------------

    [Test]
    public void BattleStartSfx_LoadedSkillConfig_SelectsQuipOrAttack_AndBuffSilent()
    {
        _cfg.battleAttack = 30001;
        _cfg.battleQuip = 40002;
        cfg.Tables tables = TestDataLoader.LoadTables();

        BattleManager.PlaySkillStartSfx(tables, 4);       // 铁拳头：物理 actiontype=0
        BattleManager.PlaySkillStartSfx(tables, 9);       // 嘴炮：actiontype=1
        BattleManager.PlaySkillStartSfx(tables, 10);      // 阴阳怪气：actiontype=1
        BattleManager.PlaySkillStartSfx(tables, 11);      // 骂街：actiontype=1
        BattleManager.PlaySkillStartSfx(tables, 1);       // 铁头功：纯 Buff（无声）
        BattleManager.PlaySkillStartSfx(tables, 0);       // 普通攻击
        BattleManager.PlaySkillStartSfx(tables, 99999);   // 技能表缺失 → 原回退
        BattleManager.PlaySkillStartSfx(null, 9);         // 表缺失 → 原回退

        CollectionAssert.AreEqual(
            new[] { 30001, 40002, 40002, 40002, 30001, 30001, 30001 }, Ids());
    }

    [Test]
    public void BattleStartSfx_QuipUnconfigured_FallsBackToAttack()
    {
        _cfg.battleAttack = 30001;
        _cfg.battleQuip = 0;
        cfg.Tables tables = TestDataLoader.LoadTables();

        BattleManager.PlaySkillStartSfx(tables, 9);

        CollectionAssert.AreEqual(new[] { 30001 }, Ids());
    }

    // ------------------------------------------------------------------
    // 战斗命中音：普通/重击/言语 sting/回退/零伤害纯治疗失效
    // ------------------------------------------------------------------

    [Test]
    public void BattleHit_ResolvePendingHits_NormalBatchPlaysOnce()
    {
        _cfg.battleHit = 30002;
        _cfg.battleHeavyHit = 40001;
        var bm = new BattleManager();
        BattleUnit actor = NewBattleUnit(50);
        BattleUnit t1 = NewBattleUnit(20);
        BattleUnit t2 = NewBattleUnit(20);

        bm.QueuePendingHit(actor, t1, 5, false, 0);
        bm.QueuePendingHit(actor, t2, 4, false, 0);
        bm.ResolvePendingHits();

        CollectionAssert.AreEqual(new[] { 30002 }, Ids(), "同批多目标只响一次普通命中");
        Assert.AreEqual(15, t1.Stats.Hp);
        Assert.AreEqual(16, t2.Stats.Hp);
    }

    [Test]
    public void BattleHit_ResolvePendingHits_PositiveLethal_PlaysHeavyOnce()
    {
        _cfg.battleHit = 30002;
        _cfg.battleHeavyHit = 40001;
        var bm = new BattleManager();
        BattleUnit actor = NewBattleUnit(50);
        BattleUnit t1 = NewBattleUnit(5);
        BattleUnit t2 = NewBattleUnit(20);

        bm.QueuePendingHit(actor, t1, 10, false, 0);   // 击杀
        bm.QueuePendingHit(actor, t2, 6, false, 0);    // 普通伤害
        bm.ResolvePendingHits();

        CollectionAssert.AreEqual(new[] { 40001 }, Ids(), "整批只响一次重击");
        Assert.IsFalse(t1.IsAlive);
        Assert.AreEqual(0, t1.Stats.Hp);
        Assert.AreEqual(14, t2.Stats.Hp);
    }

    [Test]
    public void BattleHit_ResolvePendingHits_HeavyUnconfigured_FallsBackToHit()
    {
        _cfg.battleHit = 30002;
        _cfg.battleHeavyHit = 0;
        var bm = new BattleManager();
        BattleUnit actor = NewBattleUnit(50);
        BattleUnit t = NewBattleUnit(5);

        bm.QueuePendingHit(actor, t, 10, false, 0);
        bm.ResolvePendingHits();

        CollectionAssert.AreEqual(new[] { 30002 }, Ids());
        Assert.IsFalse(t.IsAlive);
    }

    [Test]
    public void BattleHit_ResolvePendingHits_ZeroHealInvalid_StaySilent()
    {
        _cfg.battleHit = 30002;
        _cfg.battleHeavyHit = 40001;
        _cfg.battleSting = 40003;
        var bm = new BattleManager();
        BattleUnit actor = NewBattleUnit(50);

        BattleUnit zero = NewBattleUnit(20);
        bm.QueuePendingHit(actor, zero, 0, false, 0);
        bm.ResolvePendingHits();
        Assert.AreEqual(0, _calls.Count, "零伤害不触发命中/重击");

        BattleUnit heal = NewBattleUnit(10);
        bm.QueuePendingHit(actor, heal, 5, true, 0);
        bm.ResolvePendingHits();
        Assert.AreEqual(0, _calls.Count, "纯治疗不触发命中/重击");
        Assert.AreEqual(15, heal.Stats.Hp);

        BattleUnit dead = NewBattleUnit(0);
        dead.IsAlive = false;
        bm.QueuePendingHit(actor, dead, 10, false, 0);
        bm.ResolvePendingHits();
        Assert.AreEqual(0, _calls.Count, "已失效目标不入队/不出声");
    }

    [Test]
    public void BattleHit_ResolvePendingHits_VerbalUsesSting_EvenOnKill()
    {
        _cfg.battleHit = 30002;
        _cfg.battleHeavyHit = 40001;
        _cfg.battleSting = 40003;
        var bm = new BattleManager();
        BattleUnit actor = NewBattleUnit(50);

        BattleUnit t1 = NewBattleUnit(20);
        bm.QueuePendingHit(actor, t1, 6, false, 0, true);   // 言语非击杀
        bm.ResolvePendingHits();
        CollectionAssert.AreEqual(new[] { 40003 }, Ids());
        Assert.AreEqual(14, t1.Stats.Hp);

        _calls.Clear();
        BattleUnit t2 = NewBattleUnit(5);
        bm.QueuePendingHit(actor, t2, 9, false, 0, true);   // 言语击杀
        bm.ResolvePendingHits();
        CollectionAssert.AreEqual(new[] { 40003 }, Ids(), "言语击倒仍用 sting，不播拳击重击");
        Assert.IsFalse(t2.IsAlive);

        _calls.Clear();
        _cfg.battleSting = 0;
        BattleUnit t3 = NewBattleUnit(5);
        bm.QueuePendingHit(actor, t3, 9, false, 0, true);   // 未配置 sting → 回退普通命中
        bm.ResolvePendingHits();
        CollectionAssert.AreEqual(new[] { 30002 }, Ids());
    }

    // ------------------------------------------------------------------
    // ExecuteItem：直接正伤害按行动一次（重击/普通/治疗静音）
    // ------------------------------------------------------------------

    [Test]
    public void ItemExecute_DirectDamage_NormalLethalHealAndFallback()
    {
        _cfg.battleHit = 30002;
        _cfg.battleHeavyHit = 40001;

        // 隔离 BagManager.Instance：ExecuteItem 会 RemoveItem，绝不能碰真实背包单例
        FieldInfo bagInstanceField = typeof(BagManager).GetField("_instance",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(bagInstanceField, "BagManager._instance not found");
        object oldBagInstance = bagInstanceField.GetValue(null);

        // 隔离 ConditionSystem.Instance：BagManager.Add/RemoveItem 会通知全局条件系统
        FieldInfo conditionInstanceField = typeof(ConditionSystem).GetField("_instance",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(conditionInstanceField, "ConditionSystem._instance not found");
        object oldConditionInstance = conditionInstanceField.GetValue(null);

        ManagerRegistry.TryGet<DataTableManager>(out DataTableManager prevDtm);
        FieldInfo tablesField = typeof(DataTableManager).GetField("<Tables>k__BackingField",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(tablesField, "DataTableManager.Tables backing field not found");

        try
        {
            conditionInstanceField.SetValue(null, new ConditionSystem());
            var isolatedBag = new BagManager();
            bagInstanceField.SetValue(null, isolatedBag);

            var dtmGo = new GameObject("dtm_CommonAudioTest");
            _cleanup.Add(dtmGo);
            var dtm = dtmGo.AddComponent<DataTableManager>();
            tablesField.SetValue(dtm, TestDataLoader.LoadTables());
            ManagerRegistry.Register(dtm);

            Assert.AreSame(isolatedBag, BagManager.Instance, "测试必须使用隔离背包实例");
            isolatedBag.AddItem(12, 4);   // 隔离实例放鞭炮，验证 RemoveItem 只扣临时背包
            isolatedBag.AddItem(13, 1);   // 临时绷带，治疗用例同样只动隔离背包
            MethodInfo executeItem = typeof(BattleManager).GetMethod("ExecuteItem",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(executeItem, "BattleManager.ExecuteItem not found");
            var bm = new BattleManager();
            BattleUnit actor = NewBattleUnit(50);

            // 鞭炮 12：5 物理伤害（+buff29）；高血量 → 普通命中一次
            BattleUnit t1 = NewBattleUnit(20);
            executeItem.Invoke(bm, new object[] { actor, 12, new List<BattleUnit> { t1 } });
            CollectionAssert.AreEqual(new[] { 30002 }, Ids());
            Assert.AreEqual(15, t1.Stats.Hp);
            Assert.AreEqual(3, isolatedBag.GetItemCount(12), "消耗只发生在隔离背包");

            _calls.Clear();
            // 低血量击杀 → 重击一次
            BattleUnit t2 = NewBattleUnit(3);
            executeItem.Invoke(bm, new object[] { actor, 12, new List<BattleUnit> { t2 } });
            CollectionAssert.AreEqual(new[] { 40001 }, Ids());
            Assert.IsFalse(t2.IsAlive);

            _calls.Clear();
            // 绷带 13：纯治疗 → 无声
            BattleUnit t3 = NewBattleUnit(10);
            executeItem.Invoke(bm, new object[] { actor, 13, new List<BattleUnit> { t3 } });
            Assert.AreEqual(0, _calls.Count, "纯治疗物品不出命中音");
            Assert.AreEqual(20, t3.Stats.Hp);

            _calls.Clear();
            // 重击未配置 → 回退普通命中
            _cfg.battleHeavyHit = 0;
            BattleUnit t4 = NewBattleUnit(3);
            executeItem.Invoke(bm, new object[] { actor, 12, new List<BattleUnit> { t4 } });
            CollectionAssert.AreEqual(new[] { 30002 }, Ids());
        }
        finally
        {
            bagInstanceField.SetValue(null, oldBagInstance);
            conditionInstanceField.SetValue(null, oldConditionInstance);
            if (prevDtm != null) ManagerRegistry.Register(prevDtm);
            else ManagerRegistry.Unregister<DataTableManager>();
        }
    }

    // ------------------------------------------------------------------
    // helpers
    // ------------------------------------------------------------------

    private GameObject NewButton()
    {
        GameObject go = new GameObject("btn", typeof(RectTransform));
        _cleanup.Add(go);
        UIAudioTrigger.Ensure(go.AddComponent<Button>());
        return go;
    }

    private Toggle NewToggle(string name = "toggle", bool withAudio = true)
    {
        var go = new GameObject(name, typeof(RectTransform));
        _cleanup.Add(go);
        Toggle t = go.AddComponent<Toggle>();
        t.SetIsOnWithoutNotify(false);   // 统一初始态（不触发 onValueChanged）
        if (withAudio) UIAudioTrigger.EnsureToggle(t);
        return t;
    }

    private static BattleUnit NewBattleUnit(int hp)
    {
        var stats = new CharacterStats { Hp = hp, Creatorwilling = 50 };
        return new BattleUnit
        {
            PersonId = 1,
            Stats = stats,
            UnitBuffs = new BuffManager(stats),
            IsAlive = true,
            SlotIndex = 4
        };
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
