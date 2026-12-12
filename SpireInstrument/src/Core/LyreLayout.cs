using System;
using System.Collections.Generic;

namespace SpireInstrument.Core;

/// <summary>弦乐键盘布局（对齐《光遇》与《原神》）。</summary>
public enum LyreKind
{
    /// <summary>《原神》风物之诗琴：3 行 × 7 列 = 21 键，**每行一个完整八度**，顶行最高。</summary>
    Genshin21,

    /// <summary>《光遇》乐器：3 行 × 5 列 = 15 键，**自然音阶连续跨两八度**，顶行最低。</summary>
    Sky15,
}

/// <summary>一个弦乐键位的全部信息。</summary>
public readonly record struct LyreSlot(int Index, int Row, int Col, int Midi, string Note, string Label, string Key);

/// <summary>
/// 弦乐布局（**纯逻辑，不引用 Godot**，可离线自检）。
///
/// 两套布局都是**自然音阶（无半音）**，所以随便按都不会难听 —— 这是"不劝退"的根本原因。
///
/// 统一约定：<see cref="LyreSlot.Index"/> 与 <see cref="LyreSlot.Key"/> 一律**行优先、从屏幕顶行开始**；
/// <paramref name="baseMidi"/> 的含义是**该布局的最低那个 do**（两套布局一致，便于与主键盘的
/// <see cref="ScaleMath.BaseMidi"/> 对齐）。各布局最低/最高音：Genshin21 = base .. base+35，
/// Sky15 = base .. base+24。
///
/// 依据：
///  * 原神：3×7=21 键，**每行一个完整八度**（do re mi fa sol la ti），顶行 = 高音谱号（最高）——
///    slot 0..6 = do..ti（base+24..base+35），slot 7..13 = 中音八度，slot 14..20 = 低音八度。
///  * 光遇：3×5=15 键，官方说明 15 个音 = **2 个八度**、按屏幕行优先连续排布
///    （见 thatgamecompany 帮助页 FAQ #1345）—— slot 0..14 = 自然音阶连续上行，index 0 在顶行。
///    键盘映射采用 sky-piano 社区默认的 3×5 位置映射
///    （https://github.com/Shuozeli/sky-piano#key-mapping）：YUIOP / HJKL; / NM,./。
/// </summary>
public static class LyreLayout
{
    /// <summary>自然音阶各级相对主音的半音数（do re mi sol la ti 的对应值，顺序为 do re mi fa sol la ti）。</summary>
    public static readonly int[] Degrees = { 0, 2, 4, 5, 7, 9, 11 };

    /// <summary>音名（与 Degrees 对应）。</summary>
    public static readonly string[] DegreeNames = { "do", "re", "mi", "fa", "sol", "la", "ti" };

    /// <summary>光遇键位（3×5，行优先 == 屏幕行优先）：顶行 YUIOP / 中行 HJKL; / 底行 NM,./。</summary>
    private static readonly string[][] SkyKeyRows =
    {
        new[] { "Y", "U", "I", "O", "P" },
        new[] { "H", "J", "K", "L", ";" },
        new[] { "N", "M", ",", ".", "/" },
    };

    /// <summary>原神键位（3×7 行优先）：顶行 QWERTYU / 中行 ASDFGHJ / 底行 ZXCVBNM。</summary>
    private static readonly string[][] GenshinKeyRows =
    {
        new[] { "Q", "W", "E", "R", "T", "Y", "U" },
        new[] { "A", "S", "D", "F", "G", "H", "J" },
        new[] { "Z", "X", "C", "V", "B", "N", "M" },
    };

    public static int Rows(LyreKind kind) => 3;

    public static int Cols(LyreKind kind) => kind == LyreKind.Genshin21 ? 7 : 5;

    public static int SlotCount(LyreKind kind) => Rows(kind) * Cols(kind);

    /// <summary>该布局覆盖的半音跨度（最高音 − baseMidi）。原神 21 键 = 35，光遇 15 键 = 24。</summary>
    public static int SpanSemitones(LyreKind kind) => kind == LyreKind.Genshin21 ? 35 : 24;

    /// <summary>
    /// 第 <paramref name="index"/> 个键（**行优先，0 = 屏幕左上**）。
    /// <paramref name="baseMidi"/> = 该布局**最低**那个 do 的音高（两套布局都按它推算）。
    /// </summary>
    public static LyreSlot Slot(LyreKind kind, int index, int baseMidi)
    {
        int cols = Cols(kind);
        int row = index / cols;
        int col = index % cols;
        int rows = Rows(kind);

        int midi;
        string note;
        string label;

        if (kind == LyreKind.Genshin21)
        {
            // 每行一个完整八度；**顶行最高**（截图：顶行是高音谱号）
            int octaveFromBottom = rows - 1 - row;
            midi = baseMidi + octaveFromBottom * 12 + Degrees[col];
            note = DegreeNames[col];
            // 简谱记法：高音加 '、中音不加、低音加 ,（对照原神顶/中/底三行）
            string mark = row == 0 ? "'" : (row == 2 ? "," : "");
            label = (col + 1) + mark;
        }
        else
        {
            // 连续自然音阶跨行：index 0..14 直接映射到音阶级数（顶行最低）
            midi = baseMidi + (index / 7) * 12 + Degrees[index % 7];
            note = DegreeNames[index % 7];
            // 光遇玩家谱通用位置记法：顶行 A1–A5 / 中行 B1–B5 / 底行 C1–C5。
            // 它表示面板行列，而非音阶八度；因此与下方连续音高计算分开。
            char group = (char)('A' + row);
            label = group + (col + 1).ToString();
        }

        return new LyreSlot(index, row, col, midi, note, label, KeyAt(kind, index));
    }

    /// <summary>整套键位（行优先，与屏幕排布一致）。</summary>
    public static List<LyreSlot> All(LyreKind kind, int baseMidi)
    {
        var list = new List<LyreSlot>(SlotCount(kind));
        for (int i = 0; i < SlotCount(kind); i++) list.Add(Slot(kind, i, baseMidi));
        return list;
    }

    /// <summary>算上低音行的锚点：<paramref name="octave"/> 对应布局中**最低那个 do** 的八度。</summary>
    public static int AnchorMidi(int octave) => ScaleMath.BaseMidi(Math.Clamp(octave, 0, 6));

    /// <summary>槽位 → 实际音高（越界槽位夹到两端）。</summary>
    public static int SlotToMidi(LyreKind kind, int slot, int baseMidi)
        => Slot(kind, Math.Clamp(slot, 0, SlotCount(kind) - 1), baseMidi).Midi;

    /// <summary>
    /// 任意音高 → 最近的槽位（**唯一**：距离相同则取音高更低的槽位）。
    /// 这套布局没有半音，所以非音阶音会被吸附到最近的自然音 —— 与五声吸附同一思路。
    /// </summary>
    public static int MidiToSlot(LyreKind kind, int midi, int baseMidi)
    {
        int best = 0;
        int bestDist = int.MaxValue;
        int bestMidi = int.MaxValue;
        for (int i = 0; i < SlotCount(kind); i++)
        {
            int candidateMidi = SlotToMidi(kind, i, baseMidi);
            int dist = Math.Abs(candidateMidi - midi);
            if (dist < bestDist || (dist == bestDist && candidateMidi < bestMidi))
            {
                bestDist = dist;
                bestMidi = candidateMidi;
                best = i;
            }
        }
        return best;
    }

    /// <summary>槽位 → 键盘键名（原神 QWERTYU… / 光遇 YUIOP…）。</summary>
    public static string KeyAt(LyreKind kind, int slot)
    {
        if (slot < 0 || slot >= SlotCount(kind)) return "";
        int cols = Cols(kind);
        return kind == LyreKind.Genshin21
            ? GenshinKeyRows[slot / cols][slot % cols]
            : SkyKeyRows[slot / cols][slot % cols];
    }

    /// <summary>键盘键名 → 槽位（-1 = 该布局没有这个键）。大小写不敏感。</summary>
    public static int SlotForKey(LyreKind kind, string key)
    {
        if (string.IsNullOrEmpty(key)) return -1;
        string k = key.Trim();
        for (int i = 0; i < SlotCount(kind); i++)
        {
            if (string.Equals(KeyAt(kind, i), k, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    /// <summary>键盘键名 → 实际音高（-1 = 该布局没有这个键）。</summary>
    public static int MidiForKey(LyreKind kind, string key, int baseMidi)
    {
        int slot = SlotForKey(kind, key);
        return slot < 0 ? -1 : SlotToMidi(kind, slot, baseMidi);
    }

    /// <summary>该音高的音级是否正好落在自然音阶上（用于统计"被吸附"的音符数）。</summary>
    public static bool IsDiatonicMidi(int midi)
    {
        int pc = ((midi % 12) + 12) % 12;
        return Array.IndexOf(Degrees, pc) >= 0;
    }
}
