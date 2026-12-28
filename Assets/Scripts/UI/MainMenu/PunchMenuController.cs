using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// 主菜单「拳击菜单」表现：
/// 1. 右侧拳头跟随鼠标上下移动（键盘 ↑↓/WS 选择时跟随选中项）；
/// 2. 点击模块 → 拳头瞄准、蓄力、向左直击 → 顿帧+震屏+模块专属击中音效 → 模块带惯性和旋转被击飞；
/// 3. 被打掉模块上方的模块（含顶上的球）随重力依次下落、回弹、晃动，并播放着地音效；
/// 4. 从点击那一刻开始缓慢黑屏，黑透后执行对应功能（开始/继续/加载/设置/退出）。
/// 设置等不离开菜单的功能执行后，菜单在黑屏下复位再亮起。
/// </summary>
[DisallowMultipleComponent]
public class PunchMenuController : MonoBehaviour
{
    private enum State { Idle, Punching, Leaving, Executing }

    [Header("引用（由 MainMenuPsdBuilder 自动接线）")]
    [SerializeField] private RectTransform stage;
    [SerializeField] private RectTransform shakeRoot;
    [SerializeField] private Image fadeImage;
    [SerializeField] private PunchMenuFist fist;
    [Tooltip("参与堆叠的所有模块（可点击的菜单项 + 会跟着掉落的装饰，如球）")]
    [SerializeField] private List<PunchMenuModule> modules = new List<PunchMenuModule>();

    [Header("通用音效编号（AudioCatalog，0 = 不播）")]
    [SerializeField] private int whooshSfxId;
    [SerializeField] private int denySfxId;
    [SerializeField] private int hoverSfxId;
    [SerializeField, Range(0f, 1f)] private float hoverSfxVolume = 0.6f;

    [Header("黑屏")]
    [Tooltip("点击菜单后开始缓慢黑屏，黑透后进入对应功能")]
    [SerializeField] private float fadeOutDuration = 2.2f;
    [SerializeField] private AnimationCurve fadeOutCurve = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 0.4f), new Keyframe(0.35f, 0.18f, 0.8f, 0.8f), new Keyframe(1f, 1f, 1.8f, 0f));
    [Tooltip("打开菜单/从设置返回时由黑亮起")]
    [SerializeField] private float fadeInDuration = 0.6f;

    [Header("拳头跟随")]
    [SerializeField] private float followSharpness = 12f;
    [SerializeField] private float followMargin = 60f;
    [SerializeField] private float idleBobAmplitude = 6f;
    [SerializeField] private float idleBobSpeed = 2.4f;

    [Header("出拳")]
    [SerializeField] private float aimDuration = 0.1f;
    [SerializeField] private float windupDistance = 80f;
    [SerializeField] private float windupDuration = 0.1f;
    [SerializeField] private float strikeDuration = 0.07f;
    [Tooltip("拳峰打进模块右边缘的深度")]
    [SerializeField] private float penetration = 50f;
    [SerializeField] private float followThrough = 40f;
    [Tooltip("命中顿帧（秒）")]
    [SerializeField] private float hitStop = 0.06f;
    [SerializeField] private float retractDuration = 0.4f;

    [Header("击飞")]
    [Tooltip("勾选 = 模块被打向右边；默认顺着拳头方向向左飞出")]
    [SerializeField] private bool knockToRight = false;
    [SerializeField] private Vector2 knockVelocity = new Vector2(2800f, 1200f);
    [SerializeField] private float knockSpin = 600f;
    [SerializeField] private float gravity = 5200f;

    [Header("上方模块掉落")]
    [Tooltip("击飞后多久开始掉落")]
    [SerializeField] private float fallDelay = 0.1f;
    [Tooltip("越往上的模块越晚一点开始掉，形成依次着地")]
    [SerializeField] private float fallStagger = 0.04f;
    [SerializeField, Range(0f, 0.8f)] private float bounce = 0.12f;
    [Tooltip("落下后底边压进下方模块顶面的深度（像素），保证贴合不露缝")]
    [SerializeField] private float contactOverlap = 10f;
    [Tooltip("贴合下方顶面时允许的最大转角（度）")]
    [SerializeField] private float maxSettleTilt = 12f;

    [Header("击打「结束」：上方全部坍塌")]
    [Tooltip("击打这个功能的模块时，上方所有模块不再落稳，而是整体坍塌翻滚掉落出画面")]
    [SerializeField] private MainMenuAction collapseAction = MainMenuAction.Quit;
    [Tooltip("坍塌时的黑屏时长（比普通的长，让坍塌看得清）")]
    [SerializeField] private float collapseFadeDuration = 3.0f;
    [Tooltip("从下往上依次开始坍塌的间隔")]
    [SerializeField] private float collapseStagger = 0.06f;
    [SerializeField] private Vector2 collapseSideSpeed = new Vector2(240f, 580f);
    [SerializeField] private Vector2 collapseSpin = new Vector2(110f, 290f);

    [Header("震屏")]
    [SerializeField] private float hitShake = 22f;
    [SerializeField] private float landShake = 9f;
    [SerializeField] private float shakeDamping = 10f;

    private MainMenuPanel _panel;
    private State _state = State.Idle;
    private bool _hasReset;

    private readonly List<PunchMenuModule> _buttons = new List<PunchMenuModule>();
    private PunchMenuModule _hovered;
    private bool _useKeyboard;
    private Vector2 _lastMouse;

    private float _fistX, _fistY, _fistRot, _fistPulse;
    private float _fistMinY, _fistMaxY;
    private float _bobTime, _bobWeight = 1f;

    private float _fade;        // 0..1 进度
    private int _fadeDir;       // +1 变黑 / -1 变亮 / 0 静止
    private float _shake;
    private float _hitStopTimer;
    private bool _punchDone;
    private float _leaveTime;
    private float _activeFadeDuration;
    private MainMenuAction _pendingAction;
    private Canvas _canvas;

    public bool IsBusy => _state != State.Idle;

    private void Awake()
    {
        if (fist != null) fist.Capture();
        foreach (var m in modules)
        {
            if (m == null) continue;
            m.Bind(this);
            m.Landed += OnModuleLanded;
        }
    }

    private void OnDestroy()
    {
        foreach (var m in modules)
            if (m != null) m.Landed -= OnModuleLanded;
    }

    private void Start()
    {
        if (!_hasReset) ResetMenu(true);
    }

    public void Bind(MainMenuPanel panel)
    {
        _panel = panel;
    }

    /// <summary>复位到 PSD 初始摆放（打开菜单、从设置返回时调用）。</summary>
    public void ResetMenu(bool fadeIn)
    {
        _hasReset = true;
        StopAllCoroutines();
        _state = State.Idle;
        _hovered = null;
        _useKeyboard = false;
        _hitStopTimer = 0f;
        _shake = 0f;
        _punchDone = false;
        _leaveTime = 0f;
        _activeFadeDuration = 0f;
        _pendingAction = MainMenuAction.None;

        var ordered = new List<PunchMenuModule>(modules);
        ordered.RemoveAll(m => m == null);
        ordered.Sort((a, b) => a.InitialSiblingIndex.CompareTo(b.InitialSiblingIndex));
        foreach (var m in ordered)
        {
            m.ResetState(IsAvailable(m));
            if (m.transform.parent != null && m.InitialSiblingIndex < m.transform.parent.childCount)
                m.transform.SetSiblingIndex(m.InitialSiblingIndex);
        }

        _buttons.Clear();
        foreach (var m in ordered)
            if (m.IsButton) _buttons.Add(m);
        _buttons.Sort((a, b) => b.RestBodyCenter.y.CompareTo(a.RestBodyCenter.y));   // 上 → 下

        if (fist != null)
        {
            _fistX = fist.RestPosition.x;
            _fistY = fist.RestPosition.y;
            _fistRot = 0f;
            _fistPulse = 0f;
            _bobWeight = 1f;
            _fistMinY = float.MaxValue;
            _fistMaxY = float.MinValue;
            foreach (var b in _buttons)
            {
                float y = b.RestBodyCenter.y - fist.FistCenterOffsetY;
                _fistMinY = Mathf.Min(_fistMinY, y - followMargin);
                _fistMaxY = Mathf.Max(_fistMaxY, y + followMargin);
            }
            if (_buttons.Count == 0) { _fistMinY = _fistMaxY = _fistY; }
            ApplyFist(0f);
        }

        _fade = fadeIn ? 1f : 0f;
        _fadeDir = fadeIn ? -1 : 0;
        if (fadeImage != null) fadeImage.raycastTarget = false;
        ApplyFade();
        if (shakeRoot != null) shakeRoot.anchoredPosition = Vector2.zero;
        _lastMouse = ReadMousePosition();
    }

    private bool IsAvailable(PunchMenuModule m)
    {
        if (m == null) return false;
        if (!m.IsButton) return true;
        return _panel == null ? m.Action != MainMenuAction.None : _panel.IsActionAvailable(m.Action);
    }

    // ------------------------------------------------------------------
    // 每帧
    // ------------------------------------------------------------------

    private void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        float simDt = dt;
        if (_hitStopTimer > 0f)
        {
            _hitStopTimer -= dt;
            simDt = 0f;
        }

        if (_state == State.Idle) HandleInput();
        UpdateFist(dt);

        for (int i = 0; i < modules.Count; i++)
            if (modules[i] != null) modules[i].Tick(simDt);

        UpdateFade(dt);
    }

    private void LateUpdate()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        _shake *= Mathf.Exp(-shakeDamping * dt);
        if (_shake < 0.3f) _shake = 0f;
        if (shakeRoot != null)
            shakeRoot.anchoredPosition = _shake > 0f ? Random.insideUnitCircle * _shake : Vector2.zero;
    }

    private void HandleInput()
    {
        if (_panel != null && _panel.IsInputBlocked()) return;

        Vector2 mouse = ReadMousePosition();
        if ((mouse - _lastMouse).sqrMagnitude > 4f)
        {
            _useKeyboard = false;
            _lastMouse = mouse;
        }

        int dir = 0;
        if (KeyUpPressed()) dir = -1;
        else if (KeyDownPressed()) dir = 1;
        if (dir != 0)
        {
            _useKeyboard = true;
            MoveSelection(dir);
        }

        if (_hovered != null && SubmitPressed())
            OnModuleClicked(_hovered);
    }

    private void MoveSelection(int dir)
    {
        if (_buttons.Count == 0) return;
        int start = _hovered != null ? _buttons.IndexOf(_hovered) : (dir > 0 ? -1 : _buttons.Count);
        for (int step = 1; step <= _buttons.Count; step++)
        {
            int i = start + dir * step;
            if (i < 0 || i >= _buttons.Count) break;
            var m = _buttons[i];
            if (m.Available && !m.IsKnockedOut && m.gameObject.activeSelf)
            {
                SetHovered(m, true);
                return;
            }
        }
    }

    private void SetHovered(PunchMenuModule m, bool withSound)
    {
        if (_hovered == m) return;
        if (_hovered != null) _hovered.SetHover(false);
        _hovered = m;
        if (m != null)
        {
            m.SetHover(true);
            if (withSound && m.Available) PlaySfx(hoverSfxId, hoverSfxVolume, Random.Range(0.96f, 1.04f));
        }
    }

    private void UpdateFist(float dt)
    {
        if (fist == null) return;

        if (_state == State.Idle)
        {
            float targetY;
            if (_useKeyboard && _hovered != null)
            {
                targetY = _hovered.RestBodyCenter.y - fist.FistCenterOffsetY;
            }
            else
            {
                Vector2 local;
                targetY = TryMouseLocal(out local) ? local.y - fist.FistCenterOffsetY : _fistY;
            }
            targetY = Mathf.Clamp(targetY, _fistMinY, _fistMaxY);
            float k = 1f - Mathf.Exp(-followSharpness * dt);
            _fistY = Mathf.Lerp(_fistY, targetY, k);
            _fistX = Mathf.Lerp(_fistX, fist.RestPosition.x, k);
            _fistRot = Mathf.Lerp(_fistRot, 0f, k);
            _bobWeight = Mathf.MoveTowards(_bobWeight, 1f, dt * 2f);
        }
        else
        {
            _bobWeight = Mathf.MoveTowards(_bobWeight, 0f, dt * 12f);
        }

        _bobTime += dt;
        if (_fistPulse > 0f) _fistPulse = Mathf.Max(0f, _fistPulse - dt * 5f);
        ApplyFist(Mathf.Sin(_bobTime * idleBobSpeed) * idleBobAmplitude * _bobWeight);
    }

    private void ApplyFist(float bob)
    {
        fist.Rect.anchoredPosition = new Vector2(_fistX, _fistY + bob);
        fist.Rect.localEulerAngles = new Vector3(0f, 0f, _fistRot);
        float s = 1f + 0.06f * _fistPulse;
        fist.Rect.localScale = new Vector3(s, s, 1f);
    }

    private void UpdateFade(float dt)
    {
        if (_fadeDir > 0)
        {
            _fade = Mathf.Min(1f, _fade + dt / Mathf.Max(0.01f, _activeFadeDuration > 0f ? _activeFadeDuration : fadeOutDuration));
        }
        else if (_fadeDir < 0)
        {
            _fade = Mathf.Max(0f, _fade - dt / Mathf.Max(0.01f, fadeInDuration));
            if (_fade <= 0f) _fadeDir = 0;
        }
        ApplyFade();

        if (_state == State.Leaving)
        {
            _leaveTime += dt;
            bool settled = !AnyModuleMoving() || _leaveTime > 4f;
            if (_punchDone && _fade >= 1f && settled) Execute();
        }
    }

    private void ApplyFade()
    {
        if (fadeImage == null) return;
        float a = _fadeDir > 0 ? Mathf.Clamp01(fadeOutCurve.Evaluate(_fade)) : _fade;
        if (_fade >= 1f) a = 1f;
        fadeImage.color = new Color(0f, 0f, 0f, a);
        fadeImage.enabled = a > 0.001f || fadeImage.raycastTarget;
    }

    private bool AnyModuleMoving()
    {
        for (int i = 0; i < modules.Count; i++)
        {
            var m = modules[i];
            if (m != null && m.gameObject.activeSelf && (m.IsFalling || m.IsAirborne)) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // 模块事件
    // ------------------------------------------------------------------

    public void OnModuleHover(PunchMenuModule m, bool entered)
    {
        if (_state != State.Idle) return;
        if (entered)
        {
            _useKeyboard = false;
            SetHovered(m, true);
        }
        else if (_hovered == m)
        {
            SetHovered(null, false);
        }
    }

    public void OnModuleClicked(PunchMenuModule m)
    {
        if (_state != State.Idle || m == null || !m.IsButton || m.IsKnockedOut || !m.gameObject.activeSelf) return;
        if (!IsAvailable(m))
        {
            m.Deny();
            PlaySfx(denySfxId, 1f, 1f);
            return;
        }

        _state = State.Punching;
        _pendingAction = m.Action;
        _leaveTime = 0f;
        _activeFadeDuration = m.Action == collapseAction ? collapseFadeDuration : fadeOutDuration;
        SetHovered(null, false);

        // 从选择的这一刻开始缓慢黑屏，同时挡住后续点击
        _fadeDir = 1;
        if (fadeImage != null)
        {
            fadeImage.raycastTarget = true;
            fadeImage.enabled = true;
        }

        StartCoroutine(PunchRoutine(m));
    }

    private IEnumerator PunchRoutine(PunchMenuModule target)
    {
        _punchDone = false;
        if (fist == null)
        {
            Knock(target);
            _punchDone = true;
            _state = State.Leaving;
            yield break;
        }

        float restX = fist.RestPosition.x;
        float startX = _fistX;
        float startY = fist.Rect.anchoredPosition.y;
        _fistY = startY;
        float aimY = target.RestBodyCenter.y - fist.FistCenterOffsetY;

        // 1) 瞄准 + 蓄力（往右收拳）
        float total = aimDuration + windupDuration;
        for (float t = 0f; t < total; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
        {
            float aim = aimDuration > 0f ? Mathf.Clamp01(t / aimDuration) : 1f;
            float wind = Mathf.Clamp01(t / total);
            _fistY = Mathf.Lerp(startY, aimY, EaseOutCubic(aim));
            _fistX = Mathf.Lerp(startX, restX + windupDistance, EaseOutCubic(wind));
            _fistRot = Mathf.Lerp(0f, -3f, wind);
            yield return null;
        }
        _fistY = aimY;

        // 2) 直拳
        PlaySfx(whooshSfxId, 1f, Random.Range(0.95f, 1.06f));
        float contactX = target.RestBodyRight - penetration - fist.KnuckleOffsetX;
        float sx = _fistX;
        for (float t = 0f; t < strikeDuration; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
        {
            float p = Mathf.Clamp01(t / strikeDuration);
            _fistX = Mathf.LerpUnclamped(sx, contactX, p * p);
            _fistRot = Mathf.Lerp(-3f, 1.5f, p);
            yield return null;
        }
        _fistX = contactX;

        // 3) 命中：音效 + 顿帧 + 震屏
        target.Impact();
        PlaySfx(target.HitSfxId, 1f, Random.Range(0.97f, 1.03f));
        _shake += hitShake;
        _fistPulse = 1f;
        _hitStopTimer = hitStop;
        float stop = 0f;
        while (stop < hitStop)
        {
            stop += Time.unscaledDeltaTime;
            yield return null;
        }

        // 4) 击飞 + 上方模块下落
        Knock(target);

        // 5) 拳头送出一点再收回
        float fx = _fistX;
        for (float t = 0f; t < 0.06f; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
        {
            _fistX = Mathf.Lerp(fx, fx - followThrough, EaseOutCubic(Mathf.Clamp01(t / 0.06f)));
            yield return null;
        }
        fx = _fistX;
        float fr = _fistRot;
        for (float t = 0f; t < retractDuration; t += Mathf.Min(Time.unscaledDeltaTime, 0.05f))
        {
            float p = Mathf.Clamp01(t / retractDuration);
            _fistX = Mathf.LerpUnclamped(fx, restX, EaseOutBack(p));
            _fistRot = Mathf.Lerp(fr, 0f, p);
            yield return null;
        }
        _fistX = restX;
        _fistRot = 0f;

        _punchDone = true;
        _state = State.Leaving;
    }

    private void Knock(PunchMenuModule target)
    {
        // 飞出时画在其它模块前面（但仍在拳头下面）
        if (fist != null && target.transform.parent == fist.transform.parent)
        {
            int fistIndex = fist.transform.GetSiblingIndex();
            int idx = target.transform.GetSiblingIndex();
            target.transform.SetSiblingIndex(idx < fistIndex ? fistIndex - 1 : fistIndex);
        }

        float dir = knockToRight ? 1f : -1f;
        var v = new Vector2(dir * knockVelocity.x * Random.Range(0.9f, 1.1f), knockVelocity.y * Random.Range(0.85f, 1.15f));
        float spin = -dir * knockSpin * Random.Range(0.8f, 1.2f);
        target.Knock(v, spin, gravity);
        if (target.Action == collapseAction) StartCollapse(target);
        else StartStackFall(target);
    }

    /// <summary>击打「结束」：上方所有模块（含顶上的球）从下往上依次坍塌，砸到底座后翻滚掉落出画面。</summary>
    private void StartCollapse(PunchMenuModule removed)
    {
        var above = new List<PunchMenuModule>();
        PunchMenuModule ground = null;
        foreach (var m in modules)
        {
            if (m == null || m == removed || m.IsKnockedOut || !m.gameObject.activeSelf) continue;
            if (m.IsGround) { if (ground == null || m.RestTop > ground.RestTop) ground = m; continue; }
            if (m.RestBottom > removed.RestBottom - 0.5f) above.Add(m);
        }
        above.Sort((a, b) => a.RestBottom.CompareTo(b.RestBottom));

        float groundY = ground != null ? ground.RestTop : 0f;
        float lastSide = Random.value < 0.5f ? -1f : 1f;
        for (int i = 0; i < above.Count; i++)
        {
            var m = above[i];
            // 左右交替翻倒，越往上甩得越明显；球体偏重，先砸向底座再滚出
            float side = -lastSide;
            if (Random.value < 0.25f) side = lastSide;
            lastSide = side;
            float sideScale = m.IsRound ? 0.55f : (1f + i * 0.12f);
            float vx = side * Random.Range(collapseSideSpeed.x, collapseSideSpeed.y) * sideScale;
            float vy = m.IsRound ? -100f : Random.Range(-60f, 160f);
            float spin = -side * Random.Range(collapseSpin.x, collapseSpin.y);
            m.Collapse(new Vector2(vx, vy), spin, fallDelay + i * collapseStagger, gravity, ground != null, groundY);
        }
    }

    /// <summary>
    /// 被打掉模块上方的模块依次下落，每一块都落到它下面那块（最下面一块落到被打掉模块下方的模块/底座）上：
    /// 用逐列轮廓拟合出「下方模块的顶面」和「自己的底边」两条直线，下落时转到与下方顶面平行，
    /// 落地后整条底边贴住顶面（压进 contactOverlap 像素），不留浮空缝。
    /// 圆形物体（球）不转，按最低点接触，并保持原来压在下方模块后面的深度。
    /// 从下往上依次着地（上面的比下面的晚落地）。
    /// </summary>
    private void StartStackFall(PunchMenuModule removed)
    {
        var above = new List<PunchMenuModule>();
        PunchMenuModule support = null;
        foreach (var m in modules)
        {
            if (m == null || m == removed || m.IsKnockedOut || !m.gameObject.activeSelf) continue;
            if (!m.IsGround && m.RestBottom > removed.RestBottom + 0.5f) above.Add(m);
            else if (m.RestBottom < removed.RestBottom - 0.5f && (support == null || m.RestBottom > support.RestBottom)) support = m;
        }
        if (above.Count == 0) return;
        above.Sort((a, b) => a.RestBottom.CompareTo(b.RestBottom));
        float fallbackDelta = above[0].RestBottom - removed.RestBottom;

        // 圆形物体原来压在下方模块后面的深度（在任何模块移动之前量）
        var sinks = new float[above.Count];
        for (int i = 0; i < above.Count; i++)
        {
            if (!above[i].IsRound) continue;
            var original = i == 0 ? removed : above[i - 1];
            float minGap;
            sinks[i] = TryRoundMinGap(above[i], above[i].RestPosition.y, original, out minGap)
                ? Mathf.Clamp(-minGap, contactOverlap, 260f)
                : contactOverlap;
        }

        PunchMenuModule s = support;
        float prevLand = -1f;
        for (int i = 0; i < above.Count; i++)
        {
            var u = above[i];
            float ty, tr;
            if (s == null || !SolveLanding(u, s, sinks[i], out ty, out tr))
            {
                ty = u.RestPosition.y - fallbackDelta;
                tr = u.RestRotation;
            }
            ty = Mathf.Min(ty, u.RestPosition.y);

            float dist = u.RestPosition.y - ty;
            float tFall = Mathf.Sqrt(2f * Mathf.Max(0f, dist) / Mathf.Max(1f, gravity));
            float start = fallDelay + i * fallStagger;
            if (prevLand >= 0f) start = Mathf.Max(start, prevLand + 0.035f - tFall);
            u.BeginFall(ty, tr, start, gravity, bounce);
            prevLand = start + tFall;
            s = u;   // 上一块以它落地后的姿态作为下一块的支撑
        }
    }

    // ---- 落地求解 ----

    /// <summary>模块局部坐标下的一条边：y = a·x + b，x ∈ [x0, x1]。</summary>
    private struct Edge
    {
        public bool ok;
        public float a, b, x0, x1;
        public Vector2 At(float x) { return new Vector2(x, a * x + b); }
    }

    /// <summary>用逐列轮廓拟合顶面/底边直线：两头各去 8%，再去掉偏差最大的 25%（凸出小零件、挂件），重新拟合。</summary>
    private static Edge FitEdge(PunchMenuModule m, bool top)
    {
        var e = new Edge();
        var xs = new List<float>();
        var ys = new List<float>();
        int n = m.ProfileColumns;
        for (int i = 0; i < n; i++)
        {
            float y;
            bool ok = top ? m.TryTopLocal(i, out y) : m.TryBottomLocal(i, out y);
            if (!ok) continue;
            xs.Add(m.ProfileColumnLocalX(i));
            ys.Add(y);
        }
        if (xs.Count < 6) return e;

        int trim = xs.Count * 8 / 100;
        var px = xs.GetRange(trim, xs.Count - 2 * trim);
        var py = ys.GetRange(trim, ys.Count - 2 * trim);
        float a, b;
        LeastSquares(px, py, out a, out b);

        var order = new List<int>();
        for (int i = 0; i < px.Count; i++) order.Add(i);
        order.Sort((i, j) => Mathf.Abs(py[i] - (a * px[i] + b)).CompareTo(Mathf.Abs(py[j] - (a * px[j] + b))));
        int keep = Mathf.Max(4, px.Count * 3 / 4);
        var kx = new List<float>();
        var ky = new List<float>();
        for (int k = 0; k < keep && k < order.Count; k++) { kx.Add(px[order[k]]); ky.Add(py[order[k]]); }
        LeastSquares(kx, ky, out a, out b);

        e.ok = true;
        e.a = a;
        e.b = b;
        e.x0 = px[0];
        e.x1 = px[px.Count - 1];
        return e;
    }

    private static void LeastSquares(List<float> xs, List<float> ys, out float a, out float b)
    {
        double n = xs.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = 0; i < xs.Count; i++)
        {
            sx += xs[i]; sy += ys[i]; sxx += xs[i] * xs[i]; sxy += xs[i] * ys[i];
        }
        double d = n * sxx - sx * sx;
        if (n < 1 || System.Math.Abs(d) < 1e-6)
        {
            a = 0f;
            b = n > 0 ? (float)(sy / n) : 0f;
            return;
        }
        a = (float)((n * sxy - sx * sy) / d);
        b = (float)((sy - a * sx) / n);
    }

    private static Vector2 ToStage(Vector2 local, Vector2 pos, float rotDeg)
    {
        float r = rotDeg * Mathf.Deg2Rad;
        float c = Mathf.Cos(r), s = Mathf.Sin(r);
        return pos + new Vector2(c * local.x - s * local.y, s * local.x + c * local.y);
    }

    /// <summary>支撑模块顶面（舞台坐标）的两个端点，按它当前的静止姿态。</summary>
    private static bool TrySupportLine(PunchMenuModule s, out Vector2 p1, out Vector2 p2)
    {
        p1 = p2 = Vector2.zero;
        var top = FitEdge(s, true);
        if (!top.ok) return false;
        p1 = ToStage(top.At(top.x0), s.RestPosition, s.RestRotation);
        p2 = ToStage(top.At(top.x1), s.RestPosition, s.RestRotation);
        if (p2.x < p1.x) { var t = p1; p1 = p2; p2 = t; }
        return p2.x - p1.x > 1f;
    }

    /// <summary>圆形物体底部轮廓到支撑顶面的最小竖直间隙（负 = 压进去），物体 y 取 uY。</summary>
    private static bool TryRoundMinGap(PunchMenuModule u, float uY, PunchMenuModule s, out float minGap)
    {
        minGap = float.PositiveInfinity;
        Vector2 p1, p2;
        if (!TrySupportLine(s, out p1, out p2)) return false;
        float slope = (p2.y - p1.y) / (p2.x - p1.x);
        var pos = new Vector2(u.RestPosition.x, uY);
        bool any = false;
        int n = u.ProfileColumns;
        for (int i = 0; i < n; i++)
        {
            float by;
            if (!u.TryBottomLocal(i, out by)) continue;
            Vector2 q = ToStage(new Vector2(u.ProfileColumnLocalX(i), by), pos, u.RestRotation);
            if (q.x < p1.x || q.x > p2.x) continue;
            float gap = q.y - (p1.y + slope * (q.x - p1.x));
            if (gap < minGap) minGap = gap;
            any = true;
        }
        return any;
    }

    /// <summary>求模块 u 落在支撑 s 上的静止姿态（y 与角度）。</summary>
    private bool SolveLanding(PunchMenuModule u, PunchMenuModule s, float roundSink, out float targetY, out float targetRot)
    {
        targetY = u.RestPosition.y;
        targetRot = u.RestRotation;

        if (u.IsRound)
        {
            float minGap0;
            if (!TryRoundMinGap(u, 0f, s, out minGap0)) return false;
            targetY = -roundSink - minGap0;
            return true;
        }

        Vector2 p1, p2;
        if (!TrySupportLine(s, out p1, out p2)) return false;
        var bottom = FitEdge(u, false);
        if (!bottom.ok) return false;

        float slopeS = (p2.y - p1.y) / (p2.x - p1.x);
        float rot = Mathf.Clamp(Mathf.Atan(slopeS) * Mathf.Rad2Deg - Mathf.Atan(bottom.a) * Mathf.Rad2Deg,
            -maxSettleTilt, maxSettleTilt);

        var pos0 = new Vector2(u.RestPosition.x, 0f);
        Vector2 b1 = ToStage(bottom.At(bottom.x0), pos0, rot);
        Vector2 b2 = ToStage(bottom.At(bottom.x1), pos0, rot);
        if (b2.x < b1.x) { var t = b1; b1 = b2; b2 = t; }
        if (b2.x - b1.x < 1f) return false;

        float xa = Mathf.Max(b1.x, p1.x), xb = Mathf.Min(b2.x, p2.x);
        if (xb - xa < 10f)
        {
            float c = Mathf.Clamp(u.RestPosition.x, p1.x, p2.x);
            xa = xb = c;
        }

        // 整条重叠段上底边都不能高于顶面（取最大间隙对齐），再压进一点
        float maxGap = float.NegativeInfinity;
        for (int k = 0; k <= 8; k++)
        {
            float x = Mathf.Lerp(xa, xb, k / 8f);
            float ub = b1.y + (b2.y - b1.y) * (x - b1.x) / (b2.x - b1.x);
            float st = p1.y + slopeS * (x - p1.x);
            maxGap = Mathf.Max(maxGap, ub - st);
        }
        targetY = -contactOverlap - maxGap;
        targetRot = rot;
        return true;
    }

    private void OnModuleLanded(PunchMenuModule m, float speed)
    {
        float k = Mathf.Clamp01(speed / 1600f);
        PlaySfx(m.LandSfxId, 0.35f + 0.65f * k, Random.Range(0.94f, 1.06f));
        _shake += landShake * k;
    }

    private void Execute()
    {
        _state = State.Executing;
        bool leaves = false;
        if (_panel != null)
            leaves = _panel.ExecuteAction(_pendingAction);
        else
            Debug.LogWarning("[PunchMenu] 未绑定 MainMenuPanel，无法执行: " + _pendingAction);

        if (!leaves) ResetMenu(true);
    }

    // ------------------------------------------------------------------
    // 工具
    // ------------------------------------------------------------------

    /// <summary>模块是否已经飞出舞台足够远（可以隐藏）。</summary>
    public bool IsFarOutside(Vector2 pos, float size)
    {
        Vector2 half = stage != null ? stage.rect.size * 0.5f : new Vector2(1280f, 720f);
        return pos.x < -half.x - size || pos.x > half.x + size || pos.y < -half.y - size;
    }

    private bool TryMouseLocal(out Vector2 local)
    {
        local = Vector2.zero;
        if (stage == null) return false;
        if (_canvas == null) _canvas = GetComponentInParent<Canvas>();
        Camera cam = null;
        if (_canvas != null)
        {
            var root = _canvas.rootCanvas;
            if (root.renderMode != RenderMode.ScreenSpaceOverlay) cam = root.worldCamera;
        }
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(stage, ReadMousePosition(), cam, out local);
    }

    private static void PlaySfx(int id, float volume, float pitch)
    {
        if (id <= 0) return;
        if (ManagerRegistry.TryGet<AudioManager>(out var audio) && audio != null)
            audio.PlaySFX(id, volume, pitch, true);
    }

    private static float EaseOutCubic(float t) { t = 1f - t; return 1f - t * t * t; }

    private static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }

    private static Vector2 ReadMousePosition()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.mousePosition;
#elif ENABLE_INPUT_SYSTEM
        return Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
#else
        return Vector2.zero;
#endif
    }

    private static bool KeyUpPressed()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
#elif ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        return k != null && (k.upArrowKey.wasPressedThisFrame || k.wKey.wasPressedThisFrame);
#else
        return false;
#endif
    }

    private static bool KeyDownPressed()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
#elif ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        return k != null && (k.downArrowKey.wasPressedThisFrame || k.sKey.wasPressedThisFrame);
#else
        return false;
#endif
    }

    private static bool SubmitPressed()
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space);
#elif ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        return k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame);
#else
        return false;
#endif
    }

#if UNITY_EDITOR
    /// <summary>MainMenuPsdBuilder 生成 prefab 时调用。</summary>
    public void EditorSetup(RectTransform newStage, RectTransform newShakeRoot, Image newFade, PunchMenuFist newFist,
        List<PunchMenuModule> newModules, int newWhooshSfxId, int newDenySfxId, int newHoverSfxId)
    {
        stage = newStage;
        shakeRoot = newShakeRoot;
        fadeImage = newFade;
        fist = newFist;
        modules = newModules;
        whooshSfxId = newWhooshSfxId;
        denySfxId = newDenySfxId;
        hoverSfxId = newHoverSfxId;
    }

    public RectTransform EditorStage => stage;
    public PunchMenuFist EditorFist => fist;
    public IReadOnlyList<PunchMenuModule> EditorModules => modules;
    public int EditorWhooshSfxId => whooshSfxId;
#endif
}
