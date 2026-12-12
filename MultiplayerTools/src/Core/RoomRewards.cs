using System.Globalization;

namespace MultiplayerTools.Core;

/// <summary>CombatRoom resolves pending rewards by player ID when the room is loaded.</summary>
internal static class RoomRewards
{
    private static InvalidDataException Invalid() => new(Loc.Get("error.reward_owners",
        "Pending room rewards have invalid or missing player IDs. Check the save or restore a backup."));

    private static Dictionary<string, object>? Owners(Dictionary<string, object> data)
    {
        if (!data.TryGetValue("pre_finished_room", out var room) || room == null) return null;
        if (room is not Dictionary<string, object> fields) throw Invalid();
        if (!fields.TryGetValue("extra_rewards", out var rewards)) return null;
        return rewards as Dictionary<string, object> ?? throw Invalid();
    }

    internal static void Validate(Dictionary<string, object> data, IReadOnlySet<ulong> players)
    {
        if (Owners(data) is not { } owners) return;
        // Inspect raw keys because the game's ulong dictionary merges aliases such as 22 and 022.
        foreach (var (key, payload) in owners)
        {
            if (!ulong.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
                key != id.ToString(CultureInfo.InvariantCulture) || !players.Contains(id) ||
                payload is not List<object> rewards || rewards.Any(reward => reward is not Dictionary<string, object>))
                throw Invalid();
        }
    }

    // A copy or a fresh character does not earn another player's unclaimed rewards.
    internal static void ChangeOwner(Dictionary<string, object> data, ulong source, ulong? destination)
    {
        if (source == destination || Owners(data) is not { } owners) return;
        string key = source.ToString(CultureInfo.InvariantCulture);
        if (!owners.TryGetValue(key, out var rewards)) return;
        if (destination is ulong id && !owners.TryAdd(id.ToString(CultureInfo.InvariantCulture), rewards))
            throw Invalid();
        owners.Remove(key);
    }
}
