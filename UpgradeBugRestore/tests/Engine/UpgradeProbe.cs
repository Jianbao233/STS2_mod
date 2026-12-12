using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Unlocks;

[ModInitializer(nameof(Init))]
public static class UpgradeProbe
{
    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    private static int _checks;
    private static Key? _select;
    private static bool _throwOnDispatch;

    public static void Init()
    {
        if (System.Environment.GetEnvironmentVariable("UPGRADE_PROBE") != "1") return;
        Tree.CreateTimer(0.5).Timeout += Run;
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        _checks++;
        GD.Print("[UpgradeProbe] OK " + label);
    }

    private static async Task Delay(double seconds = 0.15) =>
        await Tree.ToSignal(Tree.CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    [HarmonyPriority(Priority.Last)]
    private static void Observe(Dictionary<StringName, Key> ____mKbInputMap)
    {
        if (_throwOnDispatch) throw new InvalidOperationException("simulated dispatch failure");
        _select = ____mKbInputMap.TryGetValue(MegaInput.select, out var key) ? key : null;
    }

    private static void VerifyInput()
    {
        var hotkeys = AccessTools.Method(typeof(NInputManager), "ProcessHotkeyInput");
        var holder = AccessTools.Method(typeof(NCardGrid), "OnHolderPressed");
        static bool Product(Patch p) => p.PatchMethod.DeclaringType!.Assembly.GetName().Name == "UpgradeBugRestore";
        Check(Harmony.GetPatchInfo(holder).Postfixes.Count(Product) == 1, "one grid postfix");
        var keys = Harmony.GetPatchInfo(hotkeys);
        Check(keys.Prefixes.Count(Product) == 1 && keys.Finalizers.Count(Product) == 1, "one key patch");
        var observer = new Harmony("UpgradeProbe");
        observer.Patch(hotkeys, prefix: new HarmonyMethod(typeof(UpgradeProbe), nameof(Observe)));
        var manager = NInputManager.Instance!;
        var field = AccessTools.Field(typeof(NInputManager), "_mKbInputMap");
        var original = (Dictionary<StringName, Key>)field.GetValue(manager)!;
        var probe = new Dictionary<StringName, Key>(original);
        void Dispatch(Key key, bool down)
        {
            using var ev = new InputEventKey { Keycode = key, Pressed = down };
            hotkeys.Invoke(manager, [ev]);
        }
        try
        {
            field.SetValue(manager, probe);
            Check(!probe.ContainsKey(MegaInput.select) && !probe.ContainsValue(Key.Enter), "native defaults");
            Dispatch(Key.Enter, true);
            Check(_select == Key.Enter && !probe.ContainsKey(MegaInput.select), "transient press binding");
            Dispatch(Key.Enter, false);
            Check(_select == Key.Enter && !probe.ContainsKey(MegaInput.select), "transient release binding");
            _throwOnDispatch = true;
            bool caught = false;
            try { Dispatch(Key.Enter, true); }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException?.Message == "simulated dispatch failure")
            {
                caught = true;
            }
            finally { _throwOnDispatch = false; }
            Check(caught && !probe.ContainsKey(MegaInput.select), "exception releases synthetic binding");
            Dispatch(Key.M, true);
            Check(_select == null, "unrelated hotkey");
            probe[MegaInput.select] = Key.Z;
            Dispatch(Key.Enter, true);
            Check(_select == Key.Z && probe[MegaInput.select] == Key.Z, "saved select binding retained");
            probe.Remove(MegaInput.select);
            probe[MegaInput.viewMap] = Key.Enter;
            Dispatch(Key.Enter, true);
            Check(_select == null && probe[MegaInput.viewMap] == Key.Enter, "other Enter binding retained");
            Check(manager.GetKbOnlyHotkey(MegaInput.select) == Key.Space, "keyboard-only binding untouched");
        }
        finally
        {
            field.SetValue(manager, original);
            observer.UnpatchAll(observer.Id);
        }
    }

    private static async void Run()
    {
        try
        {
            while (NGame.Instance?.MainMenu?.IsVisibleInTree() != true) await Delay();
            await Delay(1);
            VerifyInput();
            var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
            await NGame.Instance!.StartNewSingleplayerRun(player, false, ActModel.GetDefaultList(),
                Array.Empty<ModifierModel>(), "SMITH", GameMode.Standard, false);
            await Delay(1);
            var originalUpgrades = player.Deck.Cards.Count(c => c.IsUpgraded);
            var smith = new SmithRestSiteOption(player);
            var choice = smith.OnSelect();
            await Delay(0.7);
            var screen = (NDeckUpgradeSelectScreen)NOverlayStack.Instance!.Peek()!;
            var grid = screen.GetNode<NCardGrid>("%CardGrid");
            var selected = (HashSet<CardModel>)AccessTools.Field(screen.GetType(), "_selectedCards").GetValue(screen)!;
            var holders = grid.CurrentlyDisplayedCardHolders.Where(h => h.CardModel != null).Take(2).ToArray();
            Check(holders.Length == 2 && selected.Count == 0, "native smith screen");
            async Task Press(int i, int count)
            {
                holders[i].GrabFocus();
                await Delay();
                Check(holders[i].HasFocus(), "focus on holder " + i);
                using var input = new InputEventAction { Action = MegaInput.select, Pressed = true };
                holders[i]._GuiInput(input);
                await Delay();
                Check(selected.Count == count && !choice.IsCompleted, "pending selections " + count);
                Check(grid.FocusBehaviorRecursive == Control.FocusBehaviorRecursiveEnum.Inherited, "grid focus restored");
            }
            await Press(0, 1);
            AccessTools.Method(screen.GetType(), "CancelSelection").Invoke(screen, [null]);
            await Delay();
            Check(selected.Count == 0 && player.Deck.Cards.Count(c => c.IsUpgraded) == originalUpgrades, "cancel preview");
            await Press(0, 1);
            await Press(1, 2);
            var chosen = selected.ToArray();
            AccessTools.Method(screen.GetType(), "ConfirmSelection").Invoke(screen, [null]);
            Check(await choice.WaitAsync(TimeSpan.FromSeconds(6)), "smith completed");
            Check(chosen.All(c => c.IsUpgraded) && player.Deck.Cards.Count(c => c.IsUpgraded) == originalUpgrades + 2,
                "exactly two upgrades");
            GD.Print($"[UpgradeProbe] PASS {_checks}");
            Tree.Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr("[UpgradeProbe] FAIL " + ex);
            Tree.Quit(1);
        }
    }
}
