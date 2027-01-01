using UnityEngine;
using UnityEngine.UI;

public class LoadingPanel : UIWindow
{
    public override UILayer Layer => UILayer.Top;

    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private Image spinner;

    private const float FadeInSeconds = 0.30f;
    private const float FadeOutSeconds = 0.35f;
    private const float SpinnerFadeSeconds = 0.35f;
    private const float SpinnerTurnSeconds = 1f;

    private enum FadeState { Hidden, FadingIn, Shown, FadingOut }

    private FadeState _state = FadeState.Hidden;
    private float _alpha;
    private float _fadeFrom;
    private float _fadeTime;
    private float _fadeDuration;
    private float _spinnerAlpha = 1f;
    private float _spinnerFadeFrom;
    private float _spinnerFadeTime = -1f;
    private float _spinnerFadeDuration;
    private float _angle;

    public bool IsFullyOpaque => _alpha >= 0.9999f;
    public bool IsFullyTransparent => _alpha <= 0.0001f;
    public bool IsSpinnerGone => _spinnerAlpha <= 0.0001f;

    public override void OnOpen(object args)
    {
        ResolveRefs();
        _alpha = 0f;
        _fadeFrom = 0f;
        _fadeTime = 0f;
        _fadeDuration = FadeInSeconds;
        _state = FadeState.FadingIn;
        _spinnerAlpha = 1f;
        _spinnerFadeTime = -1f;
        _angle = 0f;
        Apply();
    }

    /// <summary>整组（黑色底 + 转圈）一起渐出。</summary>
    public void BeginFadeOut()
    {
        if (_state == FadeState.Hidden) return;
        _fadeFrom = _alpha;
        _fadeTime = 0f;
        _fadeDuration = FadeOutSeconds;
        _state = FadeState.FadingOut;
    }

    /// <summary>只让转圈渐隐，黑色底保持不透明（主菜单交接时用）。</summary>
    public void BeginSpinnerFadeOut()
    {
        _spinnerFadeFrom = _spinnerAlpha;
        _spinnerFadeTime = 0f;
        _spinnerFadeDuration = SpinnerFadeSeconds;
    }

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (dt > 0f)
        {
            _angle = Mathf.Repeat(_angle + 360f * dt / SpinnerTurnSeconds, 360f);
            if (_spinnerFadeTime >= 0f)
            {
                _spinnerFadeTime += dt;
                float t = _spinnerFadeDuration > 0f
                    ? Mathf.Clamp01(_spinnerFadeTime / _spinnerFadeDuration)
                    : 1f;
                _spinnerAlpha = Mathf.Lerp(_spinnerFadeFrom, 0f, Mathf.SmoothStep(0f, 1f, t));
                if (t >= 1f)
                {
                    _spinnerAlpha = 0f;
                    _spinnerFadeTime = -1f;
                }
            }
        }

        if (_state == FadeState.FadingIn || _state == FadeState.FadingOut)
        {
            _fadeTime += dt;
            float t = _fadeDuration > 0f ? Mathf.Clamp01(_fadeTime / _fadeDuration) : 1f;
            float target = _state == FadeState.FadingIn ? 1f : 0f;
            _alpha = Mathf.Lerp(_fadeFrom, target, Mathf.SmoothStep(0f, 1f, t));
            if (t >= 1f)
            {
                _alpha = target;
                _state = _state == FadeState.FadingIn ? FadeState.Shown : FadeState.Hidden;
            }
        }

        Apply();
    }

    private void ResolveRefs()
    {
        if (canvasGroup == null) canvasGroup = GetComponent<CanvasGroup>();
        if (spinner == null)
        {
            Transform child = transform.Find("Spinner");
            if (child != null) spinner = child.GetComponent<Image>();
        }
    }

    private void Apply()
    {
        if (canvasGroup != null) canvasGroup.alpha = _alpha;
        if (spinner != null)
        {
            spinner.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -_angle);
            Color color = spinner.color;
            color.a = _spinnerAlpha;
            spinner.color = color;
        }
    }
}
