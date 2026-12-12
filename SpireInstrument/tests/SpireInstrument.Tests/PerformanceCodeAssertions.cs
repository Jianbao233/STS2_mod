using System;
using System.Collections.Generic;
using System.Text;
using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Tests;

public static class PerformanceCodeAssertions
{
    public static void Run(Action<bool, string> check)
    {
        var source = new List<SongNote>
        {
            new() { Time = 0.0, Midi = 60, Duration = 0.45, Velocity = 0.8f },
            new() { Time = 0.52, Midi = 64, Duration = 0.30, Velocity = 0.65f },
            new() { Time = 1.10, Midi = 67, Duration = 0.60, Velocity = 1.0f },
        };

        string code = PerformanceCode.Encode(source, "Genshin21", 5);
        check(code.StartsWith("SI3:"), "[G] 演奏码必须带 SI3 前缀");
        check(code.Length < 512, $"[G] 三个音符的演奏码应保持短小，实际长度 {code.Length}");

        bool ok = PerformanceCode.TryDecode(code, out var decoded, out string layout, out int octave, out string error);
        check(ok && error.Length == 0, $"[G] 合法演奏码应能解码，错误：{error}");
        check(layout == "Genshin21" && octave == 5, $"[G] 演奏码应保留布局/八度，实际 {layout}/C{octave}");
        check(decoded.Count == source.Count, $"[G] 解码音符数量应保持，实际 {decoded.Count}");
        for (int i = 0; i < Math.Min(source.Count, decoded.Count); i++)
        {
            check(decoded[i].Midi == source[i].Midi, $"[G] 音高往返失败 index={i}");
            check(Math.Abs(decoded[i].Time - source[i].Time) < 0.0011, $"[G] 时间往返失败 index={i}");
            check(Math.Abs(decoded[i].Duration - source[i].Duration) < 0.0011, $"[G] 时值往返失败 index={i}");
            check(Math.Abs(decoded[i].Velocity - source[i].Velocity) < 0.01, $"[G] 力度往返失败 index={i}");
        }

        check(!PerformanceCode.TryDecode("", out _, out _, out _, out _), "[G] 空演奏码必须拒绝");
        check(!PerformanceCode.TryDecode("nope", out _, out _, out _, out _), "[G] 无前缀文本必须拒绝");
        check(!PerformanceCode.TryDecode("SI3:not-base64", out _, out _, out _, out _), "[G] 损坏的 Base64 必须拒绝");

        // 编码时会把超出边界的单个输入收敛到安全范围，防止用户手改记录拖垮回放。
        var clamped = new List<SongNote>
        {
            new() { Time = -1, Midi = -5, Duration = 0, Velocity = 2f },
        };
        string safe = PerformanceCode.Encode(clamped, "invalid", 99);
        check(PerformanceCode.TryDecode(safe, out var safeNotes, out string safeLayout, out int safeOctave, out _),
              "[G] 编码器应能收敛边界输入并生成可解码演奏码");
        check(safeLayout == "Sky15" && safeOctave == 6, "[G] 非法布局/八度应收敛到 Sky15/C6");

        var tooMany = new List<SongNote>();
        for (int i = 0; i < 513; i++) tooMany.Add(new SongNote { Time = i * 0.1, Midi = 60, Duration = 0.1, Velocity = 0.8f });
        check(!PerformanceCode.TryEncode(tooMany, "Sky15", 4, out _, out string tooManyError) &&
              tooManyError.Contains("512"), "[G] 超过 512 个音符时应拒绝生成分享码");
        bool legacyThrew = false;
        string legacyError = string.Empty;
        try { PerformanceCode.Encode(tooMany, "Sky15", 4); }
        catch (ArgumentException ex) { legacyThrew = true; legacyError = ex.Message; }
        check(legacyThrew && legacyError.Contains("512"),
              $"[G] 旧 Encode 超限也必须明确抛错而不是悄悄截断，实际：{legacyError}");

        var tooLong = new List<SongNote>
        {
            new() { Time = 600.1, Midi = 60, Duration = 0.2, Velocity = 0.8f },
        };
        check(!PerformanceCode.TryEncode(tooLong, "Sky15", 4, out _, out string tooLongError) &&
              tooLongError.Contains("10 分钟"), "[G] 超过 10 分钟时应拒绝生成分享码");
        check(safeNotes.Count == 1 && safeNotes[0].Midi == 0 && safeNotes[0].Time == 0,
              "[G] 越界音符应收敛到合法的起点和音高");

        // 边界是“恰好允许”，不是“接近就拒绝”。
        var atLimit = new List<SongNote>
        {
            new() { Time = 600.0, Midi = 60, Duration = 0.01, Velocity = 0.8f },
        };
        check(PerformanceCode.TryEncode(atLimit, "Sky15", 4, out string atLimitCode, out string atLimitError),
              $"[G] 正好 10 分钟、10ms 时值的音符应允许编码，错误：{atLimitError}");
        check(PerformanceCode.TryDecode(atLimitCode, out var atLimitNotes, out _, out _, out _) &&
              atLimitNotes.Count == 1 && Math.Abs(atLimitNotes[0].Time - 600.0) < 1e-9 &&
              Math.Abs(atLimitNotes[0].Duration - 0.01) < 1e-9,
              "[G] 边界音符应能精确往返");

        // ── 音色字段：新码保存音色，旧码默认 harp ─────────────────────
        check(PerformanceCode.TryDecode(code, out _, out string legacyInstrument, out _, out _, out _) &&
              legacyInstrument == PerformanceCode.DefaultInstrumentId,
              $"[G] 旧 SI3 演奏码（无音色字段）应默认 {PerformanceCode.DefaultInstrumentId}");

        bool withInstOk = PerformanceCode.TryEncode(source, "guzheng", "Genshin21", 5,
                                                    out string withInstCode, out string withInstError);
        check(withInstOk && withInstError.Length == 0,
              $"[G] 带音色的编码应成功，错误：{withInstError}");
        check(PerformanceCode.TryDecode(withInstCode, out var withInstNotes, out string decodedInstrument,
                                        out string decodedLayout, out int decodedOctave, out string withInstDecodeError),
              $"[G] 带音色的演奏码应能解码，错误：{withInstDecodeError}");
        check(decodedInstrument == "guzheng", $"[G] 音色应随演奏码往返，实际 {decodedInstrument}");
        check(decodedLayout == "Genshin21" && decodedOctave == 5,
              $"[G] 新码仍应保留布局/八度，实际 {decodedLayout}/C{decodedOctave}");
        check(withInstNotes.Count == source.Count, $"[G] 新码音符数量应保持，实际 {withInstNotes.Count}");

        // 旧解码入口必须还能读新码（音色被忽略，音符/布局/八度不变）。
        check(PerformanceCode.TryDecode(withInstCode, out var legacyNotes, out string legacyLayout,
                                        out int legacyOctave, out _) &&
              legacyLayout == "Genshin21" && legacyOctave == 5 && legacyNotes.Count == source.Count,
              "[G] 旧 TryDecode 必须仍能读带音色的新码");

        // 默认音色 harp 不写字段；显式空/null 也按默认处理。
        check(PerformanceCode.TryEncode(source, PerformanceCode.DefaultInstrumentId, "Sky15", 4,
                                        out string harpCode, out _) &&
              !DecodeJson(harpCode).Contains("\"i\"", StringComparison.Ordinal),
              "[G] 默认 harp 不应写入音色字段（保持旧码体积与格式）");
        check(PerformanceCode.TryEncode(source, "", "Sky15", 4, out string emptyIdCode, out _) &&
              PerformanceCode.TryDecode(emptyIdCode, out _, out string emptyIdInstrument, out _, out _, out _) &&
              emptyIdInstrument == PerformanceCode.DefaultInstrumentId,
              "[G] 空音色标识应按默认 harp 处理");
        check(PerformanceCode.TryEncode(source, null, "Sky15", 4, out _, out _),
              "[G] null 音色标识应按默认 harp 处理");

        // 标识校验：非 ASCII、空格、超长、标点一律拒绝，不能让脏标识进入分享码。
        string[] badInstrumentIds =
        {
            "bad id", "härp", "a.b", "a/b", "竖琴",
            new string('a', PerformanceCode.MaxInstrumentIdLength + 1),
        };
        foreach (string bad in badInstrumentIds)
        {
            check(!PerformanceCode.TryEncode(source, bad, "Sky15", 4, out _, out string badIdError) &&
                  badIdError.Contains("音色"),
                  $"[G] 非法音色标识应被拒绝：{bad}");
        }

        string maxLengthId = new string('a', PerformanceCode.MaxInstrumentIdLength);
        check(PerformanceCode.TryEncode(source, maxLengthId, "Sky15", 4, out string maxIdCode, out _) &&
              PerformanceCode.TryDecode(maxIdCode, out _, out string decodedMaxId, out _, out _, out _) &&
              decodedMaxId == maxLengthId,
              "[G] 32 字符的合法音色标识应能往返");

        // 手改/损坏的 payload：非法 i 字段必须整体拒绝，而不是回退成 harp。
        string badPayload = "SI3:" + Base64Url(
            "{\"layout\":\"Sky15\",\"octave\":4,\"i\":\"bad id\",\"notes\":[{\"t\":0,\"m\":60,\"d\":100,\"v\":100}]}");
        check(!PerformanceCode.TryDecode(badPayload, out _, out _, out _, out _, out string badPayloadError) &&
              badPayloadError.Contains("音色"),
              $"[G] payload 内非法音色标识应拒绝，实际错误：{badPayloadError}");

        // 超长字符串应在解码/分配之前被拒绝（防手改或粘贴垃圾拖垮 UI）。
        check(!PerformanceCode.TryDecode("SI3:" + new string('A', PerformanceCode.MaxCodeLength),
                                         out _, out _, out _, out _, out string longCodeError) &&
              longCodeError.Contains("过长"),
              $"[G] 超长演奏码应被明确拒绝，实际错误：{longCodeError}");
    }

    private static string Base64Url(string json)
    {
        string text = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        return text.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string DecodeJson(string code)
    {
        string text = code[(code.IndexOf(':') + 1)..].Replace('-', '+').Replace('_', '/');
        text += new string('=', (4 - text.Length % 4) % 4);
        return Encoding.UTF8.GetString(Convert.FromBase64String(text));
    }
}
