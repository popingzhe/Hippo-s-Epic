using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// P7 音量设置面板：音乐音量 / 音效音量 独立滑条。
/// 写入 AudioManager.SetBGMVolume / SetSFXVolume（内部 Mathf.Clamp01 + PlayerPrefs 持久化 → 重启保留）。
/// 预制体：Assets/Prefabs/UI/Global/AudioSettingsPanel.prefab；控件引用在 Inspector 上配置，不改现有 UI 布局。
/// </summary>
public class AudioSettingsPanel : UIWindow
{
    [SerializeField] private Slider bgmSlider;
    [SerializeField] private Slider sfxSlider;
    [SerializeField] private Button closeButton;

    public override UILayer Layer => UILayer.Popup;

    public override void OnCreate(object args)
    {
        if (bgmSlider != null)
        {
            bgmSlider.minValue = 0f;
            bgmSlider.maxValue = 1f;
            bgmSlider.wholeNumbers = false;
            bgmSlider.onValueChanged.AddListener(OnBgmChanged);
        }
        if (sfxSlider != null)
        {
            sfxSlider.minValue = 0f;
            sfxSlider.maxValue = 1f;
            sfxSlider.wholeNumbers = false;
            sfxSlider.onValueChanged.AddListener(OnSfxChanged);
        }
        if (closeButton != null)
            closeButton.onClick.AddListener(CloseSelf);
    }

    public override void OnOpen(object args)
    {
        if (!ManagerRegistry.TryGet<AudioManager>(out var audio) || audio == null) return;

        // 打开时回显当前音量（不触发回调，避免无谓的 SetFloat/PlayerPrefs 写）
        if (bgmSlider != null) bgmSlider.SetValueWithoutNotify(audio.GetBGMVolume());
        if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(audio.GetSFXVolume());
    }

    public override void OnClose()
    {
        // 关闭时落盘：SetBGMVolume/SetSFXVolume 只 SetFloat 到内存，PlayerPrefs.Save 后才写盘 → 重启保留
        if (ManagerRegistry.TryGet<AudioManager>(out var audio) && audio != null)
            audio.SaveVolumeSettings();
    }

    private void OnBgmChanged(float v)
    {
        if (ManagerRegistry.TryGet<AudioManager>(out var audio) && audio != null)
            audio.SetBGMVolume(v);
    }

    private void OnSfxChanged(float v)
    {
        if (ManagerRegistry.TryGet<AudioManager>(out var audio) && audio != null)
            audio.SetSFXVolume(v);
    }

    /// <summary>关闭按钮 / 面板关闭。</summary>
    public void CloseSelf()
    {
        if (ManagerRegistry.TryGet<UIManager>(out var ui) && ui != null)
            ui.Close<AudioSettingsPanel>();
    }
}
