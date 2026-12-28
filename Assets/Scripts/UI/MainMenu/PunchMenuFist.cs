using UnityEngine;

/// <summary>右侧的拳头（PSD「拳击」组）。位置由 PunchMenuController 驱动，这里只保存静止位与实体范围。</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class PunchMenuFist : MonoBehaviour
{
    [Tooltip("实体范围（相对自身 pivot）。xMin 即拳峰（最左端）")]
    [SerializeField] private Rect body;

    public Rect Body => body;
    public RectTransform Rect { get; private set; }
    public Vector2 RestPosition { get; private set; }

    /// <summary>拳峰相对 pivot 的 x 偏移。</summary>
    public float KnuckleOffsetX => body.xMin;
    /// <summary>拳头竖直中心相对 pivot 的 y 偏移（取拳头部分，不含整条手臂）。</summary>
    public float FistCenterOffsetY => body.center.y;

    private bool _captured;

    private void Awake()
    {
        Capture();
    }

    public void Capture()
    {
        if (_captured) return;
        _captured = true;
        Rect = (RectTransform)transform;
        RestPosition = Rect.anchoredPosition;
    }

#if UNITY_EDITOR
    public void EditorSetup(Rect newBody)
    {
        body = newBody;
    }
#endif
}
