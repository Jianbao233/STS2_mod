using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Runs;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
using MultiplayerTools;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;

public partial class Runner
{
    private const BindingFlags AllStatic = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    public sealed class ModCounter { public int Counter { get; set; } }
    private async Task ModCharacterProbe()
    {
        using var config = JsonDocument.Parse(System.IO.File.ReadAllText(System.Environment.GetEnvironmentVariable("MPT_MOD_CHARACTERS")!));
        var root = config.RootElement;
        var folders = root.GetProperty("searchPaths").EnumerateArray().Select(p => p.GetString()!).ToArray();
        var loadContext = AssemblyLoadContext.GetLoadContext(typeof(Runner).Assembly)!;
        loadContext.Resolving += (ctx, name) =>
        {
            foreach (string folder in folders)
            {
                string file = System.IO.Path.Combine(folder, name.Name + ".dll");
                if (System.IO.File.Exists(file)) return ctx.LoadFromAssemblyPath(file);
            }
            return null;
        };
        var runtime = loadContext.LoadFromAssemblyPath(root.GetProperty("runtime").GetString()!);
        var mods = root.GetProperty("mods").EnumerateArray().Select(m => {
            string dll = m.GetProperty("dll").GetString()!;
            return (id: m.GetProperty("id").GetString()!, assembly: loadContext.LoadFromAssemblyPath(dll),
                pack: m.TryGetProperty("pck", out var pck) ? pck.GetString()! : System.IO.Path.ChangeExtension(dll, ".pck"));
        }).ToArray();
        // Register the hosts before RitsuLib associates the discovered content assemblies.
        var loadedMods = (List<Mod>)typeof(ModManager).GetField("_mods", AllStatic)!.GetValue(null)!;
        foreach (var mod in mods)
            loadedMods.Add(new Mod { path = System.IO.Path.GetDirectoryName(mod.pack)!, state = ModLoadState.Loaded,
                manifest = new ModManifest { id = mod.id } });
        var harmony = new Harmony("MultiplayerTools.tests.mod-characters");
        // Load real content APIs only. Full mod initializers also start FMOD, patches and telemetry.
        void Patch(string patchName, MethodBase target) => harmony.Patch(target,
            postfix: new HarmonyMethod(runtime.GetType("STS2RitsuLib.Content.Patches." + patchName, true)!.GetMethod("Postfix", AllStatic)!));
        Patch("ModelDbModdedEntryPatch", AccessTools.Method(typeof(ModelDb), "GetEntry", new[] { typeof(Type) }));
        Patch("AllCharactersPatch", AccessTools.PropertyGetter(typeof(ModelDb), "AllCharacters"));
        var hub = runtime.GetType("STS2RitsuLib.Interop.ModTypeDiscoveryHub", true)!;
        hub.GetMethod("EnsureBuiltInContributorsRegistered", AllStatic)!.Invoke(null, null);
        foreach (var mod in mods) hub.GetMethod("RegisterModAssembly", AllStatic)!.Invoke(null, new object[] { mod.id, mod.assembly });
        hub.GetMethod("RunOnce", AllStatic)!.Invoke(null, new object[] { harmony });
        mods.Single(m => m.id == "Valencina").assembly.GetType("Valencina.ValencinaCode.Content.ValencinaRitsuContent", true)!
            .GetMethod("Register")!.Invoke(null, null);
        var apeiria = mods.Single(m => m.id == "Apeiria").assembly;
        var framework = runtime.GetType("STS2RitsuLib.RitsuLibFramework", true)!;
        var builder = framework.GetMethod("CreateContentPack")!.Invoke(null, new object[] { "Apeiria" })!;
        var characterType = apeiria.GetType("Apeiria.Scripts.ApeiriaCharacter", true)!;
        var characterMethod = builder.GetType().GetMethods().Single(m => m.Name == "Character" && m.IsGenericMethod && m.GetParameters().Length == 1).MakeGenericMethod(characterType);
        var configure = apeiria.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Single(m => m.Name.Contains("<Initialize>") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name.StartsWith("CharacterRegistrationEntry"));
        var target = configure.IsStatic ? null : configure.DeclaringType!.GetFields(AllStatic).First(f => f.FieldType == configure.DeclaringType).GetValue(null);
        var configureDelegate = configure.CreateDelegate(characterMethod.GetParameters()[0].ParameterType, target);
        characterMethod.Invoke(builder, new object[] { configureDelegate });
        // Isolated Apeiria fixture: its compiled starter callback and actual model types through the real builder.
        foreach (var category in new[] { ("Card", typeof(CardModel)), ("Relic", typeof(RelicModel)), ("Power", typeof(PowerModel)) })
        {
            var method = builder.GetType().GetMethods().First(m => m.Name == category.Item1 && m.IsGenericMethod && m.GetParameters().All(p => p.IsOptional));
            foreach (var model in apeiria.GetTypes().Where(t => !t.IsAbstract && category.Item2.IsAssignableFrom(t)))
            {
                var arguments = method.GetGenericArguments().Length == 1 ? new[] { model } : new[] { apeiria.GetTypes().Single(t => t.Name == "Apeiria" + category.Item1 + "Pool"), model };
                method.MakeGenericMethod(arguments).Invoke(builder, method.GetParameters().Select(p => Type.Missing).ToArray());
            }
        }
        builder.GetType().GetMethod("Apply")!.Invoke(builder, null);
        framework.GetMethod("FlushDeferredContentPacks", AllStatic)!.Invoke(null, null);
        GD.Print("MPT_PROBE: attribute and programmatic character discovery completed");
        foreach (var mod in mods)
        {
            var characters = mod.assembly.GetTypes().Where(t => !t.IsAbstract && typeof(CharacterModel).IsAssignableFrom(t)).ToArray();
            GD.Print("MPT_PROBE: " + mod.id + " characters: " + string.Join(",", characters.Select(t => t.FullName)));
        }
        var types = typeof(AbstractModel).Assembly.GetTypes().Concat(mods.SelectMany(m => m.assembly.GetTypes()))
            .Where(t => !t.IsAbstract && !t.ContainsGenericParameters && t.IsSubclassOf(typeof(AbstractModel))).ToArray();
        var init = typeof(ModelDb).GetMethods().Single(m => m.Name == "Init");
        init.Invoke(null, new object[] { types });
        typeof(ModelDb).Assembly.GetType("MegaCrit.Sts2.Core.Modding.AssemblyInfo")?.GetMethod("Init")?.Invoke(null, null);
        ModelIdSerializationCache.Init(); SaveManager.Instance.InitProfileId(1); SaveManager.Instance.InitProgressData();
        Run("real mod model database initialized", () => Assert(types.Any(t => t.Assembly != typeof(AbstractModel).Assembly)));
        foreach (var mod in mods)
            foreach (var type in mod.assembly.GetTypes().Where(t => !t.IsAbstract && typeof(CharacterModel).IsAssignableFrom(t)))
                Run("inspect " + type.FullName, () =>
                {
                    var character = ModelDb.GetById<CharacterModel>(ModelDb.GetId(type));
                    GD.Print($"MPT_PROBE: {character.Id}, HP={character.StartingHp}, deck={character.StartingDeck.Count()}, relics={character.StartingRelics.Count()}");
                    Assert(character.StartingHp > 0);
                });
        _baseline = MakeBaseline();
        Run("mount installed game and subscribed character resource packs", () => {
            var gamePack = System.Environment.GetEnvironmentVariable("MPT_GAME_PACK");
            Assert(!string.IsNullOrWhiteSpace(gamePack) && ProjectSettings.LoadResourcePack(gamePack, replaceFiles: false));
            Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(ModelDb).Assembly);
            foreach (var mod in mods)
                Assert(ProjectSettings.LoadResourcePack(mod.pack, replaceFiles: false), mod.pack);
            SaveManager.Instance.InitSettingsDataForTest();
            SaveManager.Instance.SettingsSave.Language = "zhs";
            LocManager.Initialize();
        });
        // WineFox 1.3.4 registers MagicWineFox as a playable character. Older fixtures omit it.
        var expected = root.TryGetProperty("playableTypes", out var roster)
            ? roster.EnumerateArray().Select(t => t.GetString()!).ToHashSet()
            : new HashSet<string> { "WineFox", "InsatiableCharacter", "Valencina", "ApeiriaCharacter" };
        Run("RitsuLib playable roster matches subscribed versions", () => {
            var actual = GameSaveCodec.Characters().Where(c => mods.Any(m => m.assembly == c.GetType().Assembly)).ToArray();
            Assert(actual.Length == expected.Count && expected.SetEquals(actual.Select(c => c.GetType().Name)));
            foreach (var type in mods.SelectMany(m => m.assembly.GetTypes()).Where(t => !t.IsAbstract &&
                         typeof(CharacterModel).IsAssignableFrom(t) && !expected.Contains(t.Name)))
                Throws(() => GameSaveCodec.CreatePlayer(ModelDb.GetId(type).ToString(), 33, Data(Fixture()), 2));
        });
        foreach (var character in GameSaveCodec.Characters().Where(c => mods.Any(m => m.assembly == c.GetType().Assembly)))
            Run("fresh and edit " + character.Id, () => {
                Fresh(character.Id.ToString());
                string title = CharacterDisplayNames.Resolve(character.Id.ToString());
                GD.Print($"MPT_MOD_CHARACTER: {character.Id} title={title}");
                Assert(character.Title.Exists() && title.Length > 0 && !title.Contains(character.Id.Entry.Replace('_', ' ')), "Mod title did not resolve.");
                var portrait = ToolUi.Portrait(character.Id.ToString());
                Assert(portrait.ResourcePath.StartsWith("res://" + mods.Single(m => m.assembly == character.GetType().Assembly).id + "/"), "Mod portrait was not selected: " + portrait.ResourcePath);
                string path = Fixture(); Success(PlayerOpsService.AddPlayerFresh("33", character.Id.ToString(), path));
                Success(PlayerOpsService.AddPlayerCopy(2, "44", path));
                Success(PlayerOpsService.TakeOverPlayer(2, "55", path));
                var loaded = Read(path);
                Assert(loaded.Players[2].CharacterId == character.Id && loaded.Players[3].CharacterId == character.Id);
                Success(PlayerOpsService.RemovePlayerFull(2, path)); Assert(Read(path).Players.Count == 3);
            });
        Run("RitsuLib player extension transactions", ModDataOperations);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Run("mod character buttons use registered IDs, localized titles and custom portraits", () => {
            MpSessionState.LoadSave(Fixture()); MpPanel.Build(); MpPanel.SwitchPage(MpPanel.PAGE_ADD_PLAYER);
            Node Panel() => GetTree().Root.GetNode("MultiplayerToolsPanel");
            Panel().FindChild("FreshMode", true, false).EmitSignal(Button.SignalName.Pressed);
            foreach (var type in mods.SelectMany(m => m.assembly.GetTypes()).Where(t => !t.IsAbstract && typeof(CharacterModel).IsAssignableFrom(t)))
                Assert((Panel().FindChild("Character_" + ModelDb.GetId(type).Entry, true, false) != null) == expected.Contains(type.Name));
            foreach (var character in GameSaveCodec.Characters().Where(c => mods.Any(m => m.assembly == c.GetType().Assembly))) {
                var button = (Button)Panel().FindChild("Character_" + character.Id.Entry, true, false);
                Assert(button.TooltipText == CharacterDisplayNames.Resolve(character.Id.ToString()));
                Assert(button.GetChildren().OfType<TextureRect>().Single().Texture.ResourcePath == ToolUi.Portrait(character.Id.ToString()).ResourcePath);
                button.EmitSignal(Button.SignalName.Pressed);
                Assert((string)typeof(MultiplayerTools.Tabs.AddPlayerPage).GetField("_character", AllStatic)!.GetValue(null)! == character.Id.ToString());
            }
            MpPanel.Hide();
        });
        Run("RitsuLib extension guard failures", ModDataGuards);
        Run("installed RitsuLib imports and re-exports edited player extension", () => {
            string path = ModDataFixture(); Success(PlayerOpsService.TakeOverPlayer(1, "33", path));
            var save = Read(path); var state = RunState.FromSerializable(save);
            var registry = runtime.GetType("STS2RitsuLib.RunData.RunSavedDataRegistry", true)!;
            registry.GetMethod("AttachDocumentFromJson", AllStatic)!.Invoke(null, new object[] { save, System.IO.File.ReadAllText(path) });
            registry.GetMethod("Import", AllStatic)!.Invoke(null, new object[] { save, state });
            var document = registry.GetMethod("BuildDocumentFromRun", AllStatic)!.Invoke(null, new object[] { state })!;
            var exported = (System.Text.Json.Nodes.JsonObject)document.GetType().GetMethod("ToRootObject")!.Invoke(document, null)!;
            Assert(System.Text.Json.Nodes.JsonNode.DeepEquals(exported["_ritsulib"]!["run_saved_data"], JsonSerializer.SerializeToNode(Data(path)["_ritsulib"])!["run_saved_data"]));
        });
        Run("real registered RitsuLib player slot survives takeover/copy/remove with fresh defaults", () => {
            var storeType = runtime.GetType("STS2RitsuLib.RunData.RunSavedDataStore", true)!;
            var store = storeType.GetMethod("For")!.Invoke(null, new object[] { "mpt-tests" })!;
            var slot = storeType.GetMethod("RegisterPerPlayer")!.MakeGenericMethod(typeof(ModCounter))
                .Invoke(store, new object?[] { "counter", (Func<ModCounter>)(() => new()), null })!;
            var registry = runtime.GetType("STS2RitsuLib.RunData.RunSavedDataRegistry", true)!;
            string path = Fixture(); var initial = RunState.FromSerializable(Read(path));
            slot.GetType().GetMethod("Set")!.Invoke(slot, new object[] { initial, 22UL, new ModCounter { Counter = 42 } });
            var doc = registry.GetMethod("BuildDocumentFromRun", AllStatic)!.Invoke(null, new object[] { initial })!;
            var rootObject = (System.Text.Json.Nodes.JsonObject)doc.GetType().GetMethod("ToRootObject")!.Invoke(doc, null)!;
            var data = Data(path); data["_ritsulib"] = SaveManagerHelper.DecodeJson(rootObject["_ritsulib"]!.ToJsonString());
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(data));
            RunState Load() {
                var save = Read(path);
                registry.GetMethod("AttachDocumentFromJson", AllStatic)!.Invoke(null, new object[] { save, System.IO.File.ReadAllText(path) });
                var state = RunState.FromSerializable(save);
                registry.GetMethod("Import", AllStatic)!.Invoke(null, new object[] { save, state }); return state;
            }
            int Counter(RunState state, ulong id) => ((ModCounter)slot.GetType().GetMethod("Get", new[] { typeof(RunState), typeof(ulong) })!.Invoke(slot, new object[] { state, id })!).Counter;
            Success(PlayerOpsService.TakeOverPlayer(1, "33", path)); Assert(Counter(Load(), 33) == 42);
            Success(PlayerOpsService.AddPlayerCopy(1, "44", path)); var copied = Load(); Assert(Counter(copied, 33) == 42 && Counter(copied, 44) == 42);
            Success(PlayerOpsService.RemovePlayerFull(1, path)); Assert(Counter(Load(), 44) == 42 && !Owners(Data(path), "mpt-tests", "counter").ContainsKey("33"));
            Success(PlayerOpsService.AddPlayerFresh("33", "CHARACTER.DEFECT", path)); Assert(Counter(Load(), 33) == 0);
        });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
