using Godot;
using MultiplayerTools.Core;
using MultiplayerTools.UI;
namespace MultiplayerTools.Tabs;
internal static class SettingsPage
{
    internal static void Build(VBoxContainer parent)
    {
        ToolUi.Heading(parent, "nav.settings", "ui.settings_description");
        var (left, right) = ToolUi.Split(parent);
        var fields = ToolUi.Card(left);
        ToolUi.Text(fields, Loc.Get("settings.language"), false, true);
        var language = new OptionButton { FitToLongestItem = false }; var languages = new[] { "game", "eng", "zho" };
        foreach (string name in new[] { Loc.Get("settings.follow_game"), "English", "简体中文" }) language.AddItem(name);
        language.Select(Array.IndexOf(languages, Config.ModUiLanguage)); language.GetPopup().Theme = SlateTheme.Create();
        language.ItemSelected += i => { if (Config.SaveField("mod_ui_language", languages[(int)i])) { Loc.Reload(); MpPanel.FullRefresh(); } };
        fields.AddChild(language); fields.AddChild(ToolUi.Divider());
        ToolUi.Text(fields, Loc.Get("settings.font"), false, true);
        var slider = new HSlider { MinValue = 0, MaxValue = 6, Step = 1, Value = Config.UiFontStep,
            CustomMinimumSize = new Vector2(0, 32), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        slider.DragEnded += changed => { if (changed && Config.SaveField("ui_font_step", (int)slider.Value)) MpPanel.FullRefresh(); };
        slider.FocusExited += () => { if ((int)slider.Value != Config.UiFontStep && Config.SaveField("ui_font_step", (int)slider.Value)) MpPanel.FullRefresh(); };
        fields.AddChild(slider); fields.AddChild(ToolUi.Divider());
        ToolUi.Text(fields, Loc.Get("settings.hotkey"), false, true);
        var key = new LineEdit { Text = Config.ToggleHotkey, CustomMinimumSize = new Vector2(0, 42) }; fields.AddChild(key);
        ToolUi.Button(fields, Loc.Get("settings.save_hotkey"), () =>
        {
            if (!Config.TryParseHotkey(key.Text, out _, out _, out _, out _))
            { MpPanel.ShowStatusMessage(Loc.Get("settings.invalid_hotkey"), SlateTheme.Red); return; }
            if (Config.SaveField("toggle_hotkey", key.Text.Trim()))
            { MpPanel.FullRefresh(); MpPanel.ShowStatusMessage(Loc.Get("settings.saved"), SlateTheme.Green); }
        }, true);
        ToolUi.Text(right, Loc.Get("settings.paths"));
        ToolUi.PathText(right, $"{Config.StoragePath}\n\n{SaveManagerHelper.GetPrimarySaveRoot()}\n\n{SaveManagerHelper.GetBackupRoot()}");
        right.AddChild(ToolUi.Divider()); ToolUi.Text(right, $"MultiplayerTools {ModInfo.Version}\n@Bilibili我叫煎包", false, true);
        var link = new LinkButton { Text = "GitHub", Uri = "https://github.com/Jianbao233/STS2_mod" }; right.AddChild(link);
    }
}
