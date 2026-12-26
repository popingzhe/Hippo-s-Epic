using UnityEngine.SceneManagement;

/// <summary>
/// 场景/地图/战斗 BGM 接线层：把 SceneBgmCoordinator 接到真实 AudioManager、Luban 场景表。
/// 调用点：MainMenuState.Enter / MapManager.LoadMap 成功出口 / GameApp 战斗进出。
/// </summary>
public static class SceneBGMController
{
    private static SceneBgmCoordinator _coordinator;

    private static SceneBgmCoordinator Coordinator =>
        _coordinator ?? (_coordinator = new SceneBgmCoordinator(
            LookupSceneBgm, GetActualBgmId, GetPosition, PlayBgm, StopBgm));

    public static int CurrentBgmId => Coordinator.CurrentBgmId;
    public static bool InBattle => Coordinator.InBattle;
    public static string BattleReturnMap => Coordinator.BattleReturnMap;

    /// <summary>场景重载 / 测试隔离用：丢弃状态机（不清 AudioManager 播放）。</summary>
    public static void ResetState()
    {
        _coordinator = null;
    }

    public static void OnSceneEntered(string sceneName) => Coordinator.OnSceneEntered(sceneName);

    public static void OnMapLoaded(string sceneName, string mapName, int mapOverrideId) =>
        Coordinator.OnMapLoaded(sceneName, mapName, mapOverrideId);

    public static void OnBattleStarted(string currentMapName) => Coordinator.OnBattleStarted(currentMapName);

    public static void OnBattleSceneEntered(string battleSceneName) =>
        Coordinator.OnBattleSceneEntered(battleSceneName);

    public static void OnBattleEnded() => Coordinator.OnBattleEnded();

    /// <summary>进入战斗失败（如战斗场景加载失败）：撤销战斗记忆，避免之后错误恢复。</summary>
    public static void OnBattleAborted() => Coordinator.OnBattleAborted();

    /// <summary>当前活动场景名（Unity 场景）。</summary>
    public static string ActiveSceneName => SceneManager.GetActiveScene().name;

    private static AudioManager GetAudio()
    {
        return ManagerRegistry.TryGet<AudioManager>(out AudioManager audio) ? audio : null;
    }

    private static int LookupSceneBgm(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return 0;
        if (!ManagerRegistry.TryGet<DataTableManager>(out DataTableManager dtm) || dtm == null || dtm.Tables == null)
            return 0;

        var scenes = dtm.Tables.TbScene?.DataList;
        if (scenes == null) return 0;

        for (int i = 0; i < scenes.Count; i++)
        {
            if (scenes[i] != null && scenes[i].Name == sceneName)
                return scenes[i].BgmId;
        }
        return 0;
    }

    private static int GetActualBgmId()
    {
        AudioManager audio = GetAudio();
        return audio != null ? audio.CurrentBgmId : 0;
    }

    private static double GetPosition()
    {
        AudioManager audio = GetAudio();
        return audio != null ? audio.CurrentBgmPositionSeconds : 0.0;
    }

    private static void PlayBgm(int id, double startSeconds)
    {
        AudioManager audio = GetAudio();
        if (audio == null) return;
        if (startSeconds > 0.01) audio.PlayBGM(id, startSeconds);
        else audio.PlayBGM(id);
    }

    private static void StopBgm()
    {
        AudioManager audio = GetAudio();
        if (audio != null) audio.StopBGM();
    }
}
