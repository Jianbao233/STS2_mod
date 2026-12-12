using System.Collections.Generic;
using System.Reflection;
using Godot;
using HarmonyLib;

namespace UpgradeBugRestore.Patches;

[HarmonyPatch]
internal static class KeybindRestorePatch
{
    private static readonly StringName Select = "ui_select";

    // Before the 0.110 input split the game already maps Enter. Skipping this
    // optional patch there lets the grid patch load without the newer API.
    static bool Prepare()
    {
        var type = TargetMethod()?.DeclaringType;
        if (type == null) return false;
        if (AccessTools.Field(type, "_mKbInputMap")?.FieldType != typeof(Dictionary<StringName, Key>))
        {
            GD.PushWarning("[UpgradeBugRestore] Unsupported keyboard mapping. Keeping native key bindings.");
            return false;
        }
        return true;
    }

    static MethodBase? TargetMethod()
    {
        var type = AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.CommonUi.NInputManager");
        return type == null ? null : AccessTools.DeclaredMethod(type, "ProcessHotkeyInput", new[] { typeof(InputEvent) });
    }

    // Let the game dispatch both press and release, including its own focus,
    // transition and echo checks. Respect saved bindings and occupied keys.
    static void Prefix(InputEvent __0, Dictionary<StringName, Key> ____mKbInputMap,
        out Dictionary<StringName, Key>? __state)
    {
        __state = null;
        if (__0 is not InputEventKey { Keycode: Key.Enter } ||
            ____mKbInputMap.ContainsKey(Select) || ____mKbInputMap.ContainsValue(Key.Enter)) return;

        ____mKbInputMap.Add(Select, Key.Enter);
        __state = ____mKbInputMap;
    }

    // The synthetic binding is scoped to this dispatch. It must never become
    // part of a later SaveMKbInputMapping or replace another mod's rebind.
    static void Finalizer(Dictionary<StringName, Key>? __state)
    {
        if (__state != null && __state.TryGetValue(Select, out var key) && key == Key.Enter)
            __state.Remove(Select);
    }
}
