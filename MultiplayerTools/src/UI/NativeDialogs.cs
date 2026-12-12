using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MultiplayerTools.Core;

namespace MultiplayerTools.UI;

/// <summary>Uses the game's popup scene, modal backstop, focus handling and confirm/cancel buttons.</summary>
internal static class NativeDialogs
{
    internal static bool IsOpen { get; private set; }

    internal static async void Confirm(string title, string body, Action action)
    {
        if (IsOpen || !MainMenuGuard.IsMainMenuHomeActive()) return;
        IsOpen = true;
        MpPanel.Hide();
        try
        {
            var modal = NModalContainer.Instance ?? throw new InvalidOperationException("Native modal container is unavailable.");
            if (modal.OpenModal != null) throw new InvalidOperationException(Loc.Get("ui.other_modal"));
            var popup = NGenericPopup.Create() ?? throw new InvalidOperationException("Native popup is unavailable.");
            modal.Add(popup);
            var pending = popup.WaitForConfirmation(
                new LocString("main_menu_ui", "ABANDON_RUN_CONFIRMATION.body"),
                new LocString("main_menu_ui", "ABANDON_RUN_CONFIRMATION.header"),
                new LocString("main_menu_ui", "GENERIC_POPUP.cancel"),
                new LocString("main_menu_ui", "GENERIC_POPUP.confirm"));
            var vertical = popup.GetNode<NVerticalPopup>("VerticalPopup");
            // Names from character mods and local file paths are plain text.
            vertical.GetNode<RichTextLabel>("Description").BbcodeEnabled = false;
            vertical.SetText(title, body);
            ApplySlate(popup);
            var closed = new TaskCompletionSource<bool>();
            popup.TreeExiting += () => closed.TrySetResult(false);
            bool confirmed = await await Task.WhenAny(pending, closed.Task);
            if (confirmed && MainMenuGuard.IsMainMenuHomeActive()) action();
        }
        catch (Exception ex) { MpPanel.ShowStatusMessage(ex.Message, SlateTheme.Red); }
        finally
        {
            IsOpen = false;
            // Native button callbacks clear the modal container after completing the task.
            Callable.From(MpPanel.ResumeAfterDialog).CallDeferred();
        }
    }

    private static void ApplySlate(NGenericPopup popup)
    {
        popup.Theme = SlateTheme.Create();
        popup.AnchorLeft = popup.AnchorRight = popup.AnchorTop = popup.AnchorBottom = .5f;
        popup.OffsetLeft = -280; popup.OffsetRight = 280; popup.OffsetTop = -180; popup.OffsetBottom = 180;
        var vertical = popup.GetNode<NVerticalPopup>("VerticalPopup");
        vertical.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        // Keep the native controllers and their hotkeys; replace only their artwork.
        vertical.SelfModulate = new Color(1, 1, 1, 0);
        var plate = new Godot.Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        plate.AddThemeStyleboxOverride("panel", SlateTheme.Box(SlateTheme.Background, SlateTheme.Line, 8, 0));
        vertical.AddChild(plate); vertical.MoveChild(plate, 0); plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var header = vertical.GetNode<Label>("Header");
        if (header is MegaCrit.Sts2.addons.mega_text.MegaLabel megaHeader) megaHeader.AutoSizeEnabled = false;
        header.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        header.OffsetLeft = 28; header.OffsetRight = -28; header.OffsetTop = 30; header.OffsetBottom = 76;
        header.HorizontalAlignment = HorizontalAlignment.Left; header.AddThemeFontOverride("font", SlateTheme.Font);
        header.AddThemeFontSizeOverride("font_size", 23); header.AddThemeConstantOverride("outline_size", 0);
        header.AddThemeColorOverride("font_color", SlateTheme.Text); header.AddThemeColorOverride("font_shadow_color", Colors.Transparent);
        var description = vertical.GetNode<RichTextLabel>("Description");
        if (description is MegaCrit.Sts2.addons.mega_text.MegaRichTextLabel megaBody) megaBody.AutoSizeEnabled = false;
        description.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        description.OffsetLeft = 28; description.OffsetRight = -28; description.OffsetTop = 98; description.OffsetBottom = -105;
        description.ScrollActive = true; description.FitContent = false;
        description.HorizontalAlignment = HorizontalAlignment.Left; description.VerticalAlignment = VerticalAlignment.Top;
        foreach (string font in new[] { "normal_font", "bold_font", "italics_font", "bold_italics_font", "mono_font" }) description.AddThemeFontOverride(font, SlateTheme.Font);
        foreach (string size in new[] { "normal_font_size", "bold_font_size", "italics_font_size", "bold_italics_font_size", "mono_font_size" }) description.AddThemeFontSizeOverride(size, 17);
        description.AddThemeColorOverride("default_color", SlateTheme.Muted); description.AddThemeColorOverride("font_shadow_color", Colors.Transparent);
        SkinButton(vertical.NoButton, Loc.Get("ui.cancel"), false, -320, -175);
        SkinButton(vertical.YesButton, Loc.Get("ui.confirm"), true, -163, -28);
    }

    private static void SkinButton(NPopupYesNoButton button, string text, bool primary, float left, float right)
    {
        button.GetNode<Control>("%Visuals").Hide();
        button.CustomMinimumSize = Vector2.Zero;
        button.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        button.OffsetLeft = left; button.OffsetRight = right; button.OffsetTop = -75; button.OffsetBottom = -31;
        var plate = new Godot.Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        var normal = SlateTheme.Box(primary ? new Color("326169") : SlateTheme.Raised, primary ? new Color("598B8E") : SlateTheme.Line, 5);
        plate.AddThemeStyleboxOverride("panel", normal); button.AddChild(plate); plate.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var label = ToolUi.Label(text, 16); label.HorizontalAlignment = HorizontalAlignment.Center; label.VerticalAlignment = VerticalAlignment.Center;
        label.AddThemeFontOverride("font", SlateTheme.Font); plate.AddChild(label); label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        void Focus() => plate.AddThemeStyleboxOverride("panel", SlateTheme.Box(SlateTheme.Raised.Lightened(.1f), SlateTheme.Accent, 5));
        void Unfocus() => plate.AddThemeStyleboxOverride("panel", normal);
        button.MouseEntered += Focus; button.FocusEntered += Focus; button.MouseExited += Unfocus; button.FocusExited += Unfocus;
    }
}
