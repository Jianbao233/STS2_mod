using System;
using System.Collections.Generic;
using Godot;
using SpireInstrument.Audio;
using SpireInstrument.Core;

namespace SpireInstrument.Ui;

/// <summary>
/// 游戏内演奏面板（v0.4 起为**以演奏为中心**的重设计）。
///
/// 布局主张（对照旧版三栏控制台 + 13/25 个横向琴键）：
///  * 视觉沿用尖塔的暗木 / 羊皮纸 / 黄铜氛围（配色一律取 <see cref="DesignTokens"/>，
///    底纹与包角继续用游戏的九宫格贴图 + 自绘装饰）；
///  * 结构改成"上＝控制条，中＝大琴盘，下＝结果行"，琴盘是绝对主体；
///  * 琴盘是**自绘控件** <see cref="LyrePad"/>：3×5《光遇》/ 3×7《原神》两种布局，
///    键位与音高全部来自 <see cref="LyreLayout"/>（不在这里复制映射）；
///  * 首屏只留模式 / 布局 / 曲目 + 进度 / 音色音量 + 琴盘；
///    15 种音色、MIDI 导入、录音、节拍器、听众音量全部收进可展开的高级面板。
///
/// 输入约定（P 冲突的处理见 <see cref="HandleKey"/> 与 PanelHost._Input）：
///  * 面板**关闭**时，召唤键（默认 P）只负责召出/收起面板；
///  * 面板**打开**时，召唤键不再抢 —— P 就是光遇顶行第 5 个音，必须能弹出来；
///  * 一切按**物理键**优先（输入法/键盘布局错位时仍然按对键）。
/// </summary>
public partial class InstrumentPanel : Control
{
    // ---- UI 缩放（按设置里的百分比，不用视口推断；旧版把三栏挤成 0 宽的教训）----

    private static float _ui = 1f;

    private static int Fs(int baseSize) => Mathf.RoundToInt(baseSize * _ui);

    private static UiColors C => DesignTokens.C;

    // ---- 依赖 ----

    private readonly InstrumentAudio _audio;
    private readonly Songs.SongPlayer _player;
    private readonly Net.InstrumentNet _net;
    private readonly Songs.PerformanceSession _session;
    private CampfireStrip _campfire = null!;
    private OptionButton _instrumentPicker = null!;
    private OptionButton _sizePicker = null!;
    private HBoxContainer _songControls = null!, _practiceControls = null!, _recordRow = null!;
    private VBoxContainer _audiencePanel = null!;
    private PanelContainer _listenerStrip = null!;
    private Label _listenerTitle = null!;
    private Button _listenerStop = null!;
    private Button _listenerMute = null!;
    private double _statusUntil, _listenerRefreshAt;

    // ---- 窗口骨架 ----

    private PanelContainer _window = null!;
    private VBoxContainer _root = null!;
    private PanelContainer _header = null!;
    private PanelContainer _stage = null!;
    private MarginContainer _padWrap = null!;
    private LyrePad _pad = null!;
    private ScrollContainer _advanced = null!;
    private ScrollContainer _advScroll = null!;
    private VBoxContainer _advBody = null!;
    private Button _advToggle = null!;
    private Button _dock = null!;

    // ---- 首屏控制条 ----

    private readonly List<Button> _modeButtons = new();
    private readonly List<Button> _layoutButtons = new();
    private OptionButton _songPicker = null!;
    private Button _playButton = null!;
    private ProgressBar _progress = null!;
    private HSlider _volumeSlider = null!;
    private Label _volumeLabel = null!;
    private HSlider _octaveSlider = null!;
    private Label _octaveLabel = null!;

    // ---- 琴盘下方的结果行 ----

    private HBoxContainer _infoRow = null!;
    private Label _readout = null!;
    private Label _heldLabel = null!;
    private Label _ribbon = null!;
    private Label _scoreLabel = null!;
    private HBoxContainer _hintRow = null!;
    private Label _hintLabel = null!;
    private Label _beatLabel = null!;
    private Label _voiceLabel = null!;
    private Label _netInfo = null!;
    private Label _songInfo = null!;
    private Label _statusInfo = null!;
    private Label _statusLabel = null!;
    private Button _reactionButton = null!;
    private PanelContainer _quickStartPanel = null!;
    private Label _quickStartLead = null!;
    private readonly List<Button> _quickStartButtons = new();

    // ---- 高级面板 ----

    private readonly Dictionary<string, Button> _instButtons = new();
    private HBoxContainer _presetRow = null!;
    private HBoxContainer _peerRow = null!;
    private HSlider _audienceVolume = null!;
    private CheckButton _muteAudience = null!;
    private CheckButton _muteInCombat = null!;
    private CheckButton _pedalToggle = null!;
    private CheckButton _metroToggle = null!;
    private HSlider _metroBpm = null!;
    private Label _metroLabel = null!;
    private CheckButton _accompanyToggle = null!;
    private CheckButton _assistToggle = null!;
    private HSlider _uiScaleSlider = null!;
    private Label _uiScaleLabel = null!;
    private HSlider _syncSlider = null!;
    private Label _syncLabel = null!;
    private Button _recButton = null!;
    private Button _shareRecording = null!;
    private Button _playRecButton = null!;
    private Label _recLabel = null!;

    // ---- 游戏背景音自动压低 ----

    private CheckButton _duckToggle = null!;
    private HSlider _duckSlider = null!;
    private Label _duckLabel = null!;

    // ---- 演奏状态 ----

    private readonly HashSet<int> _heldMidi = new();
    private readonly Dictionary<int, int> _midiSlot = new();          // midi → 琴盘槽位（松键时清高亮）
    private readonly Dictionary<int, int> _slotMidi = new();          // 琴盘槽位 → midi（鼠标松键时找对音）
    private readonly Dictionary<ulong, Button> _peerButtons = new();
    private readonly List<string> _recent = new();
    private System.Collections.Generic.IReadOnlyList<Songs.SongNote> _recording => _session.Recorder.Notes;
    private readonly List<(string Id, string Name, string? FilePath)> _songEntries = new();

    private Songs.Song? _loadedSong;
    private Songs.PlayMode _mode => _session.Mode;
    private PanelSize _appliedSize = PanelSize.Standard;
    private int _appliedScale = -1;
    private bool _metroOn;
    private int _metroBpmValue = 90;
    private double _songBpm = 120;      // 当前曲目的速度（内置曲取定义，外部 .mid 默认 120），只用于节拍反馈
    private double _metroNext;
    private int _metroBeat;
    private bool _recordingOn => _session.Recorder.IsRecording;
    private int _lastPresetSlot;
    private bool _dragging;
    private Vector2 _dragOffset;
    private bool _syncing;                 // 程序化同步按钮状态时避免 Toggled 递归
    private bool _rebuilding;
    private string _probeError = "";
    private VoiceHandle? _sustainProbe;
    private int _sustainBaseline;
    private bool _quickStartGuided;
    private int _quickStartFinishedBaseline;

    public InstrumentPanel(InstrumentAudio audio, Songs.SongPlayer player, Net.InstrumentNet net, Songs.PerformanceSession session)
    {
        _audio = audio;
        _player = player;
        _net = net;
        _session = session;
        _session.Audience.NoteHeard += OnAudienceNote;
        _session.Audience.Changed += RefreshPeerRow;
        _session.Audience.ReactionHeard += OnRemoteReaction;
    }

    /// <summary>面板是否展开（收起后只剩右下角音符图标）。</summary>
    public bool PanelOpen => _window != null && _window.Visible;

    // =====================================================================
    // 生命周期
    // =====================================================================

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        Size = GetViewportRect().Size;
        MouseFilter = MouseFilterEnum.Ignore;

        Localizer.HookLocale();
        ComputeUiScale();

        BuildWindow();
        BuildDock();

        _appliedSize = ModSettings.Size;
        _appliedScale = ModSettings.UiScalePercent;
        ApplySize(ModSettings.Size, reposition: true);
        SetPanelVisible(ModSettings.PanelVisible);

        _session.SetMode(ParseMode(ModSettings.PlayMode));
        SyncModeButtons();
        SyncModeChrome();

        UpdateReadout();
        UpdateStatusInfo();
        UpdateNetInfo();
        RefreshPeerRow();

        Localizer.LocalizeTree(this);
        _session.Changed += OnSessionChanged;

        GD.Print($"{SpireInstrumentMod.LogTag} panel built layout={ModSettings.Data.Layout} keys={_pad.SlotCount} " +
                 $"insts={_instButtons.Count} ui={_ui:F2} adv={_advanced.Visible}");
    }

    public override void _ExitTree()
    {
        _session.Audience.NoteHeard -= OnAudienceNote;
        _session.Audience.Changed -= RefreshPeerRow;
        _session.Audience.ReactionHeard -= OnRemoteReaction;
        _session.Changed -= OnSessionChanged;
    }

    public override void _Notification(int what)
    {
        if (what != NotificationResized) return;
        Size = GetViewportRect().Size;
        LayoutDock();
    }

    public override void _Process(double delta)
    {
        _voiceLabel.Text = Localizer.Pick($"声部 {_audio.ActiveVoices}/24", $"Voices {_audio.ActiveVoices}/24");
        if (_statusLabel.Visible && NowSeconds() > _statusUntil) _statusLabel.Visible = false;
        if (NowSeconds() > _listenerRefreshAt)
        {
            _listenerRefreshAt = NowSeconds() + 0.35;
            RefreshListenerStrip();
            if (_audiencePanel != null) _audiencePanel.Visible = _net.IsConnected || _session.Audience.Peers.Count > 0;
            if (_recButton != null && _recButton.ButtonPressed != _recordingOn)
            {
                _recButton.SetPressedNoSignal(_recordingOn);
                _recButton.Text = Localizer.Tr(_recordingOn ? "■ 停止录音" : "● 录音");
                UpdateRecLabel();
            }
        }

        if (_quickStartGuided && !_player.IsPlaying && _player.FinishedCount > _quickStartFinishedBaseline)
        {
            _quickStartGuided = false;
            ModSettings.CompletedQuickStart = true;
            SyncQuickStartVisibility();
            UpdateStatus(Localizer.Pick("快速开始完成了，现在可以自由演奏", "Quick start complete — free play is yours"));
        }

        // ★ 必须在"重建早退"之前：否则重建帧会把节拍器打断
        TickMetronome();

        // 设置页可以直接改布局；两个布局都使用自然音阶，与旧版五声音阶开关独立。
        if (_pad.Kind != ModSettings.Layout)
            SelectLayout(ModSettings.Layout, announce: false);
        if (_pad.BaseMidi != LyreLayout.AnchorMidi(ModSettings.Octave))
            SetOctave(ModSettings.Octave);
        if (_instrumentPicker.Selected != InstrumentLibrary.IndexOf(ModSettings.InstrumentId))
        {
            _session.BeforeConfigurationChange();
            ReleaseAllNotes();
            SelectInstrument(ModSettings.InstrumentId, silent: true);
        }

        if (ModSettings.Size != _appliedSize || ModSettings.UiScalePercent != _appliedScale)
        {
            RebuildUi();
            return;
        }

        // Mod 设置页与面板共享一份数据；外部改音量/压低选项后同步可见控件。
        if (_volumeSlider != null && Math.Abs(_volumeSlider.Value - ModSettings.Data.VolumePercent) > 0.5)
        {
            _volumeSlider.SetValueNoSignal(ModSettings.Data.VolumePercent);
            _volumeLabel.Text = $"{ModSettings.Data.VolumePercent}%";
        }
        if (_duckToggle != null && _duckToggle.ButtonPressed != ModSettings.AutoDuckGameAudio)
        {
            _duckToggle.SetPressedNoSignal(ModSettings.AutoDuckGameAudio);
            UpdateDuckLabel();
        }
        if (_duckSlider != null && Math.Abs(_duckSlider.Value - ModSettings.GameDuckPercent) > 0.5)
        {
            _duckSlider.SetValueNoSignal(ModSettings.GameDuckPercent);
            UpdateDuckLabel();
        }

        UpdateNetInfo();

        if (_player.IsPlaying)
        {
            _progress.Value = _player.Progress;
            if (_session.EchoPlaying) _campfire.UpdateBeat(_pad);
            else UpdateLearnHints();
            UpdateBeatLabel();
            if (_mode == Songs.PlayMode.Learn) UpdateScoreLabel();
        }
        else
        {
            if (_progress.Value != 0.0)
            {
                _progress.Value = 0.0;
                if (_playButton.Text != Localizer.Tr("▶ 播放")) _playButton.Text = Localizer.Tr("▶ 播放");
                _pad.SetHints(-1, -1);
            }

            UpdateBeatLabel();
            if (_mode == Songs.PlayMode.Learn && _player.LastJudge != null) UpdateScoreLabel();
        }
    }

    private static Songs.PlayMode ParseMode(string raw) => raw switch
    {
        "Auto" => Songs.PlayMode.Auto,
        "Learn" => Songs.PlayMode.Learn,
        _ => Songs.PlayMode.Free,
    };

    private void ComputeUiScale()
    {
        // Fit readable controls and the complete pad before applying the user's requested zoom.
        // Extra settings remain scrollable; large zoom on a small window must not hide the keys.
        var vp = GetViewportRect().Size;
        float fit = Math.Min(Math.Max(1, (vp.X - 60) / 820f), Math.Max(1, (vp.Y - 120) / 600f));
        _ui = Mathf.Clamp(Math.Min(ModSettings.UiScale, fit), 1f, 2f);
    }

    // =====================================================================
    // 骨架
    // =====================================================================

    private void BuildWindow()
    {
        _window = new PanelContainer
        {
            Name = "Window",
            MouseFilter = MouseFilterEnum.Stop,
            CustomMinimumSize = Vector2.Zero,
            ClipContents = true,
        };
        StyleBox winStyle = GameTheme.Patch(GameTheme.PanelPatch, null, C.Panel) ?? (StyleBox)MakePanelStyle(C.Panel, C.Line2, 1, DesignTokens.RadiusPanel, 0);
        winStyle.SetContentMarginAll(0);
        _window.AddThemeStyleboxOverride("panel", winStyle);
        AddChild(_window);

        // 渐变底 + 游戏九宫格底纹（叠乘），保持"羊皮纸压暗"的观感
        _window.AddChild(PanelShader.MakeBackdrop(DesignTokens.RadiusPanel, DesignTokens.BorderGold));

        var tex = GameTheme.Tex(GameTheme.PanelPatch);
        if (tex != null)
        {
            var patch = new NinePatchRect
            {
                Texture = tex,
                MouseFilter = MouseFilterEnum.Ignore,
                Modulate = new Color(1, 1, 1, 0.85f),
                Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Mul },
            };
            patch.SetAnchorsPreset(LayoutPreset.FullRect);
            patch.SetPatchMargin(Side.Left, Mathf.Min(24, Fs(18)));
            patch.SetPatchMargin(Side.Top, Mathf.Min(24, Fs(18)));
            patch.SetPatchMargin(Side.Right, Mathf.Min(24, Fs(18)));
            patch.SetPatchMargin(Side.Bottom, Mathf.Min(24, Fs(18)));
            _window.AddChild(patch);
        }

        BuildCornerOrnaments(_window);

        var margin = new MarginContainer();
        margin.AddThemeConstantOverride("margin_left", Fs(16));
        margin.AddThemeConstantOverride("margin_right", Fs(16));
        margin.AddThemeConstantOverride("margin_top", Fs(12));
        margin.AddThemeConstantOverride("margin_bottom", Fs(12));
        _window.AddChild(margin);

        var viewportScroll = new ScrollContainer { Name = "PanelViewport", VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill };
        margin.AddChild(viewportScroll);
        _root = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
        _root.AddThemeConstantOverride("separation", Fs(8));
        viewportScroll.AddChild(_root);

        BuildHeader();
        BuildStage();
        BuildAdvanced();

        _statusLabel = Styles.Label(string.Empty, C.InkDim, Fs(11));
        _statusLabel.Visible = false;
        _root.AddChild(_statusLabel);

        PanelShader.ApplyToTree(_root);
        Styles.ApplyToTree(_root);
        _campfire.ApplyTheme();
    }

    private void BuildHeader()
    {
        _header = new PanelContainer { Name = "Header" };
        _header.AddThemeStyleboxOverride("panel", GameTheme.Patch(GameTheme.SubmenuPanel, 32f, C.PanelHi)
            ?? (StyleBox)MakePanelStyle(C.PanelHi, C.Line, 1, DesignTokens.RadiusCard, Fs(8)));
        _header.GuiInput += OnHeaderGuiInput;
        _root.AddChild(_header);
        var rows = new VBoxContainer();
        rows.AddThemeConstantOverride("separation", Fs(9));
        _header.AddChild(rows);
        var titleRow = MakeRow(Fs(6));
        rows.AddChild(titleRow);
        titleRow.AddChild(Styles.Label(Localizer.Pick("尖塔乐器", "SPIRE INSTRUMENT"), C.GoldHi, Fs(18)));
        titleRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var sizes = new OptionButton { FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(Fs(72), Fs(25)) };
        _sizePicker = sizes;
        foreach (string name in new[] { "迷你", "标准", "大" }) sizes.AddItem(Localizer.Tr(name));
        sizes.Select((int)ModSettings.Size);
        sizes.ItemSelected += i => { ModSettings.Size = (PanelSize)i; ApplySize((PanelSize)i, true); };
        titleRow.AddChild(sizes);
        var collapse = MakeSmallButton("收起");
        collapse.Pressed += () => SetPanelVisible(false);
        titleRow.AddChild(collapse);
        var close = MakeSmallButton("关闭");
        close.Pressed += () => { _session.StopPlayback(); SetPanelVisible(false); };
        titleRow.AddChild(close);

        var modeRow = MakeRow(Fs(6));
        rows.AddChild(modeRow);
        _modeButtons.Clear();
        _modeButtons.Add(MakeModeButton("自由弹", Songs.PlayMode.Free));
        _modeButtons.Add(MakeModeButton("自动演奏", Songs.PlayMode.Auto));
        _modeButtons.Add(MakeModeButton("跟弹", Songs.PlayMode.Learn));
        foreach (var button in _modeButtons) modeRow.AddChild(button);
        modeRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _layoutButtons.Clear();
        _layoutButtons.Add(MakeLayoutButton("光遇 3×5", LyreKind.Sky15));
        _layoutButtons.Add(MakeLayoutButton("原神 3×7", LyreKind.Genshin21));
        foreach (var button in _layoutButtons) modeRow.AddChild(button);
    }

    private void BuildStage()
    {
        _stage = new PanelContainer { Name = "Stage", MouseFilter = MouseFilterEnum.Pass, SizeFlagsVertical = SizeFlags.ExpandFill };
        _stage.AddThemeStyleboxOverride("panel", MakePanelStyle(C.Recess, C.Line2, 1, DesignTokens.RadiusCard, Fs(10)));
        _root.AddChild(_stage);
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", Fs(10));
        _stage.AddChild(column);
        BuildQuickStart(column);

        var sound = MakeRow(Fs(7));
        column.AddChild(sound);
        sound.AddChild(Styles.Label(Localizer.Pick("音色", "Instrument"), C.Gold, Fs(11)));
        _instrumentPicker = new OptionButton { FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(Fs(120), Fs(28)) };
        foreach (var instrument in InstrumentLibrary.Items) _instrumentPicker.AddItem(Localizer.Tr(instrument.Name));
        _instrumentPicker.Select(InstrumentLibrary.IndexOf(ModSettings.InstrumentId));
        _instrumentPicker.ItemSelected += index => SelectInstrument(InstrumentLibrary.GetAt((int)index).Id);
        sound.AddChild(_instrumentPicker);
        sound.AddChild(Styles.Label(Localizer.Pick("音量", "Volume"), C.InkDim, Fs(11)));
        _volumeSlider = MakeSlider(0, 100, 1, ModSettings.Data.VolumePercent, Fs(90));
        _volumeSlider.ValueChanged += value =>
        {
            ModSettings.Volume = (float)value / 100;
            _audio.SetVolume(ModSettings.Volume);
            _volumeLabel.Text = $"{value:0}%";
        };
        sound.AddChild(_volumeSlider);
        _volumeLabel = Styles.Label($"{ModSettings.Data.VolumePercent}%", C.Ink, Fs(11));
        _volumeLabel.CustomMinimumSize = new Vector2(Fs(34), 0);
        sound.AddChild(_volumeLabel);
        var octaveDown = MakeSmallButton("−");
        octaveDown.TooltipText = Localizer.Pick("降低一个八度", "One octave lower");
        octaveDown.Pressed += () => ShiftOctave(-1); sound.AddChild(octaveDown);
        _octaveLabel = Styles.Label("C" + ModSettings.Octave, C.InkDim, Fs(11)); sound.AddChild(_octaveLabel);
        var octaveUp = MakeSmallButton("+");
        octaveUp.TooltipText = Localizer.Pick("升高一个八度", "One octave higher");
        octaveUp.Pressed += () => ShiftOctave(1); sound.AddChild(octaveUp);
        _octaveSlider = new HSlider { MinValue = 2, MaxValue = 6, Value = ModSettings.Octave, Visible = false };
        column.AddChild(_octaveSlider);

        _songControls = MakeRow(Fs(6));
        column.AddChild(_songControls);
        _songPicker = new OptionButton { FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(Fs(140), Fs(28)) };
        _songPicker.ItemSelected += _ => OnSongPicked(); _songControls.AddChild(_songPicker);
        _playButton = new Button { Text = Localizer.Tr(_player.IsPlaying ? "■ 停止" : "▶ 播放"), FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(Fs(86), Fs(28)) };
        Styles.StylePlayButton(_playButton); _playButton.Pressed += TogglePlay; _songControls.AddChild(_playButton);
        var folder = MakeSmallButton("导入 MIDI");
        folder.TooltipText = Localizer.Tr("打开歌曲文件夹：把 .mid 放进去就能导入");
        folder.Pressed += OpenSongFolder; _songControls.AddChild(folder);
        _practiceControls = MakeRow(Fs(7));
        column.AddChild(_practiceControls);
        _practiceControls.AddChild(Styles.Label(Localizer.Pick("练习速度", "Practice speed"), C.InkDim, Fs(11)));
        var speeds = new OptionButton { FocusMode = FocusModeEnum.None };
        foreach (string value in new[] { "50%", "75%", "100%" }) speeds.AddItem(value);
        speeds.Select(_practiceSpeed < 0.6 ? 0 : _practiceSpeed < 0.9 ? 1 : 2);
        speeds.ItemSelected += i => { _session.StopPlayback(); _practiceSpeed = i == 0 ? 0.5 : i == 1 ? 0.75 : 1; };
        _practiceControls.AddChild(speeds);
        _assistToggle = new CheckButton { Text = Localizer.Pick("辅助补音", "Assist"), ButtonPressed = ModSettings.Assist, FocusMode = FocusModeEnum.None };
        _assistToggle.AddThemeFontSizeOverride("font_size", Fs(11));
        _assistToggle.Toggled += on => ModSettings.Assist = on; _practiceControls.AddChild(_assistToggle);
        _practiceControls.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _practiceControls.AddChild(Styles.Label(Localizer.Pick("圆环收拢时按下", "Press as the ring closes"), C.Gold, Fs(11)));
        _progress = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, Fs(4)), MouseFilter = MouseFilterEnum.Ignore };
        column.AddChild(_progress);

        _padWrap = new MarginContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        column.AddChild(_padWrap);
        _pad = new LyrePad { Name = "LyrePad" };
        _pad.SlotDown += OnPadSlotDown; _pad.SlotUp += OnPadSlotUp; _pad.SlotHovered += OnPadHovered;
        _pad.Configure(ModSettings.Layout, LyreLayout.AnchorMidi(ModSettings.Octave));
        _padWrap.AddChild(_pad);
        _campfire = new CampfireStrip(_session, _ui, ToggleEcho, CopyEcho);
        column.AddChild(_campfire);
        _infoRow = MakeRow(Fs(8)); column.AddChild(_infoRow);
        _readout = Styles.Label("♪", C.GoldHi, Fs(18)); _infoRow.AddChild(_readout);
        _readout.Visible = false;
        _heldLabel = Styles.Label("", C.InkDim, Fs(10)); _heldLabel.Visible = false; _infoRow.AddChild(_heldLabel);
        _scoreLabel = Styles.Label("", C.Gold, Fs(11)); _scoreLabel.Visible = false; _infoRow.AddChild(_scoreLabel);
        _ribbon = Styles.Label("", C.InkDim, Fs(10)); _ribbon.Visible = false; _infoRow.AddChild(_ribbon);
        _hintRow = MakeRow(Fs(8)); column.AddChild(_hintRow);
        _hintLabel = Styles.Label(Localizer.Pick("键盘或鼠标演奏 · Esc 收起", "Keyboard or mouse · Esc to collapse"), C.InkDim, Fs(11));
        _hintLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill; _hintRow.AddChild(_hintLabel);
        _beatLabel = Styles.Label("", C.Gold, Fs(11)); _hintRow.AddChild(_beatLabel);
        _songInfo = Styles.Label("", C.InkFaint, Fs(10)); _songInfo.ClipText = true; _songInfo.Visible = false; column.AddChild(_songInfo);
        _voiceLabel = Styles.Label("", C.InkFaint, Fs(10)); _voiceLabel.Visible = false; column.AddChild(_voiceLabel);
        _statusInfo = Styles.Label("", C.InkFaint, Fs(10)); _statusInfo.Visible = false; column.AddChild(_statusInfo);
        _netInfo = Styles.Label("", C.InkFaint, Fs(10)); _netInfo.Visible = false; column.AddChild(_netInfo);
        BuildPerformanceActions(column);
        _advToggle = new Button { Text = Localizer.Tr("高级设置"), FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, Fs(24)) };
        Styles.StyleButton(_advToggle);
        _advToggle.Pressed += () => SetAdvancedOpen(!_advanced.Visible); _root.AddChild(_advToggle);
        RebuildPad(); RefreshSongList(); UpdateSongInfo();
    }

    /// <summary>
    /// 首次体验卡片：把“先点哪里”压缩成三个明确动作。
    /// 卡片只在快速开始完成前显示；进入一次演奏后会记住状态，不再挡住老玩家的琴盘。
    /// </summary>
    private void BuildQuickStart(VBoxContainer column)
    {
        _quickStartButtons.Clear();
        _quickStartPanel = new PanelContainer { Name = "QuickStart" };
        _quickStartPanel.AddThemeStyleboxOverride("panel", MakePanelStyle(C.PanelHi, C.Line2, 1, DesignTokens.RadiusCard, Fs(7)));
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", Fs(6)); _quickStartPanel.AddChild(body);
        var title = MakeRow(Fs(8)); body.AddChild(title);
        title.AddChild(Styles.Label(Localizer.Pick("从一句小曲开始", "START WITH A SHORT PHRASE"), C.GoldHi, Fs(12)));
        _quickStartLead = Styles.Label(Localizer.Pick("不用懂乐理，选一种试试", "No music experience needed"), C.InkDim, Fs(10));
        _quickStartLead.SizeFlagsHorizontal = SizeFlags.ExpandFill; _quickStartLead.HorizontalAlignment = HorizontalAlignment.Right;
        title.AddChild(_quickStartLead);
        var actions = MakeRow(Fs(6)); body.AddChild(actions);
        foreach (var card in QuickStartFlow.GetCards(!ModSettings.SeenWelcome, ModSettings.Data.Layout))
        {
            var captured = card;
            string label = card.Action == QuickStartAction.Demo ? Localizer.Pick("听一句示范", "Listen first")
                : card.Action == QuickStartAction.Guided ? Localizer.Pick("带我弹一句", "Guide my first phrase")
                : Localizer.Pick("篝火回响 · 四音成曲", "Campfire Echo · Four notes");
            var button = new Button { Text = label, FocusMode = FocusModeEnum.None, SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0, Fs(28)), TooltipText = Localizer.Tr(card.Description) };
            button.AddThemeFontSizeOverride("font_size", Fs(11)); Styles.StyleButton(button);
            if (card.Action == QuickStartAction.Free)
                button.TooltipText = Localizer.Pick("随手弹四个音，再点「听回响」", "Play four notes, then choose Play echo");
            button.Pressed += () => StartQuickStart(captured); actions.AddChild(button); _quickStartButtons.Add(button);
        }
        _quickStartPanel.Visible = ModSettings.Size != PanelSize.Mini && !ModSettings.CompletedQuickStart; column.AddChild(_quickStartPanel);
    }

    private void StartQuickStart(QuickStartCard card)
    {
        ModSettings.SeenWelcome = true;
        if (card.Action == QuickStartAction.Free)
        {
            _quickStartGuided = false;
            ModSettings.CompletedQuickStart = true;
            ToggleRecording(false);
            SetMode(Songs.PlayMode.Free);
            SyncQuickStartVisibility();
            string keys = ModSettings.Layout == LyreKind.Sky15 ? "Y I P K" : "Z C B A";
            UpdateStatus(Localizer.Pick($"试试 {keys}，再点「听回响」", $"Try {keys}, then choose Play echo"));
            return;
        }

        SelectSongId(card.SongId);
        if (_loadedSong == null) return;

        SetMode(card.Action == QuickStartAction.Demo ? Songs.PlayMode.Auto : Songs.PlayMode.Learn);
        _quickStartGuided = card.Action == QuickStartAction.Guided;
        _quickStartFinishedBaseline = _player.FinishedCount;
        TogglePlay();

        if (card.Action == QuickStartAction.Demo)
        {
            ModSettings.CompletedQuickStart = true;
            SyncQuickStartVisibility();
            UpdateStatus(Localizer.Pick("先听一遍《" + _loadedSong.Name + "》，然后你也可以跟弹", "Listen once, then try following along"));
        }
        else
        {
            UpdateStatus(Localizer.Pick("跟着亮起的琴键弹完这一小段", "Follow the lit keys to finish this short phrase"));
        }
    }

    private void SyncQuickStartVisibility()
    {
        if (_quickStartPanel == null) return;
        _quickStartPanel.Visible = ModSettings.Size != PanelSize.Mini && !ModSettings.CompletedQuickStart;
    }

    // =====================================================================
    // 高级面板（15 种音色 / MIDI / 录音 / 节拍器 / 听众音量 …一个都不少，只是收起来了）
    // =====================================================================

    private void BuildAdvanced()
    {
        _advScroll = new ScrollContainer
        {
            Name = "Advanced",
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0, Fs(150)),
        };
        _advScroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _advScroll.Visible = ModSettings.AdvancedOpen;
        _root.AddChild(_advScroll);

        _advBody = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _advBody.AddThemeConstantOverride("separation", Fs(8));
        _advScroll.AddChild(_advBody);

        BuildDuckRow();
        BuildInstrumentGrid();
        BuildPresetRow();
        BuildMetronomeRow();
        BuildMiscRow();
        BuildAudienceRow();

        _advanced = _advScroll;   // 视作同一块（开合即 Visible）
        SyncAdvancedToggle();
    }

    private void BuildInstrumentGrid()
    {
        _advBody.AddChild(MakeSectionTitle("乐器 / 音色"));
        _instButtons.Clear();

        var grid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", Fs(6));
        grid.AddThemeConstantOverride("v_separation", Fs(4));
        _advBody.AddChild(WrapRecess(grid, 0));

        foreach (var inst in InstrumentLibrary.Items)
        {
            var btn = new Button
            {
                Text = inst.Name,
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(Fs(110), Fs(26)),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                ClipText = true,
                TooltipText = inst.Tag,
            };
            btn.AddThemeFontSizeOverride("font_size", Fs(11));
            string id = inst.Id;
            btn.Pressed += () => SelectInstrument(id);
            grid.AddChild(btn);
            _instButtons[id] = btn;
        }

        SelectInstrument(ModSettings.InstrumentId, silent: true);
    }

    private void BuildPresetRow()
    {
        var row = MakeRow(Fs(6));
        _advBody.AddChild(row);
        row.AddChild(Styles.Label("预设", C.InkDim, Fs(11)));

        _presetRow = MakeRow(Fs(4));
        row.AddChild(_presetRow);

        var save = new Button { Text = "💾", FocusMode = FocusModeEnum.None, TooltipText = "保存到槽位", CustomMinimumSize = new Vector2(Fs(30), Fs(22)) };
        save.AddThemeFontSizeOverride("font_size", Fs(11));
        save.Pressed += () => SavePreset(_lastPresetSlot);
        row.AddChild(save);

        RefreshPresetRow();
    }

    private void BuildMetronomeRow()
    {
        var row = MakeRow(Fs(8));
        _advBody.AddChild(row);

        _metroToggle = new CheckButton { Text = "节拍器", ButtonPressed = _metroOn, FocusMode = FocusModeEnum.None };
        _metroToggle.AddThemeFontSizeOverride("font_size", Fs(11));
        _metroToggle.Toggled += on =>
        {
            _metroOn = on;
            _metroBeat = 0;
            _metroNext = NowSeconds();
            UpdateMetroLabel();
            SyncModeChrome();
        };
        row.AddChild(_metroToggle);

        _metroBpm = MakeSlider(40, 200, 5, _metroBpmValue, Fs(120));
        _metroBpm.ValueChanged += v =>
        {
            _metroBpmValue = (int)v;
            UpdateMetroLabel();
        };
        row.AddChild(_metroBpm);

        _metroLabel = Styles.Label(string.Empty, C.InkDim, Fs(11));
        row.AddChild(_metroLabel);

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

        _accompanyToggle = new CheckButton { Text = "自动伴奏", ButtonPressed = ModSettings.Accompany, FocusMode = FocusModeEnum.None };
        _accompanyToggle.AddThemeFontSizeOverride("font_size", Fs(11));
        _accompanyToggle.Toggled += on => ModSettings.Accompany = on;
        row.AddChild(_accompanyToggle);

        _pedalToggle = new CheckButton { Text = "延音踏板（空格）", ButtonPressed = ModSettings.SustainPedal, FocusMode = FocusModeEnum.None };
        _pedalToggle.AddThemeFontSizeOverride("font_size", Fs(11));
        _pedalToggle.Toggled += on =>
        {
            ModSettings.SustainPedal = on;
            if (!on) DampPedalVoices();
        };
        row.AddChild(_pedalToggle);

        UpdateMetroLabel();
    }

    /// <summary>
    /// 演奏时自动压低游戏背景音（一行）：开关 + 强度滑块 + 读数。
    /// 开关**关闭时仍可拖强度**（只是不生效），先把数值调好再打开；
    /// 读数始终显示百分比，开启时金色、关闭时暗色并标注"未开启"。
    /// </summary>
    private void BuildDuckRow()
    {
        var row = MakeRow(Fs(8));
        _advBody.AddChild(row);

        _duckToggle = new CheckButton
        {
            Text = "演奏时压低游戏声音",
            ButtonPressed = ModSettings.AutoDuckGameAudio,
            FocusMode = FocusModeEnum.None,
            TooltipText = "演奏时把其他游戏声音压低，让琴声听得更清楚",
        };
        _duckToggle.AddThemeFontSizeOverride("font_size", Fs(11));
        _duckToggle.Toggled += on =>
        {
            ModSettings.AutoDuckGameAudio = on;
            UpdateDuckLabel();
        };
        row.AddChild(_duckToggle);

        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

        row.AddChild(Styles.Label("压低强度", C.InkDim, Fs(11)));

        _duckSlider = MakeSlider(0, SpireInstrumentSettings.MaxGameDuckPercent, 5, ModSettings.GameDuckPercent, Fs(140));
        _duckSlider.TooltipText = "演奏时把其他游戏声音压低的百分比（0–90）";
        _duckSlider.ValueChanged += v =>
        {
            ModSettings.GameDuckPercent = (int)v;
            UpdateDuckLabel();
        };
        row.AddChild(_duckSlider);

        _duckLabel = Styles.Label(string.Empty, C.Ink, Fs(11));
        _duckLabel.CustomMinimumSize = new Vector2(Fs(76), 0);
        _duckLabel.TooltipText = "关闭开关后仍可调整强度，开启后生效";
        row.AddChild(_duckLabel);

        UpdateDuckLabel();
    }

    /// <summary>压低强度读数：开启＝金色百分比；关闭＝暗色百分比 + "（未开启）"（数值仍显示、仍可调）。</summary>
    private void UpdateDuckLabel()
    {
        if (_duckLabel == null) return;

        int pct = ModSettings.GameDuckPercent;
        bool on = ModSettings.AutoDuckGameAudio;
        _duckLabel.Text = on
            ? $"{pct}%"
            : Localizer.Pick($"{pct}%（未开启）", $"{pct}% (off)");
        _duckLabel.AddThemeColorOverride("font_color", on ? C.Gold : C.InkFaint);
    }

    private void BuildPerformanceActions(VBoxContainer parent)
    {
        _recordRow = MakeRow(Fs(6)); parent.AddChild(_recordRow);
        _recButton = new Button { Text = Localizer.Tr(_recordingOn ? "■ 停止录音" : "● 录音"), ToggleMode = true, ButtonPressed = _recordingOn, FocusMode = FocusModeEnum.None };
        _recButton.Toggled += ToggleRecording; _recordRow.AddChild(_recButton);
        _playRecButton = MakeSmallButton("▶ 回放录音"); _playRecButton.Pressed += ReplayRecording; _recordRow.AddChild(_playRecButton);
        _shareRecording = MakeSmallButton(Localizer.Pick("复制录音码", "Copy recording"));
        _shareRecording.Pressed += CopyPerformanceCode;
        _recordRow.AddChild(_shareRecording);
        _recLabel = Styles.Label("", C.InkDim, Fs(10)); _recLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill; _recordRow.AddChild(_recLabel);
        _recLabel.ClipText = true;
        var paste = MakeSmallButton(Localizer.Pick("导入演奏码", "Import code")); paste.Pressed += PastePerformanceCode; _recordRow.AddChild(paste);
        paste.TooltipText = Localizer.Pick("导入会替换当前录音，请先复制要保留的录音码", "Import replaces your recording. Copy it first to keep it.");
        foreach (var control in _recordRow.GetChildren())
            if (control is Button button)
                button.CustomMinimumSize = new Vector2(Fs(button == _recButton ? 82 : 100), Fs(26));
        UpdateRecLabel();
    }

    private void BuildAudienceRow()
    {
        var rows = new VBoxContainer(); rows.AddThemeConstantOverride("separation", Fs(5)); _audiencePanel = rows;
        _root.AddChild(rows);
        var line = MakeRow(Fs(6)); rows.AddChild(line);
        line.AddChild(Styles.Label(Localizer.Pick("一起听", "LISTEN TOGETHER"), C.Gold, Fs(11)));
        _audienceVolume = MakeSlider(0,100,5,ModSettings.Data.AudienceVolumePercent,Fs(80));
        _audienceVolume.ValueChanged += value => ModSettings.AudienceVolume = (float)value / 100; line.AddChild(_audienceVolume);
        _muteAudience = new CheckButton { Text = Localizer.Pick("静音队友", "Mute all"), ButtonPressed = ModSettings.MuteAudience, FocusMode = FocusModeEnum.None };
        _muteAudience.AddThemeFontSizeOverride("font_size",Fs(10)); _muteAudience.Toggled += on => ModSettings.MuteAudience = on; line.AddChild(_muteAudience);
        line.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        _reactionButton = MakeSmallButton("👏"); _reactionButton.Pressed += SendClap; line.AddChild(_reactionButton);
        var cheer = MakeSmallButton("🎉"); cheer.Pressed += () => SendReaction(Net.ReactionMessage.Cheer); line.AddChild(cheer);
        var heart = MakeSmallButton("❤"); heart.Pressed += () => SendReaction(Net.ReactionMessage.Heart); line.AddChild(heart);
        _peerRow = MakeRow(Fs(5)); rows.AddChild(_peerRow);
        rows.Visible = _net.IsConnected || _session.Audience.Peers.Count > 0;
        _muteInCombat = new CheckButton { Text = Localizer.Tr("战斗中静音"), ButtonPressed = ModSettings.MuteAudienceInCombat, FocusMode = FocusModeEnum.None };
        _muteInCombat.Toggled += on => ModSettings.MuteAudienceInCombat = on;
        _advBody.AddChild(_muteInCombat);
    }

    private void BuildMiscRow()
    {
        var row = MakeRow(Fs(7));
        _advBody.AddChild(row);
        row.AddChild(Styles.Label(Localizer.Tr("界面缩放"), C.InkDim, Fs(11)));
        _uiScaleSlider = MakeSlider(100, 200, 5, ModSettings.UiScalePercent, Fs(100));
        _uiScaleSlider.ValueChanged += value => ModSettings.UiScalePercent = (int)value;
        row.AddChild(_uiScaleSlider);
        _uiScaleLabel = Styles.Label($"{ModSettings.UiScalePercent}%", C.InkDim, Fs(11)); row.AddChild(_uiScaleLabel);
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        row.AddChild(Styles.Label(Localizer.Tr("同步补偿"), C.InkDim, Fs(11)));
        _syncSlider = MakeSlider(0, 500, 10, ModSettings.SyncCompensationMs, Fs(100));
        _syncSlider.ValueChanged += value => { ModSettings.SyncCompensationMs = (int)value; _syncLabel.Text = $"{value}ms"; };
        row.AddChild(_syncSlider);
        _syncLabel = Styles.Label($"{ModSettings.SyncCompensationMs}ms", C.InkDim, Fs(11)); row.AddChild(_syncLabel);
        var hint = Styles.Label(Localizer.Pick("P 唤出 · Esc 收起 · [ ] 切换八度", "P to open · Esc to collapse · [ ] octave"), C.InkDim, Fs(10));
        _advBody.AddChild(hint);
        var welcome = MakeSmallButton(Localizer.Pick("重新查看上手引导", "Show first-run guide"));
        welcome.Pressed += () => { ModSettings.CompletedQuickStart = false; SyncQuickStartVisibility(); };
        _advBody.AddChild(welcome);
        var credit = Styles.Label("作者：@Bilibili我叫煎包", C.InkFaint, Fs(10));
        credit.HorizontalAlignment = HorizontalAlignment.Right;
        _advBody.AddChild(credit);
    }

    /// <summary>开合高级设置（截图巡游与自检用）。</summary>
    public void SetAdvancedOpen(bool open)
    {
        ModSettings.AdvancedOpen = open;
        _advScroll.Visible = open;
        _advScroll.CustomMinimumSize = new Vector2(0, Fs(ModSettings.Size == PanelSize.Mini ? 84 : 150));
        SyncAdvancedToggle();
        ApplySize(ModSettings.Size, reposition: true);
    }

    private void SyncAdvancedToggle()
    {
        bool open = _advScroll != null && _advScroll.Visible;
        if (_advToggle != null) _advToggle.Text = open ? "收起高级设置" : "高级设置";
    }

    // =====================================================================
    // 琴盘 ⇄ 发声（键盘与鼠标**共用**这一条路径）
    // =====================================================================

    private void OnPadSlotDown(int slot) => NoteOn(_pad.MidiAt(slot), slot);

    private void OnPadSlotUp(int slot)
    {
        if (_slotMidi.Remove(slot, out int midi)) NoteOff(midi);
    }

    private void OnPadHovered(int slot)
    {
        _readoutHint = slot >= 0 ? _pad.SlotAt(slot).Note : string.Empty;
        UpdateReadout();
    }

    private string _readoutHint = "";
    private double _practiceSpeed = 0.75;

    private void NoteOn(int midi, int slot)
    {
        if (slot < 0 || slot >= _pad.SlotCount) return;
        if (!_heldMidi.Add(midi))
        {
            _slotMidi[slot] = midi;
            _midiSlot[midi] = slot;
            _pad.SetDown(slot, true);
            return;
        }

        _session.NoteOn(midi);
        if (_mode == Songs.PlayMode.Free && !_recordingOn) _campfire.NewNote();

        _slotMidi[slot] = midi;
        _midiSlot[midi] = slot;
        _pad.SetDown(slot, true);

        PushRecent(midi);
        UpdateReadout();

        if (!ModSettings.FirstNotePlayed)
        {
            ModSettings.FirstNotePlayed = true;
            ModSettings.SeenWelcome = true;
            if (_quickStartLead != null)
                _quickStartLead.Text = Localizer.Pick("自由弹时，四个音就能写一首小曲", "In free play, four notes make a song");
            if (_mode != Songs.PlayMode.Free || !ModSettings.CompletedQuickStart)
                UpdateStatus(Localizer.Pick("第一声已经响了，继续随手弹吧", "Your first note is in — keep playing"));
        }

        if (_recordingOn) UpdateRecLabel();

        if (_mode == Songs.PlayMode.Learn && _player.IsPlaying)
        {
            var grade = _player.Press(midi);
            if (grade == Songs.HitGrade.Miss) _pad.FlashJudge(slot, good: false);
            else if (grade != Songs.HitGrade.None) _pad.FlashJudge(slot, good: true);
        }
    }

    private void NoteOff(int midi)
    {
        if (!_heldMidi.Remove(midi)) return;

        if (_midiSlot.Remove(midi, out int slot))
        {
            _slotMidi.Remove(slot);
            _pad.SetDown(slot, false);
        }

        _session.NoteOff(midi);
        if (_recordingOn) UpdateRecLabel();
        UpdateReadout();
    }

    /// <summary>释放本机手动琴键和踏板；队友与曲谱声部由各自会话管理。</summary>
    private void ReleaseAllNotes()
    {
        _session.ReleaseManual();
        _heldMidi.Clear();
        _midiSlot.Clear();
        _slotMidi.Clear();
        _pad?.ClearAll();
        _pad?.SetHints(-1, -1);
        UpdateReadout();
    }

    public void SetPedalHeld(bool held)
    {
        _session.SetPedal(held);
    }

    private void DampPedalVoices()
    {
        _session.DampPedal();
    }

    /// <summary>
    /// 面板打开时的键盘入口。**物理键优先**（输入法/键盘布局错位也能按对），
    /// 返回 true 表示这个按键属于琴盘，宿主应把它标记为已处理（不再传给游戏）。
    /// </summary>
    public bool HandleKey(InputEventKey key)
    {
        if (!PanelOpen) return false;

        Key code = key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode;
        if (code == Key.None) return false;

        string token = KeyToken.To(code);
        int slot = LyreLayout.SlotForKey(ModSettings.Layout, token);

        // 重复（长按回声）事件：不重复发声，但如果是琴键就吞掉，
        // 免得长按琴键时把重复事件漏给游戏快捷键。
        if (key.Echo) return slot >= 0;

        if (key.Pressed)
        {
            if (code == Key.Escape)
            {
                SetPanelVisible(false);
                return true;
            }
            if (code == Key.Bracketleft)
            {
                ShiftOctave(-1);
                return true;
            }
            if (code == Key.Bracketright)
            {
                ShiftOctave(1);
                return true;
            }
        }

        if (slot < 0) return false;

        int midi = _pad.MidiAt(slot);
        if (key.Pressed) NoteOn(midi, slot);
        else NoteOff(midi);
        return true;
    }

    private void ShiftOctave(int delta)
    {
        int oct = Math.Clamp(ModSettings.Octave + delta, 2, 6);
        if (oct == ModSettings.Octave) return;
        SetOctave(oct);
    }

    private void SetOctave(int octave)
    {
        octave = Math.Clamp(octave, 2, 6);
        if (octave == ModSettings.Octave && _pad.BaseMidi == LyreLayout.AnchorMidi(octave)) return;

        _session.BeforeConfigurationChange();
        ReleaseAllNotes();
        _session.Echo.Clear();
        ModSettings.Octave = octave;
        BroadcastState();
        RebuildPad();
        UpdateStatusInfo();

        if (_octaveSlider != null && Mathf.Abs(_octaveSlider.Value - octave) > 0.5) _octaveSlider.Value = octave;
        if (_octaveLabel != null) _octaveLabel.Text = "C" + octave;
        _campfire.Refresh();
    }

    // =====================================================================
    // 布局 / 尺寸 / 可见性
    // =====================================================================

    private void RebuildPad()
    {
        int mouseHeld = _pad.MouseHeldSlot;
        _pad.Configure(ModSettings.Layout, LyreLayout.AnchorMidi(ModSettings.Octave));
        foreach (int slot in _slotMidi.Keys) _pad.SetDown(slot, true);
        _pad.MouseHeldSlot = mouseHeld;
        _pad.KeyFont = ModSettings.Size == PanelSize.Mini ? Fs(13) : (ModSettings.Size == PanelSize.Large ? Fs(17) : Fs(15));
        _pad.NoteFont = ModSettings.Size == PanelSize.Mini ? Fs(10) : Fs(12);
        _pad.Gap = ModSettings.Size == PanelSize.Mini ? Fs(4) : Fs(6);
        _pad.CustomMinimumSize = new Vector2(0, PadHeightFor(ModSettings.Size));
        SyncLayoutButtons();
        UpdateStatusInfo();
    }

    private void SelectLayout(LyreKind kind, bool announce = true)
    {
        if (!_syncing && ModSettings.Layout == kind && _pad.Kind == kind)
        {
            SyncLayoutButtons();
            return;
        }

        _session.BeforeConfigurationChange();
        ReleaseAllNotes();
        _session.Echo.Clear();
        ModSettings.Layout = kind;
        RebuildPad();
        RefreshSongList();
        UpdateSongInfo();

        _campfire.Refresh();
        if (announce)
            UpdateStatus(Localizer.Pick($"已切换布局：{Localizer.LayoutName(kind)}", $"Layout: {Localizer.LayoutName(kind)}"));
    }

    private void SyncLayoutButtons()
    {
        _syncing = true;
        try
        {
            for (int i = 0; i < _layoutButtons.Count; i++)
            {
                bool on = (i == 0 ? LyreKind.Sky15 : LyreKind.Genshin21) == ModSettings.Layout;
                _layoutButtons[i].ButtonPressed = on;
                Styles.StyleSegButton(_layoutButtons[i], on);
            }
        }
        finally { _syncing = false; }
    }

    private void SetMode(Songs.PlayMode mode, bool announce = true)
    {
        if (!_syncing && _mode == mode)
        {
            SyncModeButtons();
            return;
        }

        if (_player.IsPlaying)
        {
            _session.StopPlayback();
            if (_playButton != null) _playButton.Text = Localizer.Tr("▶ 播放");
        }

        ReleaseAllNotes();
        _session.SetMode(mode);
        SyncModeButtons();
        SyncModeChrome();

        if (announce)
        {
            UpdateStatus(mode switch
            {
                Songs.PlayMode.Auto => "自动演奏：选好曲目按播放",
                Songs.PlayMode.Learn => "跟弹引导：目标键亮起，辅助补音兜底",
                _ => "自由弹：随便按",
            });
        }
    }

    private void SyncModeButtons()
    {
        _syncing = true;
        try
        {
            for (int i = 0; i < _modeButtons.Count; i++)
            {
                bool on = i == (int)_mode;
                _modeButtons[i].ButtonPressed = on;
                Styles.StyleSegButton(_modeButtons[i], on);
            }
        }
        finally { _syncing = false; }
    }

    private void SyncModeChrome()
    {
        bool campfire = _mode == Songs.PlayMode.Free && !_recordingOn;
        _campfire.Visible = campfire;
        if (campfire) _campfire.Refresh();
        _hintRow.Visible = !campfire || _metroOn;
        if (_songControls != null) _songControls.Visible = _mode != Songs.PlayMode.Free;
        if (_practiceControls != null) _practiceControls.Visible = _mode == Songs.PlayMode.Learn;
        if (_progress != null) _progress.Visible = _mode != Songs.PlayMode.Free;
        if (_recordRow != null) _recordRow.Visible = _mode == Songs.PlayMode.Free || _recording.Count > 0;
        if (_infoRow != null) _infoRow.Visible = _mode == Songs.PlayMode.Learn;
        if (_scoreLabel != null) _scoreLabel.Visible = _mode == Songs.PlayMode.Learn && (_player.IsPlaying || _player.LastJudge != null);
        if (_songInfo != null) _songInfo.Visible = _player.IsPlaying && !campfire;
        if (_hintLabel != null && _mode != Songs.PlayMode.Learn)
            _hintLabel.Text = _mode == Songs.PlayMode.Free ? Localizer.Pick("键盘或鼠标演奏 · Esc 收起", "Keyboard or mouse · Esc to collapse")
                : Localizer.Pick("选一首曲子，听一段示范", "Pick a song and listen");
        if (_pad != null && _mode != Songs.PlayMode.Learn && !_session.EchoPlaying) _pad.SetHints(-1,-1);
    }

    private void Toggle() => SetPanelVisible(!PanelOpen);

    public void SetPanelVisible(bool visible)
    {
        ModSettings.PanelVisible = visible;
        _window.Visible = visible;
        if (_dock != null)
        {
            _dock.Visible = !visible;
            LayoutDock();
        }

        if (!visible)
        {
            ToggleRecording(false);
            // 收起释放手动琴键；正在播放的曲谱和队友声音继续，听众条仍提供停止/静音。
            ReleaseAllNotes();
            UpdateStatus(string.Empty);
        }
    }

    private void ApplySize(PanelSize size, bool reposition)
    {
        ModSettings.Size = size;
        if (!_rebuilding && _appliedScale != ModSettings.UiScalePercent) { RebuildUi(); return; }
        _appliedSize = size;
        _appliedScale = ModSettings.UiScalePercent;

        bool mini = size == PanelSize.Mini;
        if (_sizePicker != null) _sizePicker.Select((int)size);
        if (_quickStartPanel != null) _quickStartPanel.Visible = !mini && !ModSettings.CompletedQuickStart;
        _pad.ShowNoteName = !mini;
        _pad.KeyFont = mini ? Fs(13) : (size == PanelSize.Large ? Fs(17) : Fs(15));
        _pad.NoteFont = mini ? Fs(10) : Fs(12);
        _pad.Gap = mini ? Fs(4) : Fs(6);
        _pad.CustomMinimumSize = new Vector2(0, PadHeightFor(size));
        _pad.SizeFlagsVertical = _advScroll.Visible ? SizeFlags.Fill : SizeFlags.ExpandFill;

        if (_statusLabel != null) _statusLabel.Visible = !mini && _statusLabel.Text.Length > 0;
        if (_advScroll != null) _advScroll.CustomMinimumSize = new Vector2(0, Fs(mini ? 84 : 150));

        var vp = GetViewportRect().Size;
        float extra = _advScroll != null && _advScroll.Visible ? AdvExtra(size) : 0f;
        var (tw, th) = PanelLayout.TargetSize(size, _ui, vp.X, vp.Y, MiniHeight(size) + extra);
        if (size != PanelSize.Mini && extra > 0f) th += extra * _ui;
        float h = PanelLayout.ClampHeight(th, vp.Y);

        _window.CustomMinimumSize = new Vector2(tw, h);
        _window.Size = new Vector2(tw, h);
        if (reposition)
            _window.Position = new Vector2(Mathf.Max(12f, (vp.X - tw) * 0.5f), Mathf.Max(12f, (vp.Y - h) * 0.42f));

        RebuildPad();
        SyncModeChrome();
    }

    private int RowHeightFor(PanelSize size) => size switch
    {
        PanelSize.Mini => Fs(34),
        PanelSize.Large => Fs(68),
        _ => Fs(52),
    };

    private int PadHeightFor(PanelSize size) => RowHeightFor(size) * 3 + (size == PanelSize.Mini ? Fs(4) : Fs(6)) * 2;

    private int MiniHeight(PanelSize size) => PadHeightFor(size) + Fs(310);

    private float AdvExtra(PanelSize size) => size == PanelSize.Mini ? Fs(110) : Fs(190);

    /// <summary>重建整棵 UI（尺寸/缩放变化时用）。演奏状态与设置全部保留。</summary>
    private void RebuildUi()
    {
        _rebuilding = true;
        try
        {
            int mouseHeld = _pad?.MouseHeldSlot ?? -1;
            ReleaseAll();

            _instButtons.Clear();
            _modeButtons.Clear();
            _layoutButtons.Clear();
            _songEntries.Clear();
            _peerButtons.Clear();

            ComputeUiScale();
            BuildWindow();
            BuildDock();

            _appliedSize = ModSettings.Size;
            _appliedScale = ModSettings.UiScalePercent;
            ApplySize(ModSettings.Size, reposition: true);
            var rebuiltPad = _pad!;
            foreach (int slot in _slotMidi.Keys) rebuiltPad.SetDown(slot, true);
            rebuiltPad.MouseHeldSlot = mouseHeld;
            SetPanelVisible(ModSettings.PanelVisible);
            SyncModeButtons();
            SyncModeChrome();

            UpdateReadout();
            UpdateStatusInfo();
            UpdateNetInfo();
            RefreshPeerRow();
            Localizer.LocalizeTree(this);
        }
        finally { _rebuilding = false; }
    }

    private void ReleaseAll()
    {
        foreach (var child in GetChildren())
        {
            if (child == _dock) continue;
            RemoveChild(child);
            child.QueueFree();
        }

        _window = null!;
        _root = null!;
        _header = null!;
        _stage = null!;
        _padWrap = null!;
        _pad = null!;
        _advanced = null!;
        _advScroll = null!;
        _advBody = null!;
        _advToggle = null!;
        _infoRow = null!;
        _hintRow = null!;
        _songPicker = null!;
        _playButton = null!;
        _progress = null!;
        _volumeSlider = null!;
        _volumeLabel = null!;
        _octaveSlider = null!;
        _octaveLabel = null!;
        _readout = null!;
        _heldLabel = null!;
        _ribbon = null!;
        _scoreLabel = null!;
        _hintLabel = null!;
        _voiceLabel = null!;
        _netInfo = null!;
        _songInfo = null!;
        _statusInfo = null!;
        _statusLabel = null!;
        _presetRow = null!;
        _peerRow = null!;
        _audienceVolume = null!;
        _muteAudience = null!;
        _muteInCombat = null!;
        _pedalToggle = null!;
        _metroToggle = null!;
        _metroBpm = null!;
        _metroLabel = null!;
        _accompanyToggle = null!;
        _assistToggle = null!;
        _uiScaleSlider = null!;
        _uiScaleLabel = null!;
        _syncSlider = null!;
        _syncLabel = null!;
        _recButton = null!;
        _playRecButton = null!;
        _recLabel = null!;
        _duckToggle = null!;
        _duckSlider = null!;
        _duckLabel = null!;
    }

    // =====================================================================
    // 曲目
    // =====================================================================

    private void RefreshSongList()
    {
        if (_songPicker == null) return;

        _songPicker.Clear();
        _songEntries.Clear();

        foreach (var def in Songs.SongLibrary.Items)
        {
            _songPicker.AddItem(Localizer.Tr(def.Name));
            _songEntries.Add((def.Id, def.Name, null));
        }

        foreach (var (path, name) in Songs.SongFolder.ListMidiFiles())
        {
            _songPicker.AddItem("🎵 " + name);
            _songEntries.Add(("file:" + path, name, path));
        }

        if (_songEntries.Count == 0) return;

        int index = _songEntries.FindIndex(e => e.Id == ModSettings.LastSongId);
        if (index < 0) index = 0;
        _songPicker.Select(index);
        OnSongPicked();
    }

    private void OnSongPicked()
    {
        if (_rebuilding) { UpdateSongInfo(); return; }
        _session.StopPlayback();
        if (_playButton != null) _playButton.Text = Localizer.Tr("▶ 播放");

        int index = _songPicker != null ? _songPicker.Selected : -1;
        if (index < 0 || index >= _songEntries.Count)
        {
            _loadedSong = null;
            UpdateSongInfo();
            return;
        }

        var entry = _songEntries[index];
        ModSettings.LastSongId = entry.Id;

        Songs.Song? song = null;
        if (entry.FilePath != null)
        {
            var parsed = Songs.SongFolder.LoadFile(entry.FilePath);
            if (parsed.Success && parsed.Song != null)
            {
                song = parsed.Song;
                _songBpm = 120;   // 外部 .mid 没有可靠速度字段，节拍反馈退回 120
                if (ModSettings.Accompany) Songs.SongBuilder.AddAccompaniment(song, 0.5);
            }
            else
            {
                GD.PushWarning($"{SpireInstrumentMod.LogTag} song load failed: {parsed.Error}");
            }
        }
        else
        {
            var def = Songs.SongLibrary.Get(entry.Id);
            if (def != null)
            {
                song = Songs.SongBuilder.FromDefinition(def, ModSettings.Accompany);
                _songBpm = def.Bpm > 0 ? def.Bpm : 120;   // 节拍反馈按曲速走
            }
        }

        if (song == null)
        {
            _loadedSong = null;
            UpdateSongInfo();
            return;
        }

        Songs.SongBuilder.FoldToLyre(song, ModSettings.Layout, ModSettings.Octave);   // ★ 统一走琴盘折叠
        _loadedSong = song;
        UpdateSongInfo();
    }

    private void SelectSongId(string songId)
    {
        if (_songPicker == null || _songEntries.Count == 0) return;
        int index = _songEntries.FindIndex(e => e.Id == songId);
        if (index < 0) index = 0;
        _songPicker.Select(index);
        OnSongPicked();
    }

    private void UpdateSongInfo()
    {
        if (_songInfo == null) return;

        var song = _player.Current ?? _loadedSong;
        if (song == null)
        {
            _songInfo.Text = Localizer.Tr("未选择曲目");
            return;
        }

        int min = int.MaxValue, max = int.MinValue;
        foreach (var n in song.Notes)
        {
            if (n.Bass) continue;
            if (n.Midi < min) min = n.Midi;
            if (n.Midi > max) max = n.Midi;
        }

        string range = min <= max ? $"{MusicScale.NoteName(min)}~{MusicScale.NoteName(max)}" : "—";
        string title = song.Name == "Recording" ? Localizer.Pick("我的录音", "Recording") : Localizer.Tr(song.Name);
        _songInfo.Text = title + " · " + PanelText.SongInfo(song.MelodyCount, song.Duration, range,
            song.Snapped, song.Folded, song.Imported, Strings.UseEnglish);
    }

    private void TogglePlay()
    {
        if (_player.IsPlaying)
        {
            _session.StopPlayback();
            _playButton.Text = Localizer.Tr("▶ 播放");
            _pad.SetHints(-1, -1);
            if (_scoreLabel != null) _scoreLabel.Visible = false;
            return;
        }

        if (_loadedSong == null) OnSongPicked();
        if (_loadedSong == null) return;

        // 自由弹模式下按播放没有意义：自动切到自动演奏，并把原因说清楚
        if (_mode == Songs.PlayMode.Free)
        {
            SetMode(Songs.PlayMode.Auto, announce: false);
            UpdateStatus("自动演奏：选好曲目按播放");
        }

        Songs.SongBuilder.FoldToLyre(_loadedSong, ModSettings.Layout, ModSettings.Octave);
        _session.StartSong(_loadedSong, _mode, ModSettings.InstrumentId, _mode == Songs.PlayMode.Learn ? 2.0 : 0.45,
            _mode == Songs.PlayMode.Learn ? _practiceSpeed : 1.0);
        _playButton.Text = Localizer.Tr("■ 停止");
        SyncModeChrome();


    }

    private void OpenSongFolder()
    {
        Songs.SongFolder.EnsureExists();
        OS.ShellOpen(Songs.SongFolder.AbsolutePath);
    }

    private void UpdateLearnHints()
    {
        if (_pad == null) return;
        if (_mode != Songs.PlayMode.Learn || _loadedSong == null || !_player.IsPlaying)
        {
            _pad.SetHints(-1, -1);
            return;
        }

        const double window = 0.30;      // 与 LearnJudge.HitWindow 一致
        double now = _player.Position;

        double bestTime = double.MaxValue;
        int nowSlot = -1;
        foreach (var n in (_player.Current ?? _loadedSong).Notes)
        {
            if (n.State != Songs.NoteState.Pending || n.Bass) continue;
            if (n.Time < now - window) continue;
            if (n.Time >= bestTime) continue;
            bestTime = n.Time;
            nowSlot = SlotOf(n);
        }

        double nextTime = double.MaxValue;
        int nextSlot = -1;
        if (nowSlot >= 0)
        {
            foreach (var n in (_player.Current ?? _loadedSong).Notes)
            {
                if (n.State != Songs.NoteState.Pending || n.Bass) continue;
                if (n.Time <= bestTime + 1e-4) continue;
                if (n.Time >= nextTime) continue;
                nextTime = n.Time;
                nextSlot = SlotOf(n);
            }
        }

        _pad.SetTimedHints(nowSlot, nextSlot, bestTime - now);
        if (_hintLabel != null)
        {
            _hintLabel.Text = now < 0 ? Localizer.Pick($"准备 · {Math.Ceiling(-now):0}", $"Ready · {Math.Ceiling(-now):0}") : nowSlot < 0
                ? Localizer.Tr("跟弹：照着亮起的键按下")
                : Localizer.Pick(
                    $"跟弹：现在按 {SlotName(nowSlot)} · 下一个 {(nextSlot >= 0 ? SlotName(nextSlot) : "—")}",
                    $"Learn: press {SlotName(nowSlot)} now · next {(nextSlot >= 0 ? SlotName(nextSlot) : "—")}");
        }
    }

    private int SlotOf(Songs.SongNote note)
        => note.Slot >= 0 ? note.Slot : LyreLayout.MidiToSlot(ModSettings.Layout, note.KeyMidi, _pad.BaseMidi);

    private string SlotName(int slot)
    {
        if (slot < 0 || slot >= _pad.SlotCount) return "—";
        return _pad.SlotAt(slot).Key;
    }

    private void UpdateScoreLabel()
    {
        var judge = _player.Judge ?? _player.LastJudge;
        if (_scoreLabel == null || judge == null) return;
        _scoreLabel.Visible = true;
        _scoreLabel.Text = PanelText.PracticeResult(judge.Hits, judge.AutoPlayed, judge.Misses, judge.Accuracy, Strings.UseEnglish);
    }

    // =====================================================================
    // 音色 / 预设
    // =====================================================================

    private void SelectInstrument(string id, bool silent = false)
    {
        id = InstrumentLibrary.Get(id).Id;
        if (ModSettings.InstrumentId != id)
        {
            _session.BeforeConfigurationChange();
            ReleaseAllNotes();
        }
        ModSettings.InstrumentId = id;
        if (_instrumentPicker != null) _instrumentPicker.Select(InstrumentLibrary.IndexOf(id));

        foreach (var (key, btn) in _instButtons)
        {
            bool on = key == id;
            btn.AddThemeColorOverride("font_color", on ? C.GoldHi : C.Ink);
            btn.AddThemeColorOverride("font_hover_color", on ? C.GoldHi : C.Ink);
            btn.AddThemeStyleboxOverride("normal", on
                ? MakePanelStyle(new Color(0.18f, 0.16f, 0.09f), C.Gold, 1, DesignTokens.RadiusCard, Fs(4))
                : MakePanelStyle(new Color(0.11f, 0.13f, 0.16f), new Color(0.23f, 0.25f, 0.29f), 1, DesignTokens.RadiusCard, Fs(4)));
        }

        BroadcastState();
        UpdateStatusInfo();

        if (silent) return;

        // 试听：布局的第 1/3/5 个音（两种布局里都正好是 do-mi-sol）
        var def = InstrumentLibrary.Get(id);
        foreach (int slot in new[] { 0, 2, 4 })
        {
            if (slot >= _pad.SlotCount) break;
            _audio.PlayPreview(_pad.MidiAt(slot), 0.7f, def, 0.9);
        }
    }

    private void RefreshPresetRow()
    {
        if (_presetRow == null) return;

        ModSettings.Data.EnsurePresets();
        foreach (var child in _presetRow.GetChildren())
        {
            _presetRow.RemoveChild(child);
            child.QueueFree();
        }

        var presets = ModSettings.Data.Presets;
        for (int i = 0; i < presets.Count && i < SpireInstrumentSettings.MaxPresets; i++)
        {
            var preset = presets[i];
            bool active = preset.InstrumentId == ModSettings.InstrumentId
                          && preset.Octave == ModSettings.Octave
                           && preset.Layout == ModSettings.Data.Layout;
            var btn = new Button
            {
                Text = (active ? "▸" : "") + (i + 1) + " " + preset.Name,
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(Fs(96), Fs(22)),
                ClipText = true,
            };
            btn.AddThemeFontSizeOverride("font_size", Fs(11));
            int slot = i;
            btn.Pressed += () => ApplyPreset(slot);
            btn.TooltipText = "保存到槽位";
            _presetRow.AddChild(btn);
        }
    }

    private void ApplyPreset(int slot)
    {
        var presets = ModSettings.Data.Presets;
        if (slot < 0 || slot >= presets.Count) return;

        _lastPresetSlot = slot;
        var p = presets[slot];
        _session.BeforeConfigurationChange();
        ReleaseAllNotes();

        if (ModSettings.Octave != p.Octave || ModSettings.Data.Layout != p.Layout)
            _session.Echo.Clear();
        ModSettings.InstrumentId = p.InstrumentId;
        ModSettings.Octave = p.Octave;
        ModSettings.Layout = p.Layout == "Genshin21" ? LyreKind.Genshin21 : LyreKind.Sky15;
        ModSettings.Volume = p.VolumePercent / 100f;
        _audio.SetVolume(ModSettings.Volume);

        BroadcastState();
        RebuildPad();
        RefreshPresetRow();

        if (_volumeSlider != null) _volumeSlider.Value = ModSettings.Data.VolumePercent;
        if (_volumeLabel != null) _volumeLabel.Text = $"{ModSettings.Data.VolumePercent}%";
        if (_octaveSlider != null) _octaveSlider.Value = ModSettings.Octave;
        if (_octaveLabel != null) _octaveLabel.Text = "C" + ModSettings.Octave;
        SelectInstrument(p.InstrumentId, silent: true);
        _campfire.Refresh();
        RefreshInstrumentButtons();

        UpdateStatus(Localizer.Pick($"已载入预设 {slot + 1}：{p.Name}", $"Preset {slot + 1}: {p.Name}"));
    }

    private void SavePreset(int slot)
    {
        var presets = ModSettings.Data.Presets;
        if (slot < 0 || slot >= presets.Count) slot = 0;

        _lastPresetSlot = slot;
        var def = InstrumentLibrary.Get(ModSettings.InstrumentId);
        var p = presets[slot];
        p.InstrumentId = ModSettings.InstrumentId;
        p.Octave = ModSettings.Octave;
        p.ScaleSnap = ModSettings.ScaleSnap;
        p.Layout = ModSettings.Data.Layout;
        p.VolumePercent = ModSettings.Data.VolumePercent;
        p.Name = $"{def.Name}·C{ModSettings.Octave}";

        ModSettings.SaveNow();
        RefreshPresetRow();
        UpdateStatus(Localizer.Pick($"已保存到槽位 {slot + 1}", $"Saved to slot {slot + 1}"));
    }

    private void RefreshInstrumentButtons()
    {
        foreach (var (key, btn) in _instButtons)
        {
            bool on = key == ModSettings.InstrumentId;
            btn.AddThemeColorOverride("font_color", on ? C.GoldHi : C.Ink);
        }
    }

    private void BroadcastState()
    {
        _session.BroadcastState();
    }

    // =====================================================================
    // 录音 / 节拍器
    // =====================================================================

    private void ToggleRecording(bool on)
    {
        if (on) { SetMode(Songs.PlayMode.Free); ReleaseAllNotes(); _session.BeginRecording(); }
        else _session.StopRecording();
        if (_recButton != null)
        {
            _recButton.SetPressedNoSignal(_recordingOn);
            _recButton.Text = Localizer.Tr(_recordingOn ? "■ 停止录音" : "● 录音");
        }
        UpdateRecLabel();
    }

    private void ReplayRecording()
    {
        if (_recording.Count == 0) return;
        ReleaseAllNotes();
        _session.Replay();
        if (_playButton != null) _playButton.Text = Localizer.Tr("■ 停止");
        SyncModeButtons(); SyncModeChrome(); UpdateSongInfo(); UpdateRecLabel();
    }

    private void ToggleEcho()
    {
        if (_session.EchoPlaying) { _session.StopPlayback(); return; }
        if (!_session.Echo.Ready || _recordingOn || _mode != Songs.PlayMode.Free) return;
        ReleaseAllNotes();
        ModSettings.CompletedQuickStart = true;
        SyncQuickStartVisibility();
        UpdateStatus("");
        _session.PlayEcho();
    }

    private void CopyEcho()
    {
        if (!TryEncodeEcho(out var code, out var error))
        {
            UpdateStatus(error);
            return;
        }
        DisplayServer.ClipboardSet(code);
        UpdateStatus(Localizer.Pick("回响已复制 · 发给朋友，导入后点「回放录音」", "Echo copied · friends can import the code and click Replay"));
    }

    private bool TryEncodeEcho(out string code, out string error)
        => PerformanceCode.TryEncode(_session.Echo.Arrangement?.Notes, ModSettings.InstrumentId,
            ModSettings.Data.Layout, ModSettings.Octave, out code, out error);

    private void CopyPerformanceCode()
    {
        ToggleRecording(false);
        if (_recording.Count == 0)
        {
            UpdateStatus(Localizer.Pick("先录一段演奏，再复制演奏码", "Record a phrase before sharing"));
            return;
        }
        var rec = _session.Recorder;
        if (!PerformanceCode.TryEncode(rec.Notes, rec.InstrumentId, rec.Layout, rec.Octave,
                out string code, out string error))
        {
            UpdateStatus(error); return;
        }
        DisplayServer.ClipboardSet(code);
        UpdateStatus(Localizer.Pick("演奏码已复制，可以分享给队友", "Performance code copied — share it"));
    }

    private void PastePerformanceCode()
    {
        if (!PerformanceCode.TryDecode(DisplayServer.ClipboardGet(), out var notes,
                out string instrument, out string layout, out int octave, out string error))
        {
            UpdateStatus(Localizer.Pick(error, "Invalid SpireInstrument performance code")); return;
        }
        ToggleRecording(false);
        SelectLayout(layout == "Genshin21" ? LyreKind.Genshin21 : LyreKind.Sky15, announce: false);
        SetOctave(octave);
        SelectInstrument(instrument, silent: true);
        _session.Recorder.Load(notes, InstrumentLibrary.Get(instrument).Id, layout, octave);
        UpdateRecLabel();
        UpdateStatus(Localizer.Pick($"已导入 {notes.Count} 个音符，可以回放", $"Imported {notes.Count} notes — ready to replay"));
    }

    private void UpdateRecLabel()
    {
        if (_recLabel == null) return;
        _shareRecording.Visible = _playRecButton.Visible = _recording.Count > 0 && !_recordingOn;
        if (_session.Recorder.HasError) { _recLabel.Text = _session.Recorder.LastError; return; }
        _recLabel.Text = _recordingOn
            ? Localizer.Pick($"已录 {_recording.Count} 音", $"recording · {_recording.Count} notes")
            : (_recording.Count > 0
                ? Localizer.Pick($"已录 {_recording.Count} 音", $"{_recording.Count} notes recorded")
                : string.Empty);
    }

    private void TickMetronome()
    {
        if (!_metroOn) return;

        double interval = 60.0 / Math.Clamp(_metroBpmValue, 40, 200);
        double now = NowSeconds();
        if (now < _metroNext) return;

        _metroNext = now + interval;
        _metroBeat = (_metroBeat + 1) % 4;

        var def = InstrumentLibrary.Get("drum");
        _audio.PlayPreview(_metroBeat == 0 ? 63 : 48, 0.55f, def, 0.25);
        UpdateMetroLabel();
        UpdateBeatLabel();
    }

    /// <summary>
    /// 琴盘旁的节拍反馈：跟弹时按曲速亮 4 拍循环的点，节拍器开着则以节拍器为准。
    /// （跟弹引导要求"当前/下一提示 + 节拍反馈"都在首屏可见。）
    /// </summary>
    private void UpdateBeatLabel()
    {
        if (_beatLabel == null) return;

        if (!_metroOn && !(_mode == Songs.PlayMode.Learn && _player.IsPlaying))
        {
            if (_beatLabel.Text.Length > 0) _beatLabel.Text = string.Empty;
            return;
        }

        int beat;
        if (_metroOn)
        {
            beat = _metroBeat;
        }
        else
        {
            double interval = 60.0 / (Math.Clamp(_songBpm, 40.0, 240.0) * _practiceSpeed);
            beat = (int)(_player.Position / interval) % 4;
        }

        string dots = string.Empty;
        for (int i = 0; i < 4; i++) dots += i == beat ? "●" : "○";
        if (_beatLabel.Text != dots) _beatLabel.Text = dots;   // 每帧都调，值没变就不写（省重排）
    }

    private void UpdateMetroLabel()
    {
        if (_metroLabel == null) return;
        string dots = string.Empty;
        for (int i = 0; i < 4; i++) dots += i == _metroBeat ? "●" : "○";
        _metroLabel.Text = $"{_metroBpmValue} BPM  {dots}";
    }

    private static double NowSeconds() => Time.GetTicksMsec() / 1000.0;

    // =====================================================================
    // 读数 / 状态 / 联机
    // =====================================================================

    private void PushRecent(int midi)
    {
        _recent.Insert(0, MusicScale.NoteName(midi));
        while (_recent.Count > 16) _recent.RemoveAt(_recent.Count - 1);
        if (_ribbon != null) _ribbon.Text = string.Join("  ", _recent);
    }

    private void UpdateReadout()
    {
        if (_readout == null || _heldLabel == null) return;

        if (_heldMidi.Count == 0)
        {
            _readout.Text = string.IsNullOrEmpty(_readoutHint) ? "—" : _readoutHint;
            _heldLabel.Text = Localizer.Tr("按下琴键开始演奏");
            return;
        }

        var sorted = new List<int>(_heldMidi);
        sorted.Sort();
        _readout.Text = MusicScale.NoteName(sorted[^1]);

        var names = new List<string>(sorted.Count);
        foreach (int midi in sorted) names.Add(MusicScale.NoteName(midi));
        _heldLabel.Text = string.Join(" · ", names);
    }

    private void UpdateStatus(string text)
    {
        if (_statusLabel == null) return;
        _statusLabel.Text = Localizer.Tr(text);
        _statusUntil = NowSeconds() + 6;
        _statusLabel.Visible = !string.IsNullOrEmpty(text);
    }

    private void UpdateStatusInfo()
    {
        if (_statusInfo == null || _pad == null) return;

        var kind = ModSettings.Layout;
        // 两种琴盘都是 7 个自然音 / 八度的全音阶（自然音阶）布局：
        // 旧版"五声 / 半音"是 13 键键盘时代的说法，这里按事实写。
        string scaleWord = Localizer.Pick("自然音", "Diatonic");
        int slots = LyreLayout.SlotCount(kind);
        string line1 = Localizer.Pick("音阶", "Scale") + " " + scaleWord
                       + " · " + Localizer.Pick("布局", "Layout") + " " + Localizer.LayoutName(kind)
                       + " · " + slots + " " + Localizer.Pick("键", "keys");

        var def = InstrumentLibrary.Get(ModSettings.InstrumentId);
        string line2 = Localizer.Pick("音色", "Timbre") + " " + Localizer.Tr(def.Name)
                       + " · " + Localizer.Pick("八度", "Octave") + " C" + ModSettings.Octave;

        _statusInfo.Text = line1 + "\n" + line2;
    }

    private void UpdateNetInfo()
    {
        if (_netInfo == null) return;
        int muted = 0;
        foreach (var p in _session.Audience.Peers.Values) if (p.Muted) muted++;
        string vol = ModSettings.MuteAudience ? Localizer.Pick("已静音", "muted") : $"{ModSettings.Data.AudienceVolumePercent}%";
        _netInfo.Text = PanelText.NetInfo(_net.IsConnected, vol, _session.Audience.Peers.Count,
            _net.ReceivedNotes, _net.SentNotes, muted, Strings.UseEnglish);
    }

    private void RefreshPeerRow()
    {
        if (_peerRow == null) return;
        foreach (var child in _peerRow.GetChildren())
        {
            _peerRow.RemoveChild(child); child.QueueFree();
        }
        _peerButtons.Clear();
        int shown = 0;
        foreach (var peer in _session.Audience.Peers.Values)
        {
            if (shown++ >= 6) break;
            string label = peer.Name + (string.IsNullOrEmpty(peer.SongName) ? "" : " · " + Localizer.Tr(peer.SongName));
            var btn = new Button { Text = label, ToggleMode = true, ButtonPressed = peer.Muted,
                FocusMode = FocusModeEnum.None, ClipText = true,
                CustomMinimumSize = new Vector2(Fs(100), Fs(25)),
                TooltipText = Localizer.Pick("点击静音这位队友", "Click to mute this performer") };
            btn.AddThemeFontSizeOverride("font_size", Fs(11));
            ulong id = peer.Id;
            btn.Toggled += on => _session.Audience.SetMuted(id, on);
            _peerRow.AddChild(btn); _peerButtons[id] = btn;
        }
        if (shown == 0)
            _peerRow.AddChild(Styles.Label(Localizer.Pick("暂无队友演奏", "No teammates playing"), C.InkFaint, Fs(11)));
    }

    // =====================================================================
    // 联机回调
    // =====================================================================

    private void OnAudienceNote(int midi)
    {
        if (_pad != null) _pad.FlashRemote(LyreLayout.MidiToSlot(ModSettings.Layout, midi, _pad.BaseMidi));
    }

    private void OnSessionChanged()
    {
        SyncModeButtons(); SyncModeChrome(); UpdateSongInfo();
        if (_playButton != null) _playButton.Text = Localizer.Tr(_player.IsPlaying ? "■ 停止" : "▶ 播放");
        if (_recButton != null)
        {
            _recButton.SetPressedNoSignal(_recordingOn);
            _recButton.Text = Localizer.Tr(_recordingOn ? "■ 停止录音" : "● 录音");
        }
        UpdateRecLabel();
    }

    private void SendReaction(byte kind)
    {
        _net.SendReaction(kind);
        UpdateStatus(Localizer.Pick("已送出反馈", "Reaction sent"));
    }

    private void SendClap()
    {
        SendReaction(Net.ReactionMessage.Clap);
        UpdateStatus(Localizer.Pick("👏 已送出鼓掌", "👏 Applause sent"));
    }

    private void OnRemoteReaction(string who, byte kind)
    {
        string reaction = kind switch { Net.ReactionMessage.Cheer => "🎉", Net.ReactionMessage.Heart => "❤", _ => "👏" };
        UpdateStatus(Localizer.Pick($"{who} 送来 {reaction}", $"{who} sent {reaction}"));
    }

    // =====================================================================
    // 拖窗 / 控件工厂
    // =====================================================================

    private void OnHeaderGuiInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            _dragging = mb.Pressed;
            _dragOffset = mb.Position;
            if (mb.Pressed) AcceptEvent();
            return;
        }

        if (@event is InputEventMouseMotion mm && _dragging)
        {
            _window.Position += mm.Relative;
            ClampWindowIntoView();
        }
    }

    private void ClampWindowIntoView()
    {
        var vp = GetViewportRect().Size;
        var pos = _window.Position;
        pos.X = Math.Clamp(pos.X, -_window.Size.X + 120f, vp.X - 120f);
        pos.Y = Math.Clamp(pos.Y, 0f, Mathf.Max(0f, vp.Y - 40f));
        _window.Position = pos;
    }

    private void BuildDock()
    {
        // RebuildUi 会再次调用本方法：先把旧的音符按钮摘掉，否则会叠出第二个
        if (_dock != null && GodotObject.IsInstanceValid(_dock))
        {
            RemoveChild(_dock);
            _dock.QueueFree();
        }

        _dock = new Button
        {
            Name = "Dock",
            Text = "♪",
            FocusMode = FocusModeEnum.None,
            CustomMinimumSize = new Vector2(Fs(44), Fs(44)),
        };
        Styles.StylePlayButton(_dock);
        _dock.AnchorLeft = 1f;
        _dock.AnchorTop = 1f;
        _dock.AnchorRight = 1f;
        _dock.AnchorBottom = 1f;
        _dock.TooltipText = Localizer.Pick(
            $"按 {KeyToken.Label(ModSettings.SummonKey)} 唤出演奏面板",
            $"Press {KeyToken.Label(ModSettings.SummonKey)} to open the instrument panel");
        _dock.Pressed += Toggle;
        AddChild(_dock);
        BuildListenerStrip();
        LayoutDock();
    }

    private void BuildListenerStrip()
    {
        _listenerStrip = new PanelContainer { Name = "ListenerStrip", Visible = false };
        _listenerStrip.AddThemeStyleboxOverride("panel", MakePanelStyle(C.Panel, C.Line2, 1, DesignTokens.RadiusPanel, Fs(8)));
        AddChild(_listenerStrip);
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", Fs(5)); _listenerStrip.AddChild(body);
        _listenerTitle = Styles.Label("", C.GoldHi, Fs(11));
        _listenerTitle.ClipText = true; _listenerTitle.CustomMinimumSize = new Vector2(Fs(250), 0); body.AddChild(_listenerTitle);
        var row = MakeRow(Fs(5)); body.AddChild(row);
        foreach (var reaction in new[] { ("👏", Net.ReactionMessage.Clap), ("🎉", Net.ReactionMessage.Cheer), ("❤", Net.ReactionMessage.Heart) })
        {
            byte kind = reaction.Item2;
            var button = MakeSmallButton(reaction.Item1); button.Pressed += () => SendReaction(kind); row.AddChild(button);
        }
        _listenerStop = MakeSmallButton(Localizer.Pick("停止本机", "Stop mine"));
        _listenerStop.Pressed += _session.StopPlayback; row.AddChild(_listenerStop);
        _listenerMute = MakeSmallButton(Localizer.Pick("静音", "Mute"));
        _listenerMute.Pressed += () => { ModSettings.MuteAudience = !ModSettings.MuteAudience; UpdateStatus(Localizer.Pick("队友音量已切换", "Listener mute toggled")); };
        row.AddChild(_listenerMute);
    }

    private void RefreshListenerStrip()
    {
        if (_listenerStrip == null) return;
        _listenerStop.Visible = _player.IsPlaying;
        _listenerMute.Text = ModSettings.MuteAudience ? Localizer.Pick("取消静音", "Unmute") : Localizer.Pick("静音", "Mute");
        string text = "";
        foreach (var peer in _session.Audience.Peers.Values)
        {
            if (!peer.Playing) continue;
            text = "♪ " + peer.Name + (string.IsNullOrEmpty(peer.SongName) ? "" : " · " + Localizer.Tr(peer.SongName));
            break;
        }
        if (text.Length == 0 && _player.IsPlaying) text = "♪ " + Localizer.Tr(_player.Current?.Name ?? "演奏");
        if (text.Length == 0 && NowSeconds() < _statusUntil && _statusLabel != null) text = _statusLabel.Text;
        _listenerTitle.Text = text;
        _listenerStrip.Visible = !PanelOpen && text.Length > 0;
        var vp = GetViewportRect().Size;
        _listenerStrip.Size = new Vector2(Fs(285), Fs(78));
        _listenerStrip.Position = new Vector2(Math.Max(8, vp.X - _listenerStrip.Size.X - Fs(72)), Math.Max(8, vp.Y - _listenerStrip.Size.Y - Fs(14)));
    }

    private void LayoutDock()
    {
        if (_dock == null) return;
        _dock.OffsetLeft = -Fs(58);
        _dock.OffsetTop = -Fs(58);
        _dock.OffsetRight = -Fs(14);
        _dock.OffsetBottom = -Fs(14);
    }

    private Button MakeLayoutButton(string text, LyreKind kind)
    {
        var btn = new Button { Text = text, ToggleMode = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(Fs(74), Fs(24)) };
        btn.AddThemeFontSizeOverride("font_size", Fs(11));
        btn.Toggled += on =>
        {
            if (on && !_syncing) SelectLayout(kind);
        };
        Styles.StyleSegButton(btn, false);
        return btn;
    }

    private Button MakeModeButton(string text, Songs.PlayMode mode)
    {
        var btn = new Button { Text = text, ToggleMode = true, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(Fs(66), Fs(24)) };
        btn.AddThemeFontSizeOverride("font_size", Fs(11));
        btn.Toggled += on =>
        {
            if (on && !_syncing) SetMode(mode);
        };
        Styles.StyleSegButton(btn, false);
        return btn;
    }

    private Button MakeSmallButton(string text)
    {
        var btn = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(Fs(46), Fs(24)) };
        btn.AddThemeFontSizeOverride("font_size", Fs(11));
        Styles.StyleButton(btn);
        return btn;
    }

    private HSlider MakeSlider(double min, double max, double step, double value, int width)
    {
        var slider = new HSlider
        {
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
            CustomMinimumSize = new Vector2(width, Fs(18)),
            FocusMode = FocusModeEnum.None,
        };
        Styles.StyleSlider(slider);
        return slider;
    }

    private HBoxContainer MakeRow(int separation)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", separation);
        return row;
    }

    private Control MakeDivider()
    {
        var rule = new GradientRule
        {
            From = new Color(C.Line2.R, C.Line2.G, C.Line2.B, 0.0f),
            Middle = C.Line2,
            To = new Color(C.Line2.R, C.Line2.G, C.Line2.B, 0.0f),
            BothEndsFade = true,
            Thickness = 1f,
            CustomMinimumSize = new Vector2(Fs(1), Fs(22)),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        return rule;
    }

    private Control MakeSectionTitle(string text)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", Fs(8));
        row.AddChild(new Diamond { Fill = C.Gold, Side = Fs(4), Glow = true });
        row.AddChild(Styles.Label(text, C.Gold, Fs(12)));
        row.AddChild(new GradientRule
        {
            From = new Color(C.Gold.R, C.Gold.G, C.Gold.B, 0.42f),
            To = new Color(C.Gold.R, C.Gold.G, C.Gold.B, 0.0f),
            Thickness = 1f,
            CustomMinimumSize = new Vector2(0, 1),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        });
        return row;
    }

    private Control WrapRecess(Control inner, float minWidth)
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(minWidth, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel",
            MakePanelStyle(C.Recess, new Color(C.Line.R, C.Line.G, C.Line.B, 0.60f), 1, DesignTokens.RadiusCard, Fs(6)));
        inner.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        panel.AddChild(inner);
        return panel;
    }

    private void BuildCornerOrnaments(Control host)
    {
        var overlay = new Control { Name = "Ornaments", MouseFilter = MouseFilterEnum.Ignore };
        overlay.SetAnchorsPreset(LayoutPreset.FullRect);
        host.AddChild(overlay);

        void Layout()
        {
            float arm = DesignTokens.CornerSize;
            float w = overlay.Size.X;
            float h = overlay.Size.Y;
            foreach (var child in overlay.GetChildren())
            {
                if (child is not CornerOrnament corner) continue;
                corner.Position = corner.At switch
                {
                    CornerOrnament.Corner.TopLeft => new Vector2(0, 0),
                    CornerOrnament.Corner.TopRight => new Vector2(w - corner.Size.X, 0),
                    CornerOrnament.Corner.BottomLeft => new Vector2(0, h - corner.Size.Y),
                    _ => new Vector2(w - corner.Size.X, h - corner.Size.Y),
                };
                corner.CustomMinimumSize = new Vector2(arm, arm);
                corner.Size = new Vector2(arm, arm);
            }
        }

        foreach (var at in new[]
                 {
                     CornerOrnament.Corner.TopLeft, CornerOrnament.Corner.TopRight,
                     CornerOrnament.Corner.BottomLeft, CornerOrnament.Corner.BottomRight,
                 })
        {
            overlay.AddChild(new CornerOrnament
            {
                At = at,
                Line = C.GoldHi,
                ArmLength = DesignTokens.CornerSize,
                DiamondSide = Fs(4),
                Thickness = 1f,
                MouseFilter = MouseFilterEnum.Ignore,
            });
        }

        overlay.Resized += Layout;
        Layout();
    }

    private static StyleBoxFlat MakePanelStyle(Color bg, Color border, int borderWidth, int radius, float contentMargin)
    {
        var box = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            ContentMarginLeft = contentMargin,
            ContentMarginRight = contentMargin,
            ContentMarginTop = contentMargin * 0.75f,
            ContentMarginBottom = contentMargin * 0.75f,
        };
        box.SetBorderWidthAll(borderWidth);
        box.SetCornerRadiusAll(radius);
        return box;
    }

    private void DumpChildren(Node node)
    {
        foreach (var child in node.GetChildren())
            GD.Print($"{SpireInstrumentMod.LogTag} child {child.GetType().Name} name={child.Name} visible={child is CanvasItem ci && ci.Visible}");
    }

    // =====================================================================
    // 自检入口（宿主 PanelHost 逐个转发；名字与旧版保持一致，避免构建断裂）
    // =====================================================================

    /// <summary>一行可解析的探测串：面板 / 布局 / 键数 / 音色数 / 声部 / 异常标志。</summary>
    public string SelfTestProbe()
    {
        _probeError = string.Empty;
        int played = 0;
        try
        {
            var def = InstrumentLibrary.Get(ModSettings.InstrumentId);
            for (int i = 0; i < 3; i++)
            {
                int slot = Math.Min(_pad.SlotCount - 1, i * 2);
                if (_audio.PlayPreview(_pad.MidiAt(slot), 0.7f, def, 0.5) != null) played++;
            }
        }
        catch (Exception e)
        {
            _probeError = $"{e.GetType().Name}: {e.Message}";
        }

        bool windowOk = _window != null && _root != null && _pad != null;
        return $"panel={windowOk} layout={ModSettings.Data.Layout} keys={_pad?.SlotCount ?? 0}/{LyreLayout.SlotCount(ModSettings.Layout)} " +
               $"insts={_instButtons.Count}/{InstrumentLibrary.Items.Count} voices={_audio.ActiveVoices} played={played} " +
               $"ex={_probeError.Length > 0} snap={ModSettings.ScaleSnap} oct={ModSettings.Octave} " +
               $"adv={_advScroll.Visible} open={PanelOpen} " +
               $"duck={ModSettings.AutoDuckGameAudio}/{ModSettings.GameDuckPercent}% " +
               $"duckctl={_duckToggle != null}/{_duckSlider != null}/{_duckLabel != null} " +
               $"dock={_dock.Visible}/{_dock.Position.X:0},{_dock.Position.Y:0}/{_dock.Size.X:0}x{_dock.Size.Y:0} " +
               $"minsize={_window?.CustomMinimumSize.X ?? 0:0}x{_window?.CustomMinimumSize.Y ?? 0:0} size={_window?.Size.X ?? 0:0}x{_window?.Size.Y ?? 0:0}";
    }

    /// <summary>视口 / 缩放 / 面板与琴盘的实际尺寸（截图巡游与布局排障用）。</summary>
    public string SelfTestUiScale()
    {
        var vp = GetViewportRect().Size;
        return $"viewport={vp.X:0}x{vp.Y:0} uiscale={ModSettings.UiScalePercent} scale={_ui:F2} " +
               $"panel={_window.Size.X:0}x{_window.Size.Y:0} minsize={_window.CustomMinimumSize.X:0}x{_window.CustomMinimumSize.Y:0} " +
               $"keys={_pad.SlotCount} layout={ModSettings.Data.Layout} " +
               $"pad={_pad.Size.X:0}x{_pad.Size.Y:0} padmin={_pad.CustomMinimumSize.X:0}x{_pad.CustomMinimumSize.Y:0} " +
               $"stage={_stage.Size.X:0}x{_stage.Size.Y:0} adv={_advScroll.Size.X:0}x{_advScroll.Size.Y:0} " +
               $"fonts={Fs(10)}/{Fs(17)} advOpen={_advScroll.Visible} colL={_instButtons.Count} " +
               $"fits={_window.Size.X <= vp.X + 1 && _window.Size.Y <= vp.Y + 1}";
    }

    public void SelfTestConfigure(PanelSize size, bool snap, string inst)
    {
        SelectLayout(snap ? LyreKind.Sky15 : LyreKind.Genshin21, announce: false);
        SelectInstrument(inst, silent: true);
        SetPanelVisible(true);
        ApplySize(size, reposition: true);
    }

    internal bool SelfTestRebuildKeepsPlayback()
    {
        SetPanelVisible(true);
        var current = _player.Current;
        RebuildUi();
        return current != null && ReferenceEquals(current, _player.Current) && _player.IsPlaying &&
            _playButton.Text == Localizer.Tr("■ 停止");
    }

    internal bool SelfTestRecordingResizeStart()
    {
        SetMode(Songs.PlayMode.Free, announce: false);
        ToggleRecording(true);
        NoteOn(_pad.MidiAt(0), 0);
        _pad.MouseHeldSlot = 0;
        RebuildUi();
        return _recordingOn && _recording.Count == 1 && _heldMidi.Contains(_pad.MidiAt(0)) &&
            _pad.DownCount == 1 && _pad.MouseHeldSlot == 0 &&
            _recButton.Text == Localizer.Tr("■ 停止录音");
    }

    internal void SelfTestRecordingResizeEnd()
    {
        _pad._Input(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false });
        ToggleRecording(false);
    }

    internal bool SelfTestReplayPreservesSelection()
    {
        var selected = _loadedSong;
        ReplayRecording();
        return selected != null && ReferenceEquals(selected, _loadedSong) && _player.IsPlaying &&
            _player.Current?.Name == "Recording" && _songInfo.Text.StartsWith(Localizer.Pick("我的录音", "Recording"));
    }

    internal void SelfTestEcho(Action<bool, string> check, bool sky)
    {
        if (!sky)
        {
            HandleKey(new InputEventKey { PhysicalKeycode = Key.U, Pressed = true });
            HandleKey(new InputEventKey { PhysicalKeycode = Key.U });
            check(!_player.IsPlaying, "a fresh note interrupts echo");
        }
        Strings.ForcedLanguage = "zh_CN";
        SetMode(Songs.PlayMode.Free, false);
        SetOctave(4);
        SelfTestConfigure(PanelSize.Standard, sky, sky ? "guzheng" : "harp");
        if (sky)
        {
            _session.Echo.Clear();
            ModSettings.CompletedQuickStart = false;
            ModSettings.FirstNotePlayed = false;
            SetMode(Songs.PlayMode.Auto, false);
        }
        RebuildUi();
        if (sky)
        {
            var shortcut = _quickStartButtons.Find(button => button.Text.Contains("篝火回响"));
            check(shortcut?.IsVisibleInTree() == true && !_campfire.Visible, "echo shortcut offered to returning auto-play user");
            shortcut?.EmitSignal(BaseButton.SignalName.Pressed);
            check(_mode == Songs.PlayMode.Free && !_quickStartPanel.Visible, "echo shortcut enters free play");
        }
        _session.SetEchoStyle(sky ? Songs.EchoStyle.Embers : Songs.EchoStyle.Sparks);
        check(_campfire.Visible && _campfire.Play.Disabled && _campfire.Copy.Disabled &&
            _session.Echo.Motif.Count == 0, "echo waits for manual input after layout changes");
        var previous = _loadedSong;
        var recorded = _recording[0];
        foreach (var key in sky ? new[] { Key.Y, Key.I, Key.P, Key.K } : new[] { Key.A, Key.D, Key.G, Key.Q })
        {
            HandleKey(new InputEventKey { PhysicalKeycode = key, Pressed = true });
            HandleKey(new InputEventKey { PhysicalKeycode = key, Pressed = true, Echo = true });
            HandleKey(new InputEventKey { PhysicalKeycode = key });
            if (sky && key == Key.Y)
                check(_statusLabel.Text.Contains("Y I P K"), "first key preserves echo example");
        }
        check(!_campfire.Play.Disabled && !_campfire.Copy.Disabled && PanelOpen &&
            _session.Echo.Motif.Count == 4 && _session.Echo.Motif[0] == (sky ? 60 : 72) &&
            _session.Echo.Motif[3] == (sky ? 72 : 84), "four physical keys include Sky P, ignore repeats");
        _campfire.Play.EmitSignal(BaseButton.SignalName.Pressed);
        check(_session.EchoPlaying && _mode == Songs.PlayMode.Free && _player.Mode == Songs.PlayMode.Auto &&
            _player.Current?.Notes.Count == (sky ? 32 : 39), "echo uses the chart player in free play");
        check(TryEncodeEcho(out var code, out _) &&
            PerformanceCode.TryDecode(code, out var notes, out var id, out var layout, out int octave, out _) &&
            id == _player.InstrumentId && layout == ModSettings.Data.Layout && octave == 4 &&
            notes.Count == _player.Current?.Notes.Count, "echo code carries selected timbre and notes");
        SetPanelVisible(false);
        check(_session.EchoPlaying, "collapsing keeps echo playing");
        SetPanelVisible(true);
        RebuildUi();
        check(_session.EchoPlaying && _campfire.Play.Text == "停止" &&
            ReferenceEquals(_loadedSong, previous) && _recording.Count == 1 && ReferenceEquals(recorded, _recording[0]),
            "rebuilding keeps song selection, original recording and echo controls");
    }

    internal void SelfTestEchoPlaying(Action<bool, string> check)
    {
        check(_session.EchoPlaying && _player.ScheduledNotes > 0 &&
            _campfire.IsVisibleInTree() && _campfire.Size.X <= _stage.Size.X + 1 &&
            _window.GetGlobalRect().Encloses(_campfire.GetGlobalRect()), "echo visible and scheduling notes");
        GD.Print($"{SpireInstrumentMod.LogTag} [SELFTEST] echo layout={ModSettings.Layout} scheduled={_player.ScheduledNotes} " +
            $"bar={_campfire.GetGlobalRect()} panel={_window.GetGlobalRect()}");
    }

    internal void SelfTestEchoFinished(Action<bool, string> check)
    {
        check(!_player.IsPlaying && _player.ScheduledNotes == 39 && _campfire.Play.Text == "听回响" &&
            _session.Echo.Ready && _recording.Count == 1, "natural ending restores echo controls and original recording");
        _campfire.Play.EmitSignal(BaseButton.SignalName.Pressed);
        _campfire.Play.EmitSignal(BaseButton.SignalName.Pressed);
        check(!_player.IsPlaying && _mode == Songs.PlayMode.Free, "echo stop button returns to free play");
        ToggleRecording(true);
        int pitch = _session.Echo.Motif[3];
        NoteOn(_pad.MidiAt(1), 1);
        NoteOff(_pad.MidiAt(1));
        check(!_campfire.Visible && _recordingOn && _session.Echo.Motif[3] == pitch, "recording bypasses echo capture");
        ToggleRecording(false);
    }

    public void SelfTestPlayDemo()
    {
        foreach (int slot in new[] { 0, 2, 4 })
        {
            if (slot >= _pad.SlotCount) break;
            NoteOn(_pad.MidiAt(slot), slot);
        }

        int held = Math.Min(5, _pad.SlotCount - 1);
        NoteOn(_pad.MidiAt(held), held);   // 留一个按住不放，截图里能看到按下态
    }

    /// <summary>在当前布局中按下并松开一个真实琴键，供无头测试验证输入状态闭环。</summary>
    public string SelfTestInputRoundTrip()
    {
        int slot = LyreLayout.SlotForKey(ModSettings.Layout, LyreLayout.KeyAt(ModSettings.Layout, 0));
        if (slot < 0) return "input=missing-key";
        int midi = _pad.MidiAt(slot);
        NoteOn(midi, slot);
        bool pressed = _heldMidi.Contains(midi) && _slotMidi.ContainsKey(slot);
        NoteOff(midi);
        bool released = !_heldMidi.Contains(midi) && !_slotMidi.ContainsKey(slot);
        return $"input={ModSettings.Data.Layout} midi={midi} pressed={pressed} released={released}";
    }

    public string SelfTestSustainStart()
    {
        try
        {
            var def = InstrumentLibrary.Get("melodica");
            _sustainBaseline = _audio.ActiveVoices;
            _sustainProbe = _audio.Play(LyreLayout.AnchorMidi(ModSettings.Octave) + 7, 0.8f, def);
            return $"sustain=started voices={_audio.ActiveVoices} baseline={_sustainBaseline}";
        }
        catch (Exception e)
        {
            return $"sustain=error {e.GetType().Name}: {e.Message}";
        }
    }

    public string SelfTestSustainRelease()
    {
        _audio.Release(_sustainProbe);
        _sustainProbe = null;
        return $"sustain=released voices={_audio.ActiveVoices}";
    }

    public bool SelfTestSustainAlive() => _sustainProbe != null && !_sustainProbe.Finished;

    public int SelfTestVoices() => _audio.ActiveVoices;

    public int SelfTestSustainBaseline() => _sustainBaseline;

    public string SelfTestSongStart()
    {
        var def = Songs.SongLibrary.Get("twinkle") ?? (Songs.SongLibrary.Items.Count > 0 ? Songs.SongLibrary.Items[0] : null);
        if (def == null) return "song=missing";

        var song = Songs.SongBuilder.FromDefinition(def, true);
        Songs.SongBuilder.FoldToLyre(song, ModSettings.Layout, ModSettings.Octave);
        _loadedSong = song;
        _player.Start(song, Songs.PlayMode.Auto, ModSettings.InstrumentId);
        if (_playButton != null) _playButton.Text = Localizer.Tr("■ 停止");
        return $"song=started name={song.Name} notes={song.Notes.Count} dur={song.Duration:F1}";
    }

    public string SelfTestSongStop()
    {
        int scheduled = _player.ScheduledNotes;
        double avg = _player.AverageJitterMs;
        double worst = _player.WorstJitterMs;
        double fps = Engine.GetFramesPerSecond();
        _session.StopPlayback();
        return $"song=stopped scheduled={scheduled} err={avg:F1}ms worst={worst:F1}ms fps={fps:0}";
    }

    public string SelfTestLearnStart()
    {
        SetMode(Songs.PlayMode.Learn, announce: false);
        var def = Songs.SongLibrary.Get("twinkle") ?? (Songs.SongLibrary.Items.Count > 0 ? Songs.SongLibrary.Items[0] : null);
        if (def == null) return "learn=missing";

        var song = Songs.SongBuilder.FromDefinition(def, true);
        Songs.SongBuilder.FoldToLyre(song, ModSettings.Layout, ModSettings.Octave);
        _loadedSong = song;
        _songBpm = def.Bpm > 0 ? def.Bpm : 120;
        _player.Start(song, Songs.PlayMode.Learn, ModSettings.InstrumentId, 0.2);
        if (_playButton != null) _playButton.Text = Localizer.Tr("■ 停止");
        SyncModeChrome();

        int min = int.MaxValue, max = -1;
        foreach (var n in song.Notes)
        {
            if (n.Bass || n.Slot < 0) continue;
            if (n.Slot < min) min = n.Slot;
            if (n.Slot > max) max = n.Slot;
        }
        return $"learn=started notes={song.Notes.Count} keys={_pad.SlotCount} layout={ModSettings.Data.Layout} slots={min}..{max} snapped={song.Snapped}";
    }

    public string SelfTestLocalizeProbe()
    {
        Strings.ForcedLanguage = "en_US";
        RebuildUi();
        UpdateStatusInfo();
        UpdateNetInfo();

        string status = _statusInfo.Text.Split('\n')[0];
        string auto = _modeButtons.Count > 1 ? _modeButtons[1].Text : string.Empty;
        return $"localize play='{_playButton.Text}' auto='{auto}' status='{status}' voices='{_voiceLabel.Text}' song='{_songInfo.Text}'";
    }

    public string SelfTestStress()
    {
        int peak = 0;
        string err = string.Empty;
        try
        {
            foreach (var def in InstrumentLibrary.Items)
            {
                for (int i = 0; i < 12; i++)
                {
                    _audio.Play(48 + i * 2, 0.6f, def);
                    peak = Math.Max(peak, _audio.ActiveVoices);
                }
            }

            var harp = InstrumentLibrary.Get("harp");
            for (int i = 0; i < 40; i++)
            {
                _audio.Play(60 + (i % 12), 0.6f, harp);
                peak = Math.Max(peak, _audio.ActiveVoices);
            }
            _audio.ReleaseAll();
        }
        catch (Exception e)
        {
            err = $"{e.GetType().Name}: {e.Message}";
        }

        return $"stress peakVoices={peak} voices={_audio.ActiveVoices} cache={_audio.SampleCacheCount}/{_audio.SampleCacheLimitPublic} err='{err}'";
    }

    public string SelfTestShortSong()
    {
        var song = new Songs.Song { Name = "selftest-short" };
        foreach (var (time, midi) in new[] { (0.0, 60), (0.4, 64), (0.8, 67) })
        {
            song.Notes.Add(new Songs.SongNote
            {
                Time = time,
                Midi = midi,
                Duration = 0.25,
                Velocity = 0.8f,
                KeyMidi = midi,
                Slot = LyreLayout.MidiToSlot(ModSettings.Layout, midi, _pad.BaseMidi),
            });
        }

        _loadedSong = song;
        _player.Start(song, Songs.PlayMode.Learn, ModSettings.InstrumentId, 0.1);
        if (_playButton != null) _playButton.Text = Localizer.Tr("■ 停止");
        return $"shortsong=started notes={song.Notes.Count} dur={song.Duration:F2} finished={_player.FinishedCount}";
    }

    public string SelfTestShortSongState()
        => $"shortsong=state playing={_player.IsPlaying} finished={_player.FinishedCount} judge={_player.Judge?.Describe() ?? "none"}";

    /// <summary>旧网页面板的按键入口（保留，避免外部脚本/旧调用断裂）。semi = 相对主音的半音偏移。</summary>
    public void WebKey(int semi, bool down)
    {
        try
        {
            int midi = _pad.BaseMidi + semi;
            if (down)
            {
                var def = InstrumentLibrary.Get(ModSettings.InstrumentId);
                _audio.Play(midi, 0.8f, def);
            }
            UpdateReadout();
        }
        catch (Exception e)
        {
            GD.PushError($"{SpireInstrumentMod.LogTag} [WEB] WebKey 失败: {e.Message}");
        }
    }
}
