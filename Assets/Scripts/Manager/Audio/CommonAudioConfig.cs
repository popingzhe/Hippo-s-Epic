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
}

/// <summary>通用操作音效编号表：每个事件一个音频编号，全部允许不配置(0)。</summary>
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
            default: return 0;
        }
    }
}
