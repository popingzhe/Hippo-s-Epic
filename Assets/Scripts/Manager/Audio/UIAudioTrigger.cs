using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 通用 UI 点击音效入口：幂等地为 Button 挂 UIAudioButton 并把监听器接进 Button.onClick。
/// 面板打开时 Attach(root)；运行时动态创建的按钮在创建点立即 Attach/Ensure（不做全场景周期扫描）。
///
/// 业务代码要重绑 onClick 时，请用 <see cref="ClearListeners"/> 代替 button.onClick.RemoveAllListeners()：
/// 它会先清空、再把点击音监听器补在列表最前面（早于业务监听器执行，业务回调销毁按钮也不会丢音）。
/// </summary>
public static class UIAudioTrigger
{
    /// <summary>给 root 下的所有 Button（含未激活子物体）挂上 UIAudioButton；重复调用不重复挂。</summary>
    public static void Attach(GameObject root)
    {
        if (root == null) return;
        Button[] buttons = root.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++) Ensure(buttons[i]);
    }

    public static UIAudioButton Ensure(Button button)
    {
        if (button == null) return null;

        UIAudioButton b = button.GetComponent<UIAudioButton>();
        if (b == null) b = button.gameObject.AddComponent<UIAudioButton>();
        b.EnsureListening();
        return b;
    }

    /// <summary>
    /// 幂等给 Toggle 挂 UIToggleAudio（用户左键/键盘确认时按结果播 UISelect/UIBack）。
    /// 必须挂到已存在的 Toggle 上：AddComponent 追加在 Toggle 之后，保证读到处理后的 isOn。
    /// </summary>
    public static UIToggleAudio EnsureToggle(Toggle toggle)
    {
        if (toggle == null) return null;
        UIToggleAudio t = toggle.GetComponent<UIToggleAudio>();
        if (t == null) t = toggle.gameObject.AddComponent<UIToggleAudio>();
        return t;
    }

    /// <summary>
    /// 业务重绑监听器的统一入口（代替 button.onClick.RemoveAllListeners()）：
    /// 清空旧监听器后立刻把点击音监听器加到最前面，之后业务再 AddListener 的监听器排在它后面。
    /// 这样「Button 认可点击 → 先播点击音 → 再执行可能隐藏/销毁按钮的业务回调」。
    /// </summary>
    public static void ClearListeners(Button button)
    {
        if (button == null) return;

        button.onClick.RemoveAllListeners();
        UIAudioButton b = button.GetComponent<UIAudioButton>();
        if (b == null) b = button.gameObject.AddComponent<UIAudioButton>();
        b.Rewire();   // _listening 复位后重新挂，位置在列表最前面
    }
}
