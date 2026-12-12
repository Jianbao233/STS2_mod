using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
namespace MultiplayerTools.Tabs;
internal static class TakeoverPage
{
    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.takeover", "ui.takeover_description");
        if (!ToolUi.RequireSave(parent)) return;
        string path = MpSessionState.CurrentSavePath!; string? revision = MpSessionState.CurrentFingerprint;
        string destination = MpSessionState.CurrentRelativePath;
        var (left, right) = ToolUi.Split(parent);
        var players = ToolUi.Players(left, includeHost: false);
        ToolUi.Text(right, Loc.Get("ui.takeover_card"));
        if (players.Selected < 1)
        {
            ToolUi.Text(right, Loc.Get("ui.no_guest"), false, true);
            ToolUi.Button(right, Loc.Get("nav.add_player"), () => MpPanel.SwitchPage(MpPanel.PAGE_ADD_PLAYER), primary: true);
            return;
        }
        ToolUi.Text(right, Loc.Get("ui.takeover_keep"), false, true);
        var id = ToolUi.Identity(right); right.AddChild(ToolUi.Divider());
        var selected = ToolUi.Text(right, players.GetItemText(players.Selected));
        players.ItemSelected += index => selected.Text = players.GetItemText((int)index);
        ToolUi.Button(right, Loc.Get("nav.takeover"), () =>
        {
            int index = players.Selected;
            if (index <= 0) { MpPanel.ShowStatusMessage(Loc.Get("error.host_protected"), SlateTheme.Red); return; }
            if (!ToolUi.TryTargetId(id, out string targetId)) return;
            NativeDialogs.Confirm(Loc.Get("nav.takeover"), Loc.Get("operation.confirm") +
                $"\n{destination}\n{players.GetItemText(index)}\n→ {Loc.Get("identity.label")} {targetId}",
                () => ToolUi.Complete(PlayerOpsService.TakeOverPlayer(index, targetId, path, revision)));
        }, primary: true);
        ToolUi.Hint(right, "ui.backup_hint");
    }
}
