using UnityEngine;

/// <summary>
/// Unity AudioClipInspector 的波形数据（AudioUtil.GetMinMaxData）布局解码：
/// 每声道每桶 2 个 float，顺序是 [最大值, 最小值]，多声道交错：
///   offset = (bucket * channels + channel) * 2
/// </summary>
public static class AudioWaveformUtil
{
    public static int GetBucketCount(float[] minMaxData, int channels)
    {
        if (minMaxData == null || channels <= 0) return 0;
        return minMaxData.Length / (2 * channels);
    }

    /// <summary>取某个桶（跨所有声道合并）的最小/最大值；数据非法返回 false。</summary>
    public static bool TryGetBucketRange(float[] minMaxData, int channels, int bucket,
        out float min, out float max)
    {
        min = 0f;
        max = 0f;
        if (minMaxData == null || channels <= 0) return false;

        int buckets = GetBucketCount(minMaxData, channels);
        if (bucket < 0 || bucket >= buckets) return false;

        min = float.MaxValue;
        max = float.MinValue;
        for (int c = 0; c < channels; c++)
        {
            int offset = (bucket * channels + c) * 2;
            max = Mathf.Max(max, minMaxData[offset]);       // 先 max
            min = Mathf.Min(min, minMaxData[offset + 1]);   // 后 min
        }
        return true;
    }
}
