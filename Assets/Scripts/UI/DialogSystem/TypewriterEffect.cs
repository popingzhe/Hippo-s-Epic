using System;
using TMPro;
using UnityEngine;

public class TypewriterEffect : MonoBehaviour
{
    private TMP_Text _tmpText;
    private int _totalChars;
    private float _charsPerSecond;
    private bool _isTyping;
    private Action _onComplete;
    private readonly TypewriterPacing _pacing = new TypewriterPacing();
    private char[] _chars;
    private bool[] _charVisible;

    /// <summary>第一个「有效文字」（非空格/换行/标点/富文本标签）真正显示出来时回调一次。</summary>
    public Action OnFirstVisibleChar;

    public bool IsTyping => _isTyping;

    public void Play(TMP_Text tmpText, float charsPerSecond, Action onComplete = null)
    {
        _tmpText = tmpText;
        _charsPerSecond = charsPerSecond;
        _totalChars = tmpText.textInfo.characterCount;
        _isTyping = true;
        _onComplete = onComplete;
        _pacing.Reset();
        _chars = null;
        _charVisible = null;
        _tmpText.maxVisibleCharacters = 0;
        enabled = true;
    }

    public void Skip()
    {
        if (!_isTyping) return;
        _isTyping = false;
        _tmpText.maxVisibleCharacters = _totalChars;
        enabled = false;
        DialogVoiceService.OnSkipped();
        _onComplete?.Invoke();
    }

    private void Update()
    {
        if (!_isTyping) return;

        EnsureCharCache();

        int revealed = _tmpText.maxVisibleCharacters;
        TypewriterStepResult step = _pacing.Step(
            Time.deltaTime, _charsPerSecond, revealed, _totalChars, _chars, _charVisible);

        _tmpText.maxVisibleCharacters = step.Target;

        // 有效文字显示进度（0..1）→ 句末音调/音量渐变（短句也生效，不额外补响）
        if (_totalChars > 0)
            DialogVoiceService.SetProgress(Mathf.Clamp01((float)step.Target / _totalChars));

        // 首个有效文字出现帧（保留事件；语音已改为下面的「按字驱动」，不再走单独首字通道）
        if (step.FirstVisibleChar)
            OnFirstVisibleChar?.Invoke();

        // 按字驱动发声（Round 39 B 规则）：本帧新增多少有效文字 → 给几次发声机会
        // （最短间隔由 DialogVoicePlayer 把关；同帧最多响一次）
        if (step.NewVoiceCharCount > 0)
            DialogVoiceService.OnCharactersRevealed(step.NewVoiceCharCount, Time.time);

        // 刚进入标点停顿：立刻停掉本句已排队（含未起播/正在播）的对话音效实例。
        // 只停本句播放实例，不调用 EndLine（本句节奏状态保留），不影响其它音效。
        if (step.PauseStarted)
            DialogVoiceService.OnPunctuationPause();

        if (step.Completed)
        {
            _isTyping = false;
            enabled = false;
            _onComplete?.Invoke();
        }
    }

    /// <summary>缓存 TMP 字符与可见性，避免每帧分配委托/数组。</summary>
    private void EnsureCharCache()
    {
        var info = _tmpText.textInfo;
        if (info == null || info.characterInfo == null) return;

        int count = info.characterCount;
        if (_chars != null && _chars.Length == count &&
            _charVisible != null && _charVisible.Length == count)
            return;

        _chars = new char[count];
        _charVisible = new bool[count];
        int limit = Mathf.Min(count, info.characterInfo.Length);
        for (int i = 0; i < limit; i++)
        {
            char c = info.characterInfo[i].character;
            _chars[i] = c;
            // 不能用 TMP 的 characterInfo[i].isVisible：它表示「当前是否被 maxVisibleCharacters 显示」，
            // Play() 里刚把 maxVisibleCharacters 置 0，首帧读到的全是 false，会让首字回调永远不触发。
            // 这里按字符本身判断「是不是可见文字」（排除空白/零宽/控制符）。
            _charVisible[i] = IsVisibleChar(c);
        }
    }

    private static bool IsVisibleChar(char c)
    {
        if (c == '\u200B' || c == '\u00AD' || c == '\uFEFF') return false;
        if (char.IsControl(c)) return false;
        return !char.IsWhiteSpace(c);
    }
}

/// <summary>单帧打字机推进结果（供 TypewriterEffect 与编辑器单测共用）。</summary>
public struct TypewriterStepResult
{
    public int Target;              // 本帧实际显示到的字符数
    public bool FirstVisibleChar;   // 本帧首次出现有效文字（只触发首字声，不 Tick）
    public bool TickVoice;          // 旧「时间节奏」标记（仍按旧口径计算，已不驱动发声）
    public int NewVoiceCharCount;   // 本帧新显示的有效文字数（按最终 Target 算；「每字一次发声机会」用）
    public bool PauseStarted;       // 本帧刚进入标点停顿（需停掉本句已排队的音效实例）
    public bool Completed;          // 本句是否显示完成（含末尾停顿结束）
}

/// <summary>
/// 打字机节奏核心（无 TMP/Unity 生命周期依赖，可直接用字符数组在 EditMode 重放）：
/// · 先按 deltaTime 累计待揭示区间，再逐个扫描新字符；
/// · 遇到需要停顿的标点就截断本帧显示范围（只显示到该标点，含），进入独立停顿倒计时；
/// · 停顿期间既不推进揭示计时，也不累计语音计时；
/// · 首个有效文字（排除空白/标点/不可见字符）出现前不累计语音计时；
/// · 首个有效文字出现的那一帧只发首字声，不 Tick；
/// · 之后每帧按 deltaTime 驱动语音 Tick。
/// </summary>
public sealed class TypewriterPacing
{
    public float Timer { get; private set; }
    public float PauseRemaining { get; private set; }
    public bool FirstVisibleTriggered { get; private set; }
    public bool IsPaused => PauseRemaining > 0f;

    public void Reset()
    {
        Timer = 0f;
        PauseRemaining = 0f;
        FirstVisibleTriggered = false;
    }

    /// <summary>标点停顿秒数（0 = 不是需要停顿的标点）。</summary>
    public static float PunctuationPauseSeconds(char c)
    {
        float scale = DialogVoiceService.CurrentPunctuationPauseScale;   // 当前情绪预设的标点停顿倍率
        if (scale <= 0f) scale = 1f;
        if (c == '，' || c == '、' || c == ',') return 0.12f * scale;
        if (c == '。' || c == '！' || c == '？' || c == '!' || c == '?') return 0.25f * scale;
        if (c == '…' || c == '.') return 0.30f * scale;
        return 0f;
    }

    /// <summary>是否算「有效文字」（排除空白、标点、符号）。</summary>
    public static bool IsVoiceTriggerChar(char c)
        => !char.IsWhiteSpace(c) && !char.IsPunctuation(c) && !char.IsSymbol(c);

    public TypewriterStepResult Step(float deltaTime, float charsPerSecond,
        int revealed, int totalChars, char[] chars, bool[] visible = null)
    {
        if (deltaTime < 0f) deltaTime = 0f;
        var result = new TypewriterStepResult { Target = revealed };

        // 停顿期间：只消耗停顿倒计时；不推进揭示、不显示新字符、不 Tick 语音。
        // 停顿结束的这一帧也不推进，下一帧才继续显示。
        if (PauseRemaining > 0f)
        {
            PauseRemaining -= deltaTime;
            if (PauseRemaining > 0f) return result;
            PauseRemaining = 0f;
            result.Completed = revealed >= totalChars;
            return result;
        }

        Timer += deltaTime * charsPerSecond;
        int rawTarget = Mathf.Min(Mathf.FloorToInt(Timer), totalChars);
        if (rawTarget <= revealed)
        {
            result.Completed = revealed >= totalChars;
            result.TickVoice = FirstVisibleTriggered;
            return result;
        }

        int charLen = chars != null ? chars.Length : 0;

        // 本帧新字符逐个扫描：遇到停顿标点立即截断显示范围（含该标点）。
        int target = rawTarget;
        float pauseSeconds = 0f;
        int pauseAt = -1;
        for (int i = revealed; i < rawTarget && i < charLen; i++)
        {
            float p = PunctuationPauseSeconds(chars[i]);
            if (p > 0f)
            {
                target = i + 1;
                pauseSeconds = p;
                pauseAt = i;
                break;
            }
        }

        // 只有真实显示出来的区间 [revealed, target) 才算本帧新字符。
        bool firstVisibleThisFrame = false;
        if (!FirstVisibleTriggered)
        {
            int limit = Mathf.Min(target, charLen);
            for (int i = revealed; i < limit; i++)
            {
                if (visible != null && (i >= visible.Length || !visible[i])) continue;
                if (!IsVoiceTriggerChar(chars[i])) continue;
                FirstVisibleTriggered = true;
                firstVisibleThisFrame = true;
                break;
            }
        }

        // 首字与停顿标点落在同一帧（例：100ms 卡顿帧里的「哦哟！」）：本帧只显示到标点之前，
        // 把该标点推迟到下一帧显示、下一帧再进入停顿——否则首字声刚起播就被同帧的停顿停声吞掉。
        if (firstVisibleThisFrame && pauseSeconds > 0f && pauseAt > revealed)
        {
            target = pauseAt;
            pauseSeconds = 0f;
        }

        if (pauseSeconds > 0f)
        {
            PauseRemaining = pauseSeconds;
            Timer = Mathf.Min(Timer, target);   // 截断本帧多出来的时间，不跨过停顿
            result.PauseStarted = true;
        }

        result.Target = target;

        // 本帧实际显示出来的新增有效文字数（按最终 target 算，不含被标点截断/推迟的部分）
        if (chars != null)
        {
            int countTo = Mathf.Min(target, chars.Length);
            for (int i = revealed; i < countTo; i++)
            {
                if (visible != null && (i >= visible.Length || !visible[i])) continue;
                if (!IsVoiceTriggerChar(chars[i])) continue;
                result.NewVoiceCharCount++;
            }
        }

        result.FirstVisibleChar = firstVisibleThisFrame;
        result.TickVoice = FirstVisibleTriggered && !firstVisibleThisFrame && pauseSeconds <= 0f;
        result.Completed = target >= totalChars && pauseSeconds <= 0f;
        return result;
    }
}
