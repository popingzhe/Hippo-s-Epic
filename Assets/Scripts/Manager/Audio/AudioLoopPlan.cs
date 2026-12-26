using System;

/// <summary>
/// 片段循环的 DSP 预调度表：记录两路音源各自的占用结束时间与下一段起点。
/// 纯逻辑（不依赖 Unity 声音系统），便于在 EditMode 单测中按帧率模拟验证短片段循环。
/// </summary>
public sealed class AudioLoopPlan
{
    public double End { get; private set; }
    public double BusyA { get; private set; }
    public double BusyB { get; private set; }

    public AudioLoopPlan()
    {
        BusyA = double.NegativeInfinity;
        BusyB = double.NegativeInfinity;
        End = double.NegativeInfinity;
    }

    /// <summary>开始循环：第一段（源 A）从 startAt 播 seconds 秒。</summary>
    public void Init(double startAt, double seconds)
    {
        BusyA = startAt + seconds;
        BusyB = double.NegativeInfinity;
        End = BusyA;
    }

    /// <summary>暂停恢复：源 A 从 startAt 起只播 secondsRemaining 秒到段尾，之后按整段续接。</summary>
    public void ResetAfterResume(double startAt, double secondsRemaining)
    {
        BusyA = startAt + secondsRemaining;
        BusyB = double.NegativeInfinity;
        End = BusyA;
    }

    /// <summary>
    /// 若该安排下一段了（End 在 now + lead 之内），且有一路源此刻空闲（占用结束 ≤ now），
    /// 返回要用的源（0=A，1=B）与起点；绝不把还在播放的源提前 Stop。
    /// </summary>
    public bool TryNext(double now, double seconds, double lead, out int sourceIndex, out double startAt)
    {
        sourceIndex = -1;
        startAt = 0;

        if (End > now + lead) return false;

        bool aIdle = BusyA <= now + 1e-9;
        bool bIdle = BusyB <= now + 1e-9;
        if (!aIdle && !bIdle) return false;

        sourceIndex = aIdle && (!bIdle || BusyA <= BusyB) ? 0 : 1;
        startAt = End;
        if (startAt < now + 0.02) startAt = now + 0.02;

        if (sourceIndex == 0) BusyA = startAt + seconds;
        else BusyB = startAt + seconds;
        End = startAt + seconds;
        return true;
    }
}
