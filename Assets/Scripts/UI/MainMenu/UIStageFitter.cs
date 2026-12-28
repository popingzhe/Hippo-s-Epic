using UnityEngine;

/// <summary>
/// 把按 PSD 画布尺寸（如 2560×1440）摆放的舞台等比缩放进父节点（完整显示，不裁切）。
/// 根画布参考分辨率就是 2560×1440，16:9 下缩放恰好为 1，PSD 像素坐标与 UI 单位一一对应。
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(RectTransform))]
public class UIStageFitter : MonoBehaviour
{
    [SerializeField] private Vector2 designSize = new Vector2(2560f, 1440f);

    private RectTransform _rect;
    private Vector2 _lastParentSize;

    public Vector2 DesignSize => designSize;

    private void OnEnable()
    {
        _rect = (RectTransform)transform;
        Fit();
    }

    private void LateUpdate()
    {
        var parent = _rect != null ? _rect.parent as RectTransform : null;
        if (parent != null && parent.rect.size != _lastParentSize) Fit();
    }

    private void OnRectTransformDimensionsChange()
    {
        if (isActiveAndEnabled) Fit();
    }

    public void Fit()
    {
        if (_rect == null) _rect = (RectTransform)transform;
        var parent = _rect.parent as RectTransform;
        if (parent == null || designSize.x <= 0f || designSize.y <= 0f) return;
        Vector2 size = parent.rect.size;
        _lastParentSize = size;
        if (size.x <= 0f || size.y <= 0f) return;
        float s = Mathf.Min(size.x / designSize.x, size.y / designSize.y);
        _rect.anchorMin = _rect.anchorMax = new Vector2(0.5f, 0.5f);
        _rect.pivot = new Vector2(0.5f, 0.5f);
        _rect.sizeDelta = designSize;
        _rect.anchoredPosition = Vector2.zero;
        _rect.localScale = new Vector3(s, s, 1f);
    }

#if UNITY_EDITOR
    public void EditorSetup(Vector2 size)
    {
        designSize = size;
    }
#endif
}
