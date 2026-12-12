using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.Tabs;
using MultiplayerTools.UI;

namespace MultiplayerTools;
internal static class MpPanel
{
    internal const string PAGE_SAVE_SELECT = "save_select", PAGE_TAKEOVER = "takeover", PAGE_ADD_PLAYER = "add_player",
        PAGE_REMOVE_PLAYER = "remove_player", PAGE_BACKUP = "backup", PAGE_SETTINGS = "settings";
    private static CanvasLayer? _layer;
    private static VBoxContainer? _content;
    private static Label? _context, _summary, _message;
    private static string _page = PAGE_SAVE_SELECT;
    private static readonly Dictionary<string, Button> Navigation = new();
    private static readonly (string page, string key, string icon)[] Pages =
    {
        (PAGE_SAVE_SELECT, "nav.save_select", "save"), (PAGE_TAKEOVER, "nav.takeover", "takeover"),
        (PAGE_ADD_PLAYER, "nav.add_player", "add"), (PAGE_REMOVE_PLAYER, "nav.remove_player", "remove"),
        (PAGE_BACKUP, "nav.backup", "backup"), (PAGE_SETTINGS, "nav.settings", "settings")
    };
    internal static bool IsOpen => GodotObject.IsInstanceValid(_layer) && _layer!.Visible;
    internal static void Toggle() { if (IsOpen) Hide(); else Show(); }
    internal static void Show()
    {
        if (!MainMenuGuard.IsMainMenuHomeActive() || NativeDialogs.IsOpen) return;
        if (!GodotObject.IsInstanceValid(_layer)) Build();
        _layer!.Visible = true;
        Config.Load(); Loc.Reload(); MpSessionState.RefreshProfiles();
        ShowStatusMessage("", SlateTheme.Muted);
        if (MpSessionState.CurrentSavePath is { } path && !MpSessionState.LoadSave(path))
            ShowStatusMessage(MpSessionState.LoadError, SlateTheme.Red);
        RefreshCurrentPage();
    }
    internal static void ResumeAfterDialog()
    {
        // A successful operation already refreshed its page. Keep the original controls on cancel or error.
        if (GodotObject.IsInstanceValid(_layer) && !NativeDialogs.IsOpen && MainMenuGuard.IsMainMenuHomeActive())
            _layer!.Visible = true;
    }
    internal static void Hide() { if (GodotObject.IsInstanceValid(_layer)) _layer!.Visible = false; }
    internal static void Build()
    {
        if (GodotObject.IsInstanceValid(_layer)) return;
        _layer = new CanvasLayer { Layer = 100, Name = "MultiplayerToolsPanel" };
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(_layer);
        var screen = new Control { Name = "Screen", Theme = SlateTheme.Create() };
        _layer.AddChild(screen); screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var backdrop = new ColorRect { Color = new Color(0, 0, 0, .67f), MouseFilter = Control.MouseFilterEnum.Stop };
        screen.AddChild(backdrop); backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        backdrop.GuiInput += e => { if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) Hide(); };
        var panel = new PanelContainer { Name = "Panel" };
        screen.AddChild(panel);
        panel.AnchorLeft = .055f; panel.AnchorRight = .945f; panel.AnchorTop = .065f; panel.AnchorBottom = .935f;
        var frame = SlateTheme.Box(SlateTheme.Background, new Color("4B5C63"), 8, 0);
        frame.ShadowColor = new Color(0, 0, 0, .35f); frame.ShadowSize = 18; frame.ShadowOffset = new Vector2(0, 7);
        panel.AddThemeStyleboxOverride("panel", frame);
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 0); panel.AddChild(column);
        var header = new HBoxContainer(); header.AddThemeConstantOverride("separation", 12);
        column.AddChild(ToolUi.Margin(header, 22, 13));
        header.AddChild(ToolUi.Icon("crest", SlateTheme.Gold, 28));
        header.AddChild(ToolUi.Label(Loc.Get("ui.title", "Multiplayer Tools"), 22));
        var version = ToolUi.Label(ModInfo.Version, 12, SlateTheme.Muted); version.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        header.AddChild(version); header.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        var hotkey = ToolUi.Label(Config.ToggleHotkey, 12, SlateTheme.Muted); hotkey.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        header.AddChild(hotkey);
        var close = CreateActionButton("×"); close.Name = "ClosePanel"; close.CustomMinimumSize = new Vector2(34, 34);
        close.Pressed += Hide; header.AddChild(close);
        column.AddChild(ToolUi.Divider());
        var body = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 0); column.AddChild(body);
        var sidebar = new VBoxContainer { CustomMinimumSize = new Vector2(158, 0) };
        sidebar.AddThemeConstantOverride("separation", 6); body.AddChild(ToolUi.Margin(sidebar, 12, 20));
        ToolUi.Text(sidebar, Loc.Get("ui.navigation", "ADVENTURE"), false, true);
        foreach (var item in Pages)
        {
            if (item.page == PAGE_SETTINGS) sidebar.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });
            var button = CreateActionButton(Loc.Get(item.key)); button.Name = "Nav_" + item.page;
            button.Alignment = HorizontalAlignment.Left; button.Icon = SlateTheme.Icon(item.icon); button.ExpandIcon = true;
            button.AddThemeConstantOverride("icon_max_width", 18); button.ToggleMode = true; button.Pressed += () => SwitchPage(item.page);
            sidebar.AddChild(button); Navigation[item.page] = button;
        }
        body.AddChild(ToolUi.Divider(vertical: true));
        var main = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        main.AddThemeConstantOverride("separation", 14);
        var mainMargin = ToolUi.Margin(main, 24, 20); mainMargin.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; body.AddChild(mainMargin);
        _context = ToolUi.Label("", 13, SlateTheme.Gold); _context.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _context.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; main.AddChild(_context);
        var scroll = new ScrollContainer { Name = "PageScroll", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        main.AddChild(scroll);
        _content = new VBoxContainer { Name = "Content", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _content.AddThemeConstantOverride("separation", 16); scroll.AddChild(_content);
        _message = ToolUi.Text(main, "", false, true); _message.Name = "Status"; _message.Visible = false;
        column.AddChild(ToolUi.Divider());
        var footer = new HBoxContainer(); footer.AddThemeConstantOverride("separation", 8);
        column.AddChild(ToolUi.Margin(footer, 22, 9)); footer.AddChild(ToolUi.Icon("backup", SlateTheme.Gold, 14));
        footer.AddChild(ToolUi.Label(Loc.Get("ui.backup_hint", "Automatic backup before changes"), 12, SlateTheme.Muted));
        footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        _summary = ToolUi.Label("", 12, SlateTheme.Muted); footer.AddChild(_summary);
    }
    internal static void SwitchPage(string page)
    {
        _page = page; ShowStatusMessage("", SlateTheme.Muted); RefreshCurrentPage();
        if (_content?.GetParent() is ScrollContainer scroll) scroll.ScrollVertical = 0;
    }
    internal static void RefreshCurrentPage()
    {
        if (_content == null) return;
        ClearChildren(_content); RefreshStatusBar();
        foreach (var (page, button) in Navigation)
        {
            bool active = page == _page; button.SetPressedNoSignal(active);
            button.AddThemeColorOverride("font_color", active ? SlateTheme.Accent : SlateTheme.Muted);
            button.AddThemeStyleboxOverride("normal", SlateTheme.Box(Colors.Transparent, Colors.Transparent, 6));
            button.AddThemeStyleboxOverride("pressed", SlateTheme.Box(new Color("203238"), new Color("34545B"), 6));
        }
        try
        {
            switch (_page)
            {
                case PAGE_SAVE_SELECT: SaveSelectPage.Build(_content); break;
                case PAGE_TAKEOVER: TakeoverPage.Build(_content); break;
                case PAGE_ADD_PLAYER: AddPlayerPage.Build(_content); break;
                case PAGE_REMOVE_PLAYER: RemovePlayerPage.Build(_content); break;
                case PAGE_BACKUP: BackupPage.Build(_content); break;
                case PAGE_SETTINGS: SettingsPage.Build(_content); break;
            }
        }
        catch (Exception ex) { ShowStatusMessage(ex.Message, SlateTheme.Red); }
    }
    internal static void RefreshStatusBar()
    {
        if (_context != null)
        {
            string? path = MpSessionState.CurrentSavePath;
            _context.Text = path == null ? Loc.Get("status.no_save") : MpSessionState.CurrentRelativePath.Replace("/saves/current_run_mp.save", "");
            _context.TooltipText = path ?? "";
        }
        if (_summary != null) _summary.Text = MpSessionState.CurrentSavePath == null ? "" :
            Loc.Fmt("ui.run_summary", MpSessionState.PlayerCount, MpSessionState.ActIndex + 1, MpSessionState.Ascension);
    }
    internal static void ShowStatusMessage(string text, Color color)
    {
        if (_message == null) return;
        _message.Text = text; _message.Visible = text.Length > 0; _message.AddThemeColorOverride("font_color", color);
    }
    internal static void FullRefresh()
    {
        bool visible = IsOpen;
        if (_layer != null) { _layer.GetParent()?.RemoveChild(_layer); _layer.QueueFree(); }
        _layer = null; _content = null; Navigation.Clear(); Build(); _layer!.Visible = visible; RefreshCurrentPage();
    }
    internal static Button CreateActionButton(string text, Color? color = null)
    {
        var button = new Button { Text = text }; SlateTheme.Button(button);
        if (color.HasValue) button.AddThemeColorOverride("font_color", color.Value); return button;
    }
    internal static void ClearChildren(Node parent)
    { foreach (var child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); } }
}
