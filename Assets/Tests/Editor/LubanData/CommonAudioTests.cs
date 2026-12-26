using System.Collections.Generic;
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
    private CommonAudioConfig _cfg;

    [SetUp]
    public void SetUp()
    {
        _calls.Clear();
        _cleanup.Clear();
        CommonAudio.PlaySink = (id, v) => _calls.Add((id, v));

        // 默认路径靠 AudioManager 上的 CommonAudioConfig 解析：测试配置 buttonClick = 20001
        _cfg = ScriptableObject.CreateInstance<CommonAudioConfig>();
        _cfg.buttonClick = UiClickId;
        _audio = new GameObject("AudioManager_CommonAudioTest").AddComponent<AudioManager>();
        SerializedObject so = new SerializedObject(_audio);
        so.FindProperty("commonAudioConfig").objectReferenceValue = _cfg;
        so.ApplyModifiedPropertiesWithoutUndo();
        ManagerRegistry.Register(_audio);
    }

    [TearDown]
    public void TearDown()
    {
        CommonAudio.PlaySink = null;
        ManagerRegistry.Unregister<AudioManager>();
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
    // helpers
    // ------------------------------------------------------------------

    private GameObject NewButton()
    {
        GameObject go = new GameObject("btn", typeof(RectTransform));
        _cleanup.Add(go);
        UIAudioTrigger.Ensure(go.AddComponent<Button>());
        return go;
    }

    private static void LeftClick(GameObject go)
    {
        var ped = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(go, ped, ExecuteEvents.pointerClickHandler);
    }
}
