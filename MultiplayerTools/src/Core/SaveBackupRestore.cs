using System.IO.Compression;

namespace MultiplayerTools.Core;

internal static partial class SaveBackupService
{
    /// <summary>Created before the confirmation dialog. Only an unchanged source and destination set may commit.</summary>
    internal sealed class RestorePlan(Entry source, Dictionary<string, string> before)
    {
        internal Entry Source { get; } = source;
        internal Dictionary<string, string> Before { get; } = before;
        internal string TargetRunPath => Source.TargetRunPath;
        internal bool RemovesRun => Source.Hashes[RunName] == "";
        internal IReadOnlyList<string> AffectedNames { get; } = before.Keys.Order(StringComparer.Ordinal).ToArray();
    }

    private static IOException SaveChanged() => new(Loc.Get("error.save_changed", "Save changed on disk. Refresh and select it again."));

    private static byte[]? ReadTarget(string path)
    {
        SavePaths.RejectLinks(path);
        if (Directory.Exists(path)) throw new IOException("A save target is a directory.");
        try { return File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static RestorePlan PrepareRestore(Entry requested)
    {
        lock (SaveManagerHelper.WriteLock)
        {
            var source = Recheck(requested);
            if (source.Error.Length > 0) throw new IOException(source.Error);
            string dir = Path.GetDirectoryName(source.TargetRunPath)!;
            var before = new Dictionary<string, string>();
            foreach (string name in source.Hashes.Keys)
            {
                string hash = Hash(ReadTarget(Path.Combine(dir, name)));
                if (source.ExpectedCurrent != null && hash != source.ExpectedCurrent[name])
                    throw new IOException(Loc.Get("backup.undo_changed", "The restored files have since changed. Undo was blocked to protect newer progress."));
                before.Add(name, hash);
            }
            return new RestorePlan(source, before);
        }
    }

    // Synchronous callers may additionally supply the revision of the selected multiplayer run.
    internal static string Restore(Entry requested, string expectedFingerprint)
    {
        var plan = PrepareRestore(requested);
        if (plan.Before[RunName] != expectedFingerprint) throw SaveChanged();
        return Restore(plan);
    }

    private static Dictionary<string, byte[]?> ReadPayload(Entry source)
    {
        var payload = new Dictionary<string, byte[]?>();
        foreach (var (name, hash) in source.Hashes)
        {
            if (hash == "")
            {
                payload.Add(name, null);
                continue;
            }
            string file = source.IsFile ? source.Path : Path.Combine(source.Path, name);
            SavePaths.RejectLinks(file);
            byte[] bytes = File.ReadAllBytes(file);
            if (Hash(bytes) != hash)
                throw new IOException(Loc.Get("backup.hash_mismatch", "Backup checksum failed. Nothing was restored."));
            // Undo is byte-exact, including a previously malformed file. Ordinary restores must be playable text.
            if (!source.IsUndo)
            {
                if (bytes is [0x1f, 0x8b, ..])
                {
                    using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
                    using var stream = new MemoryStream();
                    gzip.CopyTo(stream);
                    bytes = stream.ToArray();
                }
                var data = SaveManagerHelper.DecodeBytes(bytes);
                if (name is RunName or "current_run.save") GameSaveCodec.Validate(GameSaveCodec.Upgrade(data));
            }
            payload.Add(name, bytes);
        }
        return payload;
    }

    internal static string Restore(RestorePlan plan)
    {
        lock (SaveManagerHelper.WriteLock)
        {
            var source = Recheck(plan.Source);
            if (source.Error.Length > 0) throw new IOException(source.Error);
            var payload = ReadPayload(source);
            string dir = Path.GetDirectoryName(plan.TargetRunPath)!;
            var previous = new Dictionary<string, byte[]?>();
            foreach (var (name, expected) in plan.Before)
            {
                var bytes = ReadTarget(Path.Combine(dir, name));
                if (Hash(bytes) != expected) throw SaveChanged();
                previous.Add(name, bytes);
            }
            SavePaths.RejectLinks(dir);
            Directory.CreateDirectory(dir);
            var after = payload.ToDictionary(p => p.Key, p => Hash(p.Value));
            string undo = WriteBackup(plan.TargetRunPath, previous, after);
            var written = new List<string>();
            try
            {
                foreach (var (name, bytes) in payload)
                {
                    string target = Path.Combine(dir, name);
                    ReplaceIfUnchanged(target, plan.Before[name], bytes);
                    written.Add(name);
                }
            }
            catch (Exception failure)
            {
                var failures = new List<Exception> { failure };
                foreach (string name in written.AsEnumerable().Reverse())
                {
                    try { ReplaceIfUnchanged(Path.Combine(dir, name), after[name], previous[name]); }
                    catch (Exception error) { failures.Add(error); }
                }
                if (failures.Count > 1)
                    throw new AggregateException(Loc.Get("backup.rollback_failed", "Rollback incomplete. Keep the undo backup and check your saves.")
                        + "\n" + undo, failures);
                throw;
            }
            return undo;
        }
    }

    private static void ReplaceIfUnchanged(string path, string expected, byte[]? bytes)
    {
        if (bytes == null)
        {
            if (expected == "" || Hash(ReadTarget(path)) != expected) throw SaveChanged();
            File.Delete(path);
            return;
        }
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".mprestore.tmp";
        try
        {
            WriteNew(temp, bytes);
            if (Hash(ReadTarget(path)) != expected) throw SaveChanged();
            if (expected == "") File.Move(temp, path);
            else File.Replace(temp, path, null);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
