using Godot;
using MegaCrit.Sts2.Core.Modding;
using MultiplayerTools.Core;
using MultiplayerTools.UI;

namespace MultiplayerTools;

[ModInitializer(nameof(Initialize))]
public static class MultiplayerToolsMain
{
    private static bool _initialized;
    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        if (Engine.GetMainLoop() is not SceneTree tree) return;
        tree.ProcessFrame += Start;
        void Start()
        {
            tree.ProcessFrame -= Start;
            Config.Load();
            Loc.Reload();
            tree.Root.AddChild(new F1InputNode());
            tree.Root.AddChild(new MpFloatingButton());
            GD.Print($"[MultiplayerTools] Initialized {ModInfo.Version}");
        }
    }
}

internal partial class F1InputNode : Node
{
    public override void _UnhandledInput(InputEvent input)
    {
        if (NativeDialogs.IsOpen || !MainMenuGuard.IsMainMenuHomeActive()) return;
        if (input is not InputEventKey key) return;
        if (Config.Matches(key)) { MpPanel.Toggle(); GetViewport().SetInputAsHandled(); }
        else if (key.Pressed && !key.Echo && key.Keycode == Key.Escape && MpPanel.IsOpen)
        { MpPanel.Hide(); GetViewport().SetInputAsHandled(); }
    }
}
