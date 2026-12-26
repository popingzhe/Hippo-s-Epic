using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class InteractHintButton : MonoBehaviour
{
    [SerializeField] private TMP_Text buttonText;
    [SerializeField] private Color normalColor = new Color(0.1f, 0.1f, 0.1f, 1f);
    [SerializeField] private Color disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);

    public void Setup(string text, int index, bool interactable = true)
    {
        if (buttonText != null)
            buttonText.text = text;

        var btn = GetComponent<Button>();
        if (btn != null)
        {
            btn.interactable = interactable;
            UIAudioTrigger.ClearListeners(btn);
            if (interactable)
            {
                btn.onClick.AddListener(() =>
                {
                    var hint = GetComponentInParent<InteractHint>();
                    if (hint != null)
                        hint.OnButtonClicked(index);
                });
            }

            // 交互按钮：关闭通用点击音，由「交互成功」出口统一播 Interact
            UIAudioButton ab = UIAudioTrigger.Ensure(btn);
            if (ab != null) ab.disableDefault = true;
        }

        if (buttonText != null)
            buttonText.color = interactable ? normalColor : disabledColor;
    }

    // 文字换长换短后按钮自身的尺寸要重算：按钮宽度由 TMP 的
    // ContentSizeFitter(PreferredSize) 决定，父级布局组重建时子级不会自动跟着变。
    public void RefreshLayout()
    {
        if (buttonText == null) return;

        var fitter = buttonText.GetComponent<ContentSizeFitter>();
        if (fitter != null)
        {
            fitter.SetLayoutHorizontal();
            fitter.SetLayoutVertical();
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(buttonText.rectTransform);
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)transform);
    }
}
