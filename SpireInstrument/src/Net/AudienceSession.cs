using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using SpireInstrument.Audio;
using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Net;

/// <summary>Each remote performer owns a player and voice groups, independent of the local UI.</summary>
public partial class AudienceSession : Node
{
    public sealed class Peer
    {
        public ulong Id { get; init; }
        public string Name { get; set; } = "";
        public string InstrumentId { get; set; } = "harp";
        public string SongName { get; set; } = "";
        public bool Muted { get; set; }
        public double LastHeard { get; set; }
        public float Gain { get; set; } = -1;
        internal SongPlayer Player = null!;
        internal readonly Dictionary<int, VoiceHandle> Held = new();
        internal string LiveOwner => $"peer-{Id}-live";
        internal string SongOwner => $"peer-{Id}-song";
        public bool Playing => Player.IsPlaying || Now() - LastHeard < 1.8;
    }

    private readonly InstrumentAudio _audio;
    private readonly InstrumentNet _net;
    private readonly Dictionary<ulong, Peer> _peers = new();
    public IReadOnlyDictionary<ulong, Peer> Peers => _peers;
    public event Action? Changed;
    public event Action<int>? NoteHeard;
    public event Action<string, byte>? ReactionHeard;
    public int HeardNotes { get; private set; }
    public int StartedSongs { get; private set; }
    public int StoppedSongs { get; private set; }
    public bool? CombatOverride { get; set; } // explicit self-test hook; normal play uses the current room.

    public AudienceSession(InstrumentAudio audio, InstrumentNet net)
    {
        _audio = audio; _net = net;
        net.NoteReceived += ReceiveNote;
        net.PerformerStateReceived += ReceiveState;
        net.SongReceived += ReceiveSong;
        net.ReactionReceived += ReceiveReaction;
        net.ConnectionChanged += Reset;
    }

    public override void _Process(double delta)
    {
        foreach (var peer in _peers.Values) ApplyPolicy(peer);
    }

    public override void _ExitTree()
    {
        _net.NoteReceived -= ReceiveNote;
        _net.PerformerStateReceived -= ReceiveState;
        _net.SongReceived -= ReceiveSong;
        _net.ReactionReceived -= ReceiveReaction;
        _net.ConnectionChanged -= Reset;
        Reset();
    }

    private Peer GetPeer(ulong id)
    {
        if (_peers.TryGetValue(id, out var peer)) return peer;
        // A room has only a few peers; bound retained state even if a transport sends arbitrary IDs.
        if (_peers.Count >= 16) RemoveOldest();
        peer = new Peer { Id = id, Name = _net.PlayerName(id), LastHeard = -100 };
        peer.Player = new SongPlayer(_audio, peer.SongOwner) { Name = $"PeerSong{id}" };
        AddChild(peer.Player);
        _peers[id] = peer;
        ApplyPolicy(peer);
        Changed?.Invoke();
        return peer;
    }

    private void ApplyPolicy(Peer peer)
    {
        float gain = AudiencePolicy.Gain(ModSettings.Data.AudienceVolumePercent, ModSettings.MuteAudience,
            peer.Muted, ModSettings.MuteAudienceInCombat, CombatOverride ?? InCombat());
        if (Math.Abs(peer.Gain - gain) < 0.001f) return;
        peer.Gain = gain;
        _audio.SetOwnerGain(peer.LiveOwner, gain);
        _audio.SetOwnerGain(peer.SongOwner, gain);
        if (gain <= 0)
        {
            _audio.ReleaseOwned(peer.LiveOwner);
            _audio.ReleaseOwned(peer.SongOwner);
            peer.Held.Clear();
        }
    }

    public void SetMuted(ulong id, bool muted)
    {
        var peer = GetPeer(id);
        peer.Muted = muted;
        ApplyPolicy(peer);
        Changed?.Invoke();
    }

    public void ReceiveState(PerformerStateMessage message, ulong id)
    {
        var peer = GetPeer(id);
        peer.InstrumentId = InstrumentLibrary.GetAt(message.InstIndex).Id;
        Changed?.Invoke();
    }

    public void ReceiveNote(NoteMessage message, ulong id)
    {
        var peer = GetPeer(id);
        ApplyPolicy(peer);
        int midi = message.KeyIndex;
        if (midi > 127) return;
        peer.LastHeard = Now();
        if (peer.Held.Remove(midi, out var prior)) _audio.Release(prior);
        if (message.Kind != NoteMessage.KindOn || peer.Gain <= 0 || message.Velocity == 0) return;
        var def = InstrumentLibrary.Get(peer.InstrumentId);
        var handle = _audio.PlayPreview(midi, message.Velocity / 127f, def, 30, peer.LiveOwner);
        if (handle != null) peer.Held[midi] = handle;
        HeardNotes++;
        NoteHeard?.Invoke(midi);
    }

    public void ReceiveSong(SongSyncMessage message, ulong id)
    {
        var peer = GetPeer(id);
        if (message.Notes == null || message.Notes.Count == 0)
        {
            peer.Player.Stop(); peer.SongName = ""; StoppedSongs++;
            Changed?.Invoke(); return;
        }
        if (message.Notes.Count > 16384 || !float.IsFinite(message.LeadSeconds)) return;
        foreach (var note in message.Notes)
            if (!float.IsFinite(note.Time) || !float.IsFinite(note.Duration) ||
                note.Time < 0 || note.Time > 3600 || note.Duration <= 0 || note.Duration > 600 || note.Midi > 127) return;
        var song = InstrumentNet.ToSong(message);
        peer.SongName = song.Name.Length > 80 ? song.Name[..80] : song.Name;
        peer.LastHeard = Now();
        ApplyPolicy(peer);
        peer.Player.Start(song, PlayMode.Auto, peer.InstrumentId,
            Math.Clamp(message.LeadSeconds + ModSettings.SyncCompensationSeconds, 0.05, 2));
        StartedSongs++;
        Changed?.Invoke();
    }

    private void ReceiveReaction(ReactionMessage message, ulong id)
        => ReactionHeard?.Invoke(_net.PlayerName(id), message.Kind);

    private void RemoveOldest()
    {
        Peer? oldest = null;
        foreach (var p in _peers.Values) if (oldest == null || p.LastHeard < oldest.LastHeard) oldest = p;
        if (oldest != null) RemovePeer(oldest);
    }

    private void RemovePeer(Peer peer)
    {
        peer.Player.Stop(); peer.Player.QueueFree();
        _audio.ForgetOwner(peer.LiveOwner); _audio.ForgetOwner(peer.SongOwner);
        _peers.Remove(peer.Id);
    }

    public void Reset()
    {
        foreach (var peer in new List<Peer>(_peers.Values)) RemovePeer(peer);
        Changed?.Invoke();
    }

    private static double Now() => Time.GetTicksMsec() / 1000.0;
    private static bool InCombat()
    {
        try { return CombatManager.Instance.IsInProgress; }
        catch { return false; }
    }
}
