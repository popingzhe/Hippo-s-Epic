using System;
using UnityEngine;

/// <summary>
/// 主菜单窗口。界面由 MainMenuPsdBuilder 按 PSD「菜单界面」的图层组生成（每个组一个模块），
/// 表现（拳头跟随/击飞/掉落/黑屏）在 PunchMenuController，这里只负责各功能的实际执行。
/// </summary>
public class MainMenuPanel : UIWindow
{
    [SerializeField] private PunchMenuController punchMenu;

    public override void OnOpen(object args)
    {
        if (punchMenu == null) punchMenu = GetComponent<PunchMenuController>();
        if (punchMenu != null)
        {
            punchMenu.Bind(this);
            punchMenu.ResetMenu(true);
        }
    }

    /// <summary>有弹窗（如音量设置）盖在菜单上时，菜单不响应键盘。</summary>
    public bool IsInputBlocked()
    {
        return ManagerRegistry.TryGet<UIManager>(out var ui) && ui != null && ui.HasPopupOpen();
    }

    /// <summary>该功能当前能否使用（不能用的模块置灰，点击只会抖一下）。</summary>
    public bool IsActionAvailable(MainMenuAction action)
    {
        switch (action)
        {
            case MainMenuAction.NewGame:
            case MainMenuAction.Settings:
            case MainMenuAction.Quit:
            case MainMenuAction.Credits:
                return true;
            case MainMenuAction.Continue:
            case MainMenuAction.LoadGame:
                return SaveManager.Instance.HasSaveFile;
            default:
                return false;
        }
    }

    /// <summary>
    /// 黑屏结束后执行功能。返回 true 表示功能接管了画面（切场景/退出），菜单不用复位；
    /// 返回 false（设置、执行失败等）由 PunchMenuController 在黑屏下复位菜单再亮起。
    /// </summary>
    public bool ExecuteAction(MainMenuAction action)
    {
        switch (action)
        {
            case MainMenuAction.NewGame:
                return StartNewGame();
            case MainMenuAction.Continue:
                return ContinueGame();
            case MainMenuAction.LoadGame:
                return LoadGame();
            case MainMenuAction.Settings:
                OnClickSettings();
                return false;
            case MainMenuAction.Quit:
                OnClickQuit();
                return true;
            case MainMenuAction.Credits:
                Debug.Log("[MainMenu] 制作人名单面板暂未制作");
                return false;
            default:
                return false;
        }
    }

    // ---- 按钮入口（保持 void，方便 UnityEvent 直接绑定） ----

    public void OnClickStart() { StartNewGame(); }
    public void OnClickContinue() { ContinueGame(); }
    public void OnClickLoad() { LoadGame(); }

    /// <summary>主菜单的设置入口，打开音量设置面板（音乐/音效独立调节）。</summary>
    public void OnClickSettings()
    {
        if (ManagerRegistry.TryGet<UIManager>(out var ui) && ui != null)
            ui.Open<AudioSettingsPanel>();
    }

    public void OnClickQuit()
    {
        Application.Quit();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    // ---- 功能实现 ----

    /// <summary>开始新人生：进入起始地图（与原主菜单「开始游戏」一致）。</summary>
    private bool StartNewGame()
    {
        var app = GameApp.Instance;
        if (app == null) return false;
        HoldBlackUntilLoading();
        app.StartGame(app.StartMap);
        return true;
    }

    /// <summary>继续人生：用启动时已读入的存档，回到存档所在地图。</summary>
    private bool ContinueGame()
    {
        var app = GameApp.Instance;
        if (app == null) return false;
        HoldBlackUntilLoading();
        app.GoToMap(ResolveSavedMap(app));
        return true;
    }

    /// <summary>加载文件：重新从磁盘读取存档后进入存档地图（以后有存档栏位面板时改成在这里打开面板）。</summary>
    private bool LoadGame()
    {
        var app = GameApp.Instance;
        if (app == null || !SaveManager.Instance.HasSaveFile) return false;
        SaveManager.Instance.Load();
        HoldBlackUntilLoading();
        app.GoToMap(ResolveSavedMap(app));
        return true;
    }

    private static SceneMapId ResolveSavedMap(GameApp app)
    {
        int id = SaveManager.Instance.CurrentMapId;
        return Enum.IsDefined(typeof(SceneMapId), id) ? (SceneMapId)id : app.StartMap;
    }

    /// <summary>菜单关闭到 LoadingPanel 出来之间保持全黑，避免闪一下场景底色。</summary>
    private static void HoldBlackUntilLoading()
    {
        ScreenBlackout.Hold(() =>
        {
            var app = GameApp.Instance;
            if (app == null) return true;
            if (ManagerRegistry.TryGet<UIManager>(out var ui) && ui != null && ui.IsOpen<LoadingPanel>())
            {
                var loading = ui.Get<LoadingPanel>();
                if (loading != null && loading.IsFullyOpaque) return true;
            }
            return app.StateMachine != null
                   && !(app.StateMachine.Current is MainMenuState)
                   && !(app.StateMachine.Current is LoadingState);
        });
    }

#if UNITY_EDITOR
    public void EditorSetup(PunchMenuController controller)
    {
        punchMenu = controller;
    }
#endif
}
