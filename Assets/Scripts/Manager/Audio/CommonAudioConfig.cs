using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>通用操作音效事件（CommonAudioConfig 的字段一一对应；编号 0 = 未配置，不播放）。</summary>
public enum CommonAudioEvent
{
    ButtonClick = 0,
    PanelOpen = 1,
    PanelClose = 2,
    Interact = 3,
    Pickup = 4,
    GainBuff = 5,
    Consume = 6,
    Teleport = 7,
    BattleAttack = 8,
    BattleHit = 9,
    BattleWin = 10,
    BattleLose = 11,
    UISelect = 12,
    UIBack = 13,
    BattleHeavyHit = 14,
    BattleQuip = 15,
    BattleSting = 16,
    UIItemEmpty = 17,
}

/// <summary>地图环境底噪配置行：精确 scene+map 优先，其次 scene 默认（空 mapName）；audioId 0 = 静音。</summary>
[Serializable]
public class CommonAudioAmbienceEntry
{
    [Tooltip("场景名（Unity 场景）")] public string sceneName;
    [Tooltip("地图名；留空 = 该场景默认（无精确地图匹配时使用）")] public string mapName;
    [Tooltip("环境底噪音频编号；0 = 静音（可显式覆盖场景默认）")] public int audioId;
}

/// <summary>通用操作音效编号表：每个事件一个音频编号，全部允许不配置(0)；另含地图环境底噪配置。</summary>
[CreateAssetMenu(menuName = "Hippo/Audio/Common Audio Config", fileName = "CommonAudioConfig")]
public class CommonAudioConfig : ScriptableObject
{
    [Tooltip("有效按钮点击")] public int buttonClick;
    [Tooltip("面板实际打开")] public int panelOpen;
    [Tooltip("面板实际关闭")] public int panelClose;
    [Tooltip("有效交互")] public int interact;
    [Tooltip("获得物品")] public int pickup;
    [Tooltip("获得 Buff")] public int gainBuff;
    [Tooltip("使用物品")] public int consume;
    [Tooltip("执行传送")] public int teleport;
    [Tooltip("发动攻击")] public int battleAttack;
    [Tooltip("实际命中")] public int battleHit;
    [Tooltip("战斗胜利")] public int battleWin;
    [Tooltip("战斗失败")] public int battleLose;
    [Tooltip("UI 选中（Toggle 打开/选中项）")] public int uiSelect;
    [Tooltip("UI 退回（Toggle 再次关闭 / Esc 取消）")] public int uiBack;
    [Tooltip("战斗重击（命中击杀）")] public int battleHeavyHit;
    [Tooltip("战斗言语起手（咄咄逼人）")] public int battleQuip;
    [Tooltip("战斗言语命中（咄咄逼人）")] public int battleSting;
    [Tooltip("战斗翻找工具无可用物品")] public int uiItemEmpty;

    [Tooltip("地图环境底噪：精确 scene+map 优先，其次 scene 默认（空 mapName）；无配置/0 = 静音")]
    public List<CommonAudioAmbienceEntry> ambienceEntries = new List<CommonAudioAmbienceEntry>();

    /// <summary>解析地图环境底噪编号：精确 scene+map 优先，其次 scene 默认（空 mapName）；无配置返回 0。</summary>
    public int GetAmbienceId(string sceneName, string mapName)
    {
        if (ambienceEntries == null || string.IsNullOrEmpty(sceneName)) return 0;

        bool hasFallback = false;
        int fallback = 0;
        for (int i = 0; i < ambienceEntries.Count; i++)
        {
            CommonAudioAmbienceEntry e = ambienceEntries[i];
            if (e == null || e.sceneName != sceneName) continue;

            if (string.IsNullOrEmpty(e.mapName))
            {
                if (!hasFallback)
                {
                    fallback = e.audioId;
                    hasFallback = true;
                }
                continue;
            }

            if (!string.IsNullOrEmpty(mapName) && e.mapName == mapName)
                return e.audioId;               // 精确匹配（含显式 0）优先
        }

        return hasFallback ? fallback : 0;
    }

    public int Get(CommonAudioEvent evt)
    {
        switch (evt)
        {
            case CommonAudioEvent.ButtonClick: return buttonClick;
            case CommonAudioEvent.PanelOpen: return panelOpen;
            case CommonAudioEvent.PanelClose: return panelClose;
            case CommonAudioEvent.Interact: return interact;
            case CommonAudioEvent.Pickup: return pickup;
            case CommonAudioEvent.GainBuff: return gainBuff;
            case CommonAudioEvent.Consume: return consume;
            case CommonAudioEvent.Teleport: return teleport;
            case CommonAudioEvent.BattleAttack: return battleAttack;
            case CommonAudioEvent.BattleHit: return battleHit;
            case CommonAudioEvent.BattleWin: return battleWin;
            case CommonAudioEvent.BattleLose: return battleLose;
            case CommonAudioEvent.UISelect: return uiSelect;
            case CommonAudioEvent.UIBack: return uiBack;
            case CommonAudioEvent.BattleHeavyHit: return battleHeavyHit;
            case CommonAudioEvent.BattleQuip: return battleQuip;
            case CommonAudioEvent.BattleSting: return battleSting;
            case CommonAudioEvent.UIItemEmpty: return uiItemEmpty;
            default: return 0;
        }
    }
}
