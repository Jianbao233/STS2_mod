using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using SpireInstrument.Songs;

namespace SpireInstrument.Core;

/// <summary>
/// 真实按下 / 松开录音模型（纯 C#，不引用 Godot，可离线自检）。
///
/// 语义：
///  * <see cref="Start"/> 把传入时钟的当刻设为 0 点；之后 <see cref="SongNote.Time"/> 都是相对秒；
///  * <see cref="NoteOn"/> 记录按下起点与力度，<see cref="NoteOff"/> 用真实松键时刻补 Duration；
///  * <see cref="Stop"/> 把仍按住的音按停止时刻松开，保证不会留下没有时值的音；
///  * 同一音高在按住期间重复按下只算一个音（键盘 echo / 鼠标+键盘双路径不会重复记谱）；
///  * 时值下限 0.01 秒，时间戳单调不回退（时钟回拨、乱序事件不会让音符倒序）；
///  * 512 个音符 / 10 分钟是硬边界：越界时拒绝新事件并把原因写入 <see cref="LastError"/>，
///    已有音符不会被悄悄截断或丢弃。
///
/// 这个类只负责“记录成什么”，不负责何时开始/停止、也不碰 UI 与网络。
/// </summary>
public sealed class PerformanceRecorder
{
    /// <summary>单次录音最多保存的音符数。</summary>
    public const int MaxNotes = 512;

    /// <summary>单次录音的最长时间（秒，10 分钟）。</summary>
    public const double MaxDurationSeconds = 10 * 60;

    /// <summary>一个音符的最小时值（秒）。</summary>
    public const double MinDurationSeconds = 0.01;

    /// <summary>未指定音色时使用的默认值（与演奏码一致）。</summary>
    public const string DefaultInstrumentId = PerformanceCode.DefaultInstrumentId;

    /// <summary>未指定布局时使用的默认值。</summary>
    public const string DefaultLayout = "Sky15";

    public const int MinOctave = 2;
    public const int MaxOctave = 6;

    private sealed class Take
    {
        public double Start;
        public int Midi;
        public float Velocity;
        public double Duration = -1.0;   // < 0 表示还没松键
        public bool IsReleased => Duration >= 0.0;
    }

    private readonly List<Take> _takes = new(MaxNotes);
    private readonly List<SongNote> _notes = new(MaxNotes);
    private readonly ReadOnlyCollection<SongNote> _readOnlyNotes;

    private bool _recording;
    private double _startTime;
    private double _lastTime;
    private string _instrumentId = DefaultInstrumentId;
    private string _layout = DefaultLayout;
    private int _octave = 4;
    private string _lastError = string.Empty;

    public PerformanceRecorder()
    {
        _readOnlyNotes = _notes.AsReadOnly();
    }

    /// <summary>是否正在录音。Stop / Clear / Load 之后为 false。</summary>
    public bool IsRecording => _recording;

    /// <summary>当前已记录的音符，按按下时间升序；是只读视图，不能从外部增删。</summary>
    public IReadOnlyList<SongNote> Notes => _readOnlyNotes;

    /// <summary>本次录音使用的音色标识（非法输入回退 <see cref="DefaultInstrumentId"/>）。</summary>
    public string InstrumentId => _instrumentId;

    /// <summary>本次录音使用的布局（"Sky15" 或 "Genshin21"）。</summary>
    public string Layout => _layout;

    /// <summary>本次录音使用的八度（2–6）。</summary>
    public int Octave => _octave;

    /// <summary>当前已记录的音符数。</summary>
    public int Count => _notes.Count;

    /// <summary>
    /// 最近一次边界/输入错误的可读说明；成功后不会自动清空，Start / Clear / Load 时复位。
    /// 空串表示没有错误。
    /// </summary>
    public string LastError => _lastError;

    public bool HasError => _lastError.Length > 0;

    /// <summary>
    /// 开始一次新录音。会清空上一次的音符，并把 <paramref name="now"/> 设为时间 0 点。
    /// 传入非法音色 / 布局 / 八度时收敛到安全值，并在 <see cref="LastError"/> 留下说明。
    /// </summary>
    public void Start(double now, string instrumentId, string layout, int octave)
    {
        _takes.Clear();
        _notes.Clear();
        _recording = false;
        _lastError = string.Empty;
        _startTime = 0;
        _lastTime = 0;

        _instrumentId = NormalizeInstrumentId(instrumentId, reportError: true);
        _layout = NormalizeLayout(layout);
        _octave = Math.Clamp(octave, MinOctave, MaxOctave);

        if (double.IsNaN(now) || double.IsInfinity(now))
        {
            SetError("录音起始时间无效，已从 0 开始计时");
            _startTime = 0;
        }
        else
        {
            _startTime = now;
        }

        _recording = true;
    }

    /// <summary>
    /// 记录一次真实按下。未在录音、同一音高已按住、超过 512 音 / 10 分钟时不会新增音符；
    /// 边界情况会写入 <see cref="LastError"/>。
    /// </summary>
    public void NoteOn(int midi, float velocity, double now)
    {
        if (!_recording) return;

        double elapsed = Elapsed(now, out bool beyondLimit, out bool invalidClock);
        if (invalidClock)
        {
            SetError("录音时钟返回了无效时间，已忽略这次按下");
            return;
        }
        if (beyondLimit)
        {
            SetError(DurationLimitMessage);
            return;
        }

        _lastTime = Math.Max(_lastTime, elapsed);
        midi = Math.Clamp(midi, 0, 127);

        // 同一音高在按住期间重复按下：保留第一次的起点与力度，不重复记谱。
        for (int i = _takes.Count - 1; i >= 0; i--)
        {
            if (_takes[i].Midi == midi && !_takes[i].IsReleased) return;
        }

        if (_takes.Count >= MaxNotes)
        {
            SetError($"录音最多 {MaxNotes} 个音符，已拒绝新的按下（已有音符未被截断）");
            return;
        }

        _takes.Add(new Take
        {
            Start = elapsed,
            Midi = midi,
            Velocity = ClampVelocity(velocity),
        });
        Rebuild();
    }

    /// <summary>
    /// 真实松开：把对应按住音的 Duration 补成“松键时刻 − 按下时刻”，最小 0.01 秒。
    /// 没有对应按住音（重复松开、Stop 之后）时安全忽略。
    /// </summary>
    public void NoteOff(int midi, double now)
    {
        if (!_recording) return;

        double elapsed = Elapsed(now, out bool beyondLimit, out bool invalidClock);
        if (invalidClock) SetError("录音时钟返回了无效时间，已按最近的有效时刻松键");
        else if (beyondLimit) SetError(DurationLimitMessage);

        _lastTime = Math.Max(_lastTime, elapsed);
        midi = Math.Clamp(midi, 0, 127);

        for (int i = _takes.Count - 1; i >= 0; i--)
        {
            var take = _takes[i];
            if (take.Midi != midi || take.IsReleased) continue;

            take.Duration = Math.Max(MinDurationSeconds, elapsed - take.Start);
            Rebuild();
            return;
        }
    }

    /// <summary>停止录音：仍按住的音按 <paramref name="now"/> 闭合（超过 10 分钟则夹到上限并报错）。</summary>
    public void Stop(double now)
    {
        if (!_recording) return;

        double elapsed = Elapsed(now, out bool beyondLimit, out bool invalidClock);
        if (invalidClock) SetError("录音时钟返回了无效时间，已按最近的有效时刻停止");
        else if (beyondLimit) SetError(DurationLimitMessage);

        _lastTime = Math.Max(_lastTime, elapsed);
        CloseHeldNotes(elapsed);
        _recording = false;
        Rebuild();
    }

    /// <summary>
    /// 导入一份已有音符（例如从 SI3 演奏码解出的音符）。时间按升序重排，时值保留；
    /// 超过 512 音 / 10 分钟时**整体拒绝**并报错，不会只导入前一部分。
    /// 导入后不处于录音状态。
    /// </summary>
    public void Load(IEnumerable<SongNote> notes, string instrumentId, string layout, int octave)
    {
        _takes.Clear();
        _notes.Clear();
        _recording = false;
        _lastError = string.Empty;
        _startTime = 0;
        _lastTime = 0;

        _instrumentId = NormalizeInstrumentId(instrumentId, reportError: true);
        _layout = NormalizeLayout(layout);
        _octave = Math.Clamp(octave, MinOctave, MaxOctave);

        if (notes == null) return;

        var source = new List<SongNote>();
        foreach (var note in notes)
        {
            if (note != null) source.Add(note);
        }

        if (source.Count > MaxNotes)
        {
            SetError($"录音最多 {MaxNotes} 个音符（收到 {source.Count} 个），已拒绝导入（未截断）");
            return;
        }

        var ordered = new List<(SongNote Note, int Index)>(source.Count);
        for (int i = 0; i < source.Count; i++) ordered.Add((source[i], i));
        ordered.Sort((a, b) =>
        {
            int byTime = a.Note.Time.CompareTo(b.Note.Time);
            return byTime != 0 ? byTime : a.Index.CompareTo(b.Index);
        });

        var takes = new List<Take>(ordered.Count);
        double previous = 0;
        foreach (var item in ordered)
        {
            var note = item.Note;
            if (!double.IsFinite(note.Time) || note.Time < 0 || note.Time > MaxDurationSeconds ||
                !double.IsFinite(note.Duration) || note.Duration < 0 || note.Duration > MaxDurationSeconds)
            {
                SetError("导入的音符包含越界时间或时值，已整体拒绝（未截断）");
                return;
            }

            double time = Math.Max(previous, note.Time);
            takes.Add(new Take
            {
                Start = time,
                Midi = Math.Clamp(note.Midi, 0, 127),
                Velocity = ClampVelocity(note.Velocity),
                Duration = Math.Max(MinDurationSeconds, note.Duration),
            });
            previous = time;
        }

        _takes.AddRange(takes);
        _lastTime = previous;
        Rebuild();
    }

    /// <summary>停止录音并清空音符与错误，保留最近一次的音色 / 布局 / 八度。</summary>
    public void Clear()
    {
        _recording = false;
        _takes.Clear();
        _notes.Clear();
        _lastError = string.Empty;
        _startTime = 0;
        _lastTime = 0;
    }

    private void CloseHeldNotes(double elapsed)
    {
        foreach (var take in _takes)
        {
            if (take.IsReleased) continue;
            take.Duration = Math.Max(MinDurationSeconds, elapsed - take.Start);
        }
    }

    private void Rebuild()
    {
        _notes.Clear();
        foreach (var take in _takes)
        {
            double duration = take.IsReleased
                ? take.Duration
                : Math.Max(MinDurationSeconds, _lastTime - take.Start);

            _notes.Add(new SongNote
            {
                Time = take.Start,
                Midi = take.Midi,
                Duration = Math.Clamp(duration, MinDurationSeconds, MaxDurationSeconds),
                Velocity = take.Velocity,
            });
        }
    }

    /// <summary>
    /// 把绝对时钟换算成相对 Start 的秒数，并保证单调不回退。
    /// 超过 10 分钟时夹到上限并标记 beyondLimit，由调用方决定拒绝还是闭合。
    /// </summary>
    private double Elapsed(double now, out bool beyondLimit, out bool invalidClock)
    {
        beyondLimit = false;
        invalidClock = double.IsNaN(now);
        if (invalidClock) return _lastTime;

        double elapsed = now - _startTime;
        if (double.IsNegativeInfinity(now) || elapsed < 0) elapsed = 0;
        if (elapsed < _lastTime) elapsed = _lastTime;
        if (elapsed > MaxDurationSeconds)
        {
            elapsed = MaxDurationSeconds;
            beyondLimit = true;
        }
        return elapsed;
    }

    private static float ClampVelocity(float velocity)
    {
        if (float.IsNaN(velocity)) return 0.8f;
        return Math.Clamp(velocity, 0.01f, 1f);
    }

    private string NormalizeInstrumentId(string? instrumentId, bool reportError)
    {
        if (string.IsNullOrEmpty(instrumentId)) return DefaultInstrumentId;
        if (PerformanceCode.IsValidInstrumentId(instrumentId)) return instrumentId;

        if (reportError) SetError($"音色标识无效（仅允许 ASCII 字母、数字、_ 或 -）：{instrumentId}");
        return DefaultInstrumentId;
    }

    private static string NormalizeLayout(string? layout)
        => layout is "Genshin21" ? "Genshin21" : DefaultLayout;

    private static string DurationLimitMessage =>
        $"录音已达 {MaxDurationSeconds / 60:0} 分钟上限，已拒绝继续记录（已有音符未被截断）";

    private void SetError(string message)
    {
        if (!string.IsNullOrEmpty(message)) _lastError = message;
    }
}
