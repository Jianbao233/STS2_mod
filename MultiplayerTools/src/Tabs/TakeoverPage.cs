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
        var (left, right) = ToolUi.Split(parent);
        var players = ToolUi.Players(left, includeHost: false);
        ToolUi.Text(right, Loc.Get("ui.takeover_card"));
        ToolUi.Text(right, Loc.Get("ui.takeover_keep"), false, true);
        var id = ToolUi.Identity(right); right.AddChild(ToolUi.Divider());
        ToolUi.Hint(right, "ui.takeover_keep");
        ToolUi.Button(right, Loc.Get("nav.takeover"), () =>
        {
            int index = players.Selected; string targetId = id.Text.Trim();
            if (index <= 0) { MpPanel.ShowStatusMessage(Loc.Get("error.host_protected"), SlateTheme.Red); return; }
            NativeDialogs.Confirm(Loc.Get("nav.takeover"), Loc.Get("operation.confirm") +
                $"\n{ToolUi.Destination(path)}\n[{index + 1}] → {targetId}",
                () => ToolUi.Complete(PlayerOpsService.TakeOverPlayer(index, targetId, path, revision)));
        }, primary: true);
        ToolUi.Hint(right, "ui.backup_hint");
    }
}
