using System.Globalization;
using System.Text.Json;

namespace MultiplayerTools.Core;

/// <summary>RitsuLib v1 run extension: edit owner keys, never arbitrary IDs inside mod payloads.</summary>
internal static class ModPlayerData
{
    private static InvalidDataException Invalid() => new(Loc.Get("error.mod_player_data",
        "Unsupported or malformed RitsuLib player data. The save was not changed."));

    private static IEnumerable<Dictionary<string, object>> PlayerMaps(Dictionary<string, object> data)
    {
        if (!data.TryGetValue("_ritsulib", out var raw)) yield break;
        if (raw is not Dictionary<string, object> root) throw Invalid();
        // A root without RunSavedData belongs to a different extension feature; preserve it.
        if (!root.TryGetValue("run_saved_data", out var saved)) yield break;
        if (!root.TryGetValue("version", out var version) ||
            Convert.ToString(version, CultureInfo.InvariantCulture) != "1" ||
            saved is not Dictionary<string, object> mods) throw Invalid();
        foreach (var mod in mods.Values)
        {
            if (mod is not Dictionary<string, object> slots) throw Invalid();
            foreach (var rawSlot in slots.Values)
            {
                if (rawSlot is not Dictionary<string, object> slot ||
                    !slot.TryGetValue("kind", out var kind) || kind is not string scope) throw Invalid();
                if (scope == "run") continue;
                if (scope != "player" || !slot.TryGetValue("players", out var players) ||
                    players is not Dictionary<string, object> map) throw Invalid();
                foreach (var key in map.Keys)
                    if (!ulong.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ||
                        id == 0 || key != Key(id)) throw Invalid();
                yield return map;
            }
        }
    }

    private static string Key(ulong id) => id.ToString(CultureInfo.InvariantCulture);
    internal static void Validate(Dictionary<string, object> data) { foreach (var _ in PlayerMaps(data)) { } }

    internal static void Reassign(Dictionary<string, object> data, ulong source, ulong destination, bool copy)
    {
        if (source == destination) return;
        foreach (var map in PlayerMaps(data))
        {
            if (map.ContainsKey(Key(destination))) throw Invalid();
            if (!map.TryGetValue(Key(source), out var payload)) continue;
            // Decode a wrapper so scalar, array and null payloads are copied as well as objects.
            map[Key(destination)] = copy
                ? SaveManagerHelper.DecodeJson(JsonSerializer.Serialize(new Dictionary<string, object> { ["value"] = payload }))["value"]
                : payload;
            if (!copy) map.Remove(Key(source));
        }
    }

    internal static void Remove(Dictionary<string, object> data, ulong id)
    { foreach (var map in PlayerMaps(data)) map.Remove(Key(id)); }

    // A fresh character must start with framework defaults, including when a stale slot uses this ID.
    internal static void ClearNewPlayer(Dictionary<string, object> data, ulong id) => Remove(data, id);
}
