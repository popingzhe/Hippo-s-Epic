using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 单个按钮的点击音效。由 UIAudioTrigger 挂到 Button.onClick 上，
/// 因此「是否真的播放」完全由 Button 自己决定：不可用、右键、按下后拖出取消、键盘确认时不可用——
/// 这些情况 Button 不会 Invoke onClick，我们自然也不会响。
/// 业务重绑监听器时用 UIAudioTrigger.ClearListeners(button)：清空后把本监听器放到 onClick 列表最前，
/// 业务回调里隐藏/销毁按钮也不影响这次点击音（先响，再执行可能销毁按钮的业务回调）。
/// 回调只读托管字段、不读 Unity 对象状态。
/// </summary>
public sealed class UIAudioButton : MonoBehaviour
{
    [Tooltip("单独覆盖点击音效编号；0 = 使用通用 ButtonClick")]
    public int sfxOverrideId;

    [Tooltip("关闭该按钮的默认点击音效")]
    public bool disableDefault;

    private Button _button;
    private bool _listening;

    private void Awake()
    {
        _button = GetComponent<Button>();
    }

    /// <summary>把点击音效监听器挂到 Button.onClick 上（已挂则不动）。</summary>
    public void EnsureListening()
    {
        if (_listening) return;
        if (_button == null) _button = GetComponent<Button>();
        if (_button == null) return;

        _button.onClick.AddListener(OnButtonClicked);
        _listening = true;
    }

    /// <summary>业务代码 RemoveAllListeners() 重绑监听器之后调用：把点击音效监听补回。</summary>
    public void Rewire()
    {
        _listening = false;
        EnsureListening();
    }

    private void OnButtonClicked()
    {
        if (disableDefault) return;

        if (sfxOverrideId > 0) CommonAudio.PlayId(sfxOverrideId);
        else CommonAudio.Play(CommonAudioEvent.ButtonClick);
    }
}
