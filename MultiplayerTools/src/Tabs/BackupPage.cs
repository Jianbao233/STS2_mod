using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
namespace MultiplayerTools.Tabs;
internal static class BackupPage
{
    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.backup", "ui.backups_description");
        ToolUi.Text(parent, Loc.Get("backup.scope"), false, true);
        var toolbar = new HBoxContainer(); toolbar.AddThemeConstantOverride("separation", 10); parent.AddChild(toolbar);
        if (MpSessionState.CurrentSavePath is { } selected)
        {
            var create = MpPanel.CreateActionButton(Loc.Get("backup.create_now")); SlateTheme.Button(create, true);
            create.Pressed += () =>
            {
                try { SaveBackupService.Create(selected); MpPanel.RefreshCurrentPage(); MpPanel.ShowStatusMessage(Loc.Get("backup.created_short"), SlateTheme.Green); }
                catch (Exception ex) { MpPanel.ShowStatusMessage(ex.Message, SlateTheme.Red); }
            };
            toolbar.AddChild(create);
        }
        var rescan = MpPanel.CreateActionButton(Loc.Get("backup.rescan")); rescan.Pressed += MpPanel.RefreshCurrentPage; toolbar.AddChild(rescan);
        var entries = SaveBackupService.Scan();
        if (entries.Count == 0) ToolUi.Text(ToolUi.Card(parent), Loc.Get("backup.no_backups_global"));
        foreach (var entry in entries)
        {
            var card = ToolUi.Card(parent);
            ToolUi.Text(card, entry.Title);
            ToolUi.Text(card, $"{entry.ModifiedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ·  {entry.FileCount}  ·  {SaveManagerHelper.FormatSize(entry.Bytes)}", false, true);
            if (entry.TargetRunPath.Length > 0) ToolUi.PathText(card, entry.TargetRunPath);
            if (entry.Error.Length > 0) ToolUi.Text(card, entry.Error, false, true);
            var actions = new HBoxContainer(); actions.AddThemeConstantOverride("separation", 10); card.AddChild(actions);
            var restore = MpPanel.CreateActionButton(Loc.Get("backup.restore"));
            restore.Pressed += () =>
            {
                string revision = SaveManagerHelper.Fingerprint(entry.TargetRunPath);
                NativeDialogs.Confirm(Loc.Get("backup.restore"),
                    Loc.Get("backup.restore_confirm") + $"\n{entry.TargetRunPath}", () =>
                    {
                        try
                        {
                            SaveBackupService.Restore(entry, revision); MpSessionState.RefreshProfiles(); MpSessionState.LoadSave(entry.TargetRunPath);
                            MpPanel.RefreshCurrentPage(); MpPanel.ShowStatusMessage(Loc.Get("backup.restored"), SlateTheme.Green);
                        }
                        catch (Exception ex) { MpPanel.ShowStatusMessage(ex.Message, SlateTheme.Red); }
                    });
            };
            restore.Disabled = entry.Error.Length > 0; actions.AddChild(restore);
            var delete = MpPanel.CreateActionButton(Loc.Get("backup.delete")); actions.AddChild(delete);
            delete.Pressed += () => NativeDialogs.Confirm(Loc.Get("backup.delete"), Loc.Get("backup.delete_confirm") + "\n" + entry.Path, () =>
            {
                try { SaveBackupService.Delete(entry); MpPanel.RefreshCurrentPage(); }
                catch (Exception ex) { MpPanel.ShowStatusMessage(ex.Message, SlateTheme.Red); }
            });
        }
    }
}
