using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 跨面板/跨场景的黑屏衔接：主菜单黑屏结束后菜单面板会被关闭，LoadingPanel 是异步加载出来的，
/// 中间可能空一两帧露出场景底色。这里临时挂一张最顶层的全黑画布，等条件满足（如 LoadingPanel 已打开）后再淡出销毁。
/// </summary>
public class ScreenBlackout : MonoBehaviour
{
    private Func<bool> _until;
    private float _fadeOut;
    private float _timeout;
    private float _elapsed;
    private float _fadeElapsed = -1f;
    private Image _image;

    public static ScreenBlackout Hold(Func<bool> until, float fadeOutSeconds = 0.35f, float timeoutSeconds = 4f)
    {
        var go = new GameObject("[ScreenBlackout]");
        DontDestroyOnLoad(go);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        var imgGo = new GameObject("Black", typeof(RectTransform));
        imgGo.transform.SetParent(go.transform, false);
        var rt = (RectTransform)imgGo.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var image = imgGo.AddComponent<Image>();
        image.color = Color.black;
        image.raycastTarget = true;

        var b = go.AddComponent<ScreenBlackout>();
        b._image = image;
        b._until = until;
        b._fadeOut = Mathf.Max(0.01f, fadeOutSeconds);
        b._timeout = timeoutSeconds;
        return b;
    }

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (_fadeElapsed < 0f)
        {
            _elapsed += dt;
            bool done = false;
            try { done = _until == null || _until(); }
            catch (Exception e) { Debug.LogException(e); done = true; }
            if (done || _elapsed >= _timeout) _fadeElapsed = 0f;
            return;
        }

        _fadeElapsed += dt;
        float a = 1f - Mathf.Clamp01(_fadeElapsed / _fadeOut);
        _image.color = new Color(0f, 0f, 0f, a);
        _image.raycastTarget = a > 0.5f;
        if (a <= 0f) Destroy(gameObject);
    }
}
