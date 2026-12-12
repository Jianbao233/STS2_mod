using Godot;
using MultiplayerTools.Core;
namespace MultiplayerTools.UI;

internal partial class MpFloatingButton : Control
{
    private Button _button = null!;
    private bool _dragging;
    private Vector2 _press;
    public override void _Ready()
    {
        Name = "MultiplayerToolsLauncher";
        MouseFilter = MouseFilterEnum.Ignore;
        Size = new Vector2(180, 52);
        Position = new Vector2(GetViewportRect().Size.X / 2 - 90, 18);
        _button = MpPanel.CreateActionButton(Loc.Get("settings.open_panel", "Multiplayer Tools"));
        _button.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_button);
        _button.Pressed += () => { if (!_dragging) MpPanel.Show(); };
        _button.GuiInput += input =>
        {
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            { _press = GetGlobalMousePosition(); _dragging = false; }
            if (input is InputEventMouseMotion motion && Input.IsMouseButtonPressed(MouseButton.Left) &&
                (_dragging || GetGlobalMousePosition().DistanceTo(_press) > 8))
            {
                _dragging = true;
                var viewport = GetViewportRect().Size;
                Position = (Position + motion.Relative).Clamp(Vector2.Zero, (viewport - Size).Max(Vector2.Zero));
            }
        };
    }
    public override void _Process(double delta)
    {
        bool active = MainMenuGuard.IsMainMenuHomeActive();
        if (!active && MpPanel.IsOpen) MpPanel.Hide();
        Visible = active && !MpPanel.IsOpen && !NativeDialogs.IsOpen;
        if (_button != null) _button.TooltipText = Config.ToggleHotkey;
    }
}
