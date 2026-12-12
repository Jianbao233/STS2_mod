using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MultiplayerTools.Core;

namespace MultiplayerTools;

internal static class Config
{
    public static string ToggleHotkey { get; internal set; } = "F1";
    public static string ModUiLanguage { get; internal set; } = "game";
    public static int UiFontStep { get; internal set; }
    public static bool DebugMode { get; private set; }
    internal static string StoragePath => Path.Combine(SaveManagerHelper.GetPrimarySaveRoot(), "mods_settings", "MultiplayerTools.json");

    private static string LegacyPath => Path.GetDirectoryName(typeof(Config).Assembly.Location) is { Length: > 0 } directory
        ? Path.Combine(directory, "config.json") : "";

    public static void Load()
    {
        try
        {
            var data = Read();
            string hotkey = data["toggle_hotkey"]?.ToString() ?? "F1";
            ToggleHotkey = TryParseHotkey(hotkey, out _, out _, out _, out _) ? hotkey : "F1";
            string lang = data["mod_ui_language"]?.ToString() ?? data["language"]?.ToString() ?? "game";
            ModUiLanguage = lang is "eng" or "zho" ? lang : "game";
            UiFontStep = int.TryParse(data["ui_font_step"]?.ToString(), out int step) ? Math.Clamp(step, 0, 6) : 0;
            DebugMode = bool.TryParse(data["debug"]?.ToString(), out bool debug) && debug;
        }
        catch (Exception ex) { GD.PrintErr("[MultiplayerTools] Config: " + ex.Message); }
    }

    private static JsonObject Read()
    {
        string path = File.Exists(StoragePath) ? StoragePath : LegacyPath;
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new InvalidDataException("Invalid config object.") : new JsonObject();
    }

    internal static bool SaveField(string key, object value)
    {
        string temp = StoragePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var data = Read();
            // Repair stringified fields from v0.2.x while preserving unknown settings.
            if (int.TryParse(data["ui_font_step"]?.ToString(), out int step)) data["ui_font_step"] = Math.Clamp(step, 0, 6);
            if (bool.TryParse(data["debug"]?.ToString(), out bool debug)) data["debug"] = debug;
            data[key] = JsonSerializer.SerializeToNode(value);
            Directory.CreateDirectory(Path.GetDirectoryName(StoragePath)!);
            File.WriteAllText(temp, data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(StoragePath)) File.Replace(temp, StoragePath, null);
            else File.Move(temp, StoragePath);
            Load();
            return true;
        }
        catch (Exception ex) { GD.PrintErr("[MultiplayerTools] Config save: " + ex); return false; }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static bool TryParseHotkey(string value, out Key key, out bool ctrl, out bool alt, out bool shift)
    {
        key = Key.None; ctrl = alt = shift = false;
        foreach (string part in value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) ctrl = true;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) alt = true;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) shift = true;
            else if (key == Key.None && Enum.TryParse(part, true, out Key parsed) && Enum.IsDefined(parsed)) key = parsed;
            else return false;
        }
        return key != Key.None;
    }

    internal static bool Matches(InputEventKey input) =>
        !input.Echo && input.Pressed && TryParseHotkey(ToggleHotkey, out Key key, out bool ctrl, out bool alt, out bool shift)
        && (input.Keycode == key || input.PhysicalKeycode == key)
        && input.CtrlPressed == ctrl && input.AltPressed == alt && input.ShiftPressed == shift && !input.MetaPressed;
}
