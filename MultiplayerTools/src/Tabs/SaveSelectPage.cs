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
            if (MpSessionState.CurrentSavePath == null) MpSessionState.RefreshProfiles();
            else MpSessionState.ReloadSave();
            MpPanel.SwitchPage(MpPanel.PAGE_SAVE_SELECT);
            if (MpSessionState.LoadError.Length > 0)
                MpPanel.ShowStatusMessage(MpSessionState.LoadError, SlateTheme.Red);
        });
        refresh.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        var profiles = MpSessionState.AllProfiles;
        if (profiles.Count == 0) ToolUi.Text(ToolUi.Card(parent), Loc.Get("save.none"));
        foreach (var profile in profiles)
        {
            string path = profile.SavePath;
            var card = ToolUi.Card(parent);
            ToolUi.Text(card, profile.RelPath.Replace("/saves/current_run_mp.save", ""));
            card.TooltipText = path;
            if (profile.Unreadable)
            {
                ToolUi.Text(card, Loc.Get("save.unreadable"), false, true);
                ToolUi.Button(card, Loc.Get("nav.backup"), () => MpPanel.SwitchPage(MpPanel.PAGE_BACKUP))
                    .SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
                continue;
            }
            string mode = profile.Mode.ToLowerInvariant() switch
            {
                "blitz" => Loc.Get("save.blitz"), "dread" => Loc.Get("save.dread"),
                "custom" => Loc.Get("save.custom"), "" or "standard" => Loc.Get("save.standard"),
                _ => profile.Mode
            };
            string summary = Loc.Fmt("ui.run_summary", profile.PlayerCount, profile.ActIndex + 1, profile.Ascension);
            ToolUi.Text(card, $"{profile.PlayersSummary}\n{mode}  ·  {summary}  ·  {profile.ModifiedUtc.ToLocalTime():yyyy-MM-dd HH:mm}", false, true);
            if (profile.Completed) ToolUi.Hint(card, "save.completed");
            var select = ToolUi.Button(card, Loc.Get("save.select"), () =>
            {
                if (MpSessionState.LoadSave(path)) MpPanel.SwitchPage(MpPanel.PAGE_TAKEOVER);
                else
                {
                    MpPanel.RefreshCurrentPage();
                    MpPanel.ShowStatusMessage(MpSessionState.LoadError, SlateTheme.Red);
                }
            }, primary: path != MpSessionState.CurrentSavePath);
            select.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        }
    }
}
