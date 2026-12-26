using UnityEngine;
using UnityEngine.SceneManagement;

public class MainMenuState : IGameState
{
    private readonly GameApp app;
    private UIManager _ui;
    private AudioManager _audio;

    public MainMenuState(GameApp app)
    {
        this.app = app;
        _ui = ManagerRegistry.Get<UIManager>();
        _audio = ManagerRegistry.Get<AudioManager>();
    }

    public void Enter()
    {
        _ui.Close<LoadingPanel>();

        _ui.Open<MainMenuPanel>();
        SceneBGMController.OnSceneEntered(SceneManager.GetActiveScene().name);   // 主菜单音乐（场景表 bgmId）
    }

    public void Exit()
    {
        _ui.Close<MainMenuPanel>();
    }

    public void Update()
    {
    }
}
