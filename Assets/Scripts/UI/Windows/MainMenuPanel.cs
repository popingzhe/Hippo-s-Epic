using UnityEngine;

public class MainMenuPanel : UIWindow
{
    public void OnClickStart()
    {
        GameApp.Instance.StartGame(GameApp.Instance.StartMap);
    }

    /// <summary>P7：主菜单的设置入口，打开音量设置面板（音乐/音效独立调节）。</summary>
    public void OnClickSettings()
    {
        if (ManagerRegistry.TryGet<UIManager>(out var ui) && ui != null)
            ui.Open<AudioSettingsPanel>();
    }

    public void OnClickQuit()
    {
        Application.Quit();
    }
}