using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// UnityEditor.AudioUtil 的反射封装（编辑器试听 / 波形数据）。
/// 属于 Unity 内部 API：编辑器升级后若签名变化，这里要复查。
/// </summary>
internal static class AudioUtilReflect
{
    private static readonly Type AudioUtilType =
        typeof(Editor).Assembly.GetType("UnityEditor.AudioUtil");

    private static readonly MethodInfo PlayPreviewClipMethod = Find("PlayPreviewClip",
        new[] { typeof(AudioClip), typeof(int), typeof(bool) });
    private static readonly MethodInfo StopAllPreviewClipsMethod = Find("StopAllPreviewClips", Type.EmptyTypes);
    private static readonly MethodInfo IsPreviewClipPlayingMethod = Find("IsPreviewClipPlaying", Type.EmptyTypes);
    private static readonly MethodInfo GetPreviewClipSamplePositionMethod = Find("GetPreviewClipSamplePosition", Type.EmptyTypes);
    private static readonly MethodInfo GetMinMaxDataMethod = Find("GetMinMaxData", new[] { typeof(AudioImporter) });

    private static MethodInfo Find(string name, Type[] args)
    {
        if (AudioUtilType == null) return null;
        return AudioUtilType.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, args, null);
    }

    public static bool Available => AudioUtilType != null && PlayPreviewClipMethod != null;

    public static void PlayClip(AudioClip clip, int startSample, bool loop)
    {
        if (clip == null) return;
        if (PlayPreviewClipMethod == null)
        {
            Debug.LogWarning("[AudioCatalogWindow] 当前 Unity 版本没有 AudioUtil.PlayPreviewClip，无法试听");
            return;
        }
        PlayPreviewClipMethod.Invoke(null, new object[] { clip, startSample, loop });
    }

    public static void StopAll()
    {
        StopAllPreviewClipsMethod?.Invoke(null, null);
    }

    public static bool IsPlaying()
    {
        return IsPreviewClipPlayingMethod != null && (bool)IsPreviewClipPlayingMethod.Invoke(null, null);
    }

    public static int GetSamplePosition()
    {
        return GetPreviewClipSamplePositionMethod != null
            ? (int)GetPreviewClipSamplePositionMethod.Invoke(null, null)
            : 0;
    }

    public static float[] GetMinMaxData(AudioImporter importer)
    {
        if (importer == null || GetMinMaxDataMethod == null) return null;
        try
        {
            return GetMinMaxDataMethod.Invoke(null, new object[] { importer }) as float[];
        }
        catch
        {
            return null;
        }
    }
}
