using System;
using System.Collections.Generic;
using SpireInstrument.Core;

namespace SpireInstrument.Songs;

public enum EchoStyle { Embers, Sparks }

/// <summary>自由演奏的四音动机。仅记按键顺序，不改录音、曲库或存档。</summary>
public sealed class CampfireEcho
{
    public const int Length = 4;
    private readonly List<int> _motif = new(Length);
    public IReadOnlyList<int> Motif => _motif;
    public bool Ready => _motif.Count == Length;
    public EchoStyle Style { get; private set; }
    private Song? _arrangement;
    public Song? Arrangement => Ready ? _arrangement ??= Compose(_motif, Style) : null;

    public void Push(int midi)
    {
        if (Ready) _motif.RemoveAt(0);
        _motif.Add(midi);
        _arrangement = null;
    }

    public void ChangeStyle(EchoStyle style)
    {
        Style = style;
        _arrangement = null;
    }

    public void Clear()
    {
        _motif.Clear();
        _arrangement = null;
    }

    // 每半小节一个主音。余烬是舒展的 6/8，星火用切分的 4/4。
    public static int PulseMs(EchoStyle style) => style == EchoStyle.Embers ? 1050 : 880;

    public static Song Compose(IReadOnlyList<int> motif, EchoStyle style)
    {
        ArgumentNullException.ThrowIfNull(motif);
        if (motif.Count != Length) throw new ArgumentException("Expected exactly four notes.", nameof(motif));
        bool calm = style == EchoStyle.Embers;
        int pulse = PulseMs(style);
        var notes = new List<SongNote>(calm ? 32 : 39);
        var tune = new int[8];
        // 整句平移，避免跨八度的上行乐句被折成下行。琴盘跨度最大 35 个半音。
        int low = 127, highNote = 0;
        for (int i = 0; i < Length; i++)
        {
            int pitch = motif[i];
            if (pitch is < 0 or > 127 || !LyreLayout.IsDiatonicMidi(pitch))
                throw new ArgumentOutOfRangeException(nameof(motif));
            low = Math.Min(low, pitch);
            highNote = Math.Max(highNote, pitch);
        }
        int shift = 0;
        while (low + shift < 57) shift += 12;
        while (highNote + shift > 84 && low + shift - 12 >= 57) shift -= 12;
        for (int i = 0; i < Length; i++)
            tune[i] = motif[i] + shift;

        // 回答逆序引用原句中的两个音，再沿邻音落回 C。反复按同一键也能听到起伏。
        int home = tune[3] >= 66 ? 72 : 60;
        int third = home == 72 ? -3 : 4;
        tune[4] = Near(tune[calm ? 2 : 1], home + third);
        tune[5] = Near(tune[calm ? 1 : 0], home);
        if (tune[4] == tune[5]) tune[4] = home + third == tune[5] ? home + 7 : home + third;
        tune[6] = tune[5] < home ? home - 1 : home + 2;
        tune[7] = home;

        void Add(int at, int midi, int duration, int velocity, bool backing = false)
        {
            notes.Add(new SongNote
            {
                Time = at / 1000d, Midi = midi, KeyMidi = midi,
                Duration = duration / 1000d, Velocity = velocity / 127f, Bass = backing
            });
        }

        for (int i = 0; i < tune.Length; i++)
        {
            int at = i * pulse;
            int melody = tune[i];
            bool ending = i == 7;
            // 每个和弦都包含当下的旋律音。相同旋律在后半句可换一种和声。
            int root = i >= 6 ? (ending ? 48 : 43) : Root(melody % 12, (i % 2 == 1) != calm);
            int fifth = root + 7;
            int middle = root + (root is 45 or 50 ? 3 : 4);
            int high = root + 12;
            if (high >= melody - 1) high = middle;
            int strength = (i < Length ? 106 : 90) + (i % 2 == 0 ? 5 : 0);
            Add(at, melody, ending ? pulse + 120 : calm ? 835 : i % 2 == 0 ? 560 : 365, strength);
            Add(at + 30, root, ending ? pulse : calm ? 875 : 410, i % 2 == 0 ? 66 : 56, true);
            if (ending)
            {
                Add(at + 115, fifth, pulse - 115, 48, true);
                Add(at + 215, middle, pulse - 215, 43, true);
            }
            else if (calm)
            {
                Add(at + 350, fifth, 580, 50, true);
                Add(at + 700, i % 2 == 0 ? high : middle, 320, 43, true);
            }
            else
            {
                Add(at + 220, middle, 165, 46, true);
                Add(at + 330, fifth, 255, 61, true);
                Add(at + 660, i % 2 == 0 ? high : melody, 155, i % 2 == 0 ? 50 : 68, true);
            }
        }
        return SongBuilder.FromRecording(notes, calm ? "篝火回响 · 余烬" : "篝火回响 · 星火");
    }

    private static int Near(int pitch, int center)
    {
        while (pitch > center + 6) pitch -= 12;
        while (pitch < center - 5) pitch += 12;
        if (pitch < 57) pitch += 12;
        return pitch;
    }

    // C / Dm / F / G / Am, with an open fifth below the melody.
    private static int Root(int degree, bool alternate) => degree switch
    {
        0 => alternate ? 45 : 48,
        2 => alternate ? 50 : 43,
        4 => alternate ? 48 : 45,
        5 => alternate ? 41 : 50,
        7 => alternate ? 43 : 48,
        9 => alternate ? 45 : 41,
        11 => 43,
        _ => throw new ArgumentOutOfRangeException(nameof(degree))
    };
}
