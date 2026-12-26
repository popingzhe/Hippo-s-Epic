using System;

/// <summary>场景默认 BGM + 地图覆盖 的最终编号解析规则。</summary>
public static class SceneBgmRules
{
    public const int MapInherit = 0;   // 继承场景默认
    public const int MapMute = -1;     // 当前地图静音

    public static int Resolve(int sceneBgmId, int mapOverrideId)
    {
        if (mapOverrideId == MapMute) return 0;
        if (mapOverrideId > 0) return mapOverrideId;
        if (mapOverrideId < 0) return 0;               // 其它负数一律按静音
        return sceneBgmId > 0 ? sceneBgmId : 0;        // 0 = 无场景默认音乐
    }
}

/// <summary>
/// 场景/地图/战斗 BGM 状态机（纯逻辑，依赖注入，便于 EditMode 单测）。
/// 判定一律读 AudioManager 的**实际**播放编号/进度（不缓存「我以为在播」）。
/// 真实接线见 SceneBGMController。
/// </summary>
public sealed class SceneBgmCoordinator
{
    private readonly Func<string, int> _sceneBgmLookup;
    private readonly Func<int> _getActualBgmId;
    private readonly Func<double> _getBgmPosition;
    private readonly Action<int, double> _playBgm;
    private readonly Action _stopBgm;

    public string CurrentScene { get; private set; }
    public string CurrentMap { get; private set; }
    public bool InBattle { get; private set; }
    public bool HasBattleMemory => _hasBattleMemory;
    public string BattleReturnScene => _returnScene;
    public string BattleReturnMap => _returnMap;

    /// <summary>实际播放中的 BGM 编号（0 = 无 / 静音）。</summary>
    public int CurrentBgmId => _getActualBgmId();

    private bool _hasBattleMemory;
    private int _returnBgmId;
    private double _returnSeconds;
    private string _returnScene;
    private string _returnMap;

    public SceneBgmCoordinator(Func<string, int> sceneBgmLookup, Func<int> getActualBgmId,
        Func<double> getBgmPosition, Action<int, double> playBgm, Action stopBgm)
    {
        _sceneBgmLookup = sceneBgmLookup ?? (_ => 0);
        _getActualBgmId = getActualBgmId ?? (() => 0);
        _getBgmPosition = getBgmPosition ?? (() => 0.0);
        _playBgm = playBgm ?? ((_, __) => { });
        _stopBgm = stopBgm ?? (() => { });
    }

    /// <summary>进入没有地图概念的场景（主菜单等）：场景默认音乐。</summary>
    public void OnSceneEntered(string sceneName)
    {
        CurrentScene = sceneName;
        CurrentMap = null;
        Apply(SceneBgmRules.Resolve(Lookup(sceneName), SceneBgmRules.MapInherit));
    }

    /// <summary>地图加载完成（MapManager.LoadMap 成功出口）：场景默认 + 地图覆盖。</summary>
    public void OnMapLoaded(string sceneName, string mapName, int mapOverrideId)
    {
        CurrentScene = sceneName;
        CurrentMap = mapName;
        Apply(SceneBgmRules.Resolve(Lookup(sceneName), mapOverrideId));
    }

    /// <summary>进入战斗：记录原 BGM、进度与原场景/地图（回程只认同一处）。</summary>
    public void OnBattleStarted(string currentMapName)
    {
        if (InBattle) return;
        InBattle = true;
        _returnBgmId = _getActualBgmId();
        _returnSeconds = _getBgmPosition();
        _returnScene = CurrentScene;
        _returnMap = currentMapName;
        _hasBattleMemory = true;
    }

    /// <summary>战斗场景就绪：播放战斗场景的默认音乐（不看地图覆盖）。</summary>
    public void OnBattleSceneEntered(string battleSceneName)
    {
        InBattle = true;
        CurrentScene = battleSceneName;
        CurrentMap = null;
        Apply(SceneBgmRules.Resolve(Lookup(battleSceneName), SceneBgmRules.MapInherit));
    }

    /// <summary>进入战斗失败（场景加载失败等）：撤销 OnBattleStarted 记下的战斗记忆，回非战斗状态。</summary>
    public void OnBattleAborted()
    {
        InBattle = false;
        _hasBattleMemory = false;
        _returnBgmId = 0;
        _returnSeconds = 0.0;
        _returnScene = null;
        _returnMap = null;
    }

    /// <summary>战斗结束、开始返回地图：之后地图加载完成会恢复原音乐与进度。</summary>
    public void OnBattleEnded()
    {
        InBattle = false;
    }

    private int Lookup(string sceneName)
    {
        return string.IsNullOrEmpty(sceneName) ? 0 : _sceneBgmLookup(sceneName);
    }

    private void Apply(int finalId)
    {
        // 战斗记忆只消费一次；只有「原场景 + 原地图 + 原音乐编号」全匹配才恢复进度
        double startSeconds = 0.0;
        if (_hasBattleMemory && !InBattle)
        {
            _hasBattleMemory = false;
            if (finalId > 0 && finalId == _returnBgmId
                && CurrentScene == _returnScene && CurrentMap == _returnMap
                && _returnSeconds > 0.01)
            {
                startSeconds = _returnSeconds;
            }
        }

        if (finalId <= 0)
        {
            // 总是下发 StopBGM：取消在途加载 / 作废淡出队列（不能在「实际播放=0」时跳过）
            _stopBgm();
            return;
        }

        // 不在这里按「实际播放编号」提前返回：
        // 取消在途加载、作废淡出队列、同号不重播，统一交给 AudioManager 处理
        _playBgm(finalId, startSeconds);
    }
}
