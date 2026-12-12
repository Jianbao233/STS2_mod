using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MultiplayerTools.Core;

public partial class Runner
{
    private void RestoreSafety()
    {
        // Keep malformed and deliberately incomplete samples out of subsequent UI tests.
        string parent = _root;
        _root = Path.Combine(parent, "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable("SLAY_THE_SPIRE2_APPDATA", _root);
        try
        {
            RestoreConflicts();
            if (OperatingSystem.IsWindows()) RestoreRollback();
            UndoMissingFiles();
            RestoreSidecars();
            VerifyDeletionBounds();
        }
        finally
        {
            _root = parent;
            Environment.SetEnvironmentVariable("SLAY_THE_SPIRE2_APPDATA", _root);
        }
    }

    private void RestoreRollback()
    {
        string run = Fixture(account: "82005");
        string dir = Path.GetDirectoryName(run)!;
        string prefs = Path.Combine(dir, "prefs.save");
        File.WriteAllText(prefs, """{"counter":1}""");
        var entry = SaveBackupService.Describe(SaveBackupService.Create(run));
        File.WriteAllText(prefs, """{"counter":2}""");
        Success(PlayerOpsService.AddPlayerCopy(0, "33", run));
        string original = SaveManagerHelper.Fingerprint(run);
        var plan = SaveBackupService.PrepareRestore(entry);
        // Allow reads and forbid replacement of the last file, after the first file was committed.
        string locked = Path.Combine(dir, entry.Hashes.Keys.Last());
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            Throws(() => SaveBackupService.Restore(plan));
        Assert(SaveManagerHelper.Fingerprint(run) == original && File.ReadAllText(prefs) == """{"counter":2}""");
        Assert(!Directory.EnumerateFiles(dir, "*.mprestore.tmp").Any());
    }

    private void RestoreConflicts()
    {
        string run = Fixture(account: "82001");
        string progress = Path.Combine(Path.GetDirectoryName(run)!, "progress.save");
        File.WriteAllText(progress, """{"counter":1}""");
        string folder = SaveBackupService.Create(run);
        var entry = SaveBackupService.Describe(folder);
        Success(PlayerOpsService.AddPlayerCopy(0, "33", run));
        string current = SaveManagerHelper.Fingerprint(run);
        var plan = SaveBackupService.PrepareRestore(entry);
        Assert(plan.AffectedNames.Count == 2 && plan.AffectedNames.Contains("progress.save"));
        File.WriteAllText(progress, """{"counter":2}""");
        Throws(() => SaveBackupService.Restore(plan));
        Assert(SaveManagerHelper.Fingerprint(run) == current && File.ReadAllText(progress) == """{"counter":2}""");

        plan = SaveBackupService.PrepareRestore(entry);
        File.Delete(progress);
        Throws(() => SaveBackupService.Restore(plan));
        Assert(!File.Exists(progress) && SaveManagerHelper.Fingerprint(run) == current);
        plan = SaveBackupService.PrepareRestore(entry);
        File.WriteAllText(progress, "{}");
        Throws(() => SaveBackupService.Restore(plan));
        Assert(File.ReadAllText(progress) == "{}" && SaveManagerHelper.Fingerprint(run) == current);

        plan = SaveBackupService.PrepareRestore(entry);
        File.AppendAllText(Path.Combine(folder, SaveManagerHelper.BackupMetaFileName), "\n");
        Throws(() => SaveBackupService.Restore(plan));
        Throws(() => SaveBackupService.Delete(entry));
        Assert(File.Exists(run) && Directory.Exists(folder));
        var fresh = SaveBackupService.Describe(folder);
        plan = SaveBackupService.PrepareRestore(fresh);
        File.AppendAllText(Path.Combine(folder, "progress.save"), "\n");
        Throws(() => SaveBackupService.Restore(plan));
        Assert(File.ReadAllText(progress) == "{}" && SaveManagerHelper.Fingerprint(run) == current);
    }

    private void UndoMissingFiles()
    {
        string run = Fixture(account: "82002");
        string dir = Path.GetDirectoryName(run)!;
        string prefs = Path.Combine(dir, "prefs.save");
        string progress = Path.Combine(dir, "progress.save");
        File.WriteAllText(prefs, """{"counter":1}""");
        var entry = SaveBackupService.Describe(SaveBackupService.Create(run));
        File.Delete(run);
        File.Delete(prefs);
        foreach (bool hasProgress in new[] { false, true })
        {
            if (hasProgress) File.WriteAllText(progress, """{"value":1}""");
            string undo = SaveBackupService.Restore(SaveBackupService.PrepareRestore(entry));
            Assert(File.ReadAllBytes(run).SequenceEqual(_baseline) && File.Exists(prefs));
            var reverse = SaveBackupService.Describe(undo);
            Assert(reverse.IsUndo && reverse.Error == "" && reverse.CanDelete);
            if (hasProgress) File.WriteAllText(progress, """{"value":2}""");
            var undoPlan = SaveBackupService.PrepareRestore(reverse);
            Assert(undoPlan.RemovesRun && !undoPlan.AffectedNames.Contains("progress.save"));
            string redo = SaveBackupService.Restore(undoPlan);
            Assert(!File.Exists(run) && !File.Exists(prefs));
            Assert(!hasProgress || File.ReadAllText(progress) == """{"value":2}""");
            Assert(SaveBackupService.Describe(redo).Error == "");
        }

        // A newer file must never be removed by undo, even when it changed before opening the dialog.
        File.WriteAllText(run, "{broken");
        var undoEntry = SaveBackupService.Describe(SaveBackupService.Restore(SaveBackupService.PrepareRestore(entry)));
        File.AppendAllText(prefs, "\n");
        Throws(() => SaveBackupService.PrepareRestore(undoEntry));
        Assert(File.Exists(prefs) && File.ReadAllBytes(run).SequenceEqual(_baseline));
        File.WriteAllText(prefs, """{"counter":1}""");
        SaveBackupService.Restore(SaveBackupService.PrepareRestore(undoEntry));
        Assert(File.ReadAllText(run) == "{broken" && !File.Exists(prefs));

        string metaPath = Path.Combine(undoEntry.Path, SaveManagerHelper.BackupMetaFileName);
        var meta = JsonNode.Parse(File.ReadAllText(metaPath))!;
        meta["ExpectedCurrent"]!.AsObject().Remove("prefs.save");
        File.WriteAllText(metaPath, meta.ToJsonString());
        Assert(SaveBackupService.Describe(undoEntry.Path).Error.Length > 0);
    }

    private void RestoreSidecars()
    {
        string run = Fixture(account: "82003");
        string native = run + ".backup";
        File.WriteAllBytes(native, _baseline);
        var selected = SaveBackupService.Describe(native);
        var plan = SaveBackupService.PrepareRestore(selected);
        File.AppendAllText(native, "\n");
        Throws(() => SaveBackupService.Restore(plan));
        Throws(() => SaveBackupService.Delete(selected));
        Assert(File.Exists(native) && File.ReadAllBytes(run).SequenceEqual(_baseline));
        string temp = native + ".tmp";
        File.WriteAllBytes(temp, _baseline);
        var invalid = SaveBackupService.Describe(temp);
        Throws(() => SaveBackupService.Delete(invalid));
        Assert(!invalid.CanDelete && invalid.Error.Length > 0 && File.Exists(temp));

        using (var file = File.Create(run))
        using (var gzip = new GZipStream(file, CompressionMode.Compress)) gzip.Write(_baseline);
        byte[] compressed = File.ReadAllBytes(run);
        Success(PlayerOpsService.AddPlayerCopy(0, "33", run));
        var scan = SaveBackupService.Scan().Where(e => e.TargetRunPath == run).ToList();
        Assert(scan.Count == 2 && scan.All(e => e.IsFile && e.CanDelete && e.Error == ""));
        var automatic = scan.Single(e => e.Path != native);
        string undo = SaveBackupService.Restore(SaveBackupService.PrepareRestore(automatic));
        Assert(File.ReadAllBytes(automatic.Path).SequenceEqual(compressed));
        Assert(File.ReadAllBytes(run).SequenceEqual(_baseline));
        using var json = JsonDocument.Parse(File.ReadAllBytes(run));
        Assert(json.RootElement.GetProperty("players").GetArrayLength() == 2);
        Assert(Read(run).Players.Count == 2);
        SaveBackupService.Restore(SaveBackupService.PrepareRestore(SaveBackupService.Describe(undo)));
        Assert(Read(run).Players.Count == 3 && File.Exists(native) && File.Exists(temp));
        SaveBackupService.Delete(automatic);
        Assert(!File.Exists(automatic.Path) && File.Exists(native) && File.Exists(run));
    }

    private void VerifyDeletionBounds()
    {
        string run = Fixture(account: "82004");
        string folder = SaveBackupService.Create(run);
        var selected = SaveBackupService.Describe(folder);
        string extra = Path.Combine(folder, "notes.txt");
        File.WriteAllText(extra, "preserve");
        Throws(() => SaveBackupService.Delete(selected));
        var withExtra = SaveBackupService.Describe(folder);
        Assert(!withExtra.CanDelete && File.Exists(extra) && File.Exists(Path.Combine(folder, "current_run_mp.save")));
        Throws(() => SaveBackupService.Delete(withExtra));

        string unmanaged = Path.Combine(SaveManagerHelper.GetBackupRoot(), "other");
        Directory.CreateDirectory(unmanaged);
        string userFile = Path.Combine(unmanaged, "notes.txt");
        File.WriteAllText(userFile, "preserve");
        Throws(() => SaveBackupService.Delete(SaveBackupService.Describe(unmanaged)));
        Assert(File.ReadAllText(userFile) == "preserve");
    }
}
