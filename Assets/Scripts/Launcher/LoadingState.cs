using System;
using System.Collections;
using UnityEngine;

public class LoadingState : IGameState
{
    private const float LevelReadyTimeoutSeconds = 2f;

    private readonly GameApp app;
    private readonly string sceneName;
    private readonly Func<IGameState> nextStateFactory;
    private readonly Action _onReady;
    private UIManager _ui;
    private SceneController _scene;
    private InputManager _inputManager;

    private readonly IGameState _fallback;

    private int _requestVersion;
    private bool _active;
    private bool _entered;
    private bool _exited;
    private bool _hasPanel;
    private LoadingPanel _panel;

    public LoadingState(GameApp app, string sceneName, Func<IGameState> nextStateFactory,
        Action onReady = null, IGameState fallbackState = null)
    {
        this.app = app;
        this.sceneName = sceneName;
        this.nextStateFactory = nextStateFactory;
        _onReady = onReady;
        _fallback = fallbackState;
        _ui = ManagerRegistry.Get<UIManager>();
        _scene = ManagerRegistry.Get<SceneController>();
        _inputManager = ManagerRegistry.Get<InputManager>();
    }

    public void Enter()
    {
        _entered = true;
        _exited = false;
        _active = true;
        _hasPanel = false;
        _panel = null;
        int version = ++_requestVersion;

        if (_inputManager != null)
            _inputManager.DisableAll();

        if (_ui == null)
        {
            Recover("LoadingPanel 加载失败");
            return;
        }

        _ui.Open<LoadingPanel>(
            onReady: panel =>
            {
                if (!IsCurrent(version)) return;
                _panel = panel;
                _hasPanel = true;
                _ui.StartCoroutine(RunFlow(version, panel));
            },
            onFailed: () =>
            {
                if (!IsCurrent(version)) return;
                Recover("LoadingPanel 加载失败");
            });
    }

    private IEnumerator RunFlow(int version, LoadingPanel panel)
    {
        // 1) 等整组渐入到完全不透明（全黑）
        while (IsCurrent(version) && panel != null && !panel.IsFullyOpaque)
            yield return null;
        if (!IsCurrent(version)) yield break;
        if (panel == null)
        {
            RecoverIfCurrent(version, "LoadingPanel 加载失败");
            yield break;
        }

        // 2) 全黑至少完整显示一帧，再开始加载场景
        yield return null;
        if (!IsCurrent(version)) yield break;

        if (_scene == null)
        {
            RecoverIfCurrent(version, "场景加载失败");
            yield break;
        }

        bool callbackFired = false;
        bool loaded = false;
        bool loadOk = false;
        _scene.LoadScene(sceneName, null, ok =>
        {
            if (callbackFired) return;
            callbackFired = true;
            loaded = true;
            loadOk = ok;
        });

        while (IsCurrent(version) && !loaded)
            yield return null;
        if (!IsCurrent(version)) yield break;
        if (!loadOk)
        {
            RecoverIfCurrent(version, "场景加载失败");
            yield break;
        }

        IGameState next = nextStateFactory != null ? nextStateFactory() : null;
        if (next == null)
        {
            RecoverIfCurrent(version, "目标状态为空");
            yield break;
        }

        if (next is MainMenuState)
        {
            // 主菜单场景底色是蓝色，菜单又要进 MainMenuState 才异步打开：
            // 保持全黑，让转圈先淡走，再由 ScreenBlackout 一直等到菜单真正打开后交给菜单自身渐亮。
            yield return null;
            if (!IsCurrent(version)) yield break;

            if (panel != null) panel.BeginSpinnerFadeOut();
            while (IsCurrent(version) && panel != null && !panel.IsSpinnerGone)
                yield return null;
            if (!IsCurrent(version)) yield break;

            ScreenBlackout.Hold(
                () => _ui != null && _ui.IsOpen<MainMenuPanel>(),
                0.01f,
                4f);

            FinishTo(next);
            yield break;
        }

        // 3) 普通场景激活后至少等一帧；有 LevelController 时等玩家/地图初始化（有上限，不死等）
        yield return null;
        if (!IsCurrent(version)) yield break;

        float deadline = Time.unscaledTime + LevelReadyTimeoutSeconds;
        while (IsCurrent(version) && !IsLevelReady() && Time.unscaledTime < deadline)
            yield return null;
        if (!IsCurrent(version)) yield break;

        // 4) 整组约 0.35s 渐出，完全透明后再交接状态
        if (panel != null) panel.BeginFadeOut();
        while (IsCurrent(version) && panel != null && !panel.IsFullyTransparent)
            yield return null;
        if (!IsCurrent(version)) yield break;

        FinishTo(next);
    }

    private void FinishTo(IGameState next)
    {
        app.StateMachine.ChangeState(next);
        _onReady?.Invoke();
    }

    private static bool IsLevelReady()
    {
        LevelController level = LevelController.Instance;
        if (level == null) return true;
        return level.PlayerCharacter != null
               && level.MapManager != null
               && level.MapManager.CurrentMap != null;
    }

    private bool IsCurrent(int version)
    {
        return _active && _requestVersion == version;
    }

    private void RecoverIfCurrent(int version, string reason)
    {
        if (!IsCurrent(version)) return;
        Recover(reason);
    }

    /// <summary>两条失败路径（LoadingPanel 加载失败 / 场景加载失败）共用恢复：
    /// 不切目标状态、不播成功回调，回上一状态或解除输入锁定，允许重试。</summary>
    private void Recover(string reason)
    {
        Debug.LogError($"[LoadingState] {reason}: {sceneName}");
        _active = false;
        _requestVersion++;
        if (_fallback != null)
        {
            app.StateMachine.ChangeState(_fallback);
            return;
        }
        CloseOwnPanel();
        if (_inputManager != null) _inputManager.EnablePlayerAndUI();
    }

    private void CloseOwnPanel()
    {
        if (_ui == null || !_hasPanel) return;
        if (ReferenceEquals(_ui.Get<LoadingPanel>(), _panel))
            _ui.Close<LoadingPanel>();
    }

    public void Exit()
    {
        if (!_entered || _exited) return;
        _exited = true;
        bool hadPanel = _hasPanel;
        LoadingPanel panel = _panel;
        _active = false;
        _requestVersion++;
        _hasPanel = false;
        _panel = null;

        if (_ui == null) return;
        if (!hadPanel)
        {
            // 面板可能仍在异步加载中：作废本次在途请求
            _ui.Close<LoadingPanel>();
            return;
        }
        if (ReferenceEquals(_ui.Get<LoadingPanel>(), panel))
            _ui.Close<LoadingPanel>();
    }

    public void Update()
    {
    }
}
