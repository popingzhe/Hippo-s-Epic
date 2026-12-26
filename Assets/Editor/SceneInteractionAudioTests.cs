using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// P5.2 场景交互音效：交互成功才响、按类型选主音效（覆盖＞类型默认＞通用 Interact）、
/// 一次交互只响一次；鼠标 / 快捷键 / 自动触发三条入口都走同一出口。
/// </summary>
class SceneInteractionAudioTests
{
    private const BindingFlags Priv = BindingFlags.NonPublic | BindingFlags.Instance;

    private const int PickupId = 30001;
    private const int GainBuffId = 30002;
    private const int ConsumeId = 30003;
    private const int TeleportId = 30004;
    private const int InteractId = 30005;
    private const int ButtonClickId = 30006;
    private const int OverrideId = 30009;

    private readonly List<(int id, float vol)> _calls = new List<(int id, float vol)>();
    private readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
    private AudioManager _audio;
    private CommonAudioConfig _cfg;
    private DataTableManager _dtm;

    [SetUp]
    public void SetUp()
    {
        _calls.Clear();
        _cleanup.Clear();
        CommonAudio.PlaySink = (id, v) => _calls.Add((id, v));

        _cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        _cfg.pickup = PickupId;
        _cfg.gainBuff = GainBuffId;
        _cfg.consume = ConsumeId;
        _cfg.teleport = TeleportId;
        _cfg.interact = InteractId;
        _cfg.buttonClick = ButtonClickId;

        _audio = new GameObject("AudioManager_InteractionAudioTest").AddComponent<AudioManager>();
        SerializedObject so = new SerializedObject(_audio);
        so.FindProperty("commonAudioConfig").objectReferenceValue = _cfg;
        so.ApplyModifiedPropertiesWithoutUndo();
        ManagerRegistry.Register(_audio);

        _dtm = new GameObject("[DataTableManager]").AddComponent<DataTableManager>();
        _dtm.LoadTables();
        ManagerRegistry.Register(_dtm);

        ResetSingleton(typeof(BagManager));
        ResetSingleton(typeof(BuffManager));
        ResetSingleton(typeof(CharacterStatsManager));
    }

    [TearDown]
    public void TearDown()
    {
        CommonAudio.PlaySink = null;
        ManagerRegistry.Clear();
        typeof(GameApp).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
            .SetValue(null, null);
        foreach (UnityEngine.Object o in _cleanup)
            if (o != null) UnityEngine.Object.DestroyImmediate(o);
        _cleanup.Clear();
        if (_audio != null) UnityEngine.Object.DestroyImmediate(_audio.gameObject);
        if (_dtm != null) UnityEngine.Object.DestroyImmediate(_dtm.gameObject);
        if (_cfg != null) UnityEngine.Object.DestroyImmediate(_cfg);
    }

    // ------------------------------------------------------------------
    // 成功 → 一次、按类型
    // ------------------------------------------------------------------

    [Test]
    public void Consume_Success_PlaysConsumeOnce()
    {
        BagManager.Instance.AddItem(1, 3);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(ConsumeId, _calls[0].id);
    }

    [Test]
    public void GainBuff_Success_PlaysGainBuffOnce()
    {
        int buffId = _dtm.Tables.TbBuff.DataList[0].Id;
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.GainBuff, dataId = buffId, param1 = "0"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(GainBuffId, _calls[0].id);
    }

    [Test]
    public void Pickup_Success_PlaysPickupOnce()
    {
        // 10 = 经验值+1 虚拟物品：不进背包、也不弹物品提示框（避免 EditMode 里走 SceneTip 加载）
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Pickup, dataId = 10, param1 = "1"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(PickupId, _calls[0].id);
    }

    // ------------------------------------------------------------------
    // 失败 → 不播
    // ------------------------------------------------------------------

    [Test]
    public void Consume_NotEnough_NoSound()
    {
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "5"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "物品不足 → 交互失败 → 不播成功音效");
    }

    [Test]
    public void Consume_ZeroOrNegativeCount_NoSound()
    {
        BagManager.Instance.AddItem(1, 3);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "0"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "数量 ≤0 不是一次成功的消耗");
    }

    [Test]
    public void GainBuff_Duplicate_NoSecondSound()
    {
        int buffId = _dtm.Tables.TbBuff.DataList[0].Id;
        ButtonOption btn = new ButtonOption { type = InteractionType.GainBuff, dataId = buffId, param1 = "0" };
        Interactable it = NewInteractable(btn);

        it.OnPlayerExecute(0);
        Assert.AreEqual(1, _calls.Count, "第一次获得 Buff 要响");

        it.OnPlayerExecute(0);
        Assert.AreEqual(1, _calls.Count, "重复 Buff 被 BuffManager 拒绝 → 不能再响");
    }

    [Test]
    public void GainBuff_InvalidConfig_NoSound()
    {
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.GainBuff, dataId = 999999, param1 = "0"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "Buff 配置不存在 → 失败 → 不播");
    }

    [Test]
    public void Teleport_InvalidTarget_NoSound()
    {
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Teleport, param1 = "__no_such_interactable__"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "传送目标不存在 → 不播");
    }

    [Test]
    public void Teleport_TargetExistsButNoPlayer_NoSound()
    {
        var root = new GameObject("InteractableAudioRoot");
        _cleanup.Add(root);
        var targetGo = new GameObject("TargetPoint");
        targetGo.transform.SetParent(root.transform);
        targetGo.AddComponent<Interactable>();   // 目标存在

        var itGo = new GameObject("Sender");
        itGo.transform.SetParent(root.transform);
        var it = itGo.AddComponent<Interactable>();
        string targetId = targetGo.GetComponent<Interactable>().EntityId;

        var phase = new InteractionPhase
        {
            state = 0, hideAfterExecute = true,
            buttons = new List<ButtonOption> { new ButtonOption { type = InteractionType.Teleport, param1 = targetId } }
        };
        typeof(Interactable).GetField("_playerInside", Priv).SetValue(it, true);
        typeof(Interactable).GetField("_currentPhase", Priv).SetValue(it, phase);
        typeof(Interactable).GetField("_confirmSuppressFrame", Priv).SetValue(it, -1);

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "找到目标但场景里没有玩家 → 传送没发生，不播成功音");
    }

    [Test]
    public void EnterBattle_InvalidBattleConfig_NoSound_NoThrow()
    {
        var appGo = new GameObject("GameAppTest");
        _cleanup.Add(appGo);
        var app = appGo.AddComponent<GameApp>();
        typeof(GameApp).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)
            .SetValue(null, app);

        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.EnterBattle, dataId = 999999
        });

        Assert.DoesNotThrow(() => it.OnPlayerExecute(0));
        Assert.AreEqual(0, _calls.Count, "战斗配置不存在 → EnterBattle 没成功 → 不播");
    }

    [Test]
    public void SceneTip_KeyboardConfirm_DisabledButton_DoesNotConfirmOrPlay()
    {
        var go = new GameObject("SceneTipTest");
        _cleanup.Add(go);
        var tip = go.AddComponent<SceneTip>();

        var btnGo = new GameObject("confirm");
        btnGo.transform.SetParent(go.transform);
        Button btn = btnGo.AddComponent<Button>();
        btn.interactable = false;
        int hits = 0;
        btn.onClick.AddListener(() => hits++);

        typeof(SceneTip).GetField("_confirmButtonInUse", Priv).SetValue(tip, btn);
        typeof(SceneTip).GetMethod("PressConfirm", Priv).Invoke(tip, null);

        Assert.AreEqual(0, hits, "按钮置灰时按 E 不能执行确认");
        Assert.AreEqual(0, _calls.Count);
    }

    [Test]
    public void SceneTip_KeyboardConfirm_EnabledButton_ConfirmsOnce()
    {
        var go = new GameObject("SceneTipTest");
        _cleanup.Add(go);
        var tip = go.AddComponent<SceneTip>();

        var btnGo = new GameObject("confirm");
        btnGo.transform.SetParent(go.transform);
        Button btn = btnGo.AddComponent<Button>();
        btn.interactable = true;
        int hits = 0;
        btn.onClick.AddListener(() => hits++);

        typeof(SceneTip).GetField("_confirmButtonInUse", Priv).SetValue(tip, btn);
        typeof(SceneTip).GetMethod("PressConfirm", Priv).Invoke(tip, null);

        Assert.AreEqual(1, hits);
    }

    // ------------------------------------------------------------------
    // 优先级：类型默认 → 通用 Interact 兜底
    // ------------------------------------------------------------------

    [Test]
    public void TypeDefaultMissing_FallsBackToCommonInteract()
    {
        _cfg.consume = 0;   // 类型默认不配置 → 用通用 Interact
        BagManager.Instance.AddItem(1, 1);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(1, _calls.Count);
        Assert.AreEqual(InteractId, _calls[0].id);
    }

    [Test]
    public void ButtonOverride_BeatsTypeDefault_PlaysOverrideOnly()
    {
        BagManager.Instance.AddItem(1, 1);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1", sfxOverrideId = OverrideId
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(1, _calls.Count, "覆盖音效只响它一个，不能再叠类型默认/通用交互声");
        Assert.AreEqual(OverrideId, _calls[0].id);
    }

    [Test]
    public void FailureWithOverride_StillNoSound()
    {
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "9", sfxOverrideId = OverrideId
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "失败时连覆盖音效也不能响");
    }

    // ------------------------------------------------------------------
    // 三条入口：鼠标 / 快捷键 / 自动触发 → 每次只响 1 次
    // ------------------------------------------------------------------

    [Test]
    public void MouseEntry_ViaHintButton_PlaysOnce()
    {
        BagManager.Instance.AddItem(1, 3);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1"
        });

        typeof(Interactable).GetField("_visibleButtonIndices", Priv)
            .SetValue(it, new List<int> { 0 });
        typeof(Interactable).GetField("_visibleButtonInteractables", Priv)
            .SetValue(it, new List<bool> { true });
        typeof(Interactable).GetMethod("OnHintButtonClicked", Priv).Invoke(it, new object[] { 0 });

        Assert.AreEqual(1, _calls.Count, "鼠标点提示按钮也走 OnPlayerExecute，只响一次");
        Assert.AreEqual(ConsumeId, _calls[0].id);
    }

    [Test]
    public void KeyboardEntry_PlaysOnce()
    {
        BagManager.Instance.AddItem(1, 3);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1"
        });

        it.OnPlayerExecute(0);   // PlayerCharacter.PlayerExecute → OnPlayerExecute

        Assert.AreEqual(1, _calls.Count);
    }

    [Test]
    public void AutoTriggerEntry_PlaysOnce()
    {
        BagManager.Instance.AddItem(1, 3);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1"
        }, autoTrigger: true);

        typeof(Interactable).GetMethod("TryAutoTriggerFirstButton", Priv).Invoke(it, null);

        Assert.AreEqual(1, _calls.Count, "autoTriggerFirstButton 也走 OnPlayerExecute，只响一次");
        Assert.AreEqual(ConsumeId, _calls[0].id);
    }

    // ------------------------------------------------------------------

    // ------------------------------------------------------------------
    // 真实 Gain_buff 玩家节点（Hippo/Gain_buff）：确认按钮接线 + 手动确认/超时只结算一次
    // ------------------------------------------------------------------

    [Test]
    public void GainBuffNode_BindsConfirmButton_ClickPlaysOnceAndSettlesOnce()
    {
        int buffId = _dtm.Tables.TbBuff.DataList[0].Id;

        var node = new GameObject("Gain_buff");
        _cleanup.Add(node);
        var border = new GameObject("Border");
        border.transform.SetParent(node.transform);
        var btnGo = new GameObject("btn_1", typeof(RectTransform));
        btnGo.transform.SetParent(border.transform);
        Button btn = btnGo.AddComponent<Button>();

        int settled = 0;
        typeof(SceneTip).GetMethod("ShowOnGainBuffNode", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { node, buffId, (Action)(() => settled++) });

        Assert.IsNotNull(btn.GetComponent<UIAudioButton>(), "确认按钮要接点击音");
        Assert.AreEqual(1, node.GetComponentsInChildren<UIAudioButton>(true).Length);

        ClickButton(btnGo);
        Assert.AreEqual(1, _calls.Count, "确认按钮点击：只响一次点击音");
        Assert.AreEqual(ButtonClickId, _calls[0].id);
        Assert.AreEqual(1, settled, "手动确认结算一次");

        // 之后超时收起（Close）不能再结算一次
        var ah = node.GetComponent<GainBuffTipAutoHide>();
        Assert.IsNotNull(ah);
        typeof(GainBuffTipAutoHide).GetMethod("Close", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(ah, null);

        Assert.AreEqual(1, settled, "手动确认 + 超时收起不能重复结算");
        Assert.IsFalse(node.activeSelf, "确认后节点收起");
    }

    [Test]
    public void GainBuffNode_KeyConfirm_UsesButtonOnce_ThenInactive()
    {
        int buffId = _dtm.Tables.TbBuff.DataList[0].Id;
        var node = new GameObject("Gain_buff");
        _cleanup.Add(node);
        var border = new GameObject("Border");
        border.transform.SetParent(node.transform);
        var btnGo = new GameObject("btn_1", typeof(RectTransform));
        btnGo.transform.SetParent(border.transform);
        btnGo.AddComponent<Button>();
        int settled = 0;

        typeof(SceneTip).GetMethod("ShowOnGainBuffNode", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { node, buffId, (Action)(() => settled++) });

        Assert.IsTrue(GainBuffTipAutoHide.HasActiveTip, "提示显示中");
        Assert.IsTrue(GainBuffTipAutoHide.TryConfirmActiveTip(), "交互键应被 Buff 提示消费");

        Assert.AreEqual(1, settled, "键盘确认结算一次");
        Assert.AreEqual(1, _calls.Count, "走按钮 onClick，点击音一次");
        Assert.AreEqual(ButtonClickId, _calls[0].id);
        Assert.IsFalse(GainBuffTipAutoHide.HasActiveTip, "确认后不再处于激活");
        Assert.IsFalse(GainBuffTipAutoHide.TryConfirmActiveTip(), "已确认后不再消费交互键");
    }

    [Test]
    public void SceneInteraction_Frozen_WhileBuffTipActive()
    {
        int buffId = _dtm.Tables.TbBuff.DataList[0].Id;
        var node = new GameObject("Gain_buff");
        _cleanup.Add(node);
        var border = new GameObject("Border");
        border.transform.SetParent(node.transform);
        var btnGo = new GameObject("btn_1", typeof(RectTransform));
        btnGo.transform.SetParent(border.transform);
        btnGo.AddComponent<Button>();

        typeof(SceneTip).GetMethod("ShowOnGainBuffNode", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { node, buffId, null });

        Assert.IsTrue(GainBuffTipAutoHide.HasActiveTip);
        BagManager.Instance.AddItem(1, 1);
        Interactable it = NewInteractable(new ButtonOption
        {
            type = InteractionType.Consume, dataId = 1, param1 = "1"
        });

        it.OnPlayerExecute(0);

        Assert.AreEqual(0, _calls.Count, "Buff 提示未确认前，场景交互应被冻结");
        Assert.AreEqual(1, BagManager.Instance.GetItemCount(1), "物品不应被消耗");
    }

    [Test]
    public void GainBuffTip_SettlesOnce_EvenIfConfirmAndCloseBothFire()
    {
        var go = new GameObject("Gain_buff");
        _cleanup.Add(go);
        var ah = go.AddComponent<GainBuffTipAutoHide>();
        int settled = 0;
        ah.Arm(() => settled++);

        ah.Confirm();
        ah.Confirm();
        typeof(GainBuffTipAutoHide).GetMethod("Close", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(ah, null);

        Assert.AreEqual(1, settled);
    }

    private static void ClickButton(GameObject go)
    {
        var ped = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerClickHandler);
    }

    private Interactable NewInteractable(ButtonOption button, bool autoTrigger = false)
    {
        var root = new GameObject("InteractableAudioRoot");
        _cleanup.Add(root);
        var go = new GameObject("InteractableAudioTest");
        go.transform.SetParent(root.transform);
        _cleanup.Add(go);
        Interactable it = go.AddComponent<Interactable>();

        var phase = new InteractionPhase
        {
            state = 0,
            hideAfterExecute = true,
            autoTriggerFirstButton = autoTrigger,
            buttons = new List<ButtonOption> { button }
        };

        typeof(Interactable).GetField("_playerInside", Priv).SetValue(it, true);
        typeof(Interactable).GetField("_currentPhase", Priv).SetValue(it, phase);
        typeof(Interactable).GetField("_confirmSuppressFrame", Priv).SetValue(it, -1);
        return it;
    }

    private static void ResetSingleton(System.Type type)
    {
        FieldInfo f = type.GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static);
        if (f != null) f.SetValue(null, null);
    }
}
