using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Toggle 的用户操作音效：左键点击 / 键盘确认时，按 Toggle 处理后的选中状态播「选中」(UISelect) 或「取消」(UIBack)。
/// 只响应用户输入，不监听 onValueChanged：ToggleGroup 互斥关掉旧项、代码设 isOn（初始值 / 装备槽联动）都不会误响。
/// 由 UIAudioTrigger.EnsureToggle 幂等挂载；组件加入顺序在 Toggle 之后，读到的 isOn 已是本次输入处理后的结果。
/// </summary>
public sealed class UIToggleAudio : MonoBehaviour, IPointerClickHandler, ISubmitHandler
{
    private Toggle _toggle;

    private Toggle Target => _toggle != null ? _toggle : (_toggle = GetComponent<Toggle>());

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData == null) return;
        if (eventData.button != PointerEventData.InputButton.Left) return;   // 排除右键/中键
        if (eventData.dragging) return;                                    // 拖动中的松手不算点选
        PlayForCurrentState();
    }

    public void OnSubmit(BaseEventData eventData)
    {
        PlayForCurrentState();
    }

    private void PlayForCurrentState()
    {
        Toggle t = Target;
        if (t == null || !t.IsActive() || !t.IsInteractable()) return;    // 禁用/不可交互不播
        CommonAudio.Play(t.isOn ? CommonAudioEvent.UISelect : CommonAudioEvent.UIBack);
    }
}
