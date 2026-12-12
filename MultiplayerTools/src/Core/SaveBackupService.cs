using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace MultiplayerTools.Core;

/// <summary>All backup types carry one exact destination. The current UI selection is never a fallback.</summary>
internal static partial class SaveBackupService
{
    private const string RunName = "current_run_mp.save";
    private const string MetaName = SaveManagerHelper.BackupMetaFileName;

    internal sealed class Entry
    {
        internal string Path = "";
        internal string TargetRunPath = "";
        internal string Error = "";
        internal string Title = "";
        internal long Bytes;
        internal int FileCount;
        internal bool IsFile;
        internal bool CanDelete;
        internal bool IsUndo => ExpectedCurrent != null;
        internal DateTime ModifiedUtc;
        internal string MetadataHash = "";
        internal Dictionary<string, string> Hashes = new();
        internal Dictionary<string, string>? ExpectedCurrent;
    }

    private sealed class Metadata
    {
        public int Version { get; set; } = 2;
        public string RelativeRunPath { get; set; } = "";
        public string OriginalPath { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();

        // v3 undo only. Both dictionaries cover exactly the files touched, with "" denoting absence.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public Dictionary<string, string>? ExpectedCurrent { get; set; }
    }

    private static bool SaveFile(string name) =>
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Contains('\\') && !name.Contains(':') &&
        (name.EndsWith(".save", StringComparison.Ordinal) || name.EndsWith(".save.backup", StringComparison.Ordinal));

    // Native fallback, pre-0.3 backups and current per-edit backups. Never touch the game's .backup.tmp.
    private static bool Sidecar(string name) => Regex.IsMatch(name,
        @"^current_run_mp\.save\.backup(?:\.(?:legacy|[0-9]{14}|[0-9]{8}_[0-9]{6}(?:_[0-9]{3}_[a-fA-F0-9]{8})?))?\z");

    private static string Hash(byte[]? bytes) => bytes == null ? "" : Convert.ToHexString(SHA256.HashData(bytes));

    private static string FileHash(string path)
    {
        SavePaths.RejectLinks(path);
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static string Create(string runPath)
    {
        lock (SaveManagerHelper.WriteLock)
        {
            SavePaths.RelativeRunPath(runPath);
            string dir = Path.GetDirectoryName(runPath)!;
            var files = new Dictionary<string, byte[]?>();
            foreach (string file in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(file);
                if (!SaveFile(name)) continue;
                SavePaths.RejectLinks(file);
                files.Add(name, File.ReadAllBytes(file));
            }
            if (!files.ContainsKey(RunName)) throw new IOException(Loc.Get("backup.empty", "There is no multiplayer run to back up."));
            return WriteBackup(runPath, files, null);
        }
    }

    private static string WriteBackup(string runPath, Dictionary<string, byte[]?> files, Dictionary<string, string>? expected)
    {
        var meta = new Metadata
        {
            Version = expected == null ? 2 : 3,
            RelativeRunPath = SavePaths.RelativeRunPath(runPath),
            OriginalPath = Path.GetFullPath(runPath),
            ExpectedCurrent = expected
        };
        string root = SaveManagerHelper.GetBackupRoot();
        SavePaths.RejectLinks(root);
        Directory.CreateDirectory(root);
        string target = Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(target);
        foreach (var (name, bytes) in files)
        {
            meta.Hashes.Add(name, Hash(bytes));
            if (bytes != null) WriteNew(Path.Combine(target, name), bytes);
        }
        // Publish the manifest last. Incomplete folders are never mistaken for completed snapshots.
        WriteNew(Path.Combine(target, MetaName), JsonSerializer.SerializeToUtf8Bytes(meta, new JsonSerializerOptions { WriteIndented = true }));
        return target;
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        file.Flush(true);
    }

    private static string[] ListPaths(string path, bool files = false)
    {
        try
        {
            if (!Directory.Exists(path)) return [];
            SavePaths.RejectLinks(path);
            return files ? Directory.GetFiles(path, RunName + ".backup*") : Directory.GetDirectories(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static List<Entry> Scan()
    {
        var entries = ListPaths(SaveManagerHelper.GetBackupRoot()).Select(Describe).ToList();
        foreach (var account in SaveManagerHelper.EnumerateAccountRoots())
            foreach (var profileRoot in new[] { account.AccountDir, Path.Combine(account.AccountDir, "modded") })
                foreach (string profile in ListPaths(profileRoot))
                {
                    if (!Path.GetFileName(profile).StartsWith("profile", StringComparison.Ordinal)) continue;
                    foreach (string file in ListPaths(Path.Combine(profile, "saves"), true))
                        if (Sidecar(Path.GetFileName(file))) entries.Add(Describe(file));
                }
        return entries.OrderByDescending(e => e.ModifiedUtc).ToList();
    }

    internal static Entry Describe(string path)
    {
        var entry = new Entry { Path = Path.GetFullPath(path), IsFile = File.Exists(path), Title = Path.GetFileName(path) };
        try
        {
            SavePaths.RejectLinks(entry.Path);
            if (entry.IsFile)
            {
                if (!Sidecar(entry.Title)) throw new IOException("Not a multiplayer backup.");
                entry.TargetRunPath = Path.Combine(Path.GetDirectoryName(entry.Path)!, RunName);
                SavePaths.RelativeRunPath(entry.TargetRunPath);
                entry.Hashes.Add(RunName, FileHash(entry.Path));
                entry.FileCount = 1;
                entry.Bytes = new FileInfo(entry.Path).Length;
                entry.ModifiedUtc = File.GetLastWriteTimeUtc(entry.Path);
                entry.CanDelete = true;
            }
            else DescribeFolder(entry);
            entry.Title = SavePaths.RelativeRunPath(entry.TargetRunPath).Replace("/saves/current_run_mp.save", "");
        }
        catch (Exception ex) { entry.Error = ex.Message; }
        return entry;
    }

    private static void DescribeFolder(Entry entry)
    {
        string root = Path.GetFullPath(SaveManagerHelper.GetBackupRoot());
        if (!SavePaths.Within(entry.Path, root) || !string.Equals(Path.GetDirectoryName(entry.Path), root, SavePaths.Comparison))
            throw new IOException("Not a managed backup directory.");
        string[] children = Directory.GetFileSystemEntries(entry.Path);
        entry.ModifiedUtc = Directory.GetLastWriteTimeUtc(entry.Path);
        // An empty failed attempt can safely be removed with a non-recursive delete.
        entry.CanDelete = children.Length == 0;
        entry.TargetRunPath = ResolveDirectoryTarget(entry);
        if (entry.Hashes.Count == 0)
        {
            // Pre-manifest folders may also contain unrelated files. Never restore or delete those.
            foreach (string file in children)
            {
                string name = Path.GetFileName(file);
                if (SaveFile(name)) entry.Hashes.Add(name, FileHash(file));
            }
        }
        if (!entry.Hashes.ContainsKey(RunName)) throw new IOException("Backup is missing its multiplayer run.");
        var managed = new HashSet<string>(StringComparer.Ordinal);
        if (entry.MetadataHash.Length > 0) managed.Add(MetaName);
        foreach (var (name, hash) in entry.Hashes)
        {
            string file = Path.Combine(entry.Path, name);
            SavePaths.RejectLinks(file);
            if (hash == "")
            {
                if (File.Exists(file) || Directory.Exists(file)) throw Changed();
                continue;
            }
            managed.Add(name);
            entry.Bytes += new FileInfo(file).Length;
            entry.FileCount++;
        }
        entry.CanDelete = managed.Count == children.Length && children.All(f => managed.Contains(Path.GetFileName(f)));
    }

    private static string ResolveDirectoryTarget(Entry entry)
    {
        string metaPath = Path.Combine(entry.Path, MetaName);
        if (File.Exists(metaPath))
        {
            SavePaths.RejectLinks(metaPath);
            byte[] bytes = File.ReadAllBytes(metaPath);
            entry.MetadataHash = Hash(bytes);
            using var json = JsonDocument.Parse(bytes);
            if (json.RootElement.TryGetProperty("Version", out _))
            {
                var meta = json.RootElement.Deserialize<Metadata>()!;
                ValidateMetadata(meta);
                entry.Hashes = meta.Hashes;
                entry.ExpectedCurrent = meta.ExpectedCurrent;
                if (!string.IsNullOrEmpty(meta.OriginalPath) && Path.IsPathFullyQualified(meta.OriginalPath) &&
                    SaveManagerHelper.EnumerateSaveRoots().Any(root => SavePaths.Within(meta.OriginalPath, root)))
                {
                    if (SavePaths.RelativeRunPath(meta.OriginalPath) != meta.RelativeRunPath)
                        throw new IOException("Inconsistent backup identity.");
                    return Path.GetFullPath(meta.OriginalPath);
                }
                return SavePaths.ResolveRunPath(meta.RelativeRunPath);
            }
            if (json.RootElement.TryGetProperty("steam_id", out var sid) &&
                json.RootElement.TryGetProperty("profile_key", out var key))
                return ResolveLegacyIdentity(sid.GetString()!, key.GetString()!);
        }
        var match = Regex.Match(Path.GetFileName(entry.Path), @"^(\d+)_(.+)_(?:\d{14}|\d{8}_\d{6})$");
        if (!match.Success) throw new IOException(Loc.Get("backup.identity_unknown", "Backup identity is missing; automatic restore is unavailable."));
        return ResolveLegacyIdentity(match.Groups[1].Value, match.Groups[2].Value.Replace('+', '/').Replace("modded_", "modded/"));
    }

    private static void ValidateMetadata(Metadata meta)
    {
        bool undo = meta.Version == 3;
        static bool ValidHash(string hash) => hash is { Length: 64 } && hash.All(char.IsAsciiHexDigit);
        if (meta.Version is not (2 or 3) || !SavePaths.ValidRelativeRun(meta.RelativeRunPath) ||
            !meta.Hashes.ContainsKey(RunName) || undo != (meta.ExpectedCurrent != null) ||
            (undo && meta.ExpectedCurrent!.Count != meta.Hashes.Count))
            throw new IOException("Invalid backup metadata.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, hash) in meta.Hashes)
        {
            if (!SaveFile(name) || !names.Add(name) || !(ValidHash(hash) || (undo && hash == "")))
                throw new IOException("Invalid backup file or checksum.");
            if (undo && (!meta.ExpectedCurrent!.TryGetValue(name, out string? required) ||
                !(ValidHash(required) || (required == "" && hash != ""))))
                throw new IOException("Invalid undo metadata.");
        }
    }

    private static string ResolveLegacyIdentity(string id, string profile)
    {
        if (!Regex.IsMatch(profile, @"^(modded/)?profile[1-9]\d*$"))
            throw new IOException("Invalid legacy backup profile.");
        var candidates = SaveManagerHelper.EnumerateAccountRoots().Where(a => a.AccountId == id)
            .Select(a => Path.Combine(a.AccountDir, profile.Replace('/', Path.DirectorySeparatorChar), "saves", RunName))
            .Distinct().ToList();
        if (candidates.Count != 1) throw new IOException(Loc.Get("backup.identity_ambiguous", "Backup account is missing or ambiguous."));
        SavePaths.RelativeRunPath(candidates[0]);
        return candidates[0];
    }

    private static IOException Changed() => new(Loc.Get("backup.changed", "Backup changed. Rescan first."));

    private static Entry Recheck(Entry requested)
    {
        var current = Describe(requested.Path);
        if (requested.IsFile != current.IsFile || !string.Equals(requested.TargetRunPath, current.TargetRunPath, SavePaths.Comparison) ||
            requested.MetadataHash != current.MetadataHash || requested.Hashes.Count != current.Hashes.Count ||
            requested.Hashes.Any(p => !current.Hashes.TryGetValue(p.Key, out string? hash) || p.Value != hash))
            throw Changed();
        return current;
    }

    internal static void Delete(Entry requested)
    {
        lock (SaveManagerHelper.WriteLock)
        {
            var entry = Recheck(requested);
            if (!requested.CanDelete || !entry.CanDelete)
                throw new IOException(Loc.Get("backup.delete_unsafe", "Only recognized backup files may be deleted."));
            if (entry.IsFile)
            {
                File.Delete(entry.Path);
                return;
            }
            var files = entry.Hashes.Where(p => p.Value != "").ToDictionary(p => Path.Combine(entry.Path, p.Key), p => p.Value);
            if (entry.MetadataHash.Length > 0) files.Add(Path.Combine(entry.Path, MetaName), entry.MetadataHash);
            foreach (var (file, hash) in files)
                if (FileHash(file) != hash) throw Changed();
            foreach (string file in files.Keys) File.Delete(file);
            Directory.Delete(entry.Path, recursive: false);
        }
    }
}
