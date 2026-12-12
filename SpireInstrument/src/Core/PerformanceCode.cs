using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpireInstrument.Songs;

namespace SpireInstrument.Core;

/// <summary>
/// 可复制的短演奏码。它只保存玩家按下的音符事件，不保存音频素材，
/// 因此可以安全地贴到工坊评论、聊天或视频简介中。
///
/// 格式：SI3:&lt;base64url(JSON)&gt;。字段使用毫秒和 MIDI 音高，保证不同客户端回放一致。
/// 旧版 SI3 没有音色字段，解码时默认按 <see cref="DefaultInstrumentId"/>（harp）处理；
/// 新版只在音色不是默认值时写入可选的 <c>i</c> 字段，所以旧客户端仍能忽略它并回放音符。
/// </summary>
public static class PerformanceCode
{
    private const string Prefix = "SI3:";

    /// <summary>单条演奏码最多保存的音符数。</summary>
    public const int MaxNotes = 512;

    /// <summary>单条演奏码允许的最长时间（毫秒，10 分钟）。</summary>
    public const int MaxDurationMs = 10 * 60 * 1000;

    /// <summary>旧版演奏码没有音色字段时使用的默认音色。</summary>
    public const string DefaultInstrumentId = "harp";

    /// <summary>音色标识的最大长度。标识只允许 ASCII 字母、数字、下划线和连字符。</summary>
    public const int MaxInstrumentIdLength = 32;

    /// <summary>演奏码文本上限（字符）。512 个音符的合法码约 30KB，64KB 留足余量。</summary>
    public const int MaxCodeLength = 64 * 1024;

    private sealed class Payload
    {
        public string Layout { get; set; } = "Sky15";
        public int Octave { get; set; } = 4;

        /// <summary>可选音色标识。缺省（旧码）时按 <see cref="DefaultInstrumentId"/> 处理。</summary>
        public string? I { get; set; }

        public List<NoteDto> Notes { get; set; } = new();
    }

    private sealed class NoteDto
    {
        public int T { get; set; }
        public int M { get; set; }
        public int D { get; set; }
        public int V { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    /// <summary>
    /// 旧签名：不携带音色信息。保留单音符边界的收敛行为，但超过 512 音时明确抛
    /// <see cref="ArgumentException"/>，不再悄悄截断；需要错误文本的调用方请用 <see cref="TryEncode(IReadOnlyList{SongNote}?, string?, int, out string, out string)"/>。
    /// </summary>
    public static string Encode(IReadOnlyList<SongNote> notes, string? layout = null, int octave = 4)
    {
        if (notes == null) throw new ArgumentNullException(nameof(notes));
        if (notes.Count > MaxNotes)
            throw new ArgumentException($"演奏最多 {MaxNotes} 个音符，无法生成分享码", nameof(notes));

        return EncodeCore(notes, DefaultInstrumentId, layout, octave, writeInstrument: false);
    }

    /// <summary>带音色的编码入口。非法音色标识回退默认值（严格校验请用 <see cref="TryEncode(IReadOnlyList{SongNote}?, string?, string?, int, out string, out string)"/>）。</summary>
    public static string Encode(IReadOnlyList<SongNote> notes, string? instrumentId, string? layout, int octave)
    {
        if (notes == null) throw new ArgumentNullException(nameof(notes));
        if (notes.Count > MaxNotes)
            throw new ArgumentException($"演奏最多 {MaxNotes} 个音符，无法生成分享码", nameof(notes));

        string id = NormalizeInstrumentId(instrumentId);
        return EncodeCore(notes, id, layout, octave, writeInstrument: id != DefaultInstrumentId);
    }

    /// <summary>
    /// 严格编码入口。分享给玩家的 UI 应使用此方法，避免把超长录音静默截断或压扁。
    /// <see cref="Encode(IReadOnlyList{SongNote}, string?, int)"/> 保留其边界收敛行为，供旧调用方和离线兼容测试使用。
    /// </summary>
    public static bool TryEncode(IReadOnlyList<SongNote>? notes, string? layout, int octave,
                                 out string code, out string error)
        => TryEncodeCore(notes, DefaultInstrumentId, writeInstrument: false, layout, octave,
                         out code, out error);

    /// <summary>
    /// 带音色标识的严格编码入口。音色会随演奏码一起分享；默认音色 harp 省略字段以保持旧码格式。
    /// </summary>
    public static bool TryEncode(IReadOnlyList<SongNote>? notes, string? instrumentId,
                                 string? layout, int octave, out string code, out string error)
    {
        code = string.Empty;
        error = string.Empty;

        string id = string.IsNullOrEmpty(instrumentId) ? DefaultInstrumentId : instrumentId!;
        if (!IsValidInstrumentId(id))
        {
            error = $"音色标识无效（仅允许 1–{MaxInstrumentIdLength} 位 ASCII 字母、数字、_ 或 -）";
            return false;
        }

        return TryEncodeCore(notes, id, writeInstrument: id != DefaultInstrumentId,
                             layout, octave, out code, out error);
    }

    public static bool TryDecode(string? code, out List<SongNote> notes, out string layout,
                                 out int octave, out string error)
        => TryDecodeCore(code, out notes, out _, out layout, out octave, out error);

    /// <summary>
    /// 带音色标识的解码入口。旧版 SI3（没有 <c>i</c> 字段）返回 <see cref="DefaultInstrumentId"/>。
    /// </summary>
    public static bool TryDecode(string? code, out List<SongNote> notes, out string instrumentId,
                                 out string layout, out int octave, out string error)
        => TryDecodeCore(code, out notes, out instrumentId, out layout, out octave, out error);

    /// <summary>校验音色标识：非空、不超过 32 字符、只含 ASCII 字母/数字/下划线/连字符。</summary>
    public static bool IsValidInstrumentId(string? instrumentId)
    {
        if (string.IsNullOrEmpty(instrumentId) || instrumentId.Length > MaxInstrumentIdLength)
            return false;

        foreach (char c in instrumentId)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                      (c >= '0' && c <= '9') || c == '_' || c == '-';
            if (!ok) return false;
        }
        return true;
    }

    private static bool TryEncodeCore(IReadOnlyList<SongNote>? notes, string instrumentId,
                                      bool writeInstrument, string? layout, int octave,
                                      out string code, out string error)
    {
        code = string.Empty;
        error = string.Empty;

        if (notes == null || notes.Count == 0)
        {
            error = "没有可分享的音符";
            return false;
        }
        if (notes.Count > MaxNotes)
        {
            error = $"演奏太长（{notes.Count} 个音符），分享码上限为 {MaxNotes} 个";
            return false;
        }

        double previousTime = -1;
        foreach (var note in notes)
        {
            if (!double.IsFinite(note.Time) || note.Time < 0 || note.Time * 1000.0 > MaxDurationMs)
            {
                error = "演奏超过 10 分钟，无法生成分享码";
                return false;
            }
            if (note.Time < previousTime)
            {
                error = "演奏音符时间顺序异常，无法生成分享码";
                return false;
            }
            if (note.Midi is < 0 or > 127 || !double.IsFinite(note.Duration) ||
                note.Duration < 0.01 || note.Duration * 1000.0 > MaxDurationMs ||
                !float.IsFinite(note.Velocity) || note.Velocity <= 0 || note.Velocity > 1)
            {
                error = "演奏包含无法分享的音符参数";
                return false;
            }
            previousTime = note.Time;
        }

        code = EncodeCore(notes, instrumentId, layout, octave, writeInstrument);
        return true;
    }

    private static string EncodeCore(IReadOnlyList<SongNote> notes, string instrumentId,
                                     string? layout, int octave, bool writeInstrument)
    {
        var payload = new Payload
        {
            Layout = layout is "Genshin21" ? "Genshin21" : "Sky15",
            Octave = Math.Clamp(octave, 2, 6),
            I = writeInstrument ? instrumentId : null,
        };

        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            payload.Notes.Add(new NoteDto
            {
                T = ToMilliseconds(n.Time, 0.0),
                M = Math.Clamp(n.Midi, 0, 127),
                D = Math.Max(10, ToMilliseconds(n.Duration, 0.01)),
                V = Math.Clamp((int)Math.Round(Math.Clamp(ToFinite(n.Velocity, 0.8f), 0f, 1f) * 127f), 1, 127),
            });
        }

        string json = JsonSerializer.Serialize(payload, JsonOptions);
        return Prefix + ToBase64Url(Encoding.UTF8.GetBytes(json));
    }

    private static bool TryDecodeCore(string? code, out List<SongNote> notes, out string instrumentId,
                                      out string layout, out int octave, out string error)
    {
        notes = new List<SongNote>();
        instrumentId = DefaultInstrumentId;
        layout = "Sky15";
        octave = 4;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(code)) { error = "演奏码为空"; return false; }
        string raw = code.Trim();
        if (raw.Length > MaxCodeLength)
        {
            error = $"演奏码过长（上限 {MaxCodeLength} 个字符）";
            return false;
        }
        if (!raw.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            error = "不是有效的 SpireInstrument 演奏码";
            return false;
        }

        try
        {
            byte[] jsonBytes = FromBase64Url(raw[Prefix.Length..]);
            var payload = JsonSerializer.Deserialize<Payload>(jsonBytes, JsonOptions);
            if (payload == null || payload.Notes == null) { error = "演奏码内容为空"; return false; }
            if (payload.Notes.Count > MaxNotes) { error = $"演奏码音符过多（上限 {MaxNotes}）"; return false; }

            string? packedInstrument = payload.I;
            if (!string.IsNullOrEmpty(packedInstrument))
            {
                if (!IsValidInstrumentId(packedInstrument))
                {
                    error = "演奏码的音色标识无效";
                    return false;
                }
                instrumentId = packedInstrument;
            }

            layout = payload.Layout is "Genshin21" ? "Genshin21" : "Sky15";
            octave = Math.Clamp(payload.Octave, 2, 6);

            int previous = 0;
            foreach (var dto in payload.Notes)
            {
                if (dto.T < previous || dto.T < 0 || dto.T > MaxDurationMs ||
                    dto.M < 0 || dto.M > 127 || dto.D < 10 || dto.D > MaxDurationMs ||
                    dto.V < 1 || dto.V > 127)
                {
                    error = "演奏码包含越界或乱序音符";
                    notes.Clear();
                    return false;
                }

                notes.Add(new SongNote
                {
                    Time = dto.T / 1000.0,
                    Midi = dto.M,
                    Duration = dto.D / 1000.0,
                    Velocity = dto.V / 127f,
                });
                previous = dto.T;
            }

            if (notes.Count == 0) { error = "演奏码没有音符"; return false; }
            return true;
        }
        catch (Exception)
        {
            notes.Clear();
            instrumentId = DefaultInstrumentId;
            error = "演奏码无法解析";
            return false;
        }
    }

    private static string NormalizeInstrumentId(string? instrumentId)
        => IsValidInstrumentId(instrumentId) ? instrumentId! : DefaultInstrumentId;

    private static float ToFinite(float value, float fallback)
        => float.IsFinite(value) ? value : fallback;

    /// <summary>把秒转成毫秒并收敛到 [minimumSeconds, 10 分钟]；非有限值按边界处理。</summary>
    private static int ToMilliseconds(double seconds, double minimumSeconds)
    {
        if (double.IsNaN(seconds) || double.IsNegativeInfinity(seconds))
            return (int)Math.Round(minimumSeconds * 1000.0);
        if (double.IsPositiveInfinity(seconds))
            return MaxDurationMs;

        double ms = Math.Round(Math.Max(minimumSeconds, seconds) * 1000.0);
        if (ms < 0) return 0;
        if (ms > MaxDurationMs) return MaxDurationMs;
        return (int)ms;
    }

    private static string ToBase64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        string padded = text.Replace('-', '+').Replace('_', '/');
        padded += new string('=', (4 - padded.Length % 4) % 4);
        return Convert.FromBase64String(padded);
    }
}
