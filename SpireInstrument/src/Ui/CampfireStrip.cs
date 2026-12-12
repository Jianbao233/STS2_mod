using System;
using Godot;
using SpireInstrument.Core;
using SpireInstrument.Songs;

namespace SpireInstrument.Ui;

/// <summary>自由弹琴盘下的短句。只在琴键、曲风或播放状态改变时更新。</summary>
internal partial class CampfireStrip : PanelContainer
{
    private static UiColors C => DesignTokens.C;
    private readonly PerformanceSession _session;
    private readonly Label _prompt;
    private readonly Button _embers, _sparks;
    internal Button Play { get; }
    internal Button Copy { get; }
    private readonly MotifLine _line;
    private LyrePad? _pad;
    private readonly float _scale;
    private int _beat = -1;
    private int Px(int n) => Mathf.RoundToInt(_scale * n);

    public CampfireStrip(PerformanceSession session, float scale, Action play, Action copy)
    {
        Name = "CampfireEcho";
        _session = session;
        _scale = scale;
        var bg = Styles.Flat(C.Recess.Lerp(new Color("9a4421"), 0.19f), C.Line2, 1, Px(5));
        bg.SetContentMarginAll(Px(7));
        AddThemeStyleboxOverride("panel", bg);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", Px(6));
        AddChild(row);
        row.AddChild(new Hearth { CustomMinimumSize = new Vector2(Px(35), Px(36)), MouseFilter = MouseFilterEnum.Ignore });
        var title = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ShrinkCenter, CustomMinimumSize = new Vector2(Px(120), 0) };
        title.AddThemeConstantOverride("separation", 0);
        title.AddChild(Styles.Label(Localizer.Pick("篝火回响", "Campfire Echo"), C.GoldHi, Px(14)));
        _prompt = Styles.Label("", C.Ink, Px(11));
        _prompt.ClipText = true;
        title.AddChild(_prompt);
        row.AddChild(title);
        _line = new MotifLine { CustomMinimumSize = new Vector2(Px(142), Px(36)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(_line);

        Button ActionButton(string text, int width, Action action)
        {
            var button = new Button { FocusMode = FocusModeEnum.None, Text = text,
                CustomMinimumSize = new Vector2(Px(width), Px(29)), SizeFlagsVertical = SizeFlags.ShrinkCenter };
            button.Pressed += action;
            row.AddChild(button);
            return button;
        }
        _embers = ActionButton(Localizer.Pick("余烬", "Embers"), 50, () => session.SetEchoStyle(EchoStyle.Embers));
        _sparks = ActionButton(Localizer.Pick("星火", "Sparks"), 50, () => session.SetEchoStyle(EchoStyle.Sparks));
        _embers.TooltipText = Localizer.Pick("余烬 · 舒缓的六拍分解和弦", "Embers · gentle, rolling chords in 6/8");
        _sparks.TooltipText = Localizer.Pick("星火 · 轻快的切分节奏", "Sparks · upbeat, syncopated rhythm");
        Play = ActionButton("", 84, play);
        Copy = ActionButton(Localizer.Pick("复制回响", "Copy echo"), 74, copy);
        Copy.TooltipText = Localizer.Pick("复制这首小曲的演奏码，保留原录音", "Copy the full arrangement as a performance code. Your recording stays intact.");
    }

    public void ApplyTheme()
    {
        Styles.StylePlayButton(Play);
        Play.AddThemeColorOverride("font_hover_color", C.Recess);
        Play.AddThemeColorOverride("font_pressed_color", C.Recess);
        Play.AddThemeColorOverride("font_disabled_color", C.InkFaint);
        Play.AddThemeStyleboxOverride("disabled", Styles.Flat(C.Recess, C.Line2, 1, 3));
        Styles.StyleButton(Copy, true);
        Play.AddThemeFontSizeOverride("font_size", Px(12));
        Copy.AddThemeFontSizeOverride("font_size", Px(11));
        Refresh();
    }

    public void Refresh()
    {
        var echo = _session.Echo;
        bool calm = echo.Style == EchoStyle.Embers;
        Styles.StyleSegButton(_embers, calm);
        Styles.StyleSegButton(_sparks, !calm);
        _embers.AddThemeFontSizeOverride("font_size", Px(11));
        _sparks.AddThemeFontSizeOverride("font_size", Px(11));
        Play.Disabled = Copy.Disabled = !echo.Ready;
        Play.Text = _session.EchoPlaying ? Localizer.Pick("停止", "Stop") : Localizer.Pick("听回响", "Play echo");
        Play.TooltipText = _session.EchoPlaying ? Localizer.Pick("按琴键也能打断回响", "Playing a key also stops the echo")
            : Localizer.Pick("用最近四个音生成一首小曲。联机队友也会听到", "Arrange your last four notes. Co-op partners hear it too.");
        _line.SetNotes(echo);
        _beat = -2;
        UpdateBeat();
    }

    public void NewNote()
    {
        if (Play.Disabled && _session.Echo.Ready) { Refresh(); return; }
        _line.SetNotes(_session.Echo);
        _beat = -2;
        UpdateBeat();
    }

    public void UpdateBeat(LyrePad? pad = null)
    {
        if (pad != null && pad != _pad) { _pad = pad; _beat = -2; }
        var echo = _session.Echo;
        double position = _session.Player.Position;
        int beat = _session.EchoPlaying && position >= 0
            ? Math.Min((int)(position * 1000 / CampfireEcho.PulseMs(echo.Style)), 7) : -1;
        if (_beat == beat) return;
        _beat = beat;
        _line.Highlight(beat);
        if (_pad != null) _pad.SetHints(PlayingSlot(beat, echo, _pad), -1);
        int count = echo.Motif.Count;
        _prompt.Text = beat >= 4 ? Localizer.Pick("篝火的回答", "The fire replies")
            : beat >= 0 ? Localizer.Pick("你的旋律", "Your melody")
            : echo.Ready ? Localizer.Pick("最近四音 · 选个曲风", "Last four · pick a style")
            : count == 0 ? Localizer.Pick("随手弹四个音", "Play any four notes")
            : Localizer.Pick($"再弹 {4 - count} 个音", $"{count} / 4 notes");
    }

    private static int PlayingSlot(int beat, CampfireEcho echo, LyrePad pad)
    {
        if (beat < 0 || !echo.Ready) return -1;
        if (beat < 4) return LyreLayout.MidiToSlot(pad.Kind, echo.Motif[beat], pad.BaseMidi);
        // 把答句指回真实琴键。超出八度时折回同名音，避免只高亮边缘的键。
        int i = 0;
        foreach (var note in echo.Arrangement!.Notes)
        {
            if (note.Bass || i++ != beat) continue;
            int pitch = note.Midi;
            while (pitch < pad.BaseMidi) pitch += 12;
            while (pitch > pad.BaseMidi + LyreLayout.SpanSemitones(pad.Kind)) pitch -= 12;
            return LyreLayout.MidiToSlot(pad.Kind, pitch, pad.BaseMidi);
        }
        return -1;
    }
}

/// <summary>按音高起伏的四颗火种，显示实际键位，播放时沿着问句与答句分段点亮。</summary>
internal partial class MotifLine : Control
{
    private readonly string[] _keys = new string[4];
    private readonly float[] _offsets = new float[4];
    private int _count;
    private int _beat = -1;

    public void SetNotes(CampfireEcho echo)
    {
        _count = echo.Motif.Count;
        int anchor = LyreLayout.AnchorMidi(ModSettings.Octave);
        for (int i = 0; i < _count; i++)
        {
            int slot = LyreLayout.MidiToSlot(ModSettings.Layout, echo.Motif[i], anchor);
            _keys[i] = LyreLayout.KeyAt(ModSettings.Layout, slot);
            _offsets[i] = Math.Clamp((anchor + 10 - echo.Motif[i]) / 12f, -1, 1) * 0.14f;
        }
        QueueRedraw();
    }

    public void Highlight(int beat) { _beat = beat; QueueRedraw(); }

    public override void _Draw()
    {
        var c = DesignTokens.C;
        float r = Math.Min(Size.Y * 0.32f, Size.X / 11f);
        Vector2 At(int i) => new(Size.X * (i + 0.5f) / 4, Size.Y * (0.5f + (i < _count ? _offsets[i] : 0)));
        for (int i = 1; i < 4; i++) DrawLine(At(i-1), At(i), i < _count ? c.GoldLo : c.Line2, 1.4f, true);
        for (int i = 0; i < 4; i++)
        {
            var p = At(i);
            bool on = _beat >= 4 || _beat == i;
            if (on) DrawCircle(p, r * 1.4f, new Color(c.Gold, 0.22f), true, -1, true);
            DrawCircle(p, r, i >= _count ? c.Line : on ? c.GoldHi : c.Gold, true, -1, true);
            DrawCircle(p, r - 1.5f, on ? c.Gold : c.Recess, true, -1, true);
            if (i >= _count) DrawCircle(p, r * 0.16f, c.GoldLo, true, -1, true);
            else DrawString(GetThemeDefaultFont(), p + new Vector2(-r, r * 0.38f), _keys[i],
                HorizontalAlignment.Center, 2 * r, (int)(r * 1.12f), on ? c.Recess : c.GoldHi);
        }
    }
}

/// <summary>交叉柴薪与两层火焰，随面板缩放。</summary>
internal partial class Hearth : Control
{
    public override void _Draw()
    {
        var c = DesignTokens.C;
        float u = Math.Min(Size.X, Size.Y) / 36f;
        DrawSetTransform(Size / 2, 0, new Vector2(u, u));
        DrawCircle(Vector2.Zero, 17, new Color("ef79351a"), true, -1, true);
        DrawLine(new(-13, 9), new(12, 15), c.GoldLo, 3, true);
        DrawLine(new(13, 9), new(-12, 15), c.Gold, 3, true);
        DrawColoredPolygon(new Vector2[] { new(-6, 8), new(-11, 2), new(-8, -8), new(-5, -3),
            new(1, -16), new(6, -5), new(9, -8), new(11, 2), new(6, 8), new(0, 10) }, new Color("e78039"));
        DrawColoredPolygon(new Vector2[] { new(-5, 6), new(-3, -1), new(-1, 2),
            new(2, -6), new(6, 4), new(1, 9) }, c.GoldHi);
        DrawCircle(new(9, -14), 1.4f, c.Gold, true, -1, true);
        DrawCircle(new(-13, -6), 1.1f, c.GoldHi, true, -1, true);
    }
}
