using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// 主菜单的一个模块（对应 PSD 里的一个图层组）。
/// Button：可点击的菜单项（被拳头击飞）；Decor：不可点击，但参与堆叠，下方被打掉时一起往下掉（如顶上的「球」）。
/// 运动全部用 unscaledDeltaTime 自己积分（UI 不用 Rigidbody2D：画布缩放/Overlay 下物理不好控）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class PunchMenuModule : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public enum ModuleRole { Button = 0, Decor = 1, Ground = 2 }

    [SerializeField] private ModuleRole role = ModuleRole.Button;
    [SerializeField] private MainMenuAction action = MainMenuAction.None;
    [Tooltip("实体范围（相对自身 pivot，去掉透明边与零星杂点），用于拳头瞄准与堆叠落差计算")]
    [SerializeField] private Rect body;
    [Tooltip("被击飞时的音效编号（AudioCatalog）")]
    [SerializeField] private int hitSfxId;
    [Tooltip("掉落着地时的音效编号（AudioCatalog）")]
    [SerializeField] private int landSfxId;

    [Header("轮廓（算掉落时压在谁身上）")]
    [SerializeField] private int profileStep = 4;
    [Tooltip("每列最上沿（相对图片顶边的像素，-1 = 空列）")]
    [SerializeField] private short[] profileTop;
    [Tooltip("每列最下沿（相对图片顶边的像素，-1 = 空列）")]
    [SerializeField] private short[] profileBottom;
    [Tooltip("圆形物体（球）：落下时不贴合旋转，按最低点接触")]
    [SerializeField] private bool isRound;

    [Header("表现")]
    [SerializeField] private float alphaHitThreshold = 0.1f;
    [SerializeField] private Color disabledTint = new Color(0.62f, 0.62f, 0.62f, 1f);
    [SerializeField] private float hoverShift = 18f;
    [SerializeField] private float hoverScale = 0.035f;
    [SerializeField] private float hoverSharpness = 16f;

    public ModuleRole Role => role;
    public MainMenuAction Action => action;
    public bool IsButton => role == ModuleRole.Button;
    public bool IsGround => role == ModuleRole.Ground;
    /// <summary>圆形物体（如「球」）：未重建旧 prefab 时也按装饰名兜底识别。</summary>
    public bool IsRound => isRound || (role == ModuleRole.Decor && gameObject.name.Contains("球"));
    public int HitSfxId => hitSfxId;
    public int LandSfxId => landSfxId;
    public Rect Body => body;
    public RectTransform Rect { get; private set; }
    public Image Image { get; private set; }

    /// <summary>当前静止位置（堆叠掉落后会更新）。</summary>
    public Vector2 RestPosition { get; private set; }
    /// <summary>当前静止角度（度）。掉落后会贴合下方模块的顶面。</summary>
    public float RestRotation { get; private set; }
    public bool IsKnockedOut { get; private set; }
    public bool IsFalling => _falling;
    /// <summary>被击飞或坍塌中（还没离开画面）。</summary>
    public bool IsAirborne => _flying && gameObject.activeSelf;
    public bool Available { get; private set; } = true;

    public float RestBottom => RestPosition.y + body.yMin;
    public float RestTop => RestPosition.y + body.yMax;
    public Vector2 RestBodyCenter => RestPosition + body.center;
    public float RestBodyRight => RestPosition.x + body.xMax;

    /// <summary>着地回调（模块, 着地速度 px/s）。</summary>
    public event Action<PunchMenuModule, float> Landed;

    private PunchMenuController _owner;
    private Vector2 _initialPosition;
    private float _initialRotation;
    private Vector3 _initialScale;
    private int _initialSibling;
    private bool _captured;

    // 运动状态
    private Vector2 _pos;
    private float _rot;
    private Vector2 _vel;
    private float _angVel;
    private bool _flying;
    private float _gravity;
    private float _flyDelay;
    private bool _hasGround;
    private float _groundY;
    private bool _hitGround;

    private bool _falling;
    private float _fallDelay;
    private float _fallTargetY;
    private float _fallStartY;
    private float _fallStartRot;
    private float _fallTargetRot;
    private float _fallVel;
    private float _bounce;
    private int _bounces;

    private float _wobble, _wobbleVel;
    private float _hover, _hoverTarget;
    private float _denyTimer;
    private float _pulse;

    private void Awake()
    {
        Capture();
    }

    private void Capture()
    {
        if (_captured) return;
        _captured = true;
        Rect = (RectTransform)transform;
        Image = GetComponent<Image>();
        _initialPosition = Rect.anchoredPosition;
        _initialRotation = Rect.localEulerAngles.z;
        _initialScale = Rect.localScale;
        _initialSibling = transform.GetSiblingIndex();
        RestPosition = _initialPosition;
        _pos = _initialPosition;
        _rot = _initialRotation;

        if (Image != null)
        {
            Image.raycastTarget = IsButton;
            // 模块互相重叠，按像素 alpha 判定点击，点到哪块打哪块
            if (IsButton && Image.sprite != null && Image.sprite.texture != null && Image.sprite.texture.isReadable)
                Image.alphaHitTestMinimumThreshold = alphaHitThreshold;
        }
    }

    public void Bind(PunchMenuController owner)
    {
        Capture();
        _owner = owner;
    }

    public int InitialSiblingIndex { get { Capture(); return _initialSibling; } }

    /// <summary>恢复到 PSD 初始摆放。</summary>
    public void ResetState(bool available)
    {
        Capture();
        gameObject.SetActive(true);
        Available = available || !IsButton;
        IsKnockedOut = false;
        _flying = false;
        _flyDelay = 0f;
        _hasGround = false;
        _hitGround = false;
        _falling = false;
        _vel = Vector2.zero;
        _angVel = 0f;
        _wobble = _wobbleVel = 0f;
        _hover = _hoverTarget = 0f;
        _denyTimer = 0f;
        _pulse = 0f;
        RestPosition = _initialPosition;
        RestRotation = _initialRotation;
        _pos = _initialPosition;
        _rot = _initialRotation;
        Rect.localScale = _initialScale;
        if (Image != null) Image.color = Available ? Color.white : disabledTint;
        Apply();
    }

    public void SetHover(bool on)
    {
        _hoverTarget = on && Available && !IsKnockedOut ? 1f : 0f;
    }

    /// <summary>不可用时点击：原地抖一下。</summary>
    public void Deny()
    {
        _denyTimer = 0.35f;
    }

    /// <summary>被拳头击中的瞬间（顿帧期间）：轻微压扁。</summary>
    public void Impact()
    {
        _pulse = 1f;
        _hoverTarget = 0f;
    }

    /// <summary>被击飞：给初速度与角速度，之后只受重力。</summary>
    public void Knock(Vector2 velocity, float angularVelocity, float gravity)
    {
        IsKnockedOut = true;
        _falling = false;
        _flying = true;
        _flyDelay = 0f;
        _hasGround = false;
        _vel = velocity;
        _angVel = angularVelocity;
        _gravity = gravity;
        _hoverTarget = 0f;
    }

    /// <summary>
    /// 坍塌：延迟 delay 后带初速度和旋转掉落；底边第一次碰到 groundY（底座顶面）时触发着地音效、
    /// 弹起并加大翻滚，然后翻下底座掉出画面。
    /// </summary>
    public void Collapse(Vector2 velocity, float angularVelocity, float delay, float gravity, bool hasGround, float groundY)
    {
        IsKnockedOut = true;
        _falling = false;
        _flying = true;
        _flyDelay = Mathf.Max(0f, delay);
        _vel = velocity;
        _angVel = angularVelocity;
        _gravity = gravity;
        _hasGround = hasGround;
        _groundY = groundY;
        _hitGround = false;
        _hoverTarget = 0f;
    }

    /// <summary>
    /// 下方模块被打掉：延迟 delay 后从当前位置自由落体到 targetY，下落过程中转到 targetRotation，
    /// 落地时整条底边贴住下方模块顶面（不留浮空缝）。
    /// </summary>
    public void BeginFall(float targetY, float targetRotation, float delay, float gravity, float bounce)
    {
        RestPosition = new Vector2(RestPosition.x, targetY);
        RestRotation = targetRotation;
        _fallStartY = _pos.y;
        _fallStartRot = _rot;
        _fallTargetY = targetY;
        _fallTargetRot = targetRotation;
        _fallDelay = delay;
        _gravity = gravity;
        _bounce = bounce;
        _bounces = 0;
        _fallVel = 0f;
        _falling = true;
    }

    public void AddWobble(float angularKick)
    {
        _wobbleVel += angularKick;
    }

    // ---- 轮廓 ----

    public int ProfileColumns => profileBottom != null ? profileBottom.Length : 0;

    /// <summary>第 i 列中心相对 pivot 的 x。</summary>
    public float ProfileColumnLocalX(int i)
    {
        return i * profileStep + profileStep * 0.5f - Rect.rect.width * 0.5f;
    }

    /// <summary>第 i 列最下沿相对 pivot 的 y（y 向上）。</summary>
    public bool TryBottomLocal(int i, out float y)
    {
        y = 0f;
        if (profileBottom == null || i < 0 || i >= profileBottom.Length || profileBottom[i] < 0) return false;
        y = Rect.rect.height * 0.5f - (profileBottom[i] + 1);
        return true;
    }

    /// <summary>第 i 列最上沿相对 pivot 的 y（y 向上）。</summary>
    public bool TryTopLocal(int i, out float y)
    {
        y = 0f;
        if (profileTop == null || i < 0 || i >= profileTop.Length || profileTop[i] < 0) return false;
        y = Rect.rect.height * 0.5f - profileTop[i];
        return true;
    }

    /// <summary>相对 pivot 的 localX 处最上沿的 y（y 向上）。</summary>
    public bool TryTopLocalAt(float localX, out float y)
    {
        y = 0f;
        if (profileTop == null || profileStep <= 0) return false;
        int i = Mathf.FloorToInt((localX + Rect.rect.width * 0.5f) / profileStep);
        if (i < 0 || i >= profileTop.Length || profileTop[i] < 0) return false;
        y = Rect.rect.height * 0.5f - profileTop[i];
        return true;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (_owner != null) _owner.OnModuleHover(this, true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (_owner != null) _owner.OnModuleHover(this, false);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        if (_owner != null) _owner.OnModuleClicked(this);
    }

    /// <summary>由控制器每帧驱动（顿帧时传 0）。</summary>
    public void Tick(float dt)
    {
        if (!gameObject.activeSelf) return;

        if (_flying)
        {
            if (_flyDelay > 0f)
            {
                _flyDelay -= dt;
                Apply();
                return;
            }
            _vel.y -= _gravity * dt;
            _vel.x *= 1f - Mathf.Clamp01(0.15f * dt);
            _pos += _vel * dt;
            _rot += _angVel * dt;
            if (_hasGround && !_hitGround && _vel.y < 0f && _pos.y + body.yMin <= _groundY)
            {
                _hitGround = true;
                float impact = -_vel.y;
                Landed?.Invoke(this, impact);
                _vel.y = impact * 0.25f;
                _vel.x *= 1.35f;
                _angVel *= 1.6f;
            }
            if (_owner != null && _owner.IsFarOutside(_pos, Mathf.Max(Rect.rect.width, Rect.rect.height)))
            {
                _flying = false;
                gameObject.SetActive(false);
                return;
            }
        }
        else if (_falling)
        {
            if (_fallDelay > 0f)
            {
                _fallDelay -= dt;
            }
            else
            {
                _fallVel -= _gravity * dt;
                _pos.y += _fallVel * dt;
                float span = _fallStartY - _fallTargetY;
                float p = span > 0.01f ? Mathf.Clamp01((_fallStartY - _pos.y) / span) : 1f;
                if (_bounces == 0) _rot = Mathf.LerpAngle(_fallStartRot, _fallTargetRot, p * p);
                if (_pos.y <= _fallTargetY)
                {
                    _pos.y = _fallTargetY;
                    _rot = _fallTargetRot;
                    float impactSpeed = -_fallVel;
                    if (_bounces == 0) Landed?.Invoke(this, impactSpeed);
                    if (impactSpeed > 420f && _bounces < 1)
                    {
                        _fallVel = impactSpeed * _bounce;
                        _bounces++;
                        AddWobble((UnityEngine.Random.value < 0.5f ? -1f : 1f) * Mathf.Min(impactSpeed * 0.008f, 12f));
                    }
                    else
                    {
                        _fallVel = 0f;
                        _falling = false;
                    }
                }
            }
        }

        // 着地晃动：阻尼弹簧
        _wobbleVel += (-180f * _wobble - 14f * _wobbleVel) * dt;
        _wobble += _wobbleVel * dt;

        _hover = Mathf.Lerp(_hover, _hoverTarget, 1f - Mathf.Exp(-hoverSharpness * dt));
        if (_denyTimer > 0f) _denyTimer = Mathf.Max(0f, _denyTimer - dt);
        if (_pulse > 0f) _pulse = Mathf.Max(0f, _pulse - dt * 6f);

        Apply();
    }

    private void Apply()
    {
        Vector2 p = _pos;
        if (!_flying)
        {
            p.x -= hoverShift * _hover;
            if (_denyTimer > 0f) p.x += Mathf.Sin(_denyTimer * 70f) * 14f * (_denyTimer / 0.35f);
        }
        Rect.anchoredPosition = p;
        Rect.localEulerAngles = new Vector3(0f, 0f, _rot + _wobble);
        float s = 1f + hoverScale * _hover;
        Rect.localScale = new Vector3(_initialScale.x * s * (1f - 0.06f * _pulse), _initialScale.y * s * (1f + 0.04f * _pulse), _initialScale.z);
    }

#if UNITY_EDITOR
    /// <summary>MainMenuPsdBuilder 生成 prefab 时调用。</summary>
    public void EditorSetup(ModuleRole newRole, MainMenuAction newAction, Rect newBody, int newHitSfxId, int newLandSfxId,
        int newProfileStep, short[] newProfileTop, short[] newProfileBottom, bool newIsRound = false)
    {
        isRound = newIsRound;
        role = newRole;
        action = newAction;
        body = newBody;
        hitSfxId = newHitSfxId;
        landSfxId = newLandSfxId;
        profileStep = newProfileStep;
        profileTop = newProfileTop;
        profileBottom = newProfileBottom;
    }
#endif
}
