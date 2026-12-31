using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

public class UIManager : MonoBehaviour
{
    [SerializeField] private Canvas rootCanvas;

    private static readonly Dictionary<string, string> addressMap = new Dictionary<string, string>();
    private static readonly Dictionary<string, Type> windowTypes = new Dictionary<string, Type>();

    private readonly Dictionary<string, UIWindow> windowMap = new Dictionary<string, UIWindow>();
    private readonly HashSet<string> createdSet = new HashSet<string>();
    // 窗口存活期间持有其预制体加载句柄（Addressables 要求使用结果期间保留句柄），窗口销毁时释放一次
    private readonly Dictionary<string, AsyncOperationHandle<GameObject>> _windowHandles
        = new Dictionary<string, AsyncOperationHandle<GameObject>>();
    // 在途请求各自持有的句柄（按唯一请求版本登记：同一资源的两次加载句柄相等，按窗口名登记会在
    // 前一个请求退出时误删后一个请求的登记；管理器销毁时兜底释放一次）
    private readonly Dictionary<int, AsyncOperationHandle<GameObject>> _inflightHandles
        = new Dictionary<int, AsyncOperationHandle<GameObject>>();
    public static void RegisterAddress(Type windowType, string address)
    {
        addressMap[windowType.FullName] = address;
        windowTypes[windowType.FullName] = windowType;
    }

    private void Awake()
    {
        if (rootCanvas == null)
            rootCanvas = GetComponentInChildren<Canvas>(true);
    }

    private void OnEnable()
    {
        // 注册放 OnEnable: domain reload 后 DontDestroyOnLoad 对象 Awake 不重跑,
        // 但 OnEnable 会重跑 —— 保证战斗重入时 Get<UIManager>() 不失效。
        // 条件注册: 场景副本(Scene_Battle 等)不得顶掉 DDO 实例的注册
        var cur = ManagerRegistry.Get<UIManager>();
        if (cur == null || cur == this)
            ManagerRegistry.Register(this);
    }

    /// <summary>打开窗口。onReady 在窗口真正打开后回调；异步加载失败（地址未注册/资源加载失败/预制体缺组件）时回调 onFailed，
    /// 取消或过期（被新的 Open 取代）的请求不回调，并保证不会产生任何窗口副作用。</summary>
    public T Open<T>(object args = null, Action<T> onReady = null, Action onFailed = null) where T : UIWindow
    {
        string key = typeof(T).FullName;
        int version = BeginLoad(key);   // 本次请求的版本；同窗口旧的未完成请求立即过期
        // 互斥资格按请求发起顺序：同组后发请求一发起就作废先发的在途请求（不是「谁先加载完谁赢」）
        InvalidateEarlierExclusiveLoads(key);

        if (windowMap.TryGetValue(key, out var window))
        {
            CloseExclusivePeers(window);
            PlaceWindow(window);
            bool wasVisible = window.gameObject.activeSelf;
            window.gameObject.SetActive(true);

            if (!createdSet.Contains(key))
            {
                window.OnCreate(args);
                createdSet.Add(key);
            }

            window.OnOpen(args);
            UIAudioTrigger.Attach(window.gameObject);
            if (!wasVisible) PlayPanelSound(window, CommonAudioEvent.PanelOpen);
            onReady?.Invoke((T)window);
            return (T)window;
        }

        StartCoroutine(LoadAndOpenCoroutine<T>(args, onReady, onFailed, version));
        return null;
    }

    // ---- 在途请求版本：每个窗口同一时间只认最新一次 Open，旧请求（取消/重开/切面板）不产生任何副作用 ----
    private readonly Dictionary<string, int> _loadVersions = new Dictionary<string, int>();
    private int _nextLoadVersion;

    private int BeginLoad(string key)
    {
        int version = ++_nextLoadVersion;
        _loadVersions[key] = version;
        return version;
    }

    /// <summary>取消/过期统一用版本判断：Close 会 InvalidateLoad（换版本号），Open 会 BeginLoad（换版本号）。</summary>
    private bool IsLoadStale(string key, int version)
        => !_loadVersions.TryGetValue(key, out int current) || current != version;

    /// <summary>作废该窗口当前在途请求（Close 用）：换一个新版本号，所有旧请求立即过期。</summary>
    private void InvalidateLoad(string key)
    {
        _loadVersions[key] = ++_nextLoadVersion;
    }

    private void StoreWindowHandle(string key, AsyncOperationHandle<GameObject> handle)
    {
        if (_windowHandles.TryGetValue(key, out var old) && old.IsValid())
            Addressables.Release(old);
        _windowHandles[key] = handle;
    }

    private void ReleaseWindowHandle(string key)
    {
        if (_windowHandles.TryGetValue(key, out var handle))
        {
            _windowHandles.Remove(key);
            if (handle.IsValid())
                Addressables.Release(handle);
        }
    }

    /// <summary>每个请求自己持有一个加载句柄、自己只释放一次（不再共用 loadHandles 字典，避免键被提前移除后 KeyNotFoundException）。</summary>
    private static void ReleaseOwnHandle(AsyncOperationHandle<GameObject> handle)
    {
        if (handle.IsValid())
            Addressables.Release(handle);
    }

    private IEnumerator LoadAndOpenCoroutine<T>(object args, Action<T> onReady, Action onFailed, int version) where T : UIWindow
    {
        string key = typeof(T).FullName;

        if (IsLoadStale(key, version)) yield break;   // 打开后立刻被取消/取代

        if (!addressMap.TryGetValue(key, out var address))
        {
            Debug.LogError($"[UIManager] 未注册 Addressable 地址: {typeof(T).Name}");
            if (!IsLoadStale(key, version)) onFailed?.Invoke();
            yield break;
        }

        AsyncOperationHandle<GameObject> handle = Addressables.LoadAssetAsync<GameObject>(address);
        _inflightHandles[version] = handle;
        yield return handle;
        _inflightHandles.Remove(version);   // 只移除本次请求的登记，绝不碰其它（含后发请求）的登记

        // 取消或过期判断必须在任何窗口副作用（注册、关互斥窗口、实例化）之前；
        // 只释放自己的句柄，绝不修改其它请求的状态
        if (IsLoadStale(key, version))
        {
            ReleaseOwnHandle(handle);
            yield break;
        }

        if (handle.Status != AsyncOperationStatus.Succeeded)
        {
            Debug.LogError($"[UIManager] 加载失败: {address}");
            ReleaseOwnHandle(handle);
            if (!IsLoadStale(key, version)) onFailed?.Invoke();
            yield break;
        }

        var prefab = handle.Result;
        // 注意：不在这里释放句柄——使用结果期间（Instantiate、窗口存活）必须持有；窗口销毁时统一释放一次
        var instance = Instantiate(prefab, rootCanvas.transform, false);
        var window = instance.GetComponent<T>();

        if (window == null)
        {
            Debug.LogError($"[UIManager] 预制体上找不到 {typeof(T).Name} 组件: {address}");
            Destroy(instance);
            ReleaseOwnHandle(handle);
            if (!IsLoadStale(key, version)) onFailed?.Invoke();
            yield break;
        }

        windowMap[key] = window;
        CloseExclusivePeers(window);
        PlaceWindow(window);
        StoreWindowHandle(key, handle);

        window.gameObject.SetActive(true);

        if (!createdSet.Contains(key))
        {
            window.OnCreate(args);
            createdSet.Add(key);
        }

        window.OnOpen(args);
        UIAudioTrigger.Attach(window.gameObject);
        PlayPanelSound(window, CommonAudioEvent.PanelOpen);
        onReady?.Invoke(window);
    }

    public void Close<T>() where T : UIWindow
    {
        CloseInternal(typeof(T).FullName);
    }

    private void CloseInternal(string key)
    {
        if (!windowMap.TryGetValue(key, out var window))
        {
            InvalidateLoad(key);   // 取消：作废该窗口在途请求（不碰其它请求的状态）
            return;
        }

        bool wasVisible = window.gameObject.activeSelf;
        window.OnClose();
        if (wasVisible) PlayPanelSound(window, CommonAudioEvent.PanelClose);
        Destroy(window.gameObject);
        windowMap.Remove(key);
        createdSet.Remove(key);
        ReleaseWindowHandle(key);
    }

    /// <summary>
    /// 互斥组：关掉同组内其它已打开的窗口（后开的顶掉先开的）。
    /// 「先发请求被后发请求作废」在 Open 发起时由 InvalidateEarlierExclusiveLoads 完成；
    /// 这里只关已经显示出来的窗口，新窗口加载失败时不会误关旧窗口。
    /// 组名由 UIWindow.ExclusiveGroup 声明，空组不参与互斥。
    /// </summary>
    private void CloseExclusivePeers(UIWindow opening)
    {
        if (opening == null) return;
        string group = opening.ExclusiveGroup;
        if (string.IsNullOrEmpty(group)) return;

        foreach (var kvp in new List<KeyValuePair<string, UIWindow>>(windowMap))
        {
            var other = kvp.Value;
            if (other == null || other == opening) continue;
            if (other.ExclusiveGroup == group)
                CloseInternal(kvp.Key);
        }
    }

    /// <summary>
    /// 互斥组内「后发请求获胜」：本次 Open 一发起，就把同组其它窗口仍在途的请求作废。
    /// 必须在发起时做、不能在加载完成时做——否则后发请求若加载更慢，会被先发但先完成的请求顶掉。
    /// 只作废在途请求，不关闭已显示的旧窗口（那要等新窗口加载成功）。
    /// </summary>
    private void InvalidateEarlierExclusiveLoads(string key)
    {
        string group = ExclusiveGroupOfKey(key);
        if (string.IsNullOrEmpty(group)) return;

        foreach (var otherKey in new List<string>(_loadVersions.Keys))
        {
            if (otherKey == key) continue;
            if (ExclusiveGroupOfKey(otherKey) != group) continue;
            InvalidateLoad(otherKey);
        }
    }

    /// <summary>只读窗口类型的 ExclusiveGroup 常量：用未初始化实例读属性，不触发构造函数和 Unity 生命周期。</summary>
    private static string ExclusiveGroupOfKey(string key)
    {
        if (!windowTypes.TryGetValue(key, out var type)) return null;
        if (!typeof(UIWindow).IsAssignableFrom(type)) return null;
        var probe = (UIWindow)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(type);
        return probe.ExclusiveGroup;
    }

    public bool IsOpen<T>() where T : UIWindow
    {
        string key = typeof(T).FullName;
        return windowMap.TryGetValue(key, out var window) && window.gameObject.activeSelf;
    }

    public bool HasPopupOpen()
    {
        foreach (var kvp in windowMap)
        {
            var w = kvp.Value;
            if (w != null && w.gameObject.activeSelf && (int)w.Layer >= (int)UILayer.Popup)
                return true;
        }
        return false;
    }

    public void CloseTopmost()
    {
        UIWindow topmost = null;
        int topLayer = -1;

        foreach (var kvp in windowMap)
        {
            var w = kvp.Value;
            if (w != null && w.gameObject.activeSelf && (int)w.Layer > topLayer)
            {
                topmost = w;
                topLayer = (int)w.Layer;
            }
        }

        if (topmost != null)
        {
            topmost.OnClose();
            PlayPanelSound(topmost, CommonAudioEvent.PanelClose);
            Destroy(topmost.gameObject);
            foreach (var kvp in new List<KeyValuePair<string, UIWindow>>(windowMap))
            {
                if (kvp.Value == topmost)
                {
                    windowMap.Remove(kvp.Key);
                    createdSet.Remove(kvp.Key);
                    ReleaseWindowHandle(kvp.Key);
                }
            }
        }
    }

    public T Get<T>() where T : UIWindow
    {
        string key = typeof(T).FullName;

        if (windowMap.TryGetValue(key, out var window))
            return (T)window;
        return null;
    }

    /// <summary>面板开关音效：只在窗口实际可见状态变化时调用（调用方负责判断），
    /// 且窗口声明 PlaysPanelSound=false（如悬浮提示框）时静音。
    /// 打开时窗口可用 PanelOpenSfxId 覆盖通用 PanelOpen 音效（如任务面板的翻书声）。</summary>
    private static void PlayPanelSound(UIWindow window, CommonAudioEvent evt)
    {
        if (window == null || !window.PlaysPanelSound) return;
        if (evt == CommonAudioEvent.PanelOpen && window.PanelOpenSfxId > 0)
        {
            CommonAudio.PlayId(window.PanelOpenSfxId);
            return;
        }
        CommonAudio.Play(evt);
    }

    private void OnDestroy()
    {
        foreach (var kvp in windowMap)
        {
            if (kvp.Value != null)
            {
                kvp.Value.OnClose();
                Destroy(kvp.Value.gameObject);
            }
        }
        windowMap.Clear();
        createdSet.Clear();

        foreach (var kvp in _windowHandles)
        {
            if (kvp.Value.IsValid()) Addressables.Release(kvp.Value);
        }
        _windowHandles.Clear();
        foreach (var kvp in _inflightHandles)
        {
            if (kvp.Value.IsValid()) Addressables.Release(kvp.Value);
        }
        _inflightHandles.Clear();

        // 条件注销: 只有注册的是自己才删键（场景副本销毁不得删 DDO 实例的注册）
        if (ManagerRegistry.Get<UIManager>() == this)
            ManagerRegistry.Unregister<UIManager>();
    }

    private void PlaceWindow(UIWindow window)
    {
        if (rootCanvas == null) return;

        window.transform.SetParent(rootCanvas.transform, false);

        var canvas = window.GetComponent<Canvas>();
        if (canvas == null)
        {
            // 窗口根节点没有 Canvas 时补一个：UILayer 分级要靠每个窗口自己的 sortingOrder 落地，
            // 否则 sortingOrder 根本不会被设置，窗口前后关系全部由兄弟顺序（打开顺序）决定。
            // 子 Canvas 不接收鼠标事件、不需要 Scaler / Raycaster，缩放等一律继承外层根画布；
            // sortingLayer 必须跟根画布保持一致，否则排序会落到别的 sortingLayer 桶里。
            canvas = window.gameObject.AddComponent<Canvas>();
            canvas.renderMode = rootCanvas.renderMode;
            canvas.sortingLayerID = rootCanvas.sortingLayerID;
        }

        // 关键：子 Canvas 里的图形只归它自己的 GraphicRaycaster 管，父级 raycaster 看不到。
        // 不补这个，窗口内所有按钮都会失去点击（"开始游戏"点不动就是这个原因）。
        if (window.GetComponent<UnityEngine.UI.GraphicRaycaster>() == null)
            window.gameObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();

        canvas.overrideSorting = true;
        canvas.sortingOrder = (int)window.Layer;

        // UI 窗口内的 Animator 统一用独立时间：开背包/任务面板时 timeScale=0，
        // 默认 updateMode=Normal 会让 UI 动画冻住（MapPanel 的 head 也做了同样处理）
        var animators = window.GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] != null && animators[i].updateMode != AnimatorUpdateMode.UnscaledTime)
                animators[i].updateMode = AnimatorUpdateMode.UnscaledTime;
        }

        var rect = window.transform as RectTransform;
        if (rect != null)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }
    }
}
