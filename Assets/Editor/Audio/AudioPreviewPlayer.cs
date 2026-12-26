using System;
using UnityEngine;

/// <summary>
/// 编辑器试听播放器：用隐藏的 AudioSource 按**与运行时相同**的规则试听
/// （片段起止、音量、音调、片段内循环，复用 AudioLoopPlan 调度；极短循环复用
/// AudioManager.ShouldUseSimpleLoop + TryCreateLoopClip 的内存片段方案）。
/// 不写入场景：对象标记 HideFlags.HideAndDontSave。
/// </summary>
internal sealed class AudioPreviewPlayer : IDisposable
{
    private const double LoopLeadSeconds = 0.15;

    private GameObject _root;
    private AudioSource _a;
    private AudioSource _b;
    private readonly AudioLoopPlan _plan = new AudioLoopPlan();

    private AudioClip _clip;
    private float _volume = 1f;
    private float _pitch = 1f;
    private int _startSample;
    private int _endSample;
    private double _segmentSeconds;
    private double _endDsp;
    private bool _loop;
    private bool _simpleLoop;
    private AudioClip _ownedLoopClip;
    private bool _playing;

    public bool IsPlaying => _playing;

    public void Play(AudioClip clip, int startSample, int endSample, float volume, float pitch, bool loop)
    {
        if (clip == null) return;

        Ensure();
        StopInternal();

        _volume = Mathf.Clamp01(volume);
        _pitch = Mathf.Max(0.01f, pitch);
        _loop = loop;
        _segmentSeconds = (endSample - startSample) / ((double)clip.frequency * _pitch);
        if (_segmentSeconds <= 0) _segmentSeconds = 0.0001;

        // 与运行时同一条规则：极短循环用内存片段 + AudioSource.loop
        if (AudioManager.ShouldUseSimpleLoop(loop, _segmentSeconds))
        {
            AudioClip loopClip = AudioManager.TryCreateLoopClip(clip, startSample, endSample);
            if (loopClip != null)
            {
                _simpleLoop = true;
                _ownedLoopClip = loopClip;
                _clip = loopClip;

                Configure(_a, loopClip);
                _a.loop = true;
                _a.timeSamples = 0;
                _a.Play();
                _playing = true;
                return;
            }
        }

        _clip = clip;
        _startSample = startSample;
        _endSample = endSample;

        Configure(_a, clip);
        double t0 = AudioSettings.dspTime + 0.05;
        _a.timeSamples = startSample;
        _a.PlayScheduled(t0);
        _a.SetScheduledEndTime(t0 + _segmentSeconds);
        _endDsp = t0 + _segmentSeconds;

        if (loop) _plan.Init(t0, _segmentSeconds);
        _playing = true;
    }

    public void Tick()
    {
        if (!_playing || _clip == null) return;
        if (_simpleLoop) return;      // AudioSource.loop 自己循环

        double now = AudioSettings.dspTime;

        if (!_loop)
        {
            if (now >= _endDsp) StopInternal();
            return;
        }

        int guard = 0;
        while (guard++ < 64 &&
               _plan.TryNext(now, _segmentSeconds, LoopLeadSeconds, out int index, out double startAt))
        {
            AudioSource next = index == 0 ? _a : _b;
            Configure(next, _clip);
            next.timeSamples = _startSample;
            next.PlayScheduled(startAt);
            next.SetScheduledEndTime(startAt + _segmentSeconds);
        }
    }

    public void Stop()
    {
        StopInternal();
    }

    private void StopInternal()
    {
        _playing = false;
        _clip = null;

        if (_a != null) { _a.Stop(); _a.clip = null; }
        if (_b != null) { _b.Stop(); _b.clip = null; }

        if (_ownedLoopClip != null)
        {
            UnityEngine.Object.DestroyImmediate(_ownedLoopClip);
            _ownedLoopClip = null;
        }
        _simpleLoop = false;
    }

    private void Ensure()
    {
        if (_root != null) return;

        _root = new GameObject("__AudioPreview__");
        _root.hideFlags = HideFlags.HideAndDontSave;

        _a = _root.AddComponent<AudioSource>();
        _b = _root.AddComponent<AudioSource>();
        foreach (AudioSource s in new[] { _a, _b })
        {
            s.playOnAwake = false;
            s.loop = false;
            s.spatialBlend = 0f;
        }
    }

    private void Configure(AudioSource source, AudioClip clip)
    {
        source.Stop();
        source.clip = clip;
        source.loop = false;
        source.pitch = _pitch;
        source.volume = _volume;
    }

    public void Dispose()
    {
        StopInternal();
        if (_root != null)
        {
            UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }
    }
}
