using Godot;
using System.Reflection;
using MegaCrit.Sts2.Core.Models;
using MultiplayerTools.Core;
using MultiplayerTools.Steam;
using UiFont = MultiplayerTools.Panel.UiFont;
namespace MultiplayerTools.UI;

internal static class ToolUi
{
    internal static Label Label(string text, int size = 16, Color? color = null)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        UiFont.ApplyTo(label, size); label.AddThemeFontOverride("font", size >= 21 ? SlateTheme.HeadingFont : SlateTheme.Font);
        label.AddThemeColorOverride("font_color", color ?? SlateTheme.Text); return label;
    }
    internal static Label Text(VBoxContainer parent, string text, bool title = false, bool muted = false)
    {
        var label = Label(text, title ? 25 : muted ? 13 : 16, muted ? SlateTheme.Muted : null);
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart; label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        parent.AddChild(label); return label;
    }
    internal static void Heading(VBoxContainer parent, string key, string description)
    {
        var heading = new VBoxContainer(); heading.AddThemeConstantOverride("separation", 6); parent.AddChild(heading);
        Text(heading, Loc.Get(key), true); Text(heading, Loc.Get(description), false, true);
    }
    internal static MarginContainer Margin(Control child, int horizontal = 18, int vertical = 18)
    {
        var margin = new MarginContainer();
        foreach (string side in new[] { "left", "right" }) margin.AddThemeConstantOverride("margin_" + side, horizontal);
        foreach (string side in new[] { "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, vertical);
        margin.AddChild(child); return margin;
    }
    internal static ColorRect Divider(bool vertical = false) => new()
    {
        Color = SlateTheme.Line, MouseFilter = Control.MouseFilterEnum.Ignore,
        CustomMinimumSize = vertical ? new Vector2(1, 0) : new Vector2(0, 1)
    };
    internal static TextureRect Icon(string name, Color color, int size = 18) => new()
    {
        Texture = SlateTheme.Icon(name), Modulate = color, CustomMinimumSize = new Vector2(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Ignore, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
    };
    internal static VBoxContainer Card(VBoxContainer parent)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", SlateTheme.Box(SlateTheme.Surface, SlateTheme.Line, 8, 20));
        var content = new VBoxContainer(); content.AddThemeConstantOverride("separation", 12); panel.AddChild(content); parent.AddChild(panel);
        return content;
    }
    internal static (VBoxContainer left, VBoxContainer right) Split(VBoxContainer parent)
    {
        float width = ((SceneTree)Engine.GetMainLoop()).Root.GetVisibleRect().Size.X * .89f - 232;
        var split = new BoxContainer { Vertical = width < 760 + Config.UiFontStep * 24 };
        split.Name = "OperationSplit"; split.AddThemeConstantOverride("separation", 24);
        split.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; parent.AddChild(split);
        var left = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1 };
        left.AddThemeConstantOverride("separation", 12); split.AddChild(left);
        var panel = new PanelContainer { CustomMinimumSize = split.Vertical ? Vector2.Zero : new Vector2(300, 0) };
        panel.AddThemeStyleboxOverride("panel", SlateTheme.Box(SlateTheme.Surface, SlateTheme.Line, 8, 20));
        split.AddChild(panel);
        var right = new VBoxContainer(); right.AddThemeConstantOverride("separation", 12); panel.AddChild(right);
        split.Resized += () =>
        {
            bool vertical = split.Size.X < 760 + Config.UiFontStep * 24;
            if (split.Vertical == vertical) return;
            split.Vertical = vertical;
            panel.CustomMinimumSize = vertical ? Vector2.Zero : new Vector2(300, 0);
        };
        return (left, right);
    }
    internal static Button Button(VBoxContainer parent, string text, Action action, bool primary = false, bool danger = false)
    {
        var button = MpPanel.CreateActionButton(text); SlateTheme.Button(button, primary, danger);
        button.Pressed += action; parent.AddChild(button); return button;
    }
    internal static Label PathText(VBoxContainer parent, string path)
    {
        var label = Text(parent, path, false, true); label.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        label.TooltipText = path; return label;
    }
    internal static void Hint(VBoxContainer parent, string key)
    {
        var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 8); parent.AddChild(row);
        row.AddChild(Icon("shield", SlateTheme.Gold, 14));
        var text = Label(Loc.Get(key), 13, SlateTheme.Muted); text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart; row.AddChild(text);
    }
    internal static bool RequireSave(VBoxContainer parent)
    {
        if (MpSessionState.CurrentSavePath != null) return true;
        var card = Card(parent); Text(card, Loc.Get("remove.select_save"));
        Button(card, Loc.Get("nav.save_select"), () => MpPanel.SwitchPage(MpPanel.PAGE_SAVE_SELECT), true); return false;
    }
    private static void IgnoreMouse(Node parent)
    {
        foreach (var node in parent.GetChildren())
        { if (node is Control control) control.MouseFilter = Control.MouseFilterEnum.Ignore; IgnoreMouse(node); }
    }
    internal static Texture2D Portrait(string characterId)
    {
        try
        {
            var model = ModelDb.GetByIdOrNull<CharacterModel>(ModelId.Deserialize(characterId));
            string? icon = model == null ? null : typeof(CharacterModel)
                .GetProperty("CharacterSelectIconPath", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(model) as string;
            if (!string.IsNullOrWhiteSpace(icon) && ResourceLoader.Exists(icon))
                return ResourceLoader.Load<Texture2D>(icon) ?? SlateTheme.Icon("crest");
        }
        catch { /* Unloaded character or missing optional assets: keep a usable placeholder. */ }
        string entry = characterId.Split('.').Last().ToLowerInvariant();
        string path = $"res://images/packed/character_select/char_select_{entry}.png";
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<Texture2D>(path) : SlateTheme.Icon("crest");
    }
    internal static OptionButton Players(VBoxContainer parent, bool includeHost = true, int preferred = -1)
    {
        Text(parent, Loc.Get("ui.choose_player"), false, true);
        var picker = new OptionButton { Name = "PlayerSelection", Visible = false, FitToLongestItem = false };
        parent.AddChild(picker);
        var players = MpSessionState.GetPlayers();
        int firstAllowed = includeHost ? 0 : 1;
        int selected = preferred >= firstAllowed && preferred < players.Count ? preferred :
            players.Count > firstAllowed ? firstAllowed : -1;
        var buttons = new List<Button>(); var group = new ButtonGroup();
        for (int i = 0; i < players.Count; i++)
        {
            int index = i;
            var p = (Dictionary<string, object>)players[i];
            string id = p.GetValueOrDefault("net_id")?.ToString() ?? "";
            string characterId = p.GetValueOrDefault("character_id")?.ToString() ?? "";
            string character = CharacterDisplayNames.Resolve(characterId);
            picker.AddItem($"#{i + 1} {character} · ID {id}", i);
            if (i == 0 && !includeHost) picker.SetItemDisabled(i, true);
            var button = new Button { Name = "Player_" + i, ToggleMode = true, ButtonGroup = group,
                Disabled = i == 0 && !includeHost, CustomMinimumSize = new Vector2(0, 82 + Config.UiFontStep * 4),
                TooltipText = $"[{i + 1}] {character}\nID: {id}" };
            SlateTheme.Button(button); button.CustomMinimumSize = new Vector2(0, 82 + Config.UiFontStep * 4);
            button.AddThemeStyleboxOverride("normal", SlateTheme.Box(SlateTheme.Surface));
            button.AddThemeStyleboxOverride("pressed", SlateTheme.Box(new Color("24383E"), SlateTheme.Accent));
            button.AddThemeStyleboxOverride("disabled", SlateTheme.Box(new Color("17232A")));
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 12);
            var inset = Margin(row, 14, 12); button.AddChild(inset); inset.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            row.AddChild(new TextureRect { Texture = Portrait(characterId), CustomMinimumSize = new Vector2(40, 52),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered });
            var lines = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
            lines.AddThemeConstantOverride("separation", 5); row.AddChild(lines);
            var heading = new HBoxContainer();
            heading.AddThemeConstantOverride("separation", 8); lines.AddChild(heading);
            var title = Label($"#{i + 1} {character}" + (i == 0 ? "  ·  " + Loc.Get("ui.host") : ""), 16, button.Disabled ? SlateTheme.Muted : null);
            title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; heading.AddChild(title);
            var identifier = Label("ID " + (id.Length <= 8 ? id : "…" + id[^6..]), 12, button.Disabled ? SlateTheme.Muted : SlateTheme.Accent);
            identifier.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter; heading.AddChild(identifier);
            var details = Label($"HP {p.GetValueOrDefault("current_hp")} / {p.GetValueOrDefault("max_hp")}    {p.GetValueOrDefault("gold")} G", 12, SlateTheme.Muted);
            details.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; lines.AddChild(details);
            var tick = Icon(button.Disabled ? "lock" : "check", button.Disabled ? SlateTheme.Muted : SlateTheme.Accent, 16);
            tick.Modulate = button.Disabled || index == selected ? tick.Modulate : new Color(1, 1, 1, 0);
            row.AddChild(tick); IgnoreMouse(button);
            button.Toggled += active => { if (!button.Disabled) tick.Modulate = active ? SlateTheme.Accent : new Color(1, 1, 1, 0); };
            button.Pressed += () => { picker.Select(index); picker.EmitSignal(OptionButton.SignalName.ItemSelected, index); };
            parent.AddChild(button); buttons.Add(button);
        }
        picker.Select(selected); if (selected >= 0) buttons[selected].SetPressedNoSignal(true);
        Hint(parent, includeHost ? "ui.copy_hint" : "ui.host_hint");
        return picker;
    }
    internal static LineEdit Identity(VBoxContainer parent, string initialId = "")
    {
        Text(parent, Loc.Get("identity.label"), false, true);
        var input = new LineEdit { Name = "NewPlayerId", PlaceholderText = Loc.Get("identity.placeholder"), Text = initialId,
            CustomMinimumSize = new Vector2(0, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        parent.AddChild(input);
        var picker = new OptionButton { Name = "SteamContactPicker", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false };
        picker.AddItem(Loc.Get("identity.pick"));
        foreach (var contact in SteamIntegration.GetLocalFriends())
        {
            picker.AddItem($"{contact.PersonaName} · {contact.SteamId}");
            picker.SetItemMetadata(picker.ItemCount - 1, contact.SteamId);
            if (contact.SteamId == initialId) picker.Select(picker.ItemCount - 1);
        }
        picker.GetPopup().Theme = SlateTheme.Create();
        picker.ItemSelected += i =>
        {
            if (i <= 0) return;
            input.Text = picker.GetItemMetadata((int)i).AsString();
            // Assigning LineEdit.Text bypasses TextChanged, which also owns the add-page draft.
            input.EmitSignal(LineEdit.SignalName.TextChanged, input.Text);
        };
        input.TextChanged += text =>
        {
            if (picker.Selected > 0 && picker.GetSelectedMetadata().AsString() != text) picker.Select(0);
        };
        parent.AddChild(picker); return input;
    }
    internal static bool TryTargetId(LineEdit input, out string id)
    {
        id = "";
        try
        {
            ulong target = GameSaveCodec.ParsePlayerId(input.Text);
            foreach (var player in MpSessionState.GetPlayers().OfType<Dictionary<string, object>>())
                if (GameSaveCodec.ParsePlayerId(player.GetValueOrDefault("net_id")?.ToString()) == target)
                    throw new ArgumentException(Loc.Get("add.id_conflict"));
            id = target.ToString(System.Globalization.CultureInfo.InvariantCulture);
            MpPanel.ShowStatusMessage("", SlateTheme.Muted);
            return true;
        }
        catch (ArgumentException ex)
        {
            MpPanel.ShowStatusMessage(ex.Message, SlateTheme.Red);
            input.GrabFocus(); input.SelectAll();
            return false;
        }
    }
    internal static void Complete(PlayerOpsService.OperationResult result)
    {
        if (result.Success)
        {
            bool loaded = MpSessionState.ReloadSave();
            MpPanel.RefreshCurrentPage();
            if (!loaded)
            {
                MpPanel.ShowStatusMessage(result.Message + " " + MpSessionState.LoadError, SlateTheme.Red);
                return;
            }
        }
        MpPanel.ShowStatusMessage(result.Message, result.Success ? SlateTheme.Green : SlateTheme.Red);
    }
}
