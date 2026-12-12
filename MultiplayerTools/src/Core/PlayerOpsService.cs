using System.Globalization;
using System.Text.Json;
using MegaCrit.Sts2.Core.Runs;

namespace MultiplayerTools.Core;

/// <summary>Offline operations share a validated, backed-up transaction and an optional UI revision.</summary>
internal static class PlayerOpsService
{
    internal sealed class OperationResult
    {
        internal bool Success { get; }
        internal string Message { get; }
        private OperationResult(bool success, string message) { Success = success; Message = message; }
        internal static OperationResult Ok(string message) => new(true, message);
        internal static OperationResult Fail(string message) => new(false, message);
    }

    internal sealed class PlayerInfo
    {
        internal int Index;
        internal string SteamId = "";
        internal string CharacterName = "";
        internal bool IsHost;
    }

    private static OperationResult Edit(string path, string? revision, Action<Dictionary<string, object>, List<object>> edit)
    {
        try
        {
            lock (SaveManagerHelper.WriteLock)
            {
                SavePaths.RelativeRunPath(path);
                byte[] snapshot = File.ReadAllBytes(path);
                string fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(snapshot));
                if (revision != null && fingerprint != revision)
                    throw new IOException(Loc.Get("error.save_changed", "Save changed on disk. Refresh and select it again."));
                var data = GameSaveCodec.Upgrade(SaveManagerHelper.DecodeBytes(snapshot));
                GameSaveCodec.Validate(data);
                var players = Players(data);
                edit(data, players);
                SaveManagerHelper.CommitSave(path, data, fingerprint, makeBackup: true);
            }
            return OperationResult.Ok(Loc.Get("operation.saved", "Saved. An automatic backup was created."));
        }
        catch (Exception ex) { return OperationResult.Fail(ex.Message); }
    }

    internal static OperationResult TakeOverPlayer(int index, string newId, string path, string? revision = null) =>
        Edit(path, revision, (data, players) =>
        {
            ProtectHost(index, players);
            ulong id = GameSaveCodec.ParsePlayerId(newId);
            EnsureUnique(players, id, index);
            var player = (Dictionary<string, object>)players[index];
            ulong old = Id(player["net_id"]);
            ModPlayerData.Reassign(data, old, id, copy: false);
            RoomRewards.ChangeOwner(data, old, id);
            player["net_id"] = GameSaveCodec.IdValue(id);
            foreach (var node in History(data))
                foreach (var stat in Stats(node))
                    if (stat is Dictionary<string, object> d && d.TryGetValue("player_id", out var v) && Id(v) == old)
                        d["player_id"] = GameSaveCodec.IdValue(id);
            GameSaveCodec.EditDrawings(data, d => d.drawings.ForEach(p => { if (p.playerId == old) p.playerId = id; }));
        });

    internal static OperationResult RemovePlayer(int index, string path) => RemovePlayerFull(index, path);

    internal static OperationResult RemovePlayerFull(int index, string path, string? revision = null) =>
        Edit(path, revision, (data, players) =>
        {
            ProtectHost(index, players);
            ulong id = Id(((Dictionary<string, object>)players[index])["net_id"]);
            ModPlayerData.Remove(data, id);
            RoomRewards.ChangeOwner(data, id, null);
            players.RemoveAt(index);
            foreach (var node in History(data))
                Stats(node).RemoveAll(p => p is Dictionary<string, object> d &&
                    d.TryGetValue("player_id", out var v) && Id(v) == id);
            GameSaveCodec.EditDrawings(data, d => d.drawings.RemoveAll(p => p.playerId == id));
        });

    internal static OperationResult AddPlayerCopy(int sourceIndex, string newId, string path, string? revision = null) =>
        Edit(path, revision, (data, players) =>
        {
            if (sourceIndex < 0 || sourceIndex >= players.Count) throw new ArgumentOutOfRangeException(nameof(sourceIndex));
            ulong id = GameSaveCodec.ParsePlayerId(newId);
            EnsureUnique(players, id);
            var player = SaveManagerHelper.DecodeJson(JsonSerializer.Serialize(players[sourceIndex]));
            ModPlayerData.Reassign(data, Id(player["net_id"]), id, copy: true);
            player["net_id"] = GameSaveCodec.IdValue(id);
            players.Add(player);
            AddHistory(data, player);
        });

    internal static OperationResult AddPlayerFresh(string newId, string characterId, string path, string? revision = null) =>
        Edit(path, revision, (data, players) =>
        {
            ulong id = GameSaveCodec.ParsePlayerId(newId);
            EnsureUnique(players, id);
            ModPlayerData.ClearNewPlayer(data, id);
            var player = GameSaveCodec.CreatePlayer(characterId, id, data, players.Count);
            players.Add(player);
            AddHistory(data, player);
        });

    internal static List<PlayerInfo> GetPlayersInSave(string path)
    {
        var data = SaveManagerHelper.ParseSaveFile(path);
        if (data == null) return new();
        return Players(data).Select((p, i) =>
        {
            var player = (Dictionary<string, object>)p;
            return new PlayerInfo { Index = i, SteamId = player["net_id"].ToString() ?? "",
                CharacterName = player.GetValueOrDefault("character_id")?.ToString() ?? "?", IsHost = i == 0 };
        }).ToList();
    }

    private static List<object> Players(Dictionary<string, object> data) =>
        data.TryGetValue("players", out var players) && players is List<object> list
            ? list : throw new InvalidDataException("Save has no players.");

    private static void ProtectHost(int index, List<object> players)
    {
        if (index <= 0) throw new InvalidOperationException(Loc.Get("error.host_protected", "The host is protected."));
        if (index >= players.Count) throw new ArgumentOutOfRangeException(nameof(index));
    }

    private static ulong Id(object? value) => GameSaveCodec.ParsePlayerId(Convert.ToString(value, CultureInfo.InvariantCulture));

    private static void EnsureUnique(List<object> players, ulong id, int except = -1)
    {
        for (int i = 0; i < players.Count; i++)
            if (i != except && Id(((Dictionary<string, object>)players[i])["net_id"]) == id)
                throw new InvalidOperationException(Loc.Get("add.id_conflict", "Player ID already exists in this save."));
    }

    private static IEnumerable<Dictionary<string, object>> History(Dictionary<string, object> data)
    {
        if (!data.TryGetValue("map_point_history", out var value) || value is not List<object> history) yield break;
        foreach (var entry in history)
            if (entry is Dictionary<string, object> node) yield return node;
            else if (entry is List<object> floor)
                foreach (var n in floor.OfType<Dictionary<string, object>>()) yield return n;
    }

    private static List<object> Stats(Dictionary<string, object> node)
    {
        if (!node.TryGetValue("player_stats", out var stats) || stats is not List<object> list)
            node["player_stats"] = list = new();
        return list;
    }

    private static void AddHistory(Dictionary<string, object> data, Dictionary<string, object> player)
    {
        foreach (var node in History(data))
            Stats(node).Add(GameSaveCodec.ToDictionary(new PlayerMapPointHistoryEntry
            {
                PlayerId = Id(player["net_id"]),
                CurrentHp = Convert.ToInt32(player["current_hp"]),
                MaxHp = Convert.ToInt32(player["max_hp"]),
                CurrentGold = Convert.ToInt32(player["gold"])
            }));
    }
}
