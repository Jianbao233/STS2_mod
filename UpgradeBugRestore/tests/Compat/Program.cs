using System.Reflection;
using System.Runtime.Loader;

// Each invocation loads exactly one game SDK and exercises the same PatchAll
// fallback used by ModManager, without creating any Godot native objects.
var sdk = Path.GetFullPath(args[0]);
var context = AssemblyLoadContext.Default;
context.Resolving += (_, name) =>
{
    foreach (var dir in new[] { sdk }.Concat(args.Skip(2)))
    {
        var path = Path.GetFullPath(Path.Combine(dir, name.Name + ".dll"));
        if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
    }
    return null;
};
var game = context.LoadFromAssemblyPath(Path.Combine(sdk, "sts2.dll"));
var harmony = context.LoadFromAssemblyPath(Path.Combine(sdk, "0Harmony.dll")).GetType("HarmonyLib.Harmony", true);
var product = context.LoadFromAssemblyPath(Path.GetFullPath(args[1]));
var instance = Activator.CreateInstance(harmony, "UpgradeBugRestore.Compat");
harmony.GetMethod("PatchAll", new[] { typeof(Assembly) }).Invoke(instance, new object[] { product });
var methods = ((IEnumerable<MethodBase>)harmony.GetMethod("GetPatchedMethods").Invoke(instance, null)).ToArray();
var targets = methods.Select(m => m.DeclaringType.Name + "." + m.Name).Order().ToArray();
bool split = game.GetType("MegaCrit.Sts2.Core.Nodes.CommonUi.NInputManager")
    ?.GetMethod("ProcessHotkeyInput", BindingFlags.Instance | BindingFlags.NonPublic) != null;
string[] expected = split ? ["NCardGrid.OnHolderPressed", "NInputManager.ProcessHotkeyInput"] : ["NCardGrid.OnHolderPressed"];
if (!targets.SequenceEqual(expected)) throw new Exception("Unexpected patches: " + string.Join(", ", targets));
Console.WriteLine($"PASS {Path.GetFileName(sdk)}: {string.Join(", ", targets)}");
