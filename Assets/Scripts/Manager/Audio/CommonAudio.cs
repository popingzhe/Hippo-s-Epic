using System;
using UnityEngine;

/// <summary>
/// 通用操作音效统一入口：从 AudioManager 挂的 CommonAudioConfig 取编号并播放（0 = 不配置，直接跳过）。
/// 事件本身由具体业务点调用（UI 点击、面板开关、交互成功、战斗结算等）。
/// </summary>
public static class CommonAudio
{
    /// <summary>测试接缝：非空时只记录 (audioId, volumeScale)，不去真的找 AudioManager。</summary>
    public static Action<int, float> PlaySink;

    public static int ResolveId(CommonAudioEvent evt)
    {
        AudioManager audio = GetAudio();
        return audio != null ? audio.GetCommonAudioId(evt) : 0;
    }

    public static void Play(CommonAudioEvent evt, float volumeScale = 1f)
    {
        PlayId(ResolveId(evt), volumeScale);
    }

    public static void PlayId(int audioId, float volumeScale = 1f)
    {
        if (audioId <= 0) return;

        if (PlaySink != null)
        {
            PlaySink(audioId, volumeScale);
            return;
        }

        AudioManager audio = GetAudio();
        if (audio != null) audio.PlaySFXOneShot(audioId, volumeScale);
    }

    private static AudioManager GetAudio()
    {
        return ManagerRegistry.TryGet<AudioManager>(out AudioManager a) ? a : null;
    }
}
