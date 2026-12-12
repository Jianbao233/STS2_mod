using System;
using System.Collections.Generic;
using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Tests;

public static class SessionBehaviorAssertions
{
    public static void Run(Action<bool, string> check)
    {
        var original = new Song { Name = "long note" };
        original.Notes.Add(new SongNote { Time = 0, Midi = 60, KeyMidi = 72, Slot = 0, Duration = 4 });
        var copy = SongBuilder.Snapshot(original, playablePitch: true, rate: 0.5);
        check(copy.Notes[0].Midi == 72 && original.Notes[0].Midi == 60, "playable arrangement never changes the source pitch");
        check(copy.Notes[0].Duration == 8 && copy.Duration >= 8, "slow practice retains the entire final held note");
        copy.Notes[0].State = NoteState.Hit;
        check(original.Notes[0].State == NoteState.Pending, "local/remote players have isolated note-state snapshots");
        var recording = SongBuilder.FromRecording(original.Notes, "copy");
        recording.Notes[0].State = NoteState.Missed;
        check(original.Notes[0].State == NoteState.Pending && recording.Duration == 4, "recording playback preserves duration without sharing mutable judgement state");

        var chart = new Song();
        chart.Notes.Add(new SongNote { Midi = 60, KeyMidi = 60, Time = 0 });
        chart.Notes.Add(new SongNote { Midi = 62, KeyMidi = 62, Time = 1 });
        var judge = new LearnJudge(chart);
        judge.Press(60, 0);
        judge.Tick(2, true, new List<SongNote>());
        check(judge.Hits == 1 && judge.AutoPlayed == 1 && Math.Abs(judge.Accuracy - 0.5) < 0.001,
            "one manual hit plus one assisted note is 50 percent manual accuracy");
        check(judge.Combo == 0, "assistance does not preserve a manual combo");

        check(AudiencePolicy.Gain(70, false, false, false, false) == 0.7f, "listener level applies to live notes and charts");
        check(AudiencePolicy.Gain(70, true, false, false, false) == 0, "master listener mute blocks both audio paths");
        check(AudiencePolicy.Gain(70, false, true, false, false) == 0, "per-player mute blocks both audio paths");
        check(AudiencePolicy.Gain(70, false, false, true, true) == 0, "combat listener mute blocks both audio paths");
        check(AudiencePolicy.Gain(70, false, false, true, false) == 0.7f, "listener level returns after combat");
        check(AudiencePolicy.Gain(120, false, false, false, false) == 1, "listener gain clamps malformed settings");
    }
}
