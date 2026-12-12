using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;

namespace MultiplayerTools.Tabs;

internal static class BackupPage
{
    private const int PageSize = 8;
    private static string? _filter;
    private static int _offset;

    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.backup", "ui.backups_description");
        ToolUi.Text(parent, Loc.Get("backup.scope"), false, true);
        var toolbar = new HFlowContainer();
        toolbar.AddThemeConstantOverride("h_separation", 10);
        parent.AddChild(toolbar);
        if (MpSessionState.CurrentSavePath is { } selected)
        {
            if (_filter != null && _filter != selected) { _filter = null; _offset = 0; }
            var create = ActionButton(toolbar, "backup.create_now", () =>
            {
                if (SaveManagerHelper.Fingerprint(selected) != MpSessionState.CurrentFingerprint)
                    throw new IOException(Loc.Get("error.save_changed"));
                SaveBackupService.Create(selected);
                _offset = 0;
                MpPanel.RefreshCurrentPage();
                MpPanel.ShowStatusMessage(Loc.Get("backup.created_short"), SlateTheme.Green);
            });
            SlateTheme.Button(create, true);
            ActionButton(toolbar, _filter == null ? "backup.only_current" : "backup.show_all", () =>
            {
                _filter = _filter == null ? selected : null;
                SetPage(0);
            });
        }
        else _filter = null;
        ActionButton(toolbar, "backup.rescan", () => SetPage(0));
        var entries = SaveBackupService.Scan()
            .Where(e => _filter == null || string.Equals(e.TargetRunPath, _filter, SavePaths.Comparison)).ToList();
        if (entries.Count == 0)
        {
            ToolUi.Text(ToolUi.Card(parent), Loc.Get("backup.no_backups_global"));
            return;
        }
        if (_offset >= entries.Count) _offset = 0;
        if (entries.Count > PageSize)
        {
            var pager = new HFlowContainer();
            parent.AddChild(pager);
            ActionButton(pager, "backup.previous", () => SetPage(_offset - PageSize)).Disabled = _offset == 0;
            pager.AddChild(ToolUi.Label($"  {_offset + 1}–{Math.Min(entries.Count, _offset + PageSize)} / {entries.Count}  ", 14));
            ActionButton(pager, "backup.next", () => SetPage(_offset + PageSize)).Disabled = _offset + PageSize >= entries.Count;
        }
        foreach (var entry in entries.Skip(_offset).Take(PageSize)) ShowEntry(parent, entry);
    }

    private static void SetPage(int offset)
    {
        _offset = Math.Max(0, offset);
        MpPanel.SwitchPage(MpPanel.PAGE_BACKUP);
    }

    private static Button ActionButton(Container row, string key, Action action)
    {
        var button = MpPanel.CreateActionButton(Loc.Get(key));
        button.Pressed += () =>
        {
            try { action(); }
            catch (Exception ex) { MpPanel.ShowStatusMessage(ex.Message, SlateTheme.Red); }
        };
        row.AddChild(button);
        return button;
    }

    private static void ShowEntry(VBoxContainer parent, SaveBackupService.Entry entry)
    {
        var card = ToolUi.Card(parent);
        string kind = entry.Error.Length > 0 ? "backup.unavailable" : entry.IsUndo ? "backup.undo_title" :
            !entry.IsFile ? "backup.profile" : entry.Path.EndsWith(".backup", StringComparison.Ordinal)
                ? "backup.game" : "backup.auto";
        string date = entry.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        ToolUi.Text(card, $"{Loc.Get(kind)}  ·  {date}");
        ToolUi.PathText(card, entry.Title + "  ·  " + SaveManagerHelper.FormatSize(entry.Bytes)).TooltipText = entry.Path;
        if (entry.Error.Length > 0) ToolUi.Text(card, entry.Error, false, true);
        else ToolUi.Text(card, Scope(entry.Hashes.Keys), false, true);
        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 10);
        card.AddChild(actions);
        string key = entry.IsUndo ? "backup.undo" : "backup.restore";
        var restore = ActionButton(actions, key, () =>
        {
            var plan = SaveBackupService.PrepareRestore(entry);
            string message = Loc.Get(plan.RemovesRun ? "backup.remove_run" :
                entry.IsUndo ? "backup.undo_confirm" : "backup.restore_confirm");
            string body = $"{entry.Title}\n{date}\n{message}\n{Scope(plan.AffectedNames)}\n{plan.TargetRunPath}";
            NativeDialogs.Confirm(Loc.Get(key), body, () => Apply(plan));
        });
        restore.Disabled = entry.Error.Length > 0;
        restore.TooltipText = entry.Path;
        var delete = ActionButton(actions, "backup.delete", () =>
            NativeDialogs.Confirm(Loc.Get("backup.delete"), $"{Loc.Get("backup.delete_confirm")}\n{entry.Title}\n{date}\n{entry.Path}", () =>
            {
                SaveBackupService.Delete(entry);
                MpPanel.RefreshCurrentPage();
                MpPanel.ShowStatusMessage(Loc.Get("backup.deleted"), SlateTheme.Green);
            }));
        delete.Disabled = !entry.CanDelete;
        if (delete.Disabled) delete.TooltipText = Loc.Get("backup.delete_unsafe");
    }

    private static string Scope(IEnumerable<string> names)
    {
        string Label(string name) => name switch
        {
            "current_run_mp.save" => Loc.Get("backup.mp"),
            "current_run.save" => Loc.Get("backup.solo"),
            "progress.save" => Loc.Get("backup.progress"),
            "prefs.save" => Loc.Get("backup.prefs"),
            _ => name
        };
        return string.Join(" · ", names.Order(StringComparer.Ordinal).Select(Label));
    }

    private static void Apply(SaveBackupService.RestorePlan plan)
    {
        SaveBackupService.Restore(plan);
        MpSessionState.RefreshProfiles();
        if (plan.RemovesRun) MpSessionState.ClearSave();
        else MpSessionState.LoadSave(plan.TargetRunPath);
        _offset = 0;
        MpPanel.RefreshCurrentPage();
        if (MpSessionState.LoadError.Length > 0)
            MpPanel.ShowStatusMessage(Loc.Get("backup.restored") + " · " + MpSessionState.LoadError, SlateTheme.Gold);
        else
            MpPanel.ShowStatusMessage(Loc.Get(plan.Source.IsUndo ? "backup.undone" : "backup.restored"), SlateTheme.Green);
    }
}
