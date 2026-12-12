using System;
using System.Collections.Generic;
using Godot;
using SpireInstrument.Audio;
using SpireInstrument.Core;
using SpireInstrument.Net;

namespace SpireInstrument.Songs;

/// <summary>Local performance commands. Rendering and listener playback never own this state.</summary>
public partial class PerformanceSession : Node
{
    private const string LiveOwner = "local-live";
    private readonly InstrumentAudio _audio;
    private readonly InstrumentNet _net;
    private readonly Dictionary<int, (VoiceHandle Handle, InstrumentDef Instrument)> _held = new();
    private readonly List<VoiceHandle> _pedal = new();
    private bool _pedalDown;
    private bool _broadcastSong;
    private string _announcedInstrumentId = "";
    public SongPlayer Player { get; }
    public AudienceSession Audience { get; }
    public PerformanceRecorder Recorder { get; } = new();
    public CampfireEcho Echo { get; } = new();
    public bool EchoPlaying { get; private set; }
    public PlayMode Mode { get; private set; } = PlayMode.Free;
    public event Action? Changed;

    public PerformanceSession(InstrumentAudio audio, SongPlayer player, InstrumentNet net)
    {
        _audio = audio; Player = player; _net = net;
        Audience = new AudienceSession(audio, net) { Name = "Audience" };
        net.ConnectionChanged += BroadcastState;
        Player.Completed += OnCompleted;
    }

    public override void _Ready() => AddChild(Audience);
    public override void _Process(double delta)
    {
        _net.Update();
        if (Recorder.IsRecording && (Recorder.InstrumentId != ModSettings.InstrumentId ||
            Recorder.Layout != ModSettings.Data.Layout || Recorder.Octave != ModSettings.Octave))
            StopRecording();
    }
    public override void _ExitTree()
    {
        _net.ConnectionChanged -= BroadcastState;
        Player.Completed -= OnCompleted;
        ReleaseManual();
        Recorder.Stop(Now());
    }

    public void SetMode(PlayMode mode)
    {
        if (Mode == mode) return;
        StopRecording(); StopPlayback(); ReleaseManual();
        Mode = mode;
        ModSettings.PlayMode = mode.ToString();
        BroadcastState(); Changed?.Invoke();
    }

    public void StartSong(Song song, PlayMode mode, string instrumentId, double lead = 0.45,
        double rate = 1, bool playablePitch = true, bool broadcast = true)
    {
        StopPlayback(); ReleaseManual();
        if (mode == PlayMode.Auto) StopRecording();
        Mode = mode; ModSettings.PlayMode = mode.ToString();
        var prepared = SongBuilder.Snapshot(song, playablePitch, rate);
        PlayPrepared(prepared, mode, instrumentId, lead, broadcast);
    }

    // 曲谱按自动演奏调度，但保留自由弹的面板、曲库选择和录音。
    public void PlayEcho()
    {
        if (Mode != PlayMode.Free || Recorder.IsRecording || Echo.Arrangement is not { } song) return;
        StopPlayback();
        ReleaseManual();
        EchoPlaying = true;
        PlayPrepared(song, PlayMode.Auto, ModSettings.InstrumentId, _net.IsConnected ? 0.45 : 0.08, true);
    }

    public void SetEchoStyle(EchoStyle style)
    {
        if (Echo.Style == style) return;
        if (EchoPlaying) StopPlayback();
        Echo.ChangeStyle(style);
        Changed?.Invoke();
    }

    private void PlayPrepared(Song prepared, PlayMode mode, string instrumentId, double lead, bool broadcast)
    {
        Player.Start(prepared, mode, instrumentId, lead);
        BroadcastState(instrumentId);
        if (mode == PlayMode.Auto && broadcast && _net.IsConnected)
        {
            _net.SendSong(prepared, (float)lead);
            _broadcastSong = true;
        }
        Changed?.Invoke();
    }

    public void StopPlayback()
    {
        EchoPlaying = false;
        if (_broadcastSong) _net.SendSongStop();
        _broadcastSong = false;
        Player.Stop();
        BroadcastState(ModSettings.InstrumentId);
        Changed?.Invoke();
    }

    private void OnCompleted()
    {
        EchoPlaying = false;
        _broadcastSong = false;
        BroadcastState(ModSettings.InstrumentId);
        Changed?.Invoke();
    }

    public bool NoteOn(int midi, float velocity = 0.85f)
    {
        if (_held.ContainsKey(midi)) return false;
        if (EchoPlaying) StopPlayback();
        if (Mode == PlayMode.Free && !Recorder.IsRecording && midi is >= 0 and <= 127 && LyreLayout.IsDiatonicMidi(midi))
            Echo.Push(midi);
        // A recording may use another timbre. Its chart player is frozen, while live notes use the current selection.
        if (_announcedInstrumentId != ModSettings.InstrumentId) BroadcastState(ModSettings.InstrumentId);
        var def = InstrumentLibrary.Get(ModSettings.InstrumentId);
        var voice = _audio.Play(midi, velocity, def, LiveOwner);
        if (voice != null) _held[midi] = (voice, def);
        Recorder.NoteOn(midi, velocity, Now());
        _net.SendNote(true, midi, velocity);
        return true;
    }

    public void NoteOff(int midi)
    {
        Recorder.NoteOff(midi, Now());
        if (!_held.Remove(midi, out var held)) return;
        if (_pedalDown && !held.Instrument.IsSustain) _pedal.Add(held.Handle);
        else _audio.Release(held.Handle, held.Instrument.IsSustain ? 0.13 : held.Instrument.DampSeconds);
        _net.SendNote(false, midi, 0);
    }

    public void SetPedal(bool down)
    {
        _pedalDown = down;
        if (!down) DampPedal();
    }

    public void DampPedal()
    {
        foreach (var voice in _pedal) _audio.Release(voice);
        _pedal.Clear();
    }

    public void ReleaseManual()
    {
        foreach (int midi in new List<int>(_held.Keys)) NoteOff(midi);
        _pedalDown = false; _pedal.Clear();
        _audio.ReleaseOwned(LiveOwner);
    }

    public void BeginRecording()
    {
        StopPlayback(); ReleaseManual();
        Recorder.Start(Now(), ModSettings.InstrumentId, ModSettings.Data.Layout, ModSettings.Octave);
        Changed?.Invoke();
    }

    public void StopRecording()
    {
        if (!Recorder.IsRecording) return;
        Recorder.Stop(Now()); Changed?.Invoke();
    }

    public void BeforeConfigurationChange()
    {
        StopRecording(); StopPlayback(); ReleaseManual();
    }

    public void Replay()
    {
        StopRecording();
        if (Recorder.Notes.Count == 0) return;
        var song = SongBuilder.FromRecording(Recorder.Notes, "Recording");
        StartSong(song, PlayMode.Auto, Recorder.InstrumentId, playablePitch: false);
    }

    public void BroadcastState() => BroadcastState(Player.IsPlaying ? Player.InstrumentId : ModSettings.InstrumentId);
    private void BroadcastState(string instrumentId)
    {
        _announcedInstrumentId = _net.IsConnected ? instrumentId : "";
        _net.SendPerformerState(InstrumentLibrary.IndexOf(instrumentId), ModSettings.Octave, 0, (int)Mode,
            ModSettings.Layout == LyreKind.Sky15);
    }

    private static double Now() => Time.GetTicksMsec() / 1000.0;
}
