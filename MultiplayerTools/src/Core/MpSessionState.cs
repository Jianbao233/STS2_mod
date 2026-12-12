using System.Security.Cryptography;
using MultiplayerTools.Core;
using MultiplayerTools.Steam;

namespace MultiplayerTools;

/// <summary>A selection is a single validated snapshot of one multiplayer save.</summary>
internal static class MpSessionState
{
    private sealed record Selection(string Path, string Relative, string Fingerprint,
        List<object> Players, int Act, int Ascension);

    private static Selection? _selection;
    internal static string? CurrentSavePath => _selection?.Path;
    internal static string CurrentRelativePath => _selection?.Relative ?? "";
    internal static string? CurrentFingerprint => _selection?.Fingerprint;
    internal static string LoadError { get; private set; } = "";
    internal static int ActIndex => _selection?.Act ?? 0;
    internal static int Ascension => _selection?.Ascension ?? 0;
    internal static int PlayerCount => _selection?.Players.Count ?? 0;
    internal static List<object> GetPlayers() => _selection?.Players ?? [];
    internal static List<SaveProfile> AllProfiles { get; private set; } = [];

    internal static event Action? ProfilesChanged;
    internal static void RefreshProfiles()
    {
        AllProfiles = SaveManagerHelper.GetAllProfiles();
        ProfilesChanged?.Invoke();
    }

    internal static bool LoadSave(string path)
    {
        ClearSave();
        try
        {
            var relative = SavePaths.RelativeRunPath(path);
            byte[] bytes = File.ReadAllBytes(path);
            var data = GameSaveCodec.Upgrade(SaveManagerHelper.DecodeBytes(bytes));
            var run = GameSaveCodec.Validate(data);
            _selection = new Selection(path, relative, Convert.ToHexString(SHA256.HashData(bytes)),
                (List<object>)data["players"], run.CurrentActIndex, run.Ascension);
        }
        catch (Exception ex)
        {
            LoadError = Loc.Get("error.load_save_failed");
            if (ex is InvalidDataException) LoadError += " · " + ex.Message;
            return false;
        }

        SteamIntegration.ClearPersonaNameCache();
        var names = SaveManagerHelper.LoadSteamNames(path);
        if (names is { Count: > 0 }) SteamIntegration.MergeSteamNames(names);
        SteamIntegration.PreloadFromLocalVdf();
        return true;
    }

    internal static bool ReloadSave()
    {
        RefreshProfiles();
        return CurrentSavePath is { } path && LoadSave(path);
    }

    internal static void ClearSave()
    {
        _selection = null;
        LoadError = "";
    }

    internal static string ShortenSteamId(string id) =>
        string.IsNullOrEmpty(id) || id.Length < 10 ? id : $"{id[..5]}...{id[^4..]}";
}
