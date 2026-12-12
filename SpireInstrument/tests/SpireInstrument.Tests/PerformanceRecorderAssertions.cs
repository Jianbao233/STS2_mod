using System;
using System.Collections.Generic;
using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Tests;

/// <summary>
/// [H] 真实按下 / 松开录音模型的离线断言。
///
/// 这一层最容易出的不是崩溃，而是**听感上“时值不对”**：
/// 旧实现按下就写死 0.4 秒、松键完全没记录，快弹和长按回放出来都一样；
/// 时钟回拨还会让音符倒序；超过 512 音时旧代码会悄悄截断。
/// 这里把这些行为全部钉成可断言的边界。
/// </summary>
public static class PerformanceRecorderAssertions
{
    public static void Run(Action<bool, string> check)
    {
        RealPressRelease(check);
        DuplicateAndMinimum(check);
        MonotonicClock(check);
        StopClosesHeldNotes(check);
        CapacityLimit(check);
        DurationLimit(check);
        LoadAndClear(check);
        ReadOnlyAndSanitizing(check);
    }

    private static void RealPressRelease(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        check(!r.IsRecording && r.Count == 0, "[H1] 新建录音器应为空且未录音");

        r.Start(100.0, "guzheng", "Genshin21", 5);
        check(r.IsRecording, "[H1] Start 后应处于录音中");
        check(r.InstrumentId == "guzheng" && r.Layout == "Genshin21" && r.Octave == 5,
              $"[H1] 录音元信息应保留，实际 {r.InstrumentId}/{r.Layout}/C{r.Octave}");

        r.NoteOn(60, 0.8f, 100.0);
        check(r.Count == 1, $"[H1] 按下应立即得到一个音符，实际 {r.Count}");
        check(Near(r.Notes[0].Time, 0.0), $"[H1] Start 时刻应是时间 0，实际 {r.Notes[0].Time}");

        r.NoteOn(64, 0.6f, 100.5);
        r.NoteOff(60, 101.25);
        r.NoteOff(64, 101.5);

        check(r.Count == 2, $"[H1] 两个按下应得到两个音符，实际 {r.Count}");
        check(r.Notes[0].Midi == 60 && r.Notes[1].Midi == 64, "[H1] 音符应按按下顺序排列");
        check(Near(r.Notes[0].Time, 0.0) && Near(r.Notes[1].Time, 0.5),
              $"[H1] 按下时间应相对 Start，实际 {r.Notes[0].Time}/{r.Notes[1].Time}");
        check(Near(r.Notes[0].Duration, 1.25),
              $"[H1] 松键应补真实时值 1.25s，实际 {r.Notes[0].Duration}");
        check(Near(r.Notes[1].Duration, 1.0),
              $"[H1] 松键应补真实时值 1.0s，实际 {r.Notes[1].Duration}");
        check(Near(r.Notes[0].Velocity, 0.8) && Near(r.Notes[1].Velocity, 0.6),
              "[H1] 力度应按按下事件保留");
        check(!r.HasError, $"[H1] 合法操作不应报错，实际 {r.LastError}");

        r.Stop(102.0);
        check(!r.IsRecording, "[H1] Stop 后应退出录音状态");
        check(r.Count == 2, "[H1] Stop 不应改变已完成音符的数量");
    }

    private static void DuplicateAndMinimum(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        r.Start(0, "harp", "Sky15", 4);

        r.NoteOn(60, 0.8f, 0.1);
        r.NoteOn(60, 0.2f, 0.2);   // 键盘 echo / 双路径：按住期间重复按下
        check(r.Count == 1, $"[H2] 同一音高按住期间重复按下不应重复记谱，实际 {r.Count}");
        check(Near(r.Notes[0].Velocity, 0.8), "[H2] 重复按下不应覆盖第一次的力度");

        r.NoteOff(60, 0.3);
        check(Near(r.Notes[0].Duration, 0.2),
              $"[H2] 时值应从第一次按下算起（0.2s），实际 {r.Notes[0].Duration}");

        r.NoteOff(72, 0.4);   // 没有对应按住音
        check(r.Count == 1, "[H2] 重复/无对应松键应安全忽略");

        r.NoteOn(60, 0.8f, 1.0);   // 松开后再次按下是新的音
        check(r.Count == 2, "[H2] 松开后再次按下应记为新音符");
        check(Near(r.Notes[1].Time, 1.0), "[H2] 新音符应有独立起点");

        var m = new PerformanceRecorder();
        m.Start(0, "harp", "Sky15", 4);
        m.NoteOn(60, 0.8f, 1.0);
        m.NoteOff(60, 1.0);
        check(Near(m.Notes[0].Duration, PerformanceRecorder.MinDurationSeconds),
              $"[H2] 极短按键时值应保底 0.01s，实际 {m.Notes[0].Duration}");
    }

    private static void MonotonicClock(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        r.Start(10.0, "harp", "Sky15", 4);

        r.NoteOn(60, 0.8f, 10.5);   // 0.5
        r.NoteOn(64, 0.8f, 10.2);   // 时钟回拨：不能排到 60 前面
        check(r.Count == 2, "[H3] 应保留两个音");
        check(Near(r.Notes[0].Time, 0.5) && Near(r.Notes[1].Time, 0.5),
              $"[H3] 乱序事件应夹到最近有效时刻，实际 {r.Notes[0].Time}/{r.Notes[1].Time}");

        r.NoteOff(60, 10.1);   // 松键早于上一次事件：按最近有效时刻闭合
        check(Near(r.Notes[0].Duration, PerformanceRecorder.MinDurationSeconds),
              $"[H3] 倒序松键时值应保底 0.01s，实际 {r.Notes[0].Duration}");

        r.NoteOff(64, 10.6);
        check(Near(r.Notes[1].Duration, 0.1),
              $"[H3] 正常松键仍应按时值 0.1s，实际 {r.Notes[1].Duration}");
        check(r.Notes[0].Time <= r.Notes[1].Time, "[H3] 导出音符必须保持时间有序");
    }

    private static void StopClosesHeldNotes(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        r.Start(0, "harp", "Sky15", 4);
        r.NoteOn(60, 0.8f, 0.0);
        r.NoteOn(64, 0.8f, 0.5);
        r.Stop(2.0);

        check(!r.IsRecording, "[H4] Stop 后应退出录音状态");
        check(r.Count == 2, "[H4] Stop 应保留已按下的两个音");
        check(Near(r.Notes[0].Duration, 2.0),
              $"[H4] 未松音应由 Stop 闭合到 2.0s，实际 {r.Notes[0].Duration}");
        check(Near(r.Notes[1].Duration, 1.5),
              $"[H4] 后按的音应闭合到 1.5s，实际 {r.Notes[1].Duration}");

        r.NoteOff(60, 3.0);   // Stop 之后不应再改时值
        check(Near(r.Notes[0].Duration, 2.0), "[H4] Stop 后松键不应改变已闭合的时值");
        r.Stop(4.0);
        check(r.Count == 2, "[H4] 重复 Stop 应幂等");
    }

    private static void CapacityLimit(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        r.Start(0, "harp", "Sky15", 4);
        for (int i = 0; i < PerformanceRecorder.MaxNotes; i++)
        {
            double t = i * 0.002;
            r.NoteOn(60, 0.8f, t);
            r.NoteOff(60, t);
        }

        check(r.Count == PerformanceRecorder.MaxNotes,
              $"[H5] 应恰好录满 {PerformanceRecorder.MaxNotes} 个音，实际 {r.Count}");
        check(!r.HasError, $"[H5] 上限以内不应报错，实际 {r.LastError}");

        r.NoteOn(62, 0.8f, 2.0);   // 第 513 个
        check(r.Count == PerformanceRecorder.MaxNotes,
              $"[H5] 第 {PerformanceRecorder.MaxNotes + 1} 个音必须被拒绝，不能挤掉旧音，实际 {r.Count}");
        check(r.HasError && r.LastError.Contains(PerformanceRecorder.MaxNotes.ToString(), StringComparison.Ordinal),
              $"[H5] 越界应明确报错并包含 512，实际 {r.LastError}");
        check(Near(r.Notes[0].Time, 0.0) &&
              Near(r.Notes[PerformanceRecorder.MaxNotes - 1].Time, (PerformanceRecorder.MaxNotes - 1) * 0.002),
              "[H5] 拒绝新音时不能悄悄截断/移动已有音符");
    }

    private static void DurationLimit(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        r.Start(0, "harp", "Sky15", 4);

        r.NoteOn(60, 0.8f, 599.0);
        r.NoteOff(60, 600.0);
        check(r.Count == 1 && Near(r.Notes[0].Duration, 1.0),
              $"[H6] 10 分钟内的音符应正常闭合，实际 count={r.Count} dur={r.Notes[0].Duration}");
        check(!r.HasError, $"[H6] 恰好 10 分钟时不应报错，实际 {r.LastError}");

        r.NoteOn(62, 0.8f, 600.0);   // 正好在上限
        check(r.Count == 2 && Near(r.Notes[1].Time, 600.0),
              $"[H6] 正好 10 分钟的音符应允许，实际 count={r.Count}");
        r.NoteOff(62, 600.0);

        r.NoteOn(64, 0.8f, 600.001);   // 超过上限
        check(r.Count == 2, "[H6] 超过 10 分钟后不应继续新增音符");
        check(r.HasError && r.LastError.Contains("10 分钟", StringComparison.Ordinal),
              $"[H6] 超过 10 分钟应明确报错，实际 {r.LastError}");

        var s = new PerformanceRecorder();
        s.Start(0, "harp", "Sky15", 4);
        s.NoteOn(60, 0.8f, 0.0);
        s.Stop(700.0);
        check(!s.IsRecording && s.Count == 1, "[H6] Stop 超过上限也应闭合记录");
        check(Near(s.Notes[0].Duration, PerformanceRecorder.MaxDurationSeconds),
              $"[H6] Stop 超过 10 分钟时值应夹到 600s，实际 {s.Notes[0].Duration}");
        check(s.HasError && s.LastError.Contains("10 分钟", StringComparison.Ordinal),
              $"[H6] Stop 越界应明确报错而不是静默截断，实际 {s.LastError}");

        var t = new PerformanceRecorder();
        t.Start(0, "harp", "Sky15", 4);
        t.NoteOn(60, 0.8f, 599.5);
        t.Stop(605.0);
        check(Near(t.Notes[0].Duration, 0.5),
              $"[H6] 越界前按下的音只能闭合到 600s（0.5s），实际 {t.Notes[0].Duration}");
    }

    private static void LoadAndClear(Action<bool, string> check)
    {
        var r = new PerformanceRecorder();
        var notes = new List<SongNote>
        {
            new() { Time = 1.0, Midi = 64, Duration = 0.5, Velocity = 0.6f },
            new() { Time = 0.25, Midi = 60, Duration = 0.75, Velocity = 0.9f },
            new() { Time = 1.0, Midi = 67, Duration = 0.25, Velocity = 0.7f },
        };
        r.Load(notes, "organ", "Genshin21", 5);

        check(!r.IsRecording, "[H7] Load 后不应处于录音状态");
        check(r.Count == 3, $"[H7] Load 应保留全部音符，实际 {r.Count}");
        check(r.Notes[0].Midi == 60 && r.Notes[1].Midi == 64 && r.Notes[2].Midi == 67,
              "[H7] Load 应按时间排序，同一时刻保持输入顺序");
        check(Near(r.Notes[0].Time, 0.25) && Near(r.Notes[1].Time, 1.0) && Near(r.Notes[2].Time, 1.0),
              "[H7] Load 后的时间应保持原值");
        check(Near(r.Notes[0].Duration, 0.75) && Near(r.Notes[1].Duration, 0.5) &&
              Near(r.Notes[2].Duration, 0.25),
              "[H7] Load 应保留每个音的时值");
        check(r.InstrumentId == "organ" && r.Layout == "Genshin21" && r.Octave == 5,
              "[H7] Load 应保留音色/布局/八度元信息");
        check(!r.HasError, $"[H7] 合法导入不应报错，实际 {r.LastError}");

        var tooMany = new List<SongNote>();
        for (int i = 0; i < PerformanceRecorder.MaxNotes + 1; i++)
        {
            tooMany.Add(new SongNote { Time = i * 0.001, Midi = 60, Duration = 0.1, Velocity = 0.8f });
        }
        r.Load(tooMany, "harp", "Sky15", 4);
        check(r.Count == 0, $"[H7] 超限导入应整体拒绝，不能只留下前 512 个，实际 {r.Count}");
        check(r.HasError && r.LastError.Contains("512", StringComparison.Ordinal),
              $"[H7] 超限导入应明确报错，实际 {r.LastError}");

        r.Load(new[] { new SongNote { Time = 600.1, Midi = 60, Duration = 0.2, Velocity = 0.8f } },
               "harp", "Sky15", 4);
        check(r.Count == 0, "[H7] 超过 10 分钟的导入应整体拒绝");
        check(r.HasError && r.LastError.Contains("越界", StringComparison.Ordinal),
              $"[H7] 越界导入应明确报错，实际 {r.LastError}");

        r.Load(Array.Empty<SongNote>(), "harp", "Sky15", 4);
        check(r.Count == 0 && !r.HasError, "[H7] 空导入是合法的空录音");

        r.Start(0, "guzheng", "Sky15", 4);
        r.NoteOn(60, 0.8f, 0.0);
        r.NoteOff(60, 0.5);
        r.Clear();
        check(!r.IsRecording && r.Count == 0 && r.Notes.Count == 0,
              "[H7] Clear 应停止录音并清空音符");
        check(!r.HasError, "[H7] Clear 应清空错误状态");
    }

    private static void ReadOnlyAndSanitizing(Action<bool, string> check)
    {
        var idle = new PerformanceRecorder();
        idle.NoteOn(60, 0.8f, 1.0);
        idle.NoteOff(60, 2.0);
        idle.Stop(3.0);
        check(idle.Count == 0 && !idle.IsRecording,
              "[H8] 未 Start 时按下/松开/停止都应安全忽略");

        var r = new PerformanceRecorder();
        r.Start(0, "bad id", "Bogus", 99);
        check(r.InstrumentId == PerformanceCode.DefaultInstrumentId && r.Layout == "Sky15" && r.Octave == 6,
              $"[H8] 非法音色/布局/八度应收敛，实际 {r.InstrumentId}/{r.Layout}/C{r.Octave}");
        check(r.HasError, "[H8] 非法音色标识应明确报错");

        r.NoteOn(200, 2.0f, 0.0);    // 越界音高/力度应收敛
        r.NoteOn(-5, -1.0f, 0.1);
        check(r.Count == 2, "[H8] 越界音高仍应记录为合法音");
        check(r.Notes[0].Midi == 127 && Near(r.Notes[0].Velocity, 1.0),
              $"[H8] 音高 200/力度 2.0 应收敛到 127/1.0，实际 {r.Notes[0].Midi}/{r.Notes[0].Velocity}");
        check(r.Notes[1].Midi == 0 && Near(r.Notes[1].Velocity, 0.01),
              $"[H8] 音高 -5/力度 -1 应收敛到 0/0.01，实际 {r.Notes[1].Midi}/{r.Notes[1].Velocity}");

        check(r.Notes is IReadOnlyList<SongNote> && r.Notes is not List<SongNote>,
              "[H8] Notes 应是只读视图，不能把内部 List 暴露出去");
        bool threw = false;
        try { ((IList<SongNote>)r.Notes).Clear(); }
        catch (NotSupportedException) { threw = true; }
        check(threw, "[H8] 外部不能通过接口修改内部音符列表");
    }

    private static bool Near(double actual, double expected, double epsilon = 1e-6)
        => Math.Abs(actual - expected) <= epsilon;
}
