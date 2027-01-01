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
    [Tooltip("UI 选中（Toggle 打开/选中项）")] public int uiSelect;
    [Tooltip("UI 退回（Toggle 再次关闭 / Esc 取消）")] public int uiBack;
    [Tooltip("战斗重击（命中击杀）")] public int battleHeavyHit;
    [Tooltip("战斗言语起手（咄咄逼人）")] public int battleQuip;
    [Tooltip("战斗言语命中（咄咄逼人）")] public int battleSting;
    [Tooltip("战斗翻找工具无可用物品")] public int uiItemEmpty;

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
