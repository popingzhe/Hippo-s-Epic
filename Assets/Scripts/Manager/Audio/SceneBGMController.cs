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

    public static void OnSceneEntered(string sceneName)
    {
        Coordinator.OnSceneEntered(sceneName);
        // 主菜单等无地图场景：淡出环境底噪（BGM 由 Coordinator 管）
        AudioManager audio = GetAudio();
        if (audio != null) audio.FadeOutAmbience();
    }

    public static void OnMapLoaded(string sceneName, string mapName, int mapOverrideId)
    {
        Coordinator.OnMapLoaded(sceneName, mapName, mapOverrideId);
        // 环境底噪独立于 BGM：不受 BGM 覆盖值 / 是否同曲影响，始终按场景+地图应用
        AudioManager audio = GetAudio();
        if (audio != null) audio.ApplyMapAmbience(sceneName, mapName);
    }

    public static void OnBattleStarted(string currentMapName) => Coordinator.OnBattleStarted(currentMapName);

    public static void OnBattleSceneEntered(string battleSceneName)
    {
        Coordinator.OnBattleSceneEntered(battleSceneName);
        // 战斗场景播放战斗音乐：淡出地图环境底噪
        AudioManager audio = GetAudio();
        if (audio != null) audio.FadeOutAmbience();
    }

    /// <summary>
    /// 战斗结束、开始返回地图：之后地图加载完成会恢复原音乐与进度。
    /// 无 SceneController 时原地战斗（战斗场景名即原场景，CurrentMap 已置空），
    /// 不会再有 OnMapLoaded，此时直接按战斗记忆恢复地图环境底噪；常规跨场景战斗仍等 OnMapLoaded。
    /// </summary>
    public static void OnBattleEnded()
    {
        SceneBgmCoordinator coordinator = Coordinator;
        bool restoreAmbienceInPlace =
            coordinator.InBattle && coordinator.HasBattleMemory &&
            !string.IsNullOrEmpty(coordinator.BattleReturnScene) &&
            !string.IsNullOrEmpty(coordinator.BattleReturnMap) &&
            coordinator.CurrentScene == coordinator.BattleReturnScene &&
            coordinator.CurrentMap == null;

        coordinator.OnBattleEnded();

        if (!restoreAmbienceInPlace) return;
        AudioManager audio = GetAudio();
        if (audio != null)
            audio.ApplyMapAmbience(coordinator.BattleReturnScene, coordinator.BattleReturnMap);
    }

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
