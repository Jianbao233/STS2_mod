using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
namespace MultiplayerTools.Tabs;
internal static class SaveSelectPage
{
    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.save_select", "ui.saves_description");
        var refresh = ToolUi.Button(parent, Loc.Get("save.refresh"), () =>
        {
            MpSessionState.RefreshProfiles();
            if (MpSessionState.CurrentSavePath is { } path && !File.Exists(path)) MpSessionState.ClearSave();
            MpPanel.RefreshCurrentPage();
        });
        refresh.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        var profiles = MpSessionState.AllProfiles.Where(SaveManagerHelper.IsMultiplayerRunProfile).ToList();
        if (profiles.Count == 0) ToolUi.Text(ToolUi.Card(parent), Loc.Get("save.none"));
        foreach (var profile in profiles)
        {
            string path = profile.SavePath;
            var card = ToolUi.Card(parent);
            ToolUi.Text(card, profile.RelPath.Replace("/saves/current_run_mp.save", ""));
            ToolUi.Text(card, $"{profile.PlayersSummary}\n{Loc.Fmt("ui.run_summary", profile.PlayerCount, profile.ActIndex + 1, profile.Ascension)}", false, true);
            card.TooltipText = path;
            var select = ToolUi.Button(card, Loc.Get("save.select"), () =>
            {
                if (MpSessionState.LoadSave(path)) MpPanel.SwitchPage(MpPanel.PAGE_TAKEOVER);
                else MpPanel.ShowStatusMessage(Loc.Get("error.load_save_failed"), SlateTheme.Red);
            }, primary: path != MpSessionState.CurrentSavePath);
            select.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        }
    }
}
