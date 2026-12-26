using System;
using System.Collections.Generic;
using UnityEngine;

public class GameplayState : IGameState
{
    private readonly GameApp app;
    private UIManager _ui;
    private AudioManager _audio;
    private InputManager _inputManager;

    public GameplayState(GameApp app)
    {
        this.app = app;
        _ui = ManagerRegistry.Get<UIManager>();
        _audio = ManagerRegistry.Get<AudioManager>();
        _inputManager = ManagerRegistry.Get<InputManager>();
    }

    public void Enter()
    {
        Time.timeScale = 1f;

        _ui.Close<LoadingPanel>();
        _ui.Close<MainMenuPanel>();
        _ui.Open<MainPanelController>();

        // 探索地图的 BGM 不在这里播：MapManager.LoadMap 成功后按「场景默认 + 地图覆盖」解析
        // （含同场景切地图；跨场景切地图也等目标地图就绪后再解析）

        if (_inputManager != null)
            _inputManager.EnablePlayerAndUI();
    }

    public void Exit()
    {
        // 离开状态：作废所有在途加载请求，清空等待回调（它们的成功/失败都不能再影响状态）
        _bagOpenSeq++;
        _taskOpenSeq++;
        _bagReadyCallbacks.Clear();
        _taskReadyCallbacks.Clear();

        if (_bagOpen)
        {
            _bagOpen = false;
            Time.timeScale = 1f;
            _ui.Close<BagPanel>();
        }
        if (_taskOpen)
        {
            _taskOpen = false;
            Time.timeScale = 1f;
            _ui.Close<TaskPanel>();
        }
    }

    private bool _bagOpen;
    private bool _taskOpen;

    public void Update()
    {
        if (_inputManager == null) return;

        if (_bagOpen)
        {
            if (_inputManager.GameInput.UI.Cancel.WasPressedThisFrame())
            {
                if (_ui.HasPopupOpen())
                    _ui.CloseTopmost();
                else
                    CloseBag();
            }
            else if (_inputManager.GameInput.UI.Bag.WasPressedThisFrame())
            {
                CloseBag();
            }
            return;
        }

        if (_taskOpen)
        {
            if (_inputManager.GameInput.UI.Cancel.WasPressedThisFrame())
            {
                CloseTask();
            }
            else if (_inputManager.GameInput.UI.Task.WasPressedThisFrame())
            {
                CloseTask();
            }
            return;
        }

        if (_inputManager.GameInput.Player.Pause.WasPressedThisFrame())
        {
            app.TogglePause();
        }

        if (_inputManager.GameInput.UI.Bag.WasPressedThisFrame())
        {
            OpenBag();
        }
        else if (_inputManager.GameInput.UI.Task.WasPressedThisFrame())
        {
            OpenTask();
        }
        else if (_inputManager.GameInput.UI.Cancel.WasPressedThisFrame())
        {
            _ui.CloseTopmost();
        }
    }

    private readonly List<Action> _bagReadyCallbacks = new List<Action>();
    private readonly List<Action> _taskReadyCallbacks = new List<Action>();
    private int _bagOpenSeq;    // 请求版本号：关闭/重开就失效，过期请求的完成/失败回调不能影响当前状态
    private int _taskOpenSeq;

    private void OpenBag()
    {
        _bagOpen = true;
        int seq = ++_bagOpenSeq;
        Time.timeScale = 0f;
        _inputManager.DisablePlayer();
        _inputManager.EnableUI();
        _ui.Open<BagPanel>(null,
            _ => { if (seq == _bagOpenSeq && _bagOpen) FlushReadyCallbacks(_bagReadyCallbacks); },
            () => OnBagOpenFailed(seq));
    }

    /// <summary>背包面板异步加载失败：恢复暂停/输入状态、清空等待回调（旧回调不能在下一次成功时补响），允许重试。
    /// 过期请求（已被关闭/切换面板）的失败回调直接忽略，不能破坏当前面板的暂停状态。</summary>
    private void OnBagOpenFailed(int seq)
    {
        if (seq != _bagOpenSeq || !_bagOpen) return;
        _bagOpen = false;
        _bagReadyCallbacks.Clear();
        Time.timeScale = 1f;
        if (_inputManager != null) _inputManager.EnablePlayerAndUI();
    }

    private static void FlushReadyCallbacks(List<Action> callbacks)
    {
        if (callbacks.Count == 0) return;
        var pending = callbacks.ToArray();
        callbacks.Clear();
        for (int i = 0; i < pending.Length; i++) pending[i]?.Invoke();
    }

    private void CloseBag()
    {
        _bagOpen = false;
        _bagOpenSeq++;              // 作废在途请求
        _bagReadyCallbacks.Clear();   // 取消/关闭：排队中的「已打开」回调不触发
        Time.timeScale = 1f;
        _inputManager.EnablePlayerAndUI();
        _ui.Close<UseItemTip>();
        _ui.Close<BagPanel>();
    }

    public static void CloseBagIfOpen()
    {
        var app = GameApp.Instance;
        if (app != null && app.StateMachine.Current is GameplayState gs && gs._bagOpen)
            gs.CloseBag();
    }

    public void OpenBagPublic(Action onReady = null)
    {
        if (_taskOpen) CloseTask();     // 互斥：任务面板先关（其后 OpenBag 会重新设 timeScale/输入，幂等）
        if (!_bagOpen)
        {
            if (onReady != null) _bagReadyCallbacks.Add(onReady);
            OpenBag();
        }
        else if (_ui.IsOpen<BagPanel>())
        {
            onReady?.Invoke();          // 已经真正可见 = 已就绪
        }
        else if (onReady != null)
        {
            _bagReadyCallbacks.Add(onReady);   // 加载中：排队，等真正打开才回调（取消/失败不回调）
        }
    }

    public void OpenTaskPublic(Action onReady = null)
    {
        if (_bagOpen) CloseBag();       // 互斥：背包先关
        if (!_taskOpen)
        {
            if (onReady != null) _taskReadyCallbacks.Add(onReady);
            OpenTask();
        }
        else if (_ui.IsOpen<TaskPanel>())
        {
            onReady?.Invoke();
        }
        else if (onReady != null)
        {
            _taskReadyCallbacks.Add(onReady);
        }
    }

    private void OpenTask()
    {
        _taskOpen = true;
        int seq = ++_taskOpenSeq;
        Time.timeScale = 0f;
        _inputManager.DisablePlayer();
        _inputManager.EnableUI();
        _ui.Open<TaskPanel>(null,
            _ => { if (seq == _taskOpenSeq && _taskOpen) FlushReadyCallbacks(_taskReadyCallbacks); },
            () => OnTaskOpenFailed(seq));
    }

    private void OnTaskOpenFailed(int seq)
    {
        if (seq != _taskOpenSeq || !_taskOpen) return;
        _taskOpen = false;
        _taskReadyCallbacks.Clear();
        Time.timeScale = 1f;
        if (_inputManager != null) _inputManager.EnablePlayerAndUI();
    }

    private void CloseTask()
    {
        _taskOpen = false;
        _taskOpenSeq++;             // 作废在途请求
        _taskReadyCallbacks.Clear();
        Time.timeScale = 1f;
        _inputManager.EnablePlayerAndUI();
        _ui.Close<TaskPanel>();
    }

    public static void CloseTaskIfOpen()
    {
        var app = GameApp.Instance;
        if (app != null && app.StateMachine.Current is GameplayState gs && gs._taskOpen)
            gs.CloseTask();
    }
}
