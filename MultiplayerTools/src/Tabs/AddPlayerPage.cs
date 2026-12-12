using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
namespace MultiplayerTools.Tabs;
internal static class AddPlayerPage
{
    private static bool _fresh;
    private static string _character = "", _id = "", _path = "";
    private static string? _revision;
    private static int _source;
    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.add_player", "ui.add_description");
        if (!ToolUi.RequireSave(parent)) return;
        string path = MpSessionState.CurrentSavePath!; string? revision = MpSessionState.CurrentFingerprint;
        string destination = MpSessionState.CurrentRelativePath;
        if (_path != path || _revision != revision)
        {
            _path = path; _revision = revision; _id = ""; _source = 0;
        }
        var modes = new HBoxContainer(); modes.AddThemeConstantOverride("separation", 10); parent.AddChild(modes);
        foreach (bool fresh in new[] { false, true })
        {
            var button = MpPanel.CreateActionButton(Loc.Get(fresh ? "ui.fresh_mode" : "ui.copy_mode"));
            SlateTheme.Button(button, primary: fresh == _fresh); modes.AddChild(button);
            button.Name = fresh ? "FreshMode" : "CopyMode";
            button.Pressed += () => { if (_fresh != fresh) { _fresh = fresh; MpPanel.RefreshCurrentPage(); } };
        }
        var (left, right) = ToolUi.Split(parent);
        OptionButton? source = null;
        if (!_fresh)
        {
            source = ToolUi.Players(left, preferred: _source);
            source.ItemSelected += index => _source = (int)index;
        }
        else
        {
            var characters = GameSaveCodec.Characters().ToList();
            ToolUi.Text(left, Loc.Get("ui.choose_character"), false, true);
            if (characters.All(c => c.Id.ToString() != _character)) _character = characters.FirstOrDefault()?.Id.ToString() ?? "";
            var grid = new HFlowContainer(); grid.AddThemeConstantOverride("h_separation", 8); grid.AddThemeConstantOverride("v_separation", 8); left.AddChild(grid);
            foreach (var character in characters)
            {
                string cid = character.Id.ToString();
                var button = new Button { Name = "Character_" + character.Id.Entry, CustomMinimumSize = new Vector2(82, 112),
                    TooltipText = CharacterDisplayNames.Resolve(cid) };
                SlateTheme.Button(button); button.CustomMinimumSize = new Vector2(82, 112);
                button.AddThemeStyleboxOverride("normal", SlateTheme.Box(SlateTheme.Surface, cid == _character ? SlateTheme.Accent : SlateTheme.Line, 6, 4));
                var picture = new TextureRect { Texture = ToolUi.Portrait(cid), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
                button.AddChild(picture); picture.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                picture.OffsetLeft = 14; picture.OffsetTop = 8; picture.OffsetRight = -14; picture.OffsetBottom = -31;
                var label = ToolUi.Label(CharacterDisplayNames.Resolve(cid), 12); label.HorizontalAlignment = HorizontalAlignment.Center;
                label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; button.AddChild(label);
                label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide); label.OffsetLeft = 3; label.OffsetRight = -3; label.OffsetTop = -28; label.OffsetBottom = -6;
                button.Pressed += () => { _character = cid; MpPanel.RefreshCurrentPage(); }; grid.AddChild(button);
            }
            var selected = characters.FirstOrDefault(c => c.Id.ToString() == _character);
            if (selected != null) ToolUi.Text(left, Loc.Fmt("ui.character_stats", selected.StartingHp, selected.MaxEnergy, selected.StartingGold));
            ToolUi.Hint(left, "add.fresh_details");
        }
        ToolUi.Text(right, Loc.Get("ui.add_card"));
        ToolUi.Text(right, Loc.Get(_fresh ? "add.fresh_details" : "add.copy_details"), false, true);
        var id = ToolUi.Identity(right, _id); id.TextChanged += value => _id = value;
        right.AddChild(ToolUi.Divider());
        var action = ToolUi.Button(right, Loc.Get(_fresh ? "add.fresh_action" : "add.copy_action"), () =>
        {
            if (!ToolUi.TryTargetId(id, out string targetId)) return;
            int index = source?.Selected ?? -1;
            bool fresh = _fresh; string character = _character;
            string origin = fresh ? CharacterDisplayNames.Resolve(character) : source!.GetItemText(index);
            NativeDialogs.Confirm(Loc.Get(fresh ? "add.fresh_action" : "add.copy_action"), Loc.Get("operation.confirm") +
                $"\n{destination}\n{origin}\n→ {Loc.Get("identity.label")} {targetId}", () =>
                {
                    var result = fresh ? PlayerOpsService.AddPlayerFresh(targetId, character, path, revision) :
                        PlayerOpsService.AddPlayerCopy(index, targetId, path, revision);
                    if (result.Success) _id = ""; ToolUi.Complete(result);
                });
        }, primary: true);
        action.Disabled = _fresh ? _character.Length == 0 : source!.Selected < 0;
        ToolUi.Hint(right, "ui.backup_hint");
    }
}
