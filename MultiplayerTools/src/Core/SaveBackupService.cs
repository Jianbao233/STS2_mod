using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MultiplayerTools.Core;

/// <summary>Backups carry a portable identity, hashes and an exact destination. UI never chooses a fallback.</summary>
internal static class SaveBackupService
{
    internal sealed class Entry
    {
        internal string Path = "";
        internal string TargetRunPath = "";
        internal string Error = "";
        internal string Title = "";
        internal long Bytes;
        internal int FileCount;
        internal bool IsFile;
        internal DateTime ModifiedUtc;
    }

    private sealed class Metadata
    {
        public int Version { get; set; } = 2;
        public string RelativeRunPath { get; set; } = "";
        public string OriginalPath { get; set; } = "";
        public Dictionary<string, string> Hashes { get; set; } = new();
    }

    private static bool SaveFile(string name) =>
        name.EndsWith(".save", StringComparison.Ordinal) || name.EndsWith(".save.backup", StringComparison.Ordinal);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static string Create(string runPath)
    {
        lock (SaveManagerHelper.WriteLock)
        {
            string relative = SavePaths.RelativeRunPath(runPath);
            string dir = System.IO.Path.GetDirectoryName(runPath)!;
            var files = Directory.GetFiles(dir).Where(p => SaveFile(System.IO.Path.GetFileName(p))).ToList();
            if (files.Count == 0) throw new IOException(Loc.Get("backup.empty", "There are no save files to back up."));
            var meta = new Metadata { RelativeRunPath = relative, OriginalPath = System.IO.Path.GetFullPath(runPath) };
            string root = SaveManagerHelper.GetBackupRoot();
            SavePaths.RejectLinks(root);
            Directory.CreateDirectory(root);
            string target = System.IO.Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(target);
            // Metadata is the completion marker; an interrupted directory is never restorable.
            foreach (string file in files)
            {
                SavePaths.RejectLinks(file);
                byte[] bytes = File.ReadAllBytes(file);
                string name = System.IO.Path.GetFileName(file);
                File.WriteAllBytes(System.IO.Path.Combine(target, name), bytes);
                meta.Hashes[name] = Hash(bytes);
            }
            File.WriteAllText(System.IO.Path.Combine(target, SaveManagerHelper.BackupMetaFileName),
                JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
            return target;
        }
    }

    internal static List<Entry> Scan()
    {
        var entries = new List<Entry>();
        string root = SaveManagerHelper.GetBackupRoot();
        if (Directory.Exists(root))
            foreach (string dir in Directory.GetDirectories(root))
                entries.Add(Describe(dir));
        // Preserve access to historical automatic backups, including the game's .backup.
        foreach (var account in SaveManagerHelper.EnumerateAccountRoots())
            foreach (var profileRoot in new[] { account.AccountDir, System.IO.Path.Combine(account.AccountDir, "modded") })
            {
                if (!Directory.Exists(profileRoot)) continue;
                foreach (string profile in Directory.GetDirectories(profileRoot, "profile*"))
                {
                    string saves = System.IO.Path.Combine(profile, "saves");
                    if (!Directory.Exists(saves)) continue;
                    foreach (string file in Directory.GetFiles(saves, "current_run_mp.save.backup*"))
                        entries.Add(Describe(file));
                }
            }
        return entries.OrderByDescending(e => e.ModifiedUtc).ToList();
    }

    internal static Entry Describe(string path)
    {
        var entry = new Entry { Path = System.IO.Path.GetFullPath(path), IsFile = File.Exists(path),
            Title = System.IO.Path.GetFileName(path) };
        try
        {
            SavePaths.RejectLinks(path);
            if (entry.IsFile)
            {
                int i = path.LastIndexOf(".backup", StringComparison.Ordinal);
                if (i < 0 || !System.IO.Path.GetFileName(path).StartsWith("current_run_mp.save.backup", StringComparison.Ordinal))
                    throw new IOException("Not a multiplayer backup.");
                entry.TargetRunPath = path[..i];
                SavePaths.RelativeRunPath(entry.TargetRunPath);
                entry.FileCount = 1;
                entry.Bytes = new FileInfo(path).Length;
                entry.ModifiedUtc = File.GetLastWriteTimeUtc(path);
            }
            else
            {
                RequireBackupDirectory(path);
                entry.TargetRunPath = ResolveDirectoryTarget(path);
                var files = Directory.GetFiles(path).Where(f => SaveFile(System.IO.Path.GetFileName(f))).ToList();
                entry.FileCount = files.Count;
                entry.Bytes = files.Sum(f => new FileInfo(f).Length);
                entry.ModifiedUtc = Directory.GetLastWriteTimeUtc(path);
                if (files.Count == 0) throw new IOException("Backup has no save files.");
            }
            entry.Title = SavePaths.RelativeRunPath(entry.TargetRunPath).Replace("/saves/current_run_mp.save", "");
        }
        catch (Exception ex) { entry.Error = ex.Message; }
        return entry;
    }

    private static void RequireBackupDirectory(string path)
    {
        string root = System.IO.Path.GetFullPath(SaveManagerHelper.GetBackupRoot());
        if (!SavePaths.Within(path, root) ||
            !string.Equals(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)), root, SavePaths.Comparison))
            throw new IOException("Not a managed backup directory.");
        SavePaths.RejectLinks(path);
    }

    private static string ResolveDirectoryTarget(string path)
    {
        string metaPath = System.IO.Path.Combine(path, SaveManagerHelper.BackupMetaFileName);
        if (File.Exists(metaPath))
        {
            SavePaths.RejectLinks(metaPath);
            string text = File.ReadAllText(metaPath);
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.TryGetProperty("Version", out var v))
            {
                if (v.GetInt32() != 2) throw new IOException("Unknown backup metadata version.");
                var meta = JsonSerializer.Deserialize<Metadata>(text)!;
                if (!SavePaths.ValidRelativeRun(meta.RelativeRunPath) || meta.Hashes.Count == 0)
                    throw new IOException("Invalid backup metadata.");
                if (!string.IsNullOrEmpty(meta.OriginalPath))
                {
                    try
                    {
                        if (SavePaths.RelativeRunPath(meta.OriginalPath) == meta.RelativeRunPath) return System.IO.Path.GetFullPath(meta.OriginalPath);
                    }
                    catch (IOException) { /* Portable backup: resolve its full identity against this machine's primary root. */ }
                }
                return SavePaths.ResolveRunPath(meta.RelativeRunPath);
            }
            if (json.RootElement.TryGetProperty("steam_id", out var sid) &&
                json.RootElement.TryGetProperty("profile_key", out var key))
                return ResolveLegacyIdentity(sid.GetString()!, key.GetString()!);
        }
        // Historical names: account_modded+profileN_yyyyMMddHHmmss.
        var match = Regex.Match(System.IO.Path.GetFileName(path), @"^(\d+)_(.+)_(?:\d{14}|\d{8}_\d{6})$");
        if (!match.Success) throw new IOException(Loc.Get("backup.identity_unknown", "Backup identity is missing; automatic restore is unavailable."));
        return ResolveLegacyIdentity(match.Groups[1].Value, match.Groups[2].Value.Replace('+', '/').Replace("modded_", "modded/"));
    }

    private static string ResolveLegacyIdentity(string id, string profile)
    {
        if (!Regex.IsMatch(profile, @"^(modded/)?profile[1-9]\d*$"))
            throw new IOException("Invalid legacy backup profile.");
        var candidates = SaveManagerHelper.EnumerateAccountRoots().Where(a => a.AccountId == id)
            .Select(a => System.IO.Path.Combine(a.AccountDir, profile.Replace('/', System.IO.Path.DirectorySeparatorChar),
                "saves", "current_run_mp.save")).Distinct().ToList();
        if (candidates.Count != 1) throw new IOException(Loc.Get("backup.identity_ambiguous", "Backup account is missing or ambiguous."));
        SavePaths.RelativeRunPath(candidates[0]);
        return candidates[0];
    }

    internal static string Restore(Entry requested, string expectedFingerprint)
    {
        lock (SaveManagerHelper.WriteLock)
        {
            var entry = Describe(requested.Path);
            if (entry.Error.Length > 0) throw new IOException(entry.Error);
            if (!string.Equals(entry.TargetRunPath, requested.TargetRunPath, SavePaths.Comparison))
                throw new IOException("Backup target changed. Rescan first.");
            if (SaveManagerHelper.Fingerprint(entry.TargetRunPath) != expectedFingerprint)
                throw new IOException(Loc.Get("error.save_changed", "Save changed on disk. Refresh and select it again."));
            var payload = new Dictionary<string, byte[]>();
            if (entry.IsFile) payload["current_run_mp.save"] = File.ReadAllBytes(entry.Path);
            else
            {
                string metaPath = System.IO.Path.Combine(entry.Path, SaveManagerHelper.BackupMetaFileName);
                Metadata? meta = null;
                if (File.Exists(metaPath))
                {
                    using var json = JsonDocument.Parse(File.ReadAllText(metaPath));
                    if (json.RootElement.TryGetProperty("Version", out _))
                        meta = JsonSerializer.Deserialize<Metadata>(json.RootElement.GetRawText());
                }
                var names = meta?.Hashes.Keys.ToArray() ?? Directory.GetFiles(entry.Path)
                    .Select(System.IO.Path.GetFileName).Where(n => n != null && SaveFile(n)).Cast<string>().ToArray();
                foreach (string name in names)
                {
                    if (System.IO.Path.GetFileName(name) != name || name.Contains('\\') || name.Contains('/') || !SaveFile(name))
                        throw new IOException("Invalid backup filename.");
                    string source = System.IO.Path.Combine(entry.Path, name);
                    SavePaths.RejectLinks(source);
                    byte[] bytes = File.ReadAllBytes(source);
                    if (meta != null && !string.Equals(Hash(bytes), meta.Hashes[name], StringComparison.Ordinal))
                        throw new IOException(Loc.Get("backup.hash_mismatch", "Backup checksum failed. Nothing was restored."));
                    payload[name] = bytes;
                }
            }
            if (!payload.ContainsKey("current_run_mp.save")) throw new IOException("Backup is missing its multiplayer run.");
            foreach (var item in payload)
            {
                if (item.Key is "current_run_mp.save" or "current_run.save")
                    GameSaveCodec.Validate(GameSaveCodec.Upgrade(SaveManagerHelper.DecodeBytes(item.Value)));
                else _ = SaveManagerHelper.DecodeBytes(item.Value);
            }
            string targetDir = System.IO.Path.GetDirectoryName(entry.TargetRunPath)!;
            SavePaths.RejectLinks(targetDir);
            Directory.CreateDirectory(targetDir);
            // Snapshot all destinations before the first write, including absent files.
            var previous = payload.Keys.ToDictionary(n => n, n =>
            {
                string target = System.IO.Path.Combine(targetDir, n);
                SavePaths.RejectLinks(target);
                if (Directory.Exists(target)) throw new IOException("A save target is a directory.");
                return File.Exists(target) ? File.ReadAllBytes(target) : null;
            });
            string undo = Directory.GetFiles(targetDir).Any(f => SaveFile(System.IO.Path.GetFileName(f)))
                ? Create(entry.TargetRunPath) : "";
            var written = new List<string>();
            try
            {
                // Recheck the whole snapshot after the backup operation, not just the selected run.
                foreach (var item in previous)
                {
                    string target = System.IO.Path.Combine(targetDir, item.Key);
                    if (SaveManagerHelper.Fingerprint(target) != (item.Value == null ? "" : Hash(item.Value)))
                        throw new IOException("Save changed during restore preparation.");
                }
                foreach (var item in payload)
                {
                    AtomicBytes(System.IO.Path.Combine(targetDir, item.Key), item.Value);
                    written.Add(item.Key);
                }
            }
            catch
            {
                foreach (string name in written.AsEnumerable().Reverse())
                {
                    string target = System.IO.Path.Combine(targetDir, name);
                    if (previous[name] is { } bytes) AtomicBytes(target, bytes);
                    else File.Delete(target);
                }
                throw;
            }
            return undo;
        }
    }

    private static void AtomicBytes(string path, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".mprestore.tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { file.Write(bytes); file.Flush(true); }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void Delete(Entry requested)
    {
        var entry = Describe(requested.Path);
        if (entry.IsFile)
        {
            if (entry.Error.Length > 0) throw new IOException(entry.Error);
            SavePaths.RejectLinks(entry.Path);
            File.Delete(entry.Path);
        }
        else
        {
            RequireBackupDirectory(entry.Path);
            // Do not traverse a link hidden inside a backup directory.
            foreach (string child in Directory.EnumerateFileSystemEntries(entry.Path))
            {
                SavePaths.RejectLinks(child);
                if (Directory.Exists(child)) throw new IOException("Unexpected backup subdirectory.");
            }
            Directory.Delete(entry.Path, recursive: true);
        }
    }
}
