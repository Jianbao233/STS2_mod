using Godot;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.MapDrawing;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using MultiplayerTools;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;

public partial class Runner : Node
{
    private string _root = "";
    private byte[] _baseline = null!;
    private readonly List<object> _results = new();
    private int _failed;
    private int _assertions;
    private int _skipped;
    private sealed class Skipped : Exception { internal Skipped(string reason) : base(reason) { } }

    public override async void _Ready()
    {
        try
        {
            AudioServer.SetBusMute(0, true);
            Run("test process uses Dummy audio and a muted master bus", () =>
            {
                Assert(AudioServer.GetDriverName() == "Dummy");
                Assert(AudioServer.IsBusMute(0));
            });
            System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) =>
            {
                string path = System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug"), name.Name + ".dll");
                return System.IO.File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            TestMode.IsOn = true;
            typeof(ModManager).GetProperty("State")!.SetValue(null, ModManagerState.Initialized);
            _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MultiplayerToolsTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            System.Environment.SetEnvironmentVariable("SLAY_THE_SPIRE2_APPDATA", _root);
            Config.ModUiLanguage = "eng";
            Run("native manifest reader and packaged initializer", Manifest);
            if (!string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("MPT_MOD_CHARACTERS")))
            {
                await ModCharacterProbe(); WriteReport(); GetTree().Quit(_failed == 0 ? 0 : 1); return;
            }
            var init = typeof(ModelDb).GetMethods().Single(m => m.Name == "Init");
            init.Invoke(null, init.GetParameters().Length == 0 ? Array.Empty<object>() :
                new object[] { typeof(AbstractModel).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(AbstractModel))).ToArray() });
            typeof(ModelDb).Assembly.GetType("MegaCrit.Sts2.Core.Modding.AssemblyInfo")?.GetMethod("Init")?.Invoke(null, null);
            ModelIdSerializationCache.Init();
            SaveManager.Instance.InitProfileId(1);
            SaveManager.Instance.InitProgressData();
            _baseline = MakeBaseline();
            Run("fresh-install settings work without a legacy file", () =>
            {
                Config.Load();
                Assert(Config.SaveField("mod_ui_language", "eng"));
            });

            Run("native fixture / full RunState / network packet", () => Read(Fixture()));
            Run("takeover remaps history and binary drawings", Takeover);
            Run("pending room rewards and native ascension effects", TestPlayerSafety);
            Run("host, duplicate and invalid IDs are rejected without writes", GuardFailures);
            Run("copy preserves complete player state and unknown JSON", Copy);
            Run("RitsuLib player extension takeover/copy/remove/fresh and exact backup", ModDataOperations);
            Run("RitsuLib future/malformed extension and orphan collision reject without writes", ModDataGuards);
            foreach (var ch in ModelDb.AllCharacters)
            {
                string id = ch.Id.ToString();
                Run("fresh " + id, () => Fresh(id));
            }
            Run("delete preserves other drawings and one-player save stays selectable", Remove);
            Run("maximum UInt64 player ID stays exact", MaxId);
            Run("gzip input produces a valid backed-up save", Gzip);
            Run("stale selection / locked target / future schema / malformed JSON", RejectUnsafeWrites);
            Run("full profile backup, exact restore and undo backup", BackupRestore);
            Run("corrupt backup and stale restore are rejected", BackupFailures);
            Run("restore conflicts, undo, gzip and deletion safety", RestoreSafety);
            Run("portable backup and legacy identity handling", PortableAndLegacy);
            Run("backup deletion is bounded and incomplete backups are visible", BackupDeletion);
            Run("scan Steam/default/editor and modded/unmodded profiles", Scan);
            Run("unreadable runs, identity, live refresh and missing content", SessionGuards);
            Run("settings preserve types and custom fields across restarts", Settings);
            Run("configured hotkeys, modifiers and repeat handling", Hotkeys);
            Run("English and Chinese resources are complete", Localization);
            Run("optional real legacy fixture migrations and readback", LegacyFixture);
            Run("optional installed native popup assets and script binding", NativeAssets);

            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            MpSessionState.LoadSave(Fixture());
            Run("six pages build / refresh / rebuild in the Godot scene tree", Pages);
            await Lifecycle();
            await RunAsync("page buttons, native confirm/cancel and popup-close lifecycle", DialogWorkflow);
            await Screenshots();
            await RunAsync("slate layout at maximum font size and compact viewport", SlateLayout);
            for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"MPT_TESTS: groups={_results.Count}, assertions={_assertions}, skipped={_skipped}, failed={_failed}");
            WriteReport();
            GetTree().Quit(_failed == 0 ? 0 : 1);
        }
        catch (Exception ex)
        {
            _failed++;
            GD.PrintErr(ex.ToString());
            _results.Add(new { name = "runner setup", pass = false, error = ex.ToString() });
            WriteReport();
            GetTree().Quit(1);
        }
    }

    private void Run(string name, Action test)
    {
        try { test(); _results.Add(new { name, pass = true }); GD.Print("PASS " + name); }
        catch (Skipped ex) { _skipped++; _results.Add(new { name, pass = true, skipped = true, reason = ex.Message }); GD.Print("SKIP " + name + ": " + ex.Message); }
        catch (Exception ex) { _failed++; _results.Add(new { name, pass = false, error = ex.ToString() }); GD.PrintErr("FAIL " + name + "\n" + ex); }
    }
    private void Assert(bool condition, string message = "Assertion failed")
    { _assertions++; if (!condition) throw new Exception(message); }
    private async Task RunAsync(string name, Func<Task> test)
    {
        try { await test(); _results.Add(new { name, pass = true }); GD.Print("PASS " + name); }
        catch (Skipped ex) { _skipped++; _results.Add(new { name, pass = true, skipped = true, reason = ex.Message }); GD.Print("SKIP " + name + ": " + ex.Message); }
        catch (Exception ex) { _failed++; _results.Add(new { name, pass = false, error = ex.ToString() }); GD.PrintErr("FAIL " + name + "\n" + ex); }
    }
    private void Success(PlayerOpsService.OperationResult result) => Assert(result.Success, result.Message);
    private void Throws(Action action) { bool threw = false; try { action(); } catch { threw = true; } Assert(threw, "Expected rejection."); }
    private static Dictionary<string, object> PlayerDict(Dictionary<string, object> d, int i) => (Dictionary<string, object>)((List<object>)d["players"])[i];
    private static List<object> Players(Dictionary<string, object> d) => (List<object>)d["players"];
    private Dictionary<string, object> Data(string path) => SaveManagerHelper.ParseSaveFile(path)!;
    private string Fixture(int profile = 1, string platform = "editor", string account = "1", bool modded = false)
    {
        // Each fixture has its own account, while keeping the real game's profile path layout.
        string uniqueAccount = account == "1" ? (1000 + _results.Count * 10 + _assertions).ToString() : account;
        string dir = System.IO.Path.Combine(_root, platform, uniqueAccount, modded ? "modded" : "", "profile" + profile, "saves");
        Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, "current_run_mp.save");
        System.IO.File.WriteAllBytes(path, _baseline);
        return path;
    }

    private byte[] MakeBaseline()
    {
        var players = new[] {
            Player.CreateForNewRun(ModelDb.AllCharacters.First(c => c.Id.Entry == "IRONCLAD"), UnlockState.all, 11),
            Player.CreateForNewRun(ModelDb.AllCharacters.First(c => c.Id.Entry == "DEFECT"), UnlockState.all, 22) };
        var state = RunState.CreateForTest(players, seed: "MULTIPLAYERTOOLS");
        foreach (var act in state.Acts) act.GenerateRooms(new MegaCrit.Sts2.Core.Random.Rng(123), UnlockState.all, isMultiplayer: true);
        foreach (var p in players) p.PopulateRelicGrabBagIfNecessary(p.PlayerRng.Rewards);
        var run = new SerializableRun
        {
            SchemaVersion = SaveManager.Instance.GetLatestSchemaVersion<SerializableRun>(),
            Acts = state.Acts.Select(a => a.ToSave()).ToList(),
            Modifiers = new(), Players = players.Select(p => p.ToSerializable()).ToList(),
            SerializableRng = state.Rng.ToSerializable(), SerializableOdds = state.Odds.ToSerializable(),
            SerializableSharedRelicGrabBag = state.SharedRelicGrabBag.ToSerializable(),
            RunTime = 90, SaveTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            MapDrawings = new SerializableMapDrawings { drawings = new() { new() { playerId = 11 }, new() { playerId = 22 } } },
            MapPointHistory = new() { new() { new MapPointHistoryEntry(MegaCrit.Sts2.Core.Map.MapPointType.Monster, state) } }
        };
        var data = GameSaveCodec.ToDictionary(run);
        var first = PlayerDict(data, 0);
        first["current_hp"] = 23L;
        first["potions"] = new List<object> { GameSaveCodec.ToDictionary(new SerializablePotion { Id = ModelDb.AllPotions.First().Id, SlotIndex = 0 }) };
        data["mpt_unknown_field"] = new Dictionary<string, object> { ["null"] = null!, ["precise"] = 0.1234567890123456789012345678m };
        return System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data));
    }

    private SerializableRun Read(string path)
    {
        var run = GameSaveCodec.Validate(GameSaveCodec.Upgrade(Data(path)));
        var state = RunState.FromSerializable(run);
        Assert(state.Players.Count == run.Players.Count);
        var packet = new PacketWriter();
        packet.Write(run);
        Assert(packet.BytePosition > 0);
        return run;
    }

    private void Takeover()
    {
        string p = Fixture(); string hash = SaveManagerHelper.Fingerprint(p);
        Success(PlayerOpsService.TakeOverPlayer(1, "33", p, hash));
        var run = Read(p);
        Assert(run.Players[1].NetId == 33);
        Assert(run.MapPointHistory[0][0].PlayerStats.Any(s => s.PlayerId == 33));
        Assert(run.MapPointHistory[0][0].PlayerStats.All(s => s.PlayerId != 22));
        Assert(run.MapDrawings!.drawings.Any(d => d.playerId == 33));
        Assert(run.MapDrawings.drawings.Any(d => d.playerId == 11));
        var backup = Directory.GetFiles(System.IO.Path.GetDirectoryName(p)!, "*.backup.*").Single();
        Assert(System.IO.File.ReadAllBytes(backup).SequenceEqual(_baseline));
    }

    private void GuardFailures()
    {
        string p = Fixture(); string before = SaveManagerHelper.Fingerprint(p);
        foreach (var operation in new Func<PlayerOpsService.OperationResult>[] {
            () => PlayerOpsService.TakeOverPlayer(0, "33", p), () => PlayerOpsService.RemovePlayerFull(0, p),
            () => PlayerOpsService.AddPlayerCopy(0, "00022", p), () => PlayerOpsService.AddPlayerCopy(0, "0", p),
            () => PlayerOpsService.AddPlayerCopy(-1, "33", p), () => PlayerOpsService.RemovePlayerFull(9, p),
            () => PlayerOpsService.AddPlayerCopy(0, "18446744073709551616", p), () => PlayerOpsService.AddPlayerCopy(0, "-1", p) })
        { Assert(!operation().Success); Assert(before == SaveManagerHelper.Fingerprint(p)); }
        Assert(Directory.GetFiles(System.IO.Path.GetDirectoryName(p)!, "*.backup.*").Length == 0);
    }

    private void Copy()
    {
        string p = Fixture(); string before = JsonSerializer.Serialize(PlayerDict(Data(p), 0));
        Success(PlayerOpsService.AddPlayerCopy(0, "33", p));
        var after = PlayerDict(Data(p), 2);
        after["net_id"] = 11L;
        Assert(JsonSerializer.Serialize(after) == before);
        Assert(Data(p).ContainsKey("mpt_unknown_field"));
        Assert(JsonSerializer.Serialize(Data(p)["mpt_unknown_field"]).Contains("0.1234567890123456789012345678"));
        var run = Read(p);
        Assert(run.Players[2].CurrentHp == 23 && run.Players[2].Potions.Count == 1);
        Assert(run.MapPointHistory[0][0].PlayerStats.Single(s => s.PlayerId == 33).HpHealed == 0);
    }

    private void Fresh(string id)
    {
        string p = Fixture(); var before = Read(p).MapDrawings;
        Success(PlayerOpsService.AddPlayerFresh("33", id, p));
        var run = Read(p); var player = run.Players.Last(); var ch = ModelDb.GetById<CharacterModel>(ModelId.Deserialize(id));
        Assert(player.Deck.Select(c => c.Id).SequenceEqual(ch.StartingDeck.Select(c => c.Id)));
        Assert(player.BaseOrbSlotCount == ch.BaseOrbSlotCount);
        Assert(player.MaxHp == ch.StartingHp && player.CurrentHp == ch.StartingHp && player.MaxEnergy == ch.MaxEnergy && player.Gold == ch.StartingGold);
        Assert(player.Relics.Select(r => r.Id).SequenceEqual(ch.StartingRelics.Select(r => r.Id)));
        Assert(GameSaveCodec.ToDictionary(player.Rng).Values.OfType<Dictionary<string, object>>().Any(d => d.Count > 0));
        Assert(player.RelicGrabBag.RelicIdLists.Sum(k => k.Value.Count) > 0);
        var loaded = Player.FromSerializable(player);
        Assert(loaded.RelicGrabBag.HasAvailableRelics(RunState.FromSerializable(run)));
        Assert(run.MapDrawings!.drawings.Select(d => d.playerId).SequenceEqual(before!.drawings.Select(d => d.playerId)));
    }

    private void Remove()
    {
        string p = Fixture();
        Success(PlayerOpsService.RemovePlayerFull(1, p));
        var run = Read(p);
        Assert(run.Players.Count == 1);
        Assert(run.MapDrawings!.drawings.Count == 1 && run.MapDrawings.drawings[0].playerId == 11);
        Assert(run.MapPointHistory[0][0].PlayerStats.Count == 1);
        var profile = SaveManagerHelper.GetAllProfiles().Single(s => s.SavePath == p);
        Assert(SaveManagerHelper.IsMultiplayerRunProfile(profile));
        Success(PlayerOpsService.AddPlayerFresh("1", "CHARACTER.DEFECT", p));
        Assert(Read(p).Players.Count == 2);
    }

    private void MaxId()
    {
        string p = Fixture();
        Success(PlayerOpsService.AddPlayerCopy(0, ulong.MaxValue.ToString(), p));
        Assert(Read(p).Players.Last().NetId == ulong.MaxValue);
    }

    private void Gzip()
    {
        string p = Fixture();
        using (var output = System.IO.File.Create(p))
        using (var gz = new GZipStream(output, CompressionMode.Compress)) gz.Write(_baseline);
        var gzip = System.IO.File.ReadAllBytes(p);
        Success(PlayerOpsService.AddPlayerCopy(0, "33", p));
        Assert(Read(p).Players.Count == 3);
        Assert(System.IO.File.ReadAllBytes(Directory.GetFiles(System.IO.Path.GetDirectoryName(p)!, "*.backup.*").Single()).SequenceEqual(gzip));
    }

    private void RejectUnsafeWrites()
    {
        string p = Fixture(); string revision = SaveManagerHelper.Fingerprint(p);
        System.IO.File.AppendAllText(p, "\n");
        Assert(!PlayerOpsService.AddPlayerCopy(0, "33", p, revision).Success);
        string hash = SaveManagerHelper.Fingerprint(p);
        using (var handle = System.IO.File.Open(p, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read))
            Assert(!PlayerOpsService.AddPlayerCopy(0, "33", p).Success);
        Assert(hash == SaveManagerHelper.Fingerprint(p));
        var data = Data(p); data["schema_version"] = 999L;
        System.IO.File.WriteAllText(p, JsonSerializer.Serialize(data));
        hash = SaveManagerHelper.Fingerprint(p);
        Assert(!PlayerOpsService.AddPlayerCopy(0, "33", p).Success);
        Assert(hash == SaveManagerHelper.Fingerprint(p));
        System.IO.File.WriteAllText(p, "{broken"); hash = SaveManagerHelper.Fingerprint(p);
        Assert(!PlayerOpsService.AddPlayerCopy(0, "33", p).Success);
        Assert(hash == SaveManagerHelper.Fingerprint(p));
    }

    private void BackupRestore()
    {
        string p = Fixture();
        string prefs = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(p)!, "prefs.save");
        System.IO.File.WriteAllText(prefs, "{\"schema_version\":2,\"custom\":17}");
        var saved = System.IO.File.ReadAllBytes(p);
        string folder = SaveBackupService.Create(p);
        Success(PlayerOpsService.AddPlayerCopy(0, "33", p));
        var modified = System.IO.File.ReadAllBytes(p);
        System.IO.File.WriteAllText(prefs, "{\"custom\":42}");
        var entry = SaveBackupService.Describe(folder);
        string undo = SaveBackupService.Restore(entry, SaveManagerHelper.Fingerprint(p));
        Assert(System.IO.File.ReadAllBytes(p).SequenceEqual(saved));
        Assert(System.IO.File.ReadAllText(prefs).Contains("17"));
        Assert(Directory.Exists(undo));
        SaveBackupService.Restore(SaveBackupService.Describe(undo), SaveManagerHelper.Fingerprint(p));
        Assert(System.IO.File.ReadAllBytes(p).SequenceEqual(modified));
        // Source run is absent; a different selected profile must never become the destination.
        string other = Fixture(2); string otherHash = SaveManagerHelper.Fingerprint(other);
        MpSessionState.LoadSave(other);
        System.IO.File.Delete(p);
        SaveBackupService.Restore(entry, "");
        Assert(System.IO.File.ReadAllBytes(p).SequenceEqual(saved));
        Assert(SaveManagerHelper.Fingerprint(other) == otherHash);
    }

    private void BackupFailures()
    {
        string p = Fixture(); string folder = SaveBackupService.Create(p);
        var entry = SaveBackupService.Describe(folder); string hash = SaveManagerHelper.Fingerprint(p);
        Throws(() => SaveBackupService.Restore(entry, "stale"));
        System.IO.File.AppendAllText(System.IO.Path.Combine(folder, "current_run_mp.save"), "\n");
        Throws(() => SaveBackupService.Restore(entry, hash));
        Assert(SaveManagerHelper.Fingerprint(p) == hash);
    }

    private void PortableAndLegacy()
    {
        string p = Fixture(account: "77", platform: "default", modded: true);
        string folder = SaveBackupService.Create(p);
        string meta = System.IO.Path.Combine(folder, SaveManagerHelper.BackupMetaFileName);
        var json = JsonNode.Parse(System.IO.File.ReadAllText(meta))!;
        json["OriginalPath"] = @"Z:\retired-machine\wrong.save";
        System.IO.File.WriteAllText(meta, json.ToJsonString());
        Assert(SaveBackupService.Describe(folder).TargetRunPath == p);
        string legacy = System.IO.Path.Combine(SaveManagerHelper.GetBackupRoot(), "77_modded+profile1_20260402123456");
        Directory.CreateDirectory(legacy);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(legacy, "current_run_mp.save"), _baseline);
        Assert(SaveBackupService.Describe(legacy).TargetRunPath == p);
        string sidecar = p + ".backup.legacy";
        System.IO.File.WriteAllBytes(sidecar, _baseline);
        SaveBackupService.Restore(SaveBackupService.Describe(sidecar), SaveManagerHelper.Fingerprint(p));
        Assert(Read(p).Players.Count == 2);
        // The same legacy account ID on two platforms is ambiguous, so it is blocked.
        Fixture(account: "77", platform: "steam", modded: true);
        Assert(SaveBackupService.Describe(legacy).Error.Length > 0);
    }

    private void BackupDeletion()
    {
        string p = Fixture(); string folder = SaveBackupService.Create(p);
        SaveBackupService.Delete(SaveBackupService.Describe(folder));
        Assert(!Directory.Exists(folder) && System.IO.File.Exists(p));
        Throws(() => SaveBackupService.Delete(new SaveBackupService.Entry { Path = System.IO.Path.GetDirectoryName(p)! }));
        string incomplete = System.IO.Path.Combine(SaveManagerHelper.GetBackupRoot(), "incomplete");
        Directory.CreateDirectory(incomplete);
        Assert(SaveBackupService.Scan().Any(e => e.Path == incomplete && e.Error.Length > 0));
        SaveBackupService.Delete(SaveBackupService.Describe(incomplete));
        Assert(!Directory.Exists(incomplete));
    }

    private void Scan()
    {
        foreach (string platform in new[] { "steam", "default", "editor" })
            foreach (bool modded in new[] { false, true })
            {
                string p = Fixture(platform: platform, modded: modded);
                Assert(SaveManagerHelper.GetAllProfiles().Any(s => s.SavePath == p));
                Assert(SavePaths.ValidRelativeRun(SavePaths.RelativeRunPath(p)));
            }
        Assert(SaveManagerHelper.EnumerateSaveRoots().SequenceEqual(new[] { _root }));
        Assert(!SavePaths.ValidRelativeRun("steam/1/profile1/../../saves/current_run_mp.save"));
    }

    private void Settings()
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Config.StoragePath)!);
        System.IO.File.WriteAllText(Config.StoragePath, "{\"ui_font_step\":\"4\",\"debug\":\"true\",\"custom\":{\"keep\":1}}");
        Config.Load(); Assert(Config.UiFontStep == 4 && Config.DebugMode);
        Assert(Config.SaveField("mod_ui_language", "zho"));
        Config.UiFontStep = 0; Config.ModUiLanguage = "game";
        Config.Load(); Assert(Config.UiFontStep == 4 && Config.ModUiLanguage == "zho" && Config.DebugMode);
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Config.StoragePath));
        Assert(doc.RootElement.GetProperty("ui_font_step").ValueKind == JsonValueKind.Number);
        Assert(doc.RootElement.GetProperty("debug").ValueKind == JsonValueKind.True);
        Assert(doc.RootElement.GetProperty("custom").GetProperty("keep").GetInt32() == 1);
        Config.SaveField("mod_ui_language", "eng");
    }

    private void Hotkeys()
    {
        Assert(Config.SaveField("toggle_hotkey", "Ctrl+F2"));
        using var key = new InputEventKey { Pressed = true, Keycode = Key.F2, CtrlPressed = true };
        Assert(Config.Matches(key));
        key.CtrlPressed = false; Assert(!Config.Matches(key));
        key.CtrlPressed = true; key.Echo = true; Assert(!Config.Matches(key));
        Assert(!Config.TryParseHotkey("Ctrl+MadeUp", out _, out _, out _, out _));
        Config.SaveField("toggle_hotkey", "F1");
    }

    private void Localization()
    {
        var asm = typeof(Config).Assembly;
        var tables = new List<Dictionary<string, string>>();
        foreach (string language in new[] { "eng", "zho" })
        {
            using var stream = asm.GetManifestResourceStream("MultiplayerTools.localization." + language + ".ui.json")!;
            tables.Add(JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!);
        }
        Assert(tables[0].Keys.ToHashSet().SetEquals(tables[1].Keys));
        Assert(tables.All(t => t.Values.All(v => !string.IsNullOrWhiteSpace(v))));
    }

    private void Manifest()
    {
        using var file = File.OpenRead(System.Environment.GetEnvironmentVariable("MPT_MANIFEST")!);
        var manifest = ModManifest.ReadFromStream(file, out var errors);
        Assert(manifest != null && errors is not { Count: > 0 });
        Assert(manifest!.id == typeof(MultiplayerToolsMain).Assembly.GetName().Name);
        Assert(manifest.version == ModInfo.Version && manifest.minGameVersion == "0.107.1");
        Assert(manifest.hasDll && !manifest.hasPck && !manifest.affectsGameplay);
        Assert(manifest.author == "@Bilibili我叫煎包");
        Assert(typeof(MultiplayerToolsMain).IsDefined(typeof(ModInitializerAttribute), false));
    }

    private void LegacyFixture()
    {
        string? legacy = System.Environment.GetEnvironmentVariable("MPT_LEGACY_FIXTURE");
        if (string.IsNullOrWhiteSpace(legacy)) throw new Skipped("External legacy fixture not supplied.");
        byte[] before = System.IO.File.ReadAllBytes(legacy);
        string p = Fixture(); System.IO.File.WriteAllBytes(p, before);
        var upgraded = GameSaveCodec.Upgrade(Data(p));
        Assert(Convert.ToInt32(upgraded["schema_version"]) == SaveManager.Instance.GetLatestSchemaVersion<SerializableRun>());
        Success(PlayerOpsService.AddPlayerFresh("33", "CHARACTER.DEFECT", p));
        Read(p);
        Assert(System.IO.File.ReadAllBytes(legacy).SequenceEqual(before));
    }

    private void Pages()
    {
        MpPanel.Build();
        foreach (string page in new[] { MpPanel.PAGE_SAVE_SELECT, MpPanel.PAGE_TAKEOVER, MpPanel.PAGE_ADD_PLAYER,
            MpPanel.PAGE_REMOVE_PLAYER, MpPanel.PAGE_BACKUP, MpPanel.PAGE_SETTINGS })
        {
            MpPanel.ShowStatusMessage("", Colors.White);
            MpPanel.SwitchPage(page);
            var root = GetTree().Root.GetNode("MultiplayerToolsPanel");
            var content = root.FindChild("Content", true, false);
            Assert(content != null && content.GetChildCount() > 0);
            Assert(root.FindChild("Status", true, false) is Label { Text.Length: 0 }, "Page build reported an error.");
        }
        MpPanel.FullRefresh();
        Assert(GetTree().Root.GetChildren().Count(n => n.Name == "MultiplayerToolsPanel") == 1);
        MpPanel.Hide();
        Assert(!MpPanel.IsOpen);
    }

    private void NativeAssets()
    {
        string? pack = System.Environment.GetEnvironmentVariable("MPT_GAME_PACK");
        if (string.IsNullOrWhiteSpace(pack)) throw new Skipped("Matching game resource pack not supplied.");
        Assert(ProjectSettings.LoadResourcePack(pack, replaceFiles: false), "Cannot mount game resource pack.");
        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(ModelDb).Assembly);
        // Exported games can omit .cs files. The tools build of Godot still opens them
        // when binding scenes to the compiled classes registered above.
        if (!Godot.FileAccess.FileExists("res://src/Core/Nodes/Multiplayer/NGenericPopup.cs"))
        {
            var paths = typeof(ModelDb).Assembly.GetTypes()
                .SelectMany(t => t.GetCustomAttributes(typeof(ScriptPathAttribute), false).Cast<ScriptPathAttribute>())
                .Select(a => a.Path).Where(p => p.StartsWith("res://") && p.EndsWith(".cs")).Distinct();
            string archive = System.IO.Path.Combine(_root, "script-paths.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                foreach (var path in paths) zip.CreateEntry(path[6..]);
            Assert(ProjectSettings.LoadResourcePack(archive, replaceFiles: false), "Cannot mount script paths.");
        }
        var scene = ResourceLoader.Load<PackedScene>("res://scenes/ui/generic_popup.tscn");
        Assert(scene != null, "Native generic popup is missing.");
        var popup = scene!.Instantiate();
        Assert(popup is MegaCrit.Sts2.Core.Nodes.Multiplayer.NGenericPopup, "Native popup script binding failed.");
        Assert(popup.GetNode("VerticalPopup") is MegaCrit.Sts2.Core.Nodes.CommonUi.NVerticalPopup);
        popup.Free();
    }

    private async Task Screenshots()
    {
        string? output = System.Environment.GetEnvironmentVariable("MPT_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        Config.SaveField("mod_ui_language", "zho");
        Config.SaveField("ui_font_step", 0);
        Loc.Reload();
        MpPanel.FullRefresh();
        GetTree().Root.GetNode<CanvasLayer>("MultiplayerToolsPanel").Visible = true;
        foreach (string page in new[] { MpPanel.PAGE_SAVE_SELECT, MpPanel.PAGE_TAKEOVER, MpPanel.PAGE_ADD_PLAYER,
            MpPanel.PAGE_REMOVE_PLAYER, MpPanel.PAGE_BACKUP, MpPanel.PAGE_SETTINGS })
        {
            MpPanel.SwitchPage(page);
            await Capture(page);
        }
    }

    private async Task Capture(string name, int width = 1280, int height = 800)
    {
        string? output = System.Environment.GetEnvironmentVariable("MPT_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Assert(image != null && image.GetWidth() == width && image.GetHeight() == height);
        Assert(image!.SavePng(System.IO.Path.Combine(output, name + ".png")) == Error.Ok, "Screenshot failed.");
    }

    private async Task Frames(int count = 3)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private IEnumerable<T> Descendants<T>(Node node) where T : Node
    {
        foreach (var child in node.GetChildren())
        {
            if (child is T match) yield return match;
            foreach (var match2 in Descendants<T>(child)) yield return match2;
        }
    }

    private Button ActionButton(string key) => Descendants<Button>(GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("Content", true, false))
        .Single(b => b.Text == Loc.Get(key));

    private async Task DialogWorkflow()
    {
        if (string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("MPT_GAME_PACK")))
            throw new Skipped("Matching native resources are required for popup interaction.");
        // Supply native UI singletons without starting NGame, Steam, FMOD or real save managers.
        var game = new NGame();
        var hotkeys = new NHotkeyManager();
        var inputManager = new NInputManager();
        var controllerManager = new NControllerManager();
        typeof(NGame).GetProperty("Instance")!.SetValue(null, game);
        typeof(NGame).GetProperty("HotkeyManager")!.SetValue(game, hotkeys);
        typeof(NGame).GetProperty("InputManager")!.SetValue(game, inputManager);
        typeof(NInputManager).GetProperty("ControllerManager")!.SetValue(inputManager, controllerManager);
        var menu = new Control { Name = "MainMenu" };
        menu.AddChild(new Control { Name = "MainMenuTextButtons" });
        menu.AddChild(new Control { Name = "Submenus" });
        GetTree().Root.AddChild(menu);
        var modalLayer = new CanvasLayer { Layer = 200 };
        var modal = new NModalContainer { Name = "ModalContainer", Size = new Vector2(1280, 800) };
        var backstop = new ColorRect { Name = "Backstop", Color = new Color(0, 0, 0, 0), Size = modal.Size, Visible = false };
        modal.AddChild(backstop);
        modalLayer.AddChild(modal);
        GetTree().Root.AddChild(modalLayer);
        try
        {
            SaveManager.Instance.InitSettingsDataForTest();
            SaveManager.Instance.SettingsSave.Language = "zhs";
            MegaCrit.Sts2.Core.Localization.LocManager.Initialize();
            Config.SaveField("mod_ui_language", "zho");
            Config.SaveField("ui_font_step", 0);
            Loc.Reload();
            string p = Fixture();
            MpSessionState.LoadSave(p);
            MpPanel.FullRefresh();
            MpPanel.Show();
            MpPanel.SwitchPage(MpPanel.PAGE_ADD_PLAYER);
            void OpenCopy(string id = "33")
            {
                Descendants<LineEdit>(GetTree().Root.GetNode("MultiplayerToolsPanel")).Single().Text = id;
                // Only the native scene factory is unavailable in TestMode; all storage remains mocked.
                TestMode.IsOn = false;
                try { ActionButton("add.copy_action").EmitSignal(Button.SignalName.Pressed); }
                finally { TestMode.IsOn = true; }
            }
            NVerticalPopup Popup()
            {
                Assert(NativeDialogs.IsOpen && !MpPanel.IsOpen, "The native confirmation did not open.");
                return modal.GetNode<NGenericPopup>("GenericPopup").GetNode<NVerticalPopup>("VerticalPopup");
            }
            string before = SaveManagerHelper.Fingerprint(p);
            OpenCopy();
            await Frames();
            var popup = Popup();
            Assert(!popup.NoButton.GetGlobalRect().Intersects(popup.YesButton.GetGlobalRect()), "Native popup buttons overlap.");
            await Capture("07-native-confirmation");
            popup.NoButton.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, popup.NoButton);
            await Frames();
            Assert(!NativeDialogs.IsOpen && MpPanel.IsOpen && modal.OpenModal == null);
            Assert(SaveManagerHelper.Fingerprint(p) == before, "Cancel changed the selected save.");
            var selectedRow = GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("Player_1", true, false) as Button;
            selectedRow!.ButtonPressed = true; selectedRow.EmitSignal(Button.SignalName.Pressed);
            Assert(Descendants<OptionButton>(GetTree().Root.GetNode("MultiplayerToolsPanel")).Single(b => b.Name == "PlayerSelection").Selected == 1);
            OpenCopy();
            await Frames();
            popup = Popup();
            popup.YesButton.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, popup.YesButton);
            await Frames();
            Assert(!NativeDialogs.IsOpen && MpPanel.IsOpen && modal.OpenModal == null);
            Assert(Read(p).Players.Count == 3);
            Assert(MpSessionState.GetPlayers().Count == 3);
            Assert(Read(p).Players[2].CurrentHp == 75, "The clicked source character was not copied.");
            await Capture("08-copy-success");
            MpPanel.SwitchPage(MpPanel.PAGE_TAKEOVER);
            await Capture("09-three-player-result");
            MpPanel.SwitchPage(MpPanel.PAGE_ADD_PLAYER);
            before = SaveManagerHelper.Fingerprint(p);
            OpenCopy("34");
            await Frames();
            Popup();
            modal.Clear();
            await Frames();
            Assert(!NativeDialogs.IsOpen && MpPanel.IsOpen);
            Assert(SaveManagerHelper.Fingerprint(p) == before, "Closing the modal changed the save.");

            void PressAction(string key)
            {
                TestMode.IsOn = false;
                try { ActionButton(key).EmitSignal(Button.SignalName.Pressed); }
                finally { TestMode.IsOn = true; }
            }
            await PlayerUiWorkflow(p, PressAction, Popup);
            GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("FreshMode", true, false).EmitSignal(Button.SignalName.Pressed);
            GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("Character_DEFECT", true, false).EmitSignal(Button.SignalName.Pressed);
            Descendants<LineEdit>(GetTree().Root.GetNode("MultiplayerToolsPanel")).Single().Text = "44";
            await Frames(); await Capture("10-fresh-character");
            PressAction("add.fresh_action"); await Frames(); popup = Popup();
            popup.YesButton.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, popup.YesButton);
            await Frames(); var fresh = Read(p).Players.Last();
            Assert(fresh.NetId == 44 && fresh.CharacterId?.Entry == "DEFECT" && fresh.BaseOrbSlotCount == 3);
            MpPanel.SwitchPage(MpPanel.PAGE_REMOVE_PLAYER);
            var removeRow = (Button)GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("Player_3", true, false);
            removeRow.ButtonPressed = true; removeRow.EmitSignal(Button.SignalName.Pressed);
            PressAction("nav.remove_player"); await Frames(); popup = Popup();
            popup.YesButton.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, popup.YesButton);
            await Frames(); Assert(Read(p).Players.All(player => player.NetId != 44));
            MpPanel.SwitchPage(MpPanel.PAGE_TAKEOVER);
            var takeoverRow = (Button)GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("Player_2", true, false);
            takeoverRow.ButtonPressed = true; takeoverRow.EmitSignal(Button.SignalName.Pressed);
            Descendants<LineEdit>(GetTree().Root.GetNode("MultiplayerToolsPanel")).Single().Text = "55";
            PressAction("nav.takeover"); await Frames(); popup = Popup();
            popup.YesButton.EmitSignal(MegaCrit.Sts2.Core.Nodes.GodotExtensions.NClickableControl.SignalName.Released, popup.YesButton);
            await Frames(); Assert(Read(p).Players[2].NetId == 55);
            await Capture("11-takeover-success");
            await BackupUiWorkflow(PressAction, Popup);
            Assert(MpSessionState.LoadSave(p));
            MpPanel.SwitchPage(MpPanel.PAGE_ADD_PLAYER);
            GetTree().Root.GetNode("MultiplayerToolsPanel").FindChild("CopyMode", true, false).EmitSignal(Button.SignalName.Pressed);
        }
        finally
        {
            TestMode.IsOn = true;
            modal.Clear();
            await Frames();
            modalLayer.QueueFree();
            menu.QueueFree();
            await Frames();
            typeof(NModalContainer).GetProperty("Instance")!.SetValue(null, null);
            typeof(NGame).GetProperty("Instance")!.SetValue(null, null);
            game.Free(); hotkeys.Free(); inputManager.Free(); controllerManager.Free();
        }
    }

    private async Task SlateLayout()
    {
        var viewport = GetTree().Root;
        var original = viewport.Size;
        try
        {
            viewport.Size = new Vector2I(960, 640);
            Config.SaveField("ui_font_step", 6);
            MpPanel.FullRefresh();
            viewport.GetNode<CanvasLayer>("MultiplayerToolsPanel").Visible = true;
            foreach (string page in new[] { MpPanel.PAGE_SAVE_SELECT, MpPanel.PAGE_TAKEOVER, MpPanel.PAGE_ADD_PLAYER,
                MpPanel.PAGE_REMOVE_PLAYER, MpPanel.PAGE_BACKUP, MpPanel.PAGE_SETTINGS })
            {
                MpPanel.SwitchPage(page); await Frames();
                var root = viewport.GetNode("MultiplayerToolsPanel");
                var scroll = (ScrollContainer)root.FindChild("PageScroll", true, false);
                var boundary = scroll.GetGlobalRect();
                Assert(root.FindChild("Status", true, false) is Label { Text.Length: 0 });
                foreach (var button in Descendants<Button>(root.FindChild("Content", true, false)).Where(b => b.IsVisibleInTree()))
                    Assert(button.GetGlobalRect().End.X <= boundary.End.X + 1, "A control overflows the compact viewport: " + button.Name);
                await Capture("compact-max-font-" + page, 960, 640);
            }
        }
        finally
        {
            viewport.Size = original; Config.SaveField("ui_font_step", 0); MpPanel.FullRefresh(); await Frames();
        }
    }

    private async Task Lifecycle()
    {
        var menu = new Control { Name = "MainMenu" };
        var home = new Control { Name = "MainMenuTextButtons" };
        var submenus = new Control { Name = "Submenus" };
        menu.AddChild(home); menu.AddChild(submenus);
        GetTree().Root.AddChild(menu);
        MultiplayerToolsMain.Initialize();
        MultiplayerToolsMain.Initialize();
        for (int i = 0; i < 3; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Run("initializer, custom hotkey and main-menu guard lifecycle", () =>
        {
            Assert(GetTree().Root.GetChildren().OfType<F1InputNode>().Count() == 1);
            Assert(GetTree().Root.GetChildren().OfType<MultiplayerTools.UI.MpFloatingButton>().Count() == 1);
            Assert(MainMenuGuard.IsMainMenuHomeActive());
            var input = GetTree().Root.GetChildren().OfType<F1InputNode>().Single();
            using var key = new InputEventKey { Pressed = true, Keycode = Key.F1 };
            MpPanel.Hide();
            input._UnhandledInput(key); Assert(MpPanel.IsOpen);
            key.Echo = true; input._UnhandledInput(key); Assert(MpPanel.IsOpen);
            key.Echo = false; input._UnhandledInput(key); Assert(!MpPanel.IsOpen);
            home.Hide(); Assert(!MainMenuGuard.IsMainMenuHomeActive());
            input._UnhandledInput(key); Assert(!MpPanel.IsOpen);
            home.Show();
            var submenu = new Control();
            submenus.AddChild(submenu); Assert(!MainMenuGuard.IsMainMenuHomeActive());
            submenu.Hide(); Assert(MainMenuGuard.IsMainMenuHomeActive());
            menu.Hide();
        });
        MpPanel.Hide();
        menu.QueueFree();
        foreach (var node in GetTree().Root.GetChildren().Where(n => n is F1InputNode or MultiplayerTools.UI.MpFloatingButton))
            node.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void WriteReport()
    {
        string output = System.Environment.GetEnvironmentVariable("MPT_TEST_REPORT")
            ?? System.IO.Path.Combine(_root, "results.json");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output)!);
        System.IO.File.WriteAllText(output, JsonSerializer.Serialize(new { assertions = _assertions, failed = _failed, skipped = _skipped,
            fixtureRoot = _root, gameAssembly = typeof(Player).Assembly.FullName,
            displayDriver = DisplayServer.GetName(), audioDriver = AudioServer.GetDriverName(),
            masterBusMuted = AudioServer.IsBusMute(0), results = _results },
            new JsonSerializerOptions { WriteIndented = true }));
        GD.Print("REPORT " + output);
    }
}
