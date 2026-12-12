using System;
using System.Collections.Generic;
using Godot;
using SpireInstrument.Audio;
using SpireInstrument.Core;
using SpireInstrument.Net;
using SpireInstrument.Songs;

namespace SpireInstrument;

/// <summary>Opt-in engine-side regression of audible ownership and session commands, using Dummy audio.</summary>
internal static class SessionProbe
{
    public static void Run(SceneTree tree, Action<bool, string> check, Action done)
    {
        var host = Ui.PanelHost.Instance;
        var session = host?.Session;
        var audio = host?.Audio;
        if (session == null || audio == null) { check(false, "session services missing"); done(); return; }
        session.BeforeConfigurationChange();
        audio.ReleaseAll();
        bool oldMute = ModSettings.MuteAudience, oldCombat = ModSettings.MuteAudienceInCombat;
        int oldLevel = ModSettings.Data.AudienceVolumePercent;
        ModSettings.MuteAudience = false; ModSettings.AudienceVolume = 1; ModSettings.MuteAudienceInCombat = false;
        var audience = session.Audience;
        audience.ReceiveState(new PerformerStateMessage { InstIndex = (byte)InstrumentLibrary.IndexOf("melodica") }, 9001);
        audience.ReceiveNote(new NoteMessage { Kind = NoteMessage.KindOn, KeyIndex = 60, Velocity = 100 }, 9001);
        var remoteVoiceOwner = "peer-9001-live";
        check(audio.VoicesOwned(remoteVoiceOwner) == 1, "remote sustained note has a listener-owned voice");
        host!.SelfTestCollapse();
        check(audio.VoicesOwned(remoteVoiceOwner) == 1, "collapsing the local panel preserves remote audio");

        var song = new Song { Name = "local-practice", Duration = 4 };
        song.Notes.Add(new SongNote { Time = 0, Midi = 60, KeyMidi = 60, Slot = 0, Duration = 2 });
        session.StartSong(song, PlayMode.Learn, "harp", 0.05, broadcast: false);
        var localChart = session.Player.Current;
        var message = new SongSyncMessage { Name = "peer-song", LeadSeconds = 0.05f,
            Notes = new List<SongNotePacket> { new() { Time = 0, Midi = 64, Duration = 2, Velocity = 100 } } };
        audience.ReceiveSong(message, 9001);
        audience.ReceiveSong(message, 9002);
        check(ReferenceEquals(localChart, session.Player.Current) && session.Player.Mode == PlayMode.Learn,
            "two remote songs cannot replace the local practice session");
        check(audience.Peers[9001].Playing && audience.Peers[9002].Playing, "each remote performer owns an independent player");
        audience.SetMuted(9001, true);
        check(audience.Peers[9001].Gain == 0 && audio.VoicesOwned(remoteVoiceOwner) == 0,
            "per-peer mute immediately releases an already sounding note");
        ModSettings.MuteAudience = true;
        audience.ReceiveSong(message, 9002);
        check(audience.Peers[9002].Gain == 0, "master listener mute applies to received charts");
        ModSettings.MuteAudience = false; ModSettings.MuteAudienceInCombat = true; audience.CombatOverride = true;
        audience.ReceiveSong(message, 9002);
        check(audience.Peers[9002].Gain == 0, "combat listener mute applies to received charts");
        audience.CombatOverride = false;
        audience.ReceiveSong(new SongSyncMessage { Notes = new List<SongNotePacket>() }, 9002);
        check(!audience.Peers[9002].Player.IsPlaying && ReferenceEquals(localChart, session.Player.Current),
            "a remote stop stops only that performer");
        check(session.Player.InstrumentId == "harp", "a running player's instrument is frozen for its session");
        check(host.SelfTestRebuildKeepsPlayback(), "rebuilding the panel preserves playback and its stop button");
        session.BeginRecording();
        session.SetMode(PlayMode.Auto);
        check(!session.Recorder.IsRecording, "changing mode closes an empty active recording");

        // Old release timers must not silence a voice that reused the same pooled audio player.
        var oldHandle = audio.PlayPreview(60, 0.7f, InstrumentLibrary.Get("melodica"), 0.05, "probe-reuse");
        audio.ReleaseOwned("probe-reuse");
        VoiceHandle? newest = null;
        for (int i = 0; i < 30; i++) newest = audio.Play(60 + i % 4, 0.5f, InstrumentLibrary.Get("melodica"), "probe-reuse");

        check(host.SelfTestRecordingResizeStart(), "UI rebuild preserves the held recording note and its controls");
        tree.CreateTimer(0.18).Timeout += () =>
        {
            try
            {
                host.SelfTestRecordingResizeEnd();
                check(session.Recorder.Notes.Count == 1 && session.Recorder.Notes[0].Duration >= 0.10,
                    "real session records the actual press-to-release duration");
                check(newest != null && !newest.Finished, "old pool-release timers cannot stop a newer sustained note");
                check(host.SelfTestReplayPreservesSelection(), "recording replay shows its actual title and preserves the selected library song");
            }
            catch (Exception e) { check(false, "session probe: " + e.Message); }
            finally
            {
                session.BeforeConfigurationChange(); audience.Reset(); audience.CombatOverride = null;
                audio.ReleaseOwned("probe-reuse");
                ModSettings.MuteAudience = oldMute; ModSettings.AudienceVolume = oldLevel / 100f;
                ModSettings.MuteAudienceInCombat = oldCombat;
                GD.Print($"{SpireInstrumentMod.LogTag} [SELFTEST] session-probe complete");
                done();
            }
        };
    }
}
