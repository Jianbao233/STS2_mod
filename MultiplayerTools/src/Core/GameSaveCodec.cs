using System.Globalization;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.MapDrawing;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Unlocks;

namespace MultiplayerTools.Core;

/// <summary>Schema, character and drawing knowledge comes from the loaded game.</summary>
internal static class GameSaveCodec
{
    // Only migration metadata and in-memory Migrate are used; never LoadSave or recovery/file APIs.
    private static readonly Lazy<MigrationManager> Migrations = new(() => new MigrationManager(null!));

    internal static Dictionary<string, object> Upgrade(Dictionary<string, object> source)
    {
        var data = new MigratingData(JsonSerializer.Serialize(source));
        if (!data.Has("schema_version"))
            throw new InvalidDataException(Loc.Get("error.schema_missing", "Save has no schema version."));
        int version = data.GetInt("schema_version");
        int latest = Migrations.Value.GetLatestVersion<SerializableRun>();
        if (version > latest)
            throw new InvalidDataException(Loc.Get("error.schema_newer", "This save was created by a newer game."));
        var migrations = Migrations.Value.GetMigrationsForType(typeof(SerializableRun)).ToList();
        while (version < latest)
        {
            var next = migrations.Where(m => m.FromVersion == version).OrderBy(m => m.ToVersion).FirstOrDefault()
                ?? throw new InvalidDataException($"Missing save migration: {version} → {latest}");
            if (next.ToVersion <= version) throw new InvalidDataException("Invalid save migration.");
            data = next.Migrate(data);
            version = next.ToVersion;
            data.Set("schema_version", version);
        }
        return SaveManagerHelper.DecodeJson(data.GetRawNode().ToJsonString());
    }

    internal static SerializableRun Validate(Dictionary<string, object> data)
    {
        ModPlayerData.Validate(data);
        var run = JsonSerializer.Deserialize<SerializableRun>(JsonSerializer.Serialize(data), JsonSerializationUtility.Options)
            ?? throw new InvalidDataException("Empty run.");
        if (run.Players == null || run.Players.Count == 0)
            throw new InvalidDataException(Loc.Get("error.no_players", "Save has no players."));
        var ids = new HashSet<ulong>();
        foreach (var player in run.Players)
        {
            if (player.NetId == 0 || !ids.Add(player.NetId))
                throw new InvalidDataException(Loc.Get("error.player_ids", "Player IDs must be unique positive integers."));
            // RunState accepts deprecated placeholders for missing content. Check active
            // inventory after migration, without rejecting historical or reward-pool IDs.
            Require<CharacterModel>(player.CharacterId);
            foreach (var card in player.Deck)
            {
                Require<CardModel>(card.Id);
                if (card.Enchantment != null) Require<EnchantmentModel>(card.Enchantment.Id);
            }
            foreach (var relic in player.Relics) Require<RelicModel>(relic.Id);
            foreach (var potion in player.Potions) Require<PotionModel>(potion.Id);
        }
        foreach (var modifier in run.Modifiers) Require<ModifierModel>(modifier.Id);
        RoomRewards.Validate(data, ids);
        _ = RunState.FromSerializable(run);
        return run;
    }

    private static void Require<T>(ModelId? id) where T : AbstractModel
    {
        if (id == null || ModelDb.GetByIdOrNull<T>(id) == null)
            throw new InvalidDataException(Loc.Fmt("error.missing_model", id?.ToString() ?? typeof(T).Name));
    }

    internal static ulong ParsePlayerId(string? value)
    {
        if (!ulong.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == 0)
            throw new ArgumentException(Loc.Get("error.player_id", "Enter a positive numeric player ID."));
        return id;
    }

    internal static object IdValue(ulong id) => id <= long.MaxValue ? (object)(long)id : id;

    internal static Dictionary<string, object> CreatePlayer(string characterId, ulong id,
        Dictionary<string, object> run, int slot)
    {
        var character = ModelDb.GetById<CharacterModel>(ModelId.Deserialize(characterId));
        if (!Characters().Any(c => c.Id == character.Id))
            throw new InvalidDataException("This character is not registered as playable.");
        var snapshot = JsonSerializer.Deserialize<SerializableRun>(JsonSerializer.Serialize(run), JsonSerializationUtility.Options)!;
        var player = Player.CreateForNewRun(character, UnlockState.FromSerializable(snapshot.Players[0].UnlockState), id);
        string seed = run.TryGetValue("rng", out var rng) && rng is Dictionary<string, object> rd &&
                      rd.TryGetValue("seed", out var seedValue) ? seedValue?.ToString() ?? "" : "";
        // Formal uses uint seeds; beta widened the constructor to ulong. DefaultBinder widens
        // the uint argument, allowing the same DLL to run on both APIs.
        var rngSet = (PlayerRngSet)Activator.CreateInstance(typeof(PlayerRngSet),
            new object[] { BinaryPrimitives.ReadUInt32LittleEndian(
                SHA256.HashData(Encoding.UTF8.GetBytes($"{seed}/MultiplayerTools/{slot}/{id}"))) })!;
        player.PopulateRelicGrabBagIfNecessary(rngSet.Rewards);
        var saved = player.ToSerializable();
        saved.Rng = rngSet.ToSerializable();
        if (snapshot.Ascension > 0)
        {
            // Loading a save skips the new-run effects. Attach the new player to an isolated
            // run so the game can create owned cards, and only write that player's changes.
            snapshot.Players.Add(saved);
            var state = RunState.FromSerializable(snapshot);
            var fresh = state.Players[^1];
            AscensionsFor(state).ApplyEffectsTo(fresh);
            saved = fresh.ToSerializable();
        }
        return ToDictionary(saved);
    }

    private static AscensionManager AscensionsFor(RunState state)
    {
        // Newer builds select effects by mode and clamp legacy Blitz levels on load.
        var byMode = typeof(AscensionManager).GetConstructor([typeof(GameMode), typeof(int)]);
        return byMode != null
            ? (AscensionManager)byMode.Invoke([state.GameMode, state.AscensionLevel])
            : (AscensionManager)Activator.CreateInstance(typeof(AscensionManager), state.AscensionLevel)!;
    }

    // Frameworks register playable characters here; subclasses can also be hidden transformations.
    internal static IEnumerable<CharacterModel> Characters() => ModelDb.AllCharacters.DistinctBy(c => c.Id);

    internal static Dictionary<string, object> ToDictionary<T>(T value) =>
        SaveManagerHelper.DecodeJson(JsonSerializer.Serialize(value, JsonSerializationUtility.Options));

    internal static void EditDrawings(Dictionary<string, object> data, Action<SerializableMapDrawings> edit)
    {
        if (!data.TryGetValue("map_drawings", out var value) || value == null) return;
        if (value is not string encoded || string.IsNullOrEmpty(encoded))
            throw new InvalidDataException(Loc.Get("error.drawings", "Invalid map drawings; restore a valid backup first."));
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(encoded)));
        reader.Read();
        var converter = new SerializableMapDrawingsJsonConverter();
        var drawings = converter.Read(ref reader, typeof(SerializableMapDrawings), JsonSerializationUtility.Options);
        edit(drawings);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            converter.Write(writer, drawings, JsonSerializationUtility.Options);
        data["map_drawings"] = JsonSerializer.Deserialize<string>(stream.ToArray())!;
    }
}
