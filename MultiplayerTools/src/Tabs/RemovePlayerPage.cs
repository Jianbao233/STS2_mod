using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
namespace MultiplayerTools.Tabs;
internal static class RemovePlayerPage
{
    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.remove_player", "ui.remove_description");
        if (!ToolUi.RequireSave(parent)) return;
        string path = MpSessionState.CurrentSavePath!; string? revision = MpSessionState.CurrentFingerprint;
        string destination = MpSessionState.CurrentRelativePath;
        var (left, right) = ToolUi.Split(parent); var players = ToolUi.Players(left, includeHost: false);
        ToolUi.Text(right, Loc.Get("ui.remove_card"));
        ToolUi.Text(right, Loc.Get("remove.notice"), false, true);
        var selected = ToolUi.Text(right, "");
        void Update() => selected.Text = players.Selected >= 0 ? players.GetItemText(players.Selected) : Loc.Get("ui.no_guest");
        Update(); players.ItemSelected += _ => Update();
        right.AddChild(ToolUi.Divider()); ToolUi.Text(right, Loc.Get("ui.remove_warning"), false, true);
        var action = ToolUi.Button(right, Loc.Get("nav.remove_player"), () =>
        {
            int index = players.Selected;
            if (index <= 0) { MpPanel.ShowStatusMessage(Loc.Get("error.host_protected"), SlateTheme.Red); return; }
            NativeDialogs.Confirm(Loc.Get("remove.confirm_title"), Loc.Get("operation.confirm") +
                $"\n{destination}\n{players.GetItemText(index)}",
                () => ToolUi.Complete(PlayerOpsService.RemovePlayerFull(index, path, revision)));
        }, danger: true);
        action.Disabled = players.Selected < 1; ToolUi.Hint(right, "ui.backup_hint");
    }
}
