using System.Reflection;
using Godot;
using HarmonyLib;

namespace UpgradeBugRestore.Patches;

// ModManager calls Harmony.PatchAll for DLLs without a ModInitializer.
// HolderPressed runs the preview handler synchronously, before this postfix.
[HarmonyPatch]
internal static class DeckUpgradeFocusPatch
{
    static MethodBase TargetMethod()
    {
        var grid = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Cards.NCardGrid");
        var holder = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.Cards.Holders.NCardHolder");
        return AccessTools.DeclaredMethod(grid, "OnHolderPressed", new[] { holder })
            ?? throw new System.MissingMethodException("NCardGrid.OnHolderPressed(NCardHolder)");
    }

    static void Postfix(Control __instance)
    {
        if (GodotObject.IsInstanceValid(__instance) && !__instance.IsQueuedForDeletion() &&
            __instance.FocusBehaviorRecursive == Control.FocusBehaviorRecursiveEnum.Disabled)
        {
            __instance.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Inherited;
        }
    }
}
