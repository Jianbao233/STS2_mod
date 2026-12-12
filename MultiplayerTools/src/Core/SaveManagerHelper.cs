using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using Godot;
using MultiplayerTools.Platform;

namespace MultiplayerTools.Core
{
    /// <summary>
    /// Save file I/O. Reads/writes SlayTheSpire2 save files.
    /// Save files are JSON with CRLF line endings, sometimes gzip-compressed.
    ///
    /// All paths follow the same layout as the Python v2 tool:
    ///   %APPDATA%\SlayTheSpire2\steam\{steamId}\[modded\]profileN\saves\
    ///   %APPDATA%\SlayTheSpire2\backups\
    /// </summary>
    internal static class SaveManagerHelper
    {
        internal static readonly object WriteLock = new();
        internal const string BackupMetaFileName = "mp_backup_meta.json";
        private static readonly string[] AccountPlatformDirs = { "steam", "default", "editor" };

        private static string GetRoamingSts2Dir()
        {
            try
            {
                var appData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(appData)) return "";
                return Path.Combine(appData, "SlayTheSpire2");
            }
            catch
            {
                return "";
            }
        }

        internal static string GetPrimarySaveRoot()
        {
            string? envOverride = TryGetEnvSaveRoot();
            if (!string.IsNullOrEmpty(envOverride))
                return envOverride;

            string godotDir = OS.GetUserDataDir().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string roaming = GetRoamingSts2Dir().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (!OperatingSystem.IsWindows() && !string.IsNullOrEmpty(godotDir))
                return godotDir;

            if (!string.IsNullOrEmpty(roaming))
                return roaming;

            return godotDir;
        }

        private static string? TryGetEnvSaveRoot()
        {
            try
            {
                var env = System.Environment.GetEnvironmentVariable("SLAY_THE_SPIRE2_APPDATA")?.Trim();
                if (string.IsNullOrEmpty(env)) return null;
                var p = env.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return Directory.Exists(p) ? p : null;
            }
            catch
            {
                return null;
            }
        }

        internal static IEnumerable<string> EnumerateSaveRoots()
        {
            // Optional override (same as Python v2 save_io.py SLAY_THE_SPIRE2_APPDATA)
            string? envOverride = TryGetEnvSaveRoot();
            if (envOverride != null)
            {
                yield return envOverride;
                yield break;
            }

            string godotDir = OS.GetUserDataDir().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string roaming = GetRoamingSts2Dir();

            if (PlatformInfo.IsMobile)
            {
                if (Directory.Exists(godotDir))
                    yield return godotDir;
                if (!string.Equals(godotDir, roaming, StringComparison.OrdinalIgnoreCase) && Directory.Exists(roaming))
                    yield return roaming;
                yield break;
            }

            // Priority: %APPDATA%\SlayTheSpire2  (matches Python v2 / Steam reality)
            if (Directory.Exists(roaming))
                yield return roaming;

            // Godot's own user data dir (fallback for dev/testing)
            if (!string.Equals(godotDir, roaming, StringComparison.OrdinalIgnoreCase) && Directory.Exists(godotDir))
                yield return godotDir;
        }

        private static string[] ChildDirectories(string parent)
        {
            try
            {
                if (!Directory.Exists(parent)) return [];
                SavePaths.RejectLinks(parent);
                return Directory.GetDirectories(parent);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        }

        internal static IEnumerable<SaveAccountRoot> EnumerateAccountRoots()
        {
            foreach (string root in EnumerateSaveRoots())
            foreach (string platform in AccountPlatformDirs)
            foreach (string account in ChildDirectories(Path.Combine(root, platform)))
            {
                string id = Path.GetFileName(account);
                if (!SavePaths.IsAccount(id)) continue;
                yield return new SaveAccountRoot
                {
                    Root = root, PlatformDirName = platform, AccountId = id, AccountDir = account
                };
            }
        }

        // Read only the multiplayer header for the picker. Migrations and native model
        // validation run when the user opens a save, never for every profile on disk.
        internal static List<SaveProfile> GetAllProfiles()
        {
            var results = new List<SaveProfile>();
            foreach (var account in EnumerateAccountRoots())
            foreach (string root in new[] { account.AccountDir, Path.Combine(account.AccountDir, "modded") })
            foreach (string profile in ChildDirectories(root))
            {
                string path = Path.Combine(profile, "saves", "current_run_mp.save");
                if (!File.Exists(path)) continue;
                string relative;
                try { relative = SavePaths.RelativeRunPath(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                var item = new SaveProfile { SavePath = path, RelPath = relative };
                try
                {
                    item.ModifiedUtc = File.GetLastWriteTimeUtc(path);
                    using var doc = JsonDocument.Parse(DecodeText(File.ReadAllBytes(path)));
                    var data = doc.RootElement;
                    var players = data.GetProperty("players");
                    item.PlayerCount = players.GetArrayLength();
                    if (item.PlayerCount == 0) throw new InvalidDataException();
                    item.ActIndex = data.GetProperty("current_act_index").GetInt32();
                    item.Ascension = data.GetProperty("ascension").GetInt32();
                    item.PlayersSummary = string.Join(", ", players.EnumerateArray().Select(player =>
                        CharacterDisplayNames.Resolve(player.GetProperty("character_id").GetString() ?? "?")));
                    if (data.TryGetProperty("game_mode", out var mode) && mode.ValueKind == JsonValueKind.String)
                        item.Mode = mode.GetString() ?? "";
                    if (data.TryGetProperty("is_custom_game", out var custom) && custom.ValueKind == JsonValueKind.True)
                        item.Mode = "custom";
                    if (data.TryGetProperty("start_time", out var start) && start.TryGetInt64(out long stamp))
                        item.Completed = File.Exists(Path.Combine(profile, "saves", "history", $"{stamp}.run"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                    or InvalidOperationException or KeyNotFoundException or FormatException or InvalidDataException)
                {
                    item.Unreadable = true;
                }
                results.Add(item);
            }
            return results.OrderByDescending(x => x.ModifiedUtc).ThenBy(x => x.RelPath, StringComparer.Ordinal).ToList();
        }

        internal static bool IsMultiplayerRunProfile(SaveProfile p) =>
            !p.Unreadable && p.PlayerCount > 0 && File.Exists(p.SavePath) &&
            Path.GetFileName(p.SavePath) == "current_run_mp.save";

        internal static Dictionary<string, object>? ParseSaveFile(string path)
        {
            try { return DecodeBytes(File.ReadAllBytes(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                return null;
            }
        }

        internal static Dictionary<string, object> DecodeBytes(byte[] bytes) => DecodeJson(DecodeText(bytes));

        private static string DecodeText(byte[] bytes)
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var gzip = bytes.Length > 1 && bytes[0] == 0x1f && bytes[1] == 0x8b
                ? new GZipStream(input, CompressionMode.Decompress) : null;
            using var reader = new StreamReader((Stream?)gzip ?? input, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }

        internal static Dictionary<string, object> DecodeJson(string json)
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Save root must be an object.");
            return JsonElementToDict(doc.RootElement);
        }

        internal static string Fingerprint(string path) =>
            File.Exists(path) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) : "";

        internal static void CommitSave(string path, Dictionary<string, object> data, string expectedFingerprint, bool makeBackup)
        {
            SavePaths.RelativeRunPath(path);
            GameSaveCodec.Validate(data);
            string json = JsonSerializer.Serialize(data, new JsonSerializerOptions
            {
                WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".mpwrite.tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None,
                    4096, FileOptions.WriteThrough))
                {
                    file.Write(System.Text.Encoding.UTF8.GetBytes(json));
                    file.Flush(true);
                }
                if (Fingerprint(path) != expectedFingerprint)
                    throw new IOException(Loc.Get("error.save_changed", "Save changed on disk. Refresh and select it again."));
                if (File.Exists(path))
                {
                    string? backup = makeBackup ? path + ".backup." + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff")
                        + "_" + Guid.NewGuid().ToString("N")[..8] : null;
                    File.Replace(temp, path, backup);
                }
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        /// <summary>Get the backup root directory (%APPDATA%\SlayTheSpire2\backups).</summary>
        internal static string GetBackupRoot()
        {
            return Path.Combine(GetPrimarySaveRoot(), "backups");
        }

        /// <summary>
        /// Load <c>steam_names.json</c> from the saves directory of the given save path.
        /// This file is maintained by the v2 Python tool and stores Steam persona names
        /// indexed by SteamID64 — mirroring v2 App._load_profile + get_all_contacts.
        /// Returns null if the file does not exist or cannot be parsed.
        /// </summary>
        internal static Dictionary<string, string>? LoadSteamNames(string savePath)
        {
            try
            {
                var dir = Path.GetDirectoryName(savePath);
                if (string.IsNullOrEmpty(dir)) return null;

                var namesFile = Path.Combine(dir, "steam_names.json");
                if (!File.Exists(namesFile)) return null;

                var text = File.ReadAllText(namesFile);
                if (string.IsNullOrWhiteSpace(text)) return null;

                var raw = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text);
                if (raw == null) return null;

                var result = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kvp in raw)
                {
                    if (kvp.Value.ValueKind == JsonValueKind.String)
                    {
                        var s = kvp.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                            result[kvp.Key] = s;
                    }
                }
                return result.Count > 0 ? result : null;
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[MultiplayerTools] LoadSteamNames failed: " + ex.Message);
                return null;
            }
        }

        /// <summary>Get a human-readable size string.</summary>
        internal static string FormatSize(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            return $"{bytes / (1024.0 * 1024.0):F1} MB";
        }

#nullable disable
        // Nullable disabled: JSON null must round-trip as C# null in Dictionary&lt;string, object&gt; values.
        private static Dictionary<string, object> JsonElementToDict(JsonElement el)
        {
            var dict = new Dictionary<string, object>();
            if (el.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in el.EnumerateObject())
                {
                    if (!dict.TryAdd(prop.Name, JsonValueToObject(prop.Value)))
                        throw new InvalidDataException(Loc.Get("error.duplicate_field", "Duplicate key in save data."));
                }
            }
            return dict;
        }

        private static object JsonValueToObject(JsonElement el)
        {
            switch (el.ValueKind)
            {
                // Critical: previously `default` turned null into "" and broke Godot's save schema.
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return null;
                case JsonValueKind.String: return el.GetString() ?? "";
                // Prefer exact integer parsing from raw text so Steam IDs / large ints are not rounded via double.
                case JsonValueKind.Number:
                    if (el.TryGetInt64(out var i64)) return i64;
                    if (el.TryGetUInt64(out var u64)) return u64;
                    {
                        var raw = el.GetRawText();
                        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lp))
                            return lp;
                        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var dec))
                            return dec;
                        return el.Clone();
                    }
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Array: return el.EnumerateArray().Select(JsonValueToObject).ToList();
                case JsonValueKind.Object: return JsonElementToDict(el);
                default: return null;
            }
        }
#nullable enable
    }

    internal sealed class SaveAccountRoot
    {
        internal string Root { get; set; } = "";
        internal string PlatformDirName { get; set; } = "";
        internal string AccountId { get; set; } = "";
        internal string AccountDir { get; set; } = "";
    }

    internal sealed class SaveProfile
    {
        internal required string SavePath { get; init; }
        internal required string RelPath { get; init; }
        internal DateTime ModifiedUtc { get; set; }
        internal int PlayerCount { get; set; }
        internal int ActIndex { get; set; }
        internal int Ascension { get; set; }
        internal string PlayersSummary { get; set; } = "";
        internal string Mode { get; set; } = "";
        internal bool Unreadable { get; set; }
        internal bool Completed { get; set; }
    }
}
