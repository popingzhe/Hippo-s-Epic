using System;
using UnityEngine;

public class LoadingState : IGameState
{
    private readonly GameApp app;
    private readonly string sceneName;
    private readonly Func<IGameState> nextStateFactory;
    private readonly Action _onReady;
    private UIManager _ui;
    private SceneController _scene;
    private InputManager _inputManager;

    private readonly IGameState _fallback;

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
        if (_inputManager != null)
            _inputManager.DisableAll();

        _ui.Open<LoadingPanel>(
            onReady: panel =>
            {
                _scene.LoadScene(
                    sceneName,
                    progress =>
                    {
                        if (panel != null)
                            panel.SetProgress(progress);
                    },
                    ok =>
                    {
                        if (ok)
                        {
                            app.StateMachine.ChangeState(nextStateFactory());
                            _onReady?.Invoke();
                            return;
                        }
                        Recover("场景加载失败");
                    });
            },
            onFailed: () => Recover("LoadingPanel 加载失败"));
    }

    /// <summary>两条失败路径（LoadingPanel 加载失败 / 场景加载失败）共用恢复：
    /// 不切目标状态、不播成功回调，回上一状态或解除输入锁定，允许重试。</summary>
    private void Recover(string reason)
    {
        Debug.LogError($"[LoadingState] {reason}: {sceneName}");
        if (_fallback != null)
        {
            app.StateMachine.ChangeState(_fallback);
            return;
        }
        if (_ui != null) _ui.Close<LoadingPanel>();
        if (_inputManager != null) _inputManager.EnablePlayerAndUI();
    }

    public void Exit()
    {
        _ui.Close<LoadingPanel>();
    }

    public void Update()
    {
    }
}
