using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// P4 场景/地图/战斗 BGM 规则：
/// - 场景继承：地图覆盖 0 时用场景表 bgmId
/// - 地图覆盖：override>0 覆盖场景默认
/// - 强制静音：override=-1 → 停止 BGM(0)
/// - 战斗往返：进入战斗记录原音乐/进度/场景/地图；只有回原场景原地图才恢复进度
/// - 判定读「实际播放」：请求未成功时重复请求不会被同号拦截
/// </summary>
class SceneBgmTests
{
    private sealed class Harness
    {
        public readonly Dictionary<string, int> SceneBgm = new Dictionary<string, int>
        {
            { "Scene_Staff_Lounge", 10001 },
            { "Scene_Battle", 10003 },     // BGM 区间是 10001–19999；40001 是战斗音效区间
            { "Scene_Init", 10009 },
        };

        public readonly List<(int id, double start)> Plays = new List<(int, double)>();
        public int Stops;
        public int ActualId;        // 模拟 AudioManager.CurrentBgmId（实际在播）
        public double Position;     // 模拟 AudioManager.CurrentBgmPositionSeconds
        public bool PlaySucceeds = true;
        public SceneBgmCoordinator Coord;

        public Harness()
        {
            Coord = new SceneBgmCoordinator(
                name => SceneBgm.TryGetValue(name, out int id) ? id : 0,
                () => ActualId,
                () => Position,
                (id, start) =>
                {
                    if (id == ActualId) return;     // AudioManager 行为：同号不重播
                    Plays.Add((id, start));
                    if (PlaySucceeds) { ActualId = id; Position = start; }
                },
                () => { Stops++; ActualId = 0; Position = 0; });
        }

        public (int, double) Last => Plays[Plays.Count - 1];
    }

    [Test]
    public void Resolve_Rules()
    {
        Assert.AreEqual(10001, SceneBgmRules.Resolve(10001, 0), "0 = 继承场景默认");
        Assert.AreEqual(10002, SceneBgmRules.Resolve(10001, 10002), ">0 = 地图覆盖");
        Assert.AreEqual(0, SceneBgmRules.Resolve(10001, -1), "-1 = 强制静音");
        Assert.AreEqual(0, SceneBgmRules.Resolve(0, 0), "场景无默认音乐");
        Assert.AreEqual(0, SceneBgmRules.Resolve(0, -3), "其它负数按静音");
    }

    [Test]
    public void SceneInherit_PlaysSceneTableBgm_AndMapWithOverride0KeepsIt()
    {
        Harness h = new Harness();

        h.Coord.OnSceneEntered("Scene_Staff_Lounge");
        Assert.AreEqual(10001, h.Coord.CurrentBgmId);
        Assert.AreEqual(1, h.Plays.Count);
        Assert.AreEqual(10001, h.Last.Item1);
        Assert.AreEqual(0.0, h.Last.Item2);

        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", SceneBgmRules.MapInherit);
        Assert.AreEqual(10001, h.Coord.CurrentBgmId);
        Assert.AreEqual(1, h.Plays.Count, "同号不重播（保持进度）");
    }

    [Test]
    public void MapOverride_ReplacesSceneBgm_ThenSwitchingBackRestoresSceneBgm()
    {
        Harness h = new Harness();
        h.Coord.OnSceneEntered("Scene_Staff_Lounge");

        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Underground Boxing Gym", 10002);
        Assert.AreEqual(10002, h.Coord.CurrentBgmId);
        Assert.AreEqual(10002, h.Last.Item1);

        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(10001, h.Coord.CurrentBgmId);
        Assert.AreEqual(10001, h.Last.Item1);
    }

    [Test]
    public void MapOverrideMute_StopsBgm_ThenUnmuteResumesSceneBgm()
    {
        Harness h = new Harness();
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(10001, h.Coord.CurrentBgmId);

        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Silent Room", SceneBgmRules.MapMute);
        Assert.AreEqual(0, h.Coord.CurrentBgmId);
        Assert.AreEqual(1, h.Stops, "静音必须真正停掉 BGM");

        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(10001, h.Coord.CurrentBgmId);
        Assert.AreEqual(10001, h.Last.Item1);
    }

    [Test]
    public void BattleRoundTrip_ReturnsToOriginalMap_RestoresItsMusicAndProgress()
    {
        Harness h = new Harness();

        // 休息室 → 地下拳馆（地图覆盖 10002）
        h.Coord.OnSceneEntered("Scene_Staff_Lounge");
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Underground Boxing Gym", 10002);
        Assert.AreEqual(10002, h.Coord.CurrentBgmId);

        // 拳馆里已经播到 37.5s 时进入战斗
        h.Position = 37.5;
        h.Coord.OnBattleStarted("Underground Boxing Gym");
        Assert.IsTrue(h.Coord.InBattle);
        Assert.AreEqual("Underground Boxing Gym", h.Coord.BattleReturnMap);
        Assert.AreEqual("Scene_Staff_Lounge", h.Coord.BattleReturnScene);

        // 战斗场景播放战斗音乐（Scene_Battle 表的 bgmId = 10003）
        h.Coord.OnBattleSceneEntered("Scene_Battle");
        Assert.AreEqual(10003, h.Coord.CurrentBgmId);
        Assert.AreEqual(10003, h.Last.Item1);

        // 战斗结束 → 返回地下拳馆（地图覆盖 10002）→ 应恢复 10002 与 37.5s，而不是休息室的 10001
        h.Coord.OnBattleEnded();
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Underground Boxing Gym", 10002);
        Assert.AreEqual(10002, h.Coord.CurrentBgmId, "恢复的是地下拳馆的音乐，不是休息室默认");
        Assert.AreEqual(10002, h.Last.Item1);
        Assert.AreEqual(37.5, h.Last.Item2, 1e-6, "恢复战斗前的播放进度");
        Assert.IsFalse(h.Coord.HasBattleMemory, "战斗记忆只消费一次");
    }

    [Test]
    public void BattleRoundTrip_BackToMapWithNoOverride_RestoresSceneBgmProgress()
    {
        Harness h = new Harness();
        h.Coord.OnSceneEntered("Scene_Staff_Lounge");
        h.Position = 12.25;
        h.Coord.OnBattleStarted("Staff Lounge");
        h.Coord.OnBattleSceneEntered("Scene_Battle");
        h.Coord.OnBattleEnded();
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);

        Assert.AreEqual(10001, h.Coord.CurrentBgmId);
        Assert.AreEqual(12.25, h.Last.Item2, 1e-6);
    }

    [Test]
    public void BattleReturn_OtherMapWithSameMusic_DoesNotRestoreOldProgress()
    {
        Harness h = new Harness();
        h.Coord.OnSceneEntered("Scene_Staff_Lounge");
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Underground Boxing Gym", 10002);

        h.Position = 37.5;
        h.Coord.OnBattleStarted("Underground Boxing Gym");
        h.Coord.OnBattleSceneEntered("Scene_Battle");
        h.Coord.OnBattleEnded();

        // 回到「另一张」同样用 10002 的地图：音乐相同，但不是原地图 → 不恢复旧进度
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Another Gym Map", 10002);
        Assert.AreEqual(10002, h.Coord.CurrentBgmId);
        Assert.AreEqual(0.0, h.Last.Item2, "换了地图不应沿用旧进度");
        Assert.IsFalse(h.Coord.HasBattleMemory);
    }

    [Test]
    public void BattleReturn_SameMusicAsBattle_StillConsumesMemory()
    {
        Harness h = new Harness();
        h.Coord.OnSceneEntered("Scene_Staff_Lounge");
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Map With Battle Music", 10003);  // 与战斗音乐同号
        h.Position = 20.0;

        h.Coord.OnBattleStarted("Map With Battle Music");
        h.Coord.OnBattleSceneEntered("Scene_Battle");   // 同号：不重播
        Assert.AreEqual(10003, h.Coord.CurrentBgmId);

        h.Coord.OnBattleEnded();
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Map With Battle Music", 10003);
        Assert.IsFalse(h.Coord.HasBattleMemory, "同号提前返回也必须消费掉战斗记忆");
    }

    [Test]
    public void RepeatedRequest_WhenPlayNotYetSuccessful_IsNotBlocked()
    {
        Harness h = new Harness();
        h.PlaySucceeds = false;       // 请求发出但 AudioManager 还没播成功（加载中/失败）

        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);

        Assert.AreEqual(0, h.Coord.CurrentBgmId, "实际还没在播");
        Assert.AreEqual(2, h.Plays.Count, "判定要读实际状态，不能被自己的缓存挡住");
    }

    [Test]
    public void BattleBgmId_10003_IsAcceptedByRealAudioCatalog_AsBgm()
    {
        AudioCatalog catalog = ScriptableObject.CreateInstance<AudioCatalog>();
        try
        {
            Assert.IsTrue(catalog.AddEntry(new AudioCatalogEntry { id = 10001, category = AudioCategory.BGM }));
            Assert.IsTrue(catalog.AddEntry(new AudioCatalogEntry { id = 10002, category = AudioCategory.BGM }));
            Assert.IsTrue(catalog.AddEntry(new AudioCatalogEntry { id = 10003, category = AudioCategory.BGM }),
                "战斗 BGM 用 10003（BGM 区间内）");
            Assert.IsFalse(catalog.AddEntry(new AudioCatalogEntry { id = 40001, category = AudioCategory.BGM }),
                "40001 属战斗音效区间，不能当 BGM 注册");
        }
        finally
        {
            Object.DestroyImmediate(catalog);
        }
    }

    [Test]
    public void NoSceneMusicAndNoOverride_StopsRatherThanPlays()
    {
        Harness h = new Harness();
        h.Coord.OnMapLoaded("Scene_Unknown", "Some Map", 0);
        Assert.AreEqual(0, h.Coord.CurrentBgmId);
        Assert.AreEqual(0, h.Plays.Count);
    }

    [Test]
    public void RapidMapSwitches_LastResolvedMusicWins()
    {
        Harness h = new Harness();
        h.Coord.OnSceneEntered("Scene_Staff_Lounge");
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "A", 10002);
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "B", 10003);
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "A", 10002);

        Assert.AreEqual(10002, h.Coord.CurrentBgmId);
        Assert.AreEqual(10002, h.Last.Item1);
    }

    /// <summary>模拟 AudioManager 的异步行为：同号请求作废在途；未成功的请求不改变实际播放。</summary>
    private sealed class FakeAudio
    {
        public int Actual;
        public int Pending = -1;
        public int Stops;

        public void Play(int id, double start)
        {
            if (id == Actual) { Pending = -1; return; }   // 同号：AudioManager 作废在途并保持
            if (Pending == id) return;
            Pending = id;
        }

        public void CompleteLoad()
        {
            if (Pending >= 0) { Actual = Pending; Pending = -1; }
        }

        public void Stop() { Stops++; Pending = -1; Actual = 0; }
    }

    [Test]
    public void RapidSwitch_BackToPlayingTrackBeforePendingLoads_CancelsPending()
    {
        FakeAudio audio = new FakeAudio { Actual = 10001 };
        SceneBgmCoordinator coord = new SceneBgmCoordinator(
            name => name == "Scene_Staff_Lounge" ? 10001 : 0,
            () => audio.Actual, () => 0.0,
            (id, s) => audio.Play(id, s), () => audio.Stop());

        // A 在播 → 请求 B（10002 加载中）→ B 完成前回 A
        coord.OnMapLoaded("Scene_Staff_Lounge", "Underground Boxing Gym", 10002);
        Assert.AreEqual(10002, audio.Pending);

        coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(10001, audio.Actual);
        Assert.AreEqual(-1, audio.Pending, "回 A 时必须作废在途的 B（否则 B 完成会串曲）");

        audio.CompleteLoad();     // 迟到的 B 完成（应已被作废）
        Assert.AreEqual(10001, audio.Actual, "最终仍是 10001");
    }

    [Test]
    public void RequestThenMuteMap_StopsPendingRequest_StaysSilent()
    {
        FakeAudio audio = new FakeAudio();   // Actual=0：10001 还在加载中
        SceneBgmCoordinator coord = new SceneBgmCoordinator(
            name => name == "Scene_Staff_Lounge" ? 10001 : 0,
            () => audio.Actual, () => 0.0,
            (id, s) => audio.Play(id, s), () => audio.Stop());

        coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);      // 请求 10001（加载中）
        Assert.AreEqual(10001, audio.Pending);

        coord.OnMapLoaded("Scene_Staff_Lounge", "Silent Room", -1);       // 静音地图
        Assert.AreEqual(1, audio.Stops, "静音必须下发 StopBGM 取消在途");
        Assert.AreEqual(-1, audio.Pending);

        audio.CompleteLoad();     // 迟到的加载完成
        Assert.AreEqual(0, audio.Actual, "静音必须保持静音");
    }

    [Test]
    public void BattleAbort_ClearsMemory_AndDoesNotRestoreOnNextMapLoad()
    {
        var h = new Harness();
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);   // 10001
        h.Position = 37.5;
        h.Coord.OnBattleStarted("Staff Lounge");
        Assert.IsTrue(h.Coord.InBattle);
        Assert.IsTrue(h.Coord.HasBattleMemory);

        h.Coord.OnBattleAborted();     // 战斗场景加载失败
        Assert.IsFalse(h.Coord.InBattle, "中止后退出战斗态");
        Assert.IsFalse(h.Coord.HasBattleMemory, "中止后战斗记忆必须清掉");

        h.ActualId = 0;
        h.Coord.OnMapLoaded("Scene_Staff_Lounge", "Staff Lounge", 0);
        Assert.AreEqual(0, h.Last.Item2, "记忆已清：之后加载不能恢复旧进度");
    }
}
