using NUnit.Framework;

/// <summary>
/// AudioUtil.GetMinMaxData 布局校验：每声道每桶 [最大值, 最小值]，声道交错：
///   offset = (bucket * channels + channel) * 2
/// （对照 UnityCsReference AudioClipInspector.cs 的 offset1/offset2 用法）
/// </summary>
class AudioWaveformUtilTests
{
    [Test]
    public void BucketCount_DividesByChannelsAndTwo()
    {
        float[] data = new float[2 * 3 * 2];  // 3 桶 × 2 声道 × 2
        Assert.AreEqual(3, AudioWaveformUtil.GetBucketCount(data, 2));
        Assert.AreEqual(6, AudioWaveformUtil.GetBucketCount(data, 1));
        Assert.AreEqual(0, AudioWaveformUtil.GetBucketCount(data, 0));
        Assert.AreEqual(0, AudioWaveformUtil.GetBucketCount(null, 1));
    }

    [Test]
    public void TryGetBucketRange_ReadsMaxFirst_ThenMin_PerChannelInterleaved()
    {
        // 2 声道 2 桶，布局 [max, min] × 声道
        float[] data =
        {
            // bucket 0
            0.50f, -0.20f,   // ch0 max, min
            0.90f, -0.70f,   // ch1 max, min
            // bucket 1
            0.10f, -0.30f,   // ch0
            0.40f, -0.60f    // ch1
        };

        Assert.IsTrue(AudioWaveformUtil.TryGetBucketRange(data, 2, 0, out float mn, out float mx));
        Assert.AreEqual(0.90f, mx, 1e-5f, "桶 0 最大值应取各声道 max");
        Assert.AreEqual(-0.70f, mn, 1e-5f, "桶 0 最小值应取各声道 min");

        Assert.IsTrue(AudioWaveformUtil.TryGetBucketRange(data, 2, 1, out mn, out mx));
        Assert.AreEqual(0.40f, mx, 1e-5f);
        Assert.AreEqual(-0.60f, mn, 1e-5f);

        Assert.IsFalse(AudioWaveformUtil.TryGetBucketRange(data, 2, 2, out _, out _), "桶越界");
        Assert.IsFalse(AudioWaveformUtil.TryGetBucketRange(data, 2, -1, out _, out _));
        Assert.IsFalse(AudioWaveformUtil.TryGetBucketRange(null, 2, 0, out _, out _));
    }

    [Test]
    public void TryGetBucketRange_IfMaxMinWereReversed_WouldDiffer()
    {
        // 单声道 1 桶：若把 [0] 当 min、[1] 当 max，结果会变成 min=0.5/max=-0.2
        float[] data = { 0.5f, -0.2f };
        Assert.IsTrue(AudioWaveformUtil.TryGetBucketRange(data, 1, 0, out float mn, out float mx));
        Assert.AreEqual(0.5f, mx);
        Assert.AreEqual(-0.2f, mn);
    }
}
