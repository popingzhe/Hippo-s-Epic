using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 物品获得提示框（SceneTip）—— 按物品 ID 从物品表取数据填充：
///   HintText    &lt;- item.Gethint     （获取方式）
///   tip_content &lt;- item.Tip         （物品详情，已有字段）
///   ButtonText  &lt;- item.Getexclaim  （获取感叹，按钮上的文字）
///   icon        &lt;- item.Icon        （IconLoader.LoadItemIcon）
///   btn_1       =  确认按钮
/// 用法：实例化后调用 Show(itemId[, onConfirm])；确认按钮点击后自动隐藏并回调。
/// </summary>
public class SceneTip : MonoBehaviour
{
    [Header("物品信息")]
    [SerializeField] private Image itemIcon;
    [SerializeField] private TextMeshProUGUI hintText;
    [SerializeField] private TextMeshProUGUI tipText;
    [SerializeField] private TextMeshProUGUI exclaimText;

    [Header("操作按钮")]
    [SerializeField] private Button confirmButton;

    [Header("框体（需带 VerticalLayoutGroup + ContentSizeFitter）")]
    [SerializeField] private GameObject boxRoot;

    [Header("悬浮才显示的详情")]
    [SerializeField] private RectTransform hoverArea;   // icon 节点
    [SerializeField] private GameObject detailBox;      // left_detail 节点
    [Tooltip("靠近屏幕边缘时改用另一侧的详情节点（right_detail），内容与 left_detail 一致。")]
    [SerializeField] private GameObject detailBoxRight;

    [Header("内容变体（长期 Buff 提示）")]
    [Tooltip("默认内容节点（物品提示用）。")]
    [SerializeField] private GameObject contentDefault;
    [Tooltip("长期 Buff 提示内容节点（Content_2y）。ShowBuff 时显示它、隐藏默认内容。")]
    [SerializeField] private GameObject contentBuff;

    private bool _buffCached;
    private GameObject _buffBox;
    private ContentSizeFitter _buffFitter;
    private VerticalLayoutGroup _buffLayout;
    private TextMeshProUGUI _buffHint;
    private TextMeshProUGUI _buffTip;
    private TextMeshProUGUI _buffTipRight;
    private TextMeshProUGUI _buffExclaim;
    private Image _buffIcon;
    private Button _buffConfirm;

    private Action _onConfirm;
    private ContentSizeFitter _boxFitter;
    private VerticalLayoutGroup _boxLayout;
    private bool _cached;
    private InputAction _confirmAction;
    private Button _confirmButtonInUse;   // 本次提示正在用的确认按钮（物品 confirmButton / Buff _buffConfirm）
    private PointerEventData _pointerData;
    private int _pendingRebuildFrames;
    private TextMeshProUGUI _detailTextRight;
    private bool _detailSidesResolved;

    private void Awake()
    {
        CacheLayout();
        Hide();
    }

    private void CacheLayout()
    {
        Transform t = boxRoot != null ? boxRoot.transform : transform;
        _boxFitter = t.GetComponent<ContentSizeFitter>();
        _boxLayout = t.GetComponent<VerticalLayoutGroup>();
        ResolveDetailSides();
        _cached = true;
    }

    // 左右两个详情节点按名字兜底解析：预制体没连字段时也能工作。
    private void ResolveDetailSides()
    {
        if (_detailSidesResolved) return;
        _detailSidesResolved = true;

        if (detailBox == null)
        {
            Transform t = transform.Find("Content/Border/left_detail");
            if (t != null) detailBox = t.gameObject;
        }

        if (detailBoxRight == null)
        {
            Transform t = transform.Find("Content/Border/right_detail");
            if (t != null) detailBoxRight = t.gameObject;
        }

        if (detailBoxRight != null)
            _detailTextRight = FindText(detailBoxRight.transform, "tip_content");
    }

    // 两个详情节点显示同一份内容，切换时不会出现文字不一致。
    private void SetDetailText(string content)
    {
        ResolveDetailSides();
        string value = content ?? string.Empty;
        if (tipText != null) tipText.text = value;
        if (_detailTextRight != null) _detailTextRight.text = value;
    }

    /// <summary>按物品 ID 显示提示。onConfirm 为确认按钮回调，可为 null。</summary>
    public bool Show(int itemId, Action onConfirm = null)
    {
        cfg.Tables tables = GetTables();
        if (tables == null)
        {
            Debug.LogWarning("[SceneTip] Tables 未就绪，无法显示");
            return false;
        }

        cfg.cfg.item.Item itemCfg = tables.TbItem.GetOrDefault(itemId);
        if (itemCfg == null)
        {
            Debug.LogWarning("[SceneTip] 物品表中不存在 id=" + itemId);
            return false;
        }

        if (!_cached) CacheLayout();
        ApplyContentVariant(false);   // 物品提示用默认内容

        _onConfirm = onConfirm;
        EnsureConfirmAction();

        if (hintText != null) hintText.text = itemCfg.Gethint ?? string.Empty;
        SetDetailText(itemCfg.Tip ?? string.Empty);
        if (exclaimText != null) exclaimText.text = itemCfg.Getexclaim ?? string.Empty;

        if (itemIcon != null)
        {
            Sprite sp = IconLoader.LoadItemIcon(itemCfg.Icon);
            itemIcon.sprite = sp;
            itemIcon.gameObject.SetActive(sp != null);
        }

        if (confirmButton != null)
        {
            UIAudioTrigger.ClearListeners(confirmButton);
            confirmButton.onClick.AddListener(OnConfirmClicked);
            _confirmButtonInUse = confirmButton;
        }

        SetDetailVisible(false);
        if (boxRoot != null) boxRoot.SetActive(true);
        gameObject.SetActive(true);
        ForceRebuildLayout();
        _pendingRebuildFrames = 1;   // 下一帧（激活后）再重建一次
        return true;
    }

    public void Hide()
    {
        if (confirmButton != null) confirmButton.onClick.RemoveAllListeners();
        if (_buffConfirm != null) _buffConfirm.onClick.RemoveAllListeners();
        _confirmButtonInUse = null;
        _onConfirm = null;
        if (boxRoot != null) boxRoot.SetActive(false);
        ApplyContentVariant(false);   // 恢复到默认内容，下次直接复用
        gameObject.SetActive(false);
    }

    private void Update()
    {
        if (boxRoot != null ? !boxRoot.activeSelf : !gameObject.activeSelf)
        {
            SetDetailVisible(false);
            return;
        }

        if (_pendingRebuildFrames > 0)
        {
            _pendingRebuildFrames--;
            if (_pendingRebuildFrames == 0) ForceRebuildLayout();
        }

        UpdateDetailHover();

        if (_confirmAction != null)
        {
            if (_confirmAction.WasPressedThisFrame())
                PressConfirm();
            return;
        }

        // 兜底：取不到游戏交互动作时直接看键盘（E / 回车 / 空格）
        Keyboard kb = Keyboard.current;
        if (kb != null && (kb.eKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame))
            PressConfirm();
    }

    /// <summary>
    /// 统一确认出口：鼠标点击走 Button.onClick，键盘确认（E/回车/空格）也调用同一个 onClick，
    /// 这样点击音只响一次，也不会绕开 Button 的可用性判断。
    /// </summary>
    private void PressConfirm()
    {
        if (_confirmButtonInUse != null)
        {
            // 和 Button.Press 一样的可用性判断：置灰/禁用时按 E 不能确认、也不能响
            if (!_confirmButtonInUse.IsActive() || !_confirmButtonInUse.IsInteractable()) return;
            _confirmButtonInUse.onClick.Invoke();
            return;
        }
        OnConfirmClicked();
    }

    private void UpdateDetailHover()
    {
        if (detailBox == null || hoverArea == null) return;
        SetDetailVisible(IsPointerOverIcon());
    }

    private void SetDetailVisible(bool visible)
    {
        ResolveDetailSides();
        if (detailBox == null && detailBoxRight == null) return;

        GameObject target = null;
        if (visible)
            target = PickDetailSide();

        GameObject other = target == detailBoxRight ? detailBox : detailBoxRight;
        if (other != null && other.activeSelf)
            other.SetActive(false);

        if (target == null)
        {
            if (detailBox != null && detailBox.activeSelf) detailBox.SetActive(false);
            if (detailBoxRight != null && detailBoxRight.activeSelf) detailBoxRight.SetActive(false);
            return;
        }

        if (target.activeSelf) return;
        target.SetActive(true);

        // 强制刷新它自己 + 它后面（下面）节点的布局，别等下一帧
        var dRect = target.transform as RectTransform;
        if (dRect != null)
        {
            LayoutRebuilder.MarkLayoutForRebuild(dRect);
            LayoutRebuilder.ForceRebuildLayoutImmediate(dRect);
        }

        ForceRebuildLayout();
        _pendingRebuildFrames = 1;   // 下一帧（激活后）再重建一次
    }

    /// <summary>
    /// 详情节点的包围盒伸到框体外面，所以不能拿父节点的位置来判断：
    /// 把 left_detail / right_detail 都临时打开，各自量出在画布里的实际包围盒，
    /// 左边越界就用 right_detail，否则用 left_detail；两边都越界则取越界更少的那侧。
    /// </summary>
    private GameObject PickDetailSide()
    {
        if (detailBox != null && detailBoxRight == null) return detailBox;
        if (detailBox == null) return detailBoxRight;

        // 提示框可能正处于隐藏状态（Awake 里就 Hide 了），必须连未激活的父级一起找，
        // 否则拿不到自己的 Canvas，会误用 Camera.main 换算到别的相机上。
        var canvas = GetComponent<Canvas>();
        if (canvas == null) canvas = GetComponentInParent<Canvas>(true);
        Camera cam = canvas != null && canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
        // 没有相机就没法换算屏幕坐标，别做误判，保持默认左侧。
        if (cam == null) return detailBox;

        detailBox.SetActive(true);
        detailBoxRight.SetActive(true);
        ForceRebuildLayout();
        Canvas.ForceUpdateCanvases();
        var boxRect = (boxRoot != null ? boxRoot : gameObject).GetComponent<RectTransform>();
        if (boxRect != null)
        {
            LayoutRebuilder.MarkLayoutForRebuild(boxRect);
            LayoutRebuilder.ForceRebuildLayoutImmediate(boxRect);
        }
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)detailBox.transform);
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)detailBoxRight.transform);

        Rect screenBounds = new Rect(0f, 0f, Screen.width, Screen.height);
        Rect leftBounds = MeasureScreenBounds(detailBox.transform, cam);
        Rect rightBounds = MeasureScreenBounds(detailBoxRight.transform, cam);

        const float margin = 4f;
        float leftOverflow = Overflow(leftBounds, screenBounds, margin);
        float rightOverflow = Overflow(rightBounds, screenBounds, margin);

        GameObject chosen;
        if (leftOverflow <= 0f) chosen = detailBox;
        else if (rightOverflow <= 0f) chosen = detailBoxRight;
        else chosen = rightOverflow < leftOverflow ? detailBoxRight : detailBox;

        // 没被选中的那侧恢复成隐藏，避免两个同时显示。
        GameObject other = chosen == detailBoxRight ? detailBox : detailBoxRight;
        other.SetActive(false);

        return chosen;
    }

    // 取整棵子树的屏幕坐标包围盒（详情贴图伸到框体外面，必须按子级量）。
    // 这个提示框是 WorldSpace 画布（缩放 0.006），只有换算到屏幕像素才能和屏幕边缘比。
    private static Rect MeasureScreenBounds(Transform root, Camera cam)
    {
        bool has = false;
        float xMin = 0f, yMin = 0f, xMax = 0f, yMax = 0f;
        var corners = new Vector3[4];
        var all = root.GetComponentsInChildren<RectTransform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            all[i].GetWorldCorners(corners);
            for (int c = 0; c < 4; c++)
            {
                Vector2 local = RectTransformUtility.WorldToScreenPoint(cam, corners[c]);
                if (!has)
                {
                    xMin = xMax = local.x;
                    yMin = yMax = local.y;
                    has = true;
                }
                else
                {
                    if (local.x < xMin) xMin = local.x;
                    if (local.x > xMax) xMax = local.x;
                    if (local.y < yMin) yMin = local.y;
                    if (local.y > yMax) yMax = local.y;
                }
            }
        }
        return has ? Rect.MinMaxRect(xMin, yMin, xMax, yMax) : new Rect();
    }

    // 返回越界像素数（<=0 表示完全在画布内）。
    private static float Overflow(Rect bounds, Rect area, float margin)
    {
        float overflow = 0f;
        if (bounds.xMin < area.xMin + margin) overflow = Mathf.Max(overflow, area.xMin + margin - bounds.xMin);
        if (bounds.xMax > area.xMax - margin) overflow = Mathf.Max(overflow, bounds.xMax - (area.xMax - margin));
        if (bounds.yMin < area.yMin + margin) overflow = Mathf.Max(overflow, area.yMin + margin - bounds.yMin);
        if (bounds.yMax > area.yMax - margin) overflow = Mathf.Max(overflow, bounds.yMax - (area.yMax - margin));
        return overflow;
    }

    private bool IsPointerOverIcon()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || hoverArea == null) return false;

        Canvas cv = GetComponent<Canvas>();
        Camera cam = cv != null && cv.worldCamera != null ? cv.worldCamera : Camera.main;
        if (cam == null) return false;

        // 屏幕点 → 射线 → 与 icon 所在平面求交 → 换算到 icon 本地判断是否在矩形内
        // （正交/透视相机、有无缩放旋转都成立；不走 EventSystem，所以不受全屏 UI 遮挡影响）
        Vector2 screen = mouse.position.ReadValue();
        Ray ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0f));
        Plane plane = new Plane(hoverArea.rotation * Vector3.forward, hoverArea.position);
        float dist;
        if (!plane.Raycast(ray, out dist)) return false;

        Vector3 local = hoverArea.InverseTransformPoint(ray.GetPoint(dist));
        return hoverArea.rect.Contains(new Vector2(local.x, local.y));
    }

    private void EnsureConfirmAction()
    {
        if (_confirmAction != null) return;

        InputManager inputManager = ManagerRegistry.Get<InputManager>();
        if (inputManager != null && inputManager.GameInput != null)
            _confirmAction = inputManager.GameInput.Player.Interact;
    }

    private void OnConfirmClicked()
    {
        Action cb = _onConfirm;
        Hide();
        if (cb != null) cb();
    }

    private void ForceRebuildLayout()
    {
        RefreshTextMetrics(hintText);
        RefreshTextMetrics(tipText);
        RefreshTextMetrics(_detailTextRight);
        RefreshTextMetrics(exclaimText);
        Canvas.ForceUpdateCanvases();

        RebuildFitter(hintText);
        RebuildFitter(tipText);
        RebuildFitter(_detailTextRight);
        RebuildFitter(exclaimText);

        if (_boxLayout != null)
        {
            _boxLayout.CalculateLayoutInputHorizontal();
            _boxLayout.CalculateLayoutInputVertical();
            _boxLayout.SetLayoutHorizontal();
            _boxLayout.SetLayoutVertical();
        }

        if (_boxFitter != null)
        {
            _boxFitter.SetLayoutHorizontal();
            _boxFitter.SetLayoutVertical();
        }

        RectTransform rect = boxRoot != null ? boxRoot.GetComponent<RectTransform>() : GetComponent<RectTransform>();
        if (rect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
    }

    private static void RefreshTextMetrics(TextMeshProUGUI label)
    {
        if (label == null) return;
        label.ForceMeshUpdate();
        label.SetLayoutDirty();
    }

    private static void RebuildFitter(TextMeshProUGUI label)
    {
        if (label == null) return;
        ContentSizeFitter fitter = label.GetComponent<ContentSizeFitter>();
        if (fitter == null) return;
        fitter.SetLayoutHorizontal();
        fitter.SetLayoutVertical();
    }

    /// <summary>
    /// 显示"获得长期 Buff"提示：使用 Content_2y 变体（contentBuff），
    /// HintText ← buff.Name，tip_content ← buff.Descrption(+Tip)，ButtonText ← "确定"，
    /// icon ← buff.Icon（IconLoader）。onConfirm 为确认回调，可为 null。
    /// </summary>
    public bool ShowBuff(int buffId, Action onConfirm = null)
    {
        cfg.Tables tables = GetTables();
        if (tables == null)
        {
            Debug.LogWarning("[SceneTip] Tables 未就绪，无法显示 Buff 提示");
            return false;
        }

        cfg.cfg.buff.Buff buffCfg = tables.TbBuff.GetOrDefault(buffId);
        if (buffCfg == null)
        {
            Debug.LogWarning("[SceneTip] Buff 表中不存在 id=" + buffId);
            return false;
        }

        ResolveContentVariants();
        if (contentBuff == null)
        {
            Debug.LogWarning("[SceneTip] 未配置 Content_2y（contentBuff），无法显示 Buff 提示");
            return false;
        }

        if (!_cached) CacheLayout();
        CacheBuffRefs();

        _onConfirm = onConfirm;
        EnsureConfirmAction();
        ApplyContentVariant(true);

        if (_buffHint != null) _buffHint.text = string.IsNullOrEmpty(buffCfg.Gaintip) ? (buffCfg.Name ?? string.Empty) : buffCfg.Gaintip;

        if (_buffTip != null)
        {
            string desc = buffCfg.Descrption ?? string.Empty;
            string tip = buffCfg.Tip ?? string.Empty;
            _buffTip.text = string.IsNullOrEmpty(tip) ? desc : desc + "\n" + tip;
            if (_buffTipRight != null) _buffTipRight.text = _buffTip.text;
        }

        if (_buffExclaim != null) _buffExclaim.text = string.IsNullOrEmpty(buffCfg.Gainbtn) ? "确定" : buffCfg.Gainbtn;

        if (_buffIcon != null)
        {
            Sprite sp = IconLoader.LoadItemIcon(buffCfg.Icon);
            _buffIcon.sprite = sp;
            _buffIcon.gameObject.SetActive(sp != null);
        }

        if (_buffConfirm != null)
        {
            UIAudioTrigger.ClearListeners(_buffConfirm);
            _buffConfirm.onClick.AddListener(OnConfirmClicked);
            _confirmButtonInUse = _buffConfirm;
        }

        if (_buffBox != null) _buffBox.SetActive(true);
        gameObject.SetActive(true);
        RebuildBuffLayout();
        _pendingRebuildFrames = 1;
        return true;
    }

    /// <summary>字段没在预制体上连好时，按节点名兜底解析。</summary>
    private void ResolveContentVariants()
    {
        if (contentDefault == null)
        {
            Transform t = transform.Find("Content");
            if (t != null) contentDefault = t.gameObject;
        }
        if (contentBuff == null)
        {
            Transform t = transform.Find("Content_2y");
            if (t != null)
            {
                contentBuff = t.gameObject;
                _buffCached = false;   // 兜底拿到后要重新缓存内部引用
            }
        }
    }

    /// <summary>切换内容变体：false=默认(Content)，true=长期Buff(Content_2y)。</summary>
    private void ApplyContentVariant(bool buff)
    {
        ResolveContentVariants();
        if (contentDefault != null) contentDefault.SetActive(!buff);
        if (contentBuff != null) contentBuff.SetActive(buff);
        else if (buff) Debug.LogWarning("[SceneTip] 找不到 Content_2y 节点，退化为默认样式");
    }

    private void CacheBuffRefs()
    {
        if (_buffCached || contentBuff == null) return;
        _buffCached = true;

        Transform root = contentBuff.transform;
        Transform border = root.Find("Border");
        _buffBox = (border != null ? border : root).gameObject;
        _buffFitter = _buffBox.GetComponent<ContentSizeFitter>();
        _buffLayout = _buffBox.GetComponent<VerticalLayoutGroup>();

        _buffHint = FindText(root, "HintText");
        _buffTip = FindText(root, "tip_content");
        Transform rightDetail = root.Find("Border/right_detail");
        _buffTipRight = rightDetail != null ? FindText(rightDetail, "tip_content") : null;
        _buffExclaim = FindText(root, "ButtonText");
        _buffIcon = FindImage(root, "icon");

        Transform btn = root.Find("Border/btn_1");
        _buffConfirm = btn != null ? btn.GetComponent<Button>() : null;
    }

    private static TextMeshProUGUI FindText(Transform root, string nodeName)
    {
        var all = root.GetComponentsInChildren<TextMeshProUGUI>(true);
        for (int i = 0; i < all.Length; i++)
            if (all[i].name == nodeName) return all[i];
        return null;
    }

    private static Image FindImage(Transform root, string nodeName)
    {
        var all = root.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < all.Length; i++)
            if (all[i].name == nodeName) return all[i];
        return null;
    }

    private void RebuildBuffLayout()
    {
        RefreshTextMetrics(_buffHint);
        RefreshTextMetrics(_buffTip);
        RefreshTextMetrics(_buffTipRight);
        RefreshTextMetrics(_buffExclaim);
        Canvas.ForceUpdateCanvases();

        RebuildFitter(_buffHint);
        RebuildFitter(_buffTip);
        RebuildFitter(_buffTipRight);
        RebuildFitter(_buffExclaim);

        if (_buffLayout != null)
        {
            _buffLayout.CalculateLayoutInputHorizontal();
            _buffLayout.CalculateLayoutInputVertical();
            _buffLayout.SetLayoutHorizontal();
            _buffLayout.SetLayoutVertical();
        }

        if (_buffFitter != null)
        {
            _buffFitter.SetLayoutHorizontal();
            _buffFitter.SetLayoutVertical();
        }

        if (_buffBox != null)
        {
            var rt = _buffBox.transform as RectTransform;
            if (rt != null) LayoutRebuilder.ForceRebuildLayoutImmediate(rt);
        }
    }

    private const string PrefabAddress = "Assets/Prefabs/UI/Interact/SceneTip";
    private static GameObject _sharedPrefab;
    // 必须把 handle 存成静态字段，否则 Addressables 的操作会被回收，Completed 回调永远不触发
    private static AsyncOperationHandle<GameObject> _sharedHandle;
    private static bool _loading;
    private static Vector3 _tipLocalPos;   // 提示相对父节点的位置（对齐 Gain_exp）

    /// <summary>全局显示"获得长期 Buff"提示（对话等非交互系统用）。</summary>
    public static void ShowBuffGlobal(int buffId, Action onConfirm = null, Transform parent = null)
    {
        // ① 优先用玩家节点下自建的 Gain_buff（不再实例化 SceneTip 预制体）
        PlayerCharacter pc = UnityEngine.Object.FindObjectOfType<PlayerCharacter>();
        Transform gainBuff = pc != null ? pc.transform.Find("Gain_buff") : null;
        if (gainBuff != null)
        {
            ShowOnGainBuffNode(gainBuff.gameObject, buffId, onConfirm);
            return;
        }

        if (_sharedPrefab != null)
        {
            CreateAndShowBuff(buffId, onConfirm, parent);
            return;
        }
        if (_loading) return;

        _loading = true;
        _sharedHandle = Addressables.LoadAssetAsync<GameObject>(PrefabAddress);
        _sharedHandle.Completed += h =>
        {
            _loading = false;
            if (h.Status != AsyncOperationStatus.Succeeded)
            {
                Debug.LogWarning("[SceneTip] 加载 " + PrefabAddress + " 失败，无法弹 Buff 提示");
                return;
            }
            _sharedPrefab = h.Result;
            CreateAndShowBuff(buffId, onConfirm, parent);
        };
    }

    /// <summary>
    /// 用玩家节点下自建的 Gain_buff 节点显示获得 Buff 提示：
    /// 激活节点 → 按顺序填第一/第二个 TMP（名称、描述）→ 2 秒后自动收起。
    /// 节点上没有 GainBuffTipAutoHide 组件时自动补一个。
    /// </summary>
    private static void ShowOnGainBuffNode(GameObject node, int buffId, Action onConfirm = null)
    {
        if (node == null) return;

        cfg.Tables tables = GetTables();
        var buffCfg = tables != null && tables.TbBuff != null ? tables.TbBuff.GetOrDefault(buffId) : null;
        if (buffCfg != null)
        {
            var texts = node.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true);
            if (texts != null && texts.Length > 0)
            {
                // 按节点名精确填（Gain_buff 结构：Border/HintText、Border/btn_1/ButtonText、Border/left_detail/tip_content）
                string mainText = string.IsNullOrEmpty(buffCfg.Gaintip) ? (buffCfg.Name ?? string.Empty) : buffCfg.Gaintip;
                string btnText = string.IsNullOrEmpty(buffCfg.Gainbtn) ? "确定" : buffCfg.Gainbtn;

                string detail = buffCfg.Descrption ?? string.Empty;
                if (!string.IsNullOrEmpty(buffCfg.Tip)) detail = string.IsNullOrEmpty(detail) ? buffCfg.Tip : detail + "\n" + buffCfg.Tip;

                bool mainFilled = false;
                for (int i = 0; i < texts.Length; i++)
                {
                    string n = texts[i].name.ToLower();
                    if (n.Contains("btn") || n.Contains("button")) { texts[i].text = btnText; continue; }
                    if (n.Contains("tip_content") || n.Contains("detail")) { texts[i].text = detail; continue; }
                    if (!mainFilled) { texts[i].text = mainText; mainFilled = true; continue; }
                    texts[i].text = detail;
                }
            }
        }

        var autoHide = node.GetComponent<GainBuffTipAutoHide>();
        if (autoHide == null) autoHide = node.AddComponent<GainBuffTipAutoHide>();

        // 实际确认入口：Hippo 玩家节点下 Gain_buff/Border/btn_1 的 Button。
        // 点击 = 手动确认（结算 onConfirm 一次 + 收起）；2 秒超时收起也结算一次，二者互斥不重复。
        Transform btnT = node.transform.Find("Border/btn_1");
        Button confirmBtn = btnT != null ? btnT.GetComponent<Button>() : null;
        if (confirmBtn == null) confirmBtn = node.GetComponentInChildren<Button>(true);

        autoHide.Arm(onConfirm, confirmBtn);
        if (confirmBtn != null)
        {
            UIAudioTrigger.ClearListeners(confirmBtn);
            confirmBtn.onClick.AddListener(autoHide.Confirm);
        }
        else
        {
            Debug.LogWarning("[SceneTip] Gain_buff 节点缺少确认按钮（Border/btn_1）");
        }

        node.SetActive(true);
        autoHide.Restart();
        Debug.Log("[SceneTip] 用 Gain_buff 显示获得 Buff 提示: " + buffId);
    }

    /// <summary>提示的父节点：和物品/经验提示一致，挂在玩家节点下（找不到玩家则退回场景根）。</summary>
    private static Transform ResolveTipParent()
    {
        PlayerCharacter player = UnityEngine.Object.FindObjectOfType<PlayerCharacter>();
        if (player == null) return null;
        Transform ui = player.transform.Find("UI");
        if (ui != null) return ui;

        // 与"经验获取"面板对齐：挂在玩家节点下，位置取 Gain_exp 的 localPosition
        Transform gainExp = player.transform.Find("Gain_exp");
        _tipLocalPos = gainExp != null ? gainExp.localPosition : Vector3.zero;
        return player.transform;
    }

    private static void CreateAndShowBuff(int buffId, Action onConfirm, Transform parent = null)
    {
        if (parent == null)
        {
            _tipLocalPos = Vector3.zero;
            parent = ResolveTipParent();
        }
        GameObject instance = parent != null ? Instantiate(_sharedPrefab, parent) : Instantiate(_sharedPrefab);
        if (parent != null) instance.transform.localPosition = _tipLocalPos;
        instance.name = "SceneTip";
        UIAudioTrigger.Attach(instance);
        var tip = instance.GetComponent<SceneTip>();
        if (tip == null)
        {
            Debug.LogWarning("[SceneTip] 预制体上缺少 SceneTip 组件");
            return;
        }
        if (!tip.ShowBuff(buffId, onConfirm))
            tip.Hide();
    }

    private static cfg.Tables GetTables()
    {
        if (ManagerRegistry.TryGet<DataTableManager>(out DataTableManager dtm) && dtm.Tables != null)
            return dtm.Tables;
        return null;
    }
}

/// <summary>Gain_buff 提示：激活后 N 秒自动收起；也支持手动确认（按钮/交互键）。两种收起方式只结算一次。</summary>
public class GainBuffTipAutoHide : MonoBehaviour
{
    public float seconds = 2f;

    private Action _onSettled;
    private bool _settled;
    private Button _confirmButton;
    private static GainBuffTipAutoHide _active;

    /// <summary>当前是否有正在显示的 Buff 提示（场景交互该让路）。</summary>
    public static bool HasActiveTip =>
        _active != null && _active.isActiveAndEnabled && !_active._settled;

    /// <summary>交互键确认当前 Buff 提示：有提示则确认（走确认按钮 onClick，含点击音）并返回 true。</summary>
    public static bool TryConfirmActiveTip()
    {
        if (!HasActiveTip) return false;
        _active.ConfirmFromKey();
        return true;
    }

    /// <summary>登记结算回调与本次提示的确认按钮（确认或超时收起时触发一次）。</summary>
    public void Arm(Action onSettled, Button confirmButton = null)
    {
        _onSettled = onSettled;
        _confirmButton = confirmButton;
    }

    public void Restart()
    {
        CancelInvoke();
        _settled = false;
        _active = this;
        Invoke(nameof(Close), seconds);
    }

    /// <summary>鼠标点击确认按钮 → onClick 的监听（取消超时 → 收起并结算）。</summary>
    public void Confirm()
    {
        CancelInvoke();
        Settle();
    }

    /// <summary>键盘交互键确认：和鼠标一样走按钮 onClick（可用性判断 + 点击音）。</summary>
    private void ConfirmFromKey()
    {
        if (_confirmButton != null)
        {
            if (!_confirmButton.IsActive() || !_confirmButton.IsInteractable()) return;
            _confirmButton.onClick.Invoke();
            return;
        }
        CancelInvoke();
        Settle();
    }

    private void Close()
    {
        Settle();   // 超时自动收起：不播点击音，但要结算一次
    }

    private void Settle()
    {
        if (_settled) return;
        _settled = true;
        if (_active == this) _active = null;
        gameObject.SetActive(false);
        var cb = _onSettled;
        _onSettled = null;
        cb?.Invoke();
    }

    private void OnDisable()
    {
        if (_active == this) _active = null;
    }
}
