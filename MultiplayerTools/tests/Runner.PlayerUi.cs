using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MultiplayerTools;
using MultiplayerTools.Core;
using MultiplayerTools.UI;

public partial class Runner
{
    private async Task PlayerUiWorkflow(string path, Action<string> press, Func<NVerticalPopup> popup)
    {
        var panel = GetTree().Root.GetNode("MultiplayerToolsPanel");
        T ControlNamed<T>(string name) where T : Node => (T)panel.FindChild(name, true, false);
        OptionButton PlayersPicker() => ControlNamed<OptionButton>("PlayerSelection");
        LineEdit Target() => ControlNamed<LineEdit>("NewPlayerId");
        void TypeId(string id)
        {
            var input = Target();
            input.Text = id;
            input.EmitSignal(LineEdit.SignalName.TextChanged, id);
        }
        void SelectThird()
        {
            var row = ControlNamed<Button>("Player_2");
            Assert(Descendants<Label>(row).Any(label => label.Text == "ID 33"), "Player ID is only available on hover.");
            row.ButtonPressed = true;
            row.EmitSignal(Button.SignalName.Pressed);
            Assert(PlayersPicker().Selected == 2);
        }
        async Task Cancel(string key, string? id)
        {
            var picker = PlayersPicker();
            string selected = picker.GetItemText(2);
            press(key);
            await Frames();
            var dialog = popup();
            var body = dialog.GetNode<RichTextLabel>("Description").Text;
            Assert(selected.Contains("ID 33") && body.Contains(selected), "Confirmation omits the selected player.");
            if (id != null) Assert(body.Contains(id), "Confirmation omits the new player ID.");
            dialog.NoButton.EmitSignal(NClickableControl.SignalName.Released, dialog.NoButton);
            await Frames();
            Assert(!NativeDialogs.IsOpen && MpPanel.IsOpen);
            Assert(PlayersPicker() == picker && picker.Selected == 2, "Cancel reset the selected player.");
            if (id != null) Assert(Target().Text == id, "Cancel reset the target ID.");
        }

        string before = SaveManagerHelper.Fingerprint(path);
        SelectThird();
        foreach (string invalid in new[] { "", "0", "00022", "18446744073709551616" })
        {
            TypeId(invalid);
            press("add.copy_action");
            Assert(!NativeDialogs.IsOpen && ControlNamed<Label>("Status").Visible, "Invalid ID reached confirmation.");
        }
        // Inject a synthetic contact without reading or modifying any Steam account in this test.
        const string contact = "18446744073709551615";
        var contacts = ControlNamed<OptionButton>("SteamContactPicker");
        int item = contacts.ItemCount;
        contacts.AddItem("Test contact");
        contacts.SetItemMetadata(item, contact);
        contacts.Select(item);
        contacts.EmitSignal(OptionButton.SignalName.ItemSelected, item);
        Assert(Target().Text == contact);
        TypeId("44");
        Assert(contacts.Selected == 0, "Manual entry left the wrong contact selected.");
        contacts.Select(item);
        contacts.EmitSignal(OptionButton.SignalName.ItemSelected, item);
        foreach (var button in new[] { "FreshMode", "Character_DEFECT", "CopyMode" })
        {
            ControlNamed<Button>(button).EmitSignal(Button.SignalName.Pressed);
            Assert(Target().Text == contact, "A mode or character change lost the chosen Steam ID.");
        }
        Assert(PlayersPicker().Selected == 2, "Changing mode reset the copy source.");
        await Cancel("add.copy_action", contact);
        MpPanel.SwitchPage(MpPanel.PAGE_TAKEOVER);
        SelectThird();
        TypeId("00033");
        press("nav.takeover");
        Assert(!NativeDialogs.IsOpen && ControlNamed<Label>("Status").Text == Loc.Get("add.id_conflict"));
        TypeId("55");
        await Cancel("nav.takeover", "55");
        MpPanel.SwitchPage(MpPanel.PAGE_REMOVE_PLAYER);
        SelectThird();
        await Cancel("nav.remove_player", null);
        Assert(SaveManagerHelper.Fingerprint(path) == before);

        string other = Fixture(profile: 3);
        Assert(MpSessionState.LoadSave(other));
        MpPanel.SwitchPage(MpPanel.PAGE_REMOVE_PLAYER);
        int scans = 0;
        void CountScan() => scans++;
        MpSessionState.ProfilesChanged += CountScan;
        try
        {
            press("nav.remove_player");
            await Frames();
            var dialog = popup();
            dialog.YesButton.EmitSignal(NClickableControl.SignalName.Released, dialog.YesButton);
            await Frames();
            Assert(scans == 1 && MpSessionState.PlayerCount == 1, "Expected one rescan after a successful edit.");
            Assert(ActionButton("nav.remove_player").Disabled);
            MpPanel.SwitchPage(MpPanel.PAGE_TAKEOVER);
            Assert(!Descendants<LineEdit>(panel).Any(), "Host-only takeover should offer Add Player.");
            ActionButton("nav.add_player").EmitSignal(Button.SignalName.Pressed);
            Assert(Target().Text.Length == 0 && PlayersPicker().Selected == 0, "Another profile inherited the draft.");
        }
        finally
        {
            MpSessionState.ProfilesChanged -= CountScan;
            Assert(MpSessionState.LoadSave(path));
            MpPanel.SwitchPage(MpPanel.PAGE_ADD_PLAYER);
        }
    }
}
