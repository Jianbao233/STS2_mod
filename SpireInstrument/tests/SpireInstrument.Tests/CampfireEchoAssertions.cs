using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Tests;

internal static class CampfireEchoAssertions
{
    public static void Run(Action<bool, string> check)
    {
        var echo = new CampfireEcho();
        foreach (int pitch in new[] { 60, 64, 67 }) echo.Push(pitch);
        check(!echo.Ready && echo.Arrangement == null, "three notes must not play an unfinished phrase");
        echo.Push(72);
        var first = echo.Arrangement!;
        check(first.Duration > 8 && first.MelodyCount == 8, "embers has two four-note phrases");
        echo.ChangeStyle(EchoStyle.Sparks);
        check(echo.Arrangement!.Duration < first.Duration && echo.Motif.SequenceEqual(new[] { 60, 64, 67, 72 }),
            "style changes the groove without changing the motif");
        echo.Push(72);
        check(echo.Motif.SequenceEqual(new[] { 64, 67, 72, 72 }), "keep latest four strikes including repeats");
        echo.Clear();
        check(!echo.Ready && echo.Arrangement == null && echo.Motif.Count == 0, "clear on layout change");

        foreach (var layout in Enum.GetValues<LyreKind>())
        foreach (var style in Enum.GetValues<EchoStyle>())
        for (int octave = 2; octave <= 6; octave++)
        {
            var slots = LyreLayout.All(layout, LyreLayout.AnchorMidi(octave));
            foreach (var key in slots)
            {
                int[] pitches = { key.Midi, slots[0].Midi, slots[^1].Midi, key.Midi };
                var song = CampfireEcho.Compose(pitches, style);
                var melody = song.Notes.Where(n => !n.Bass).ToArray();
                string tag = $"{layout} {style} C{octave} {key.Key}";
                check(melody.Take(4).Select(n => n.Midi % 12).SequenceEqual(pitches.Select(p => p % 12))
                    && melody.Length == 8 && melody[^1].Midi % 12 == 0, $"{tag} melody and cadence");
                check(melody.Take(4).Select((n, i) => n.Midi - pitches[i]).Distinct().Count() == 1,
                    $"{tag} all four notes preserve their relative intervals");
                check(song.Notes.All(n => n.Midi is >= 41 and <= 95 && LyreLayout.IsDiatonicMidi(n.Midi))
                    && song.Duration is >= 7 and <= 9 && song.Notes.Count < 40, $"{tag} range and length");
                check(song.Notes.All(n => !song.Notes.Any(other => other.Midi == n.Midi &&
                    other.Time > n.Time && other.Time + 0.00001 < n.Time + n.Duration)), $"{tag} overlapping unison");
                bool encoded = PerformanceCode.TryEncode(song.Notes, "guzheng", layout.ToString(), octave,
                    out string code, out _);
                check(encoded && PerformanceCode.TryDecode(code, out var copy, out var id, out var keys,
                    out int oct, out _) && id == "guzheng" && keys == layout.ToString() && oct == octave &&
                    copy.Count == song.Notes.Count && copy.Zip(song.Notes).All(pair =>
                        pair.First.Midi == pair.Second.Midi && pair.First.Time == pair.Second.Time &&
                        pair.First.Duration == pair.Second.Duration && pair.First.Velocity == pair.Second.Velocity),
                    $"{tag} exact SI3 round trip");
            }
        }
        var highRow = CampfireEcho.Compose(new[] { 84, 86, 88, 89 }, EchoStyle.Embers);
        check(highRow.Notes.Where(n => !n.Bass).Take(4).Select(n => n.Midi).SequenceEqual(new[] { 72, 74, 76, 77 }),
            "Genshin Q W E R ascends across the upper register");
        foreach (int same in new[] { 60, 65, 71, 72, 84 })
        {
            var song = CampfireEcho.Compose(Enumerable.Repeat(same, 4).ToArray(), EchoStyle.Embers);
            check(song.Notes.Where(n => !n.Bass).Select(n => n.Midi).Distinct().Count() >= 3,
                $"{same} repeated taps produce a melodic answer");
        }
    }
}
