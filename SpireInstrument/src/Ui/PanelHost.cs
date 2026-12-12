using System;
using Godot;
using SpireInstrument.Audio;

namespace SpireInstrument.Ui;

/// <summary>
/// 浮窗宿主：把演奏面板挂到场景树根上（独立 CanvasLayer，不随任何界面销毁）。
///
/// 选这条路而不是 Harmony 补丁的原因：mod 初始化时游戏场景可能还没建好，
/// 用 SceneTree.Root + CallDeferred 即可稳定挂载，且不需要补丁任何游戏方法。
/// </summary>
public partial class PanelHost : CanvasLayer
{
    private const int LayerIndex = 90;   // 高于游戏常规 UI，低于系统弹窗

    private static PanelHost? _s_instance;

    private InstrumentPanel? _panel;
    private InstrumentAudio? _audio;
    private Songs.SongPlayer? _player;
    private Net.InstrumentNet? _net;
    internal Net.InstrumentNet? Network => _net;
    internal InstrumentPanel? Panel => _panel;
    public Songs.PerformanceSession? Session { get; private set; }

    /// <summary>供无头自检使用。</summary>
    public static PanelHost? Instance => _s_instance;

    /// <summary>供自检使用：音频层（读声部数）。</summary>
    public InstrumentAudio? Audio => _audio;

    /// <summary>供无头自检使用：返回一行可解析的探测串。</summary>
    public string SelfTestProbe()
    {
        if (_panel == null) return "panel=missing";

        return _panel.SelfTestProbe();
    }

    /// <summary>供截图巡游使用：把面板切到指定尺寸/音阶模式/音色。</summary>
    public void SelfTestConfigure(Core.PanelSize size, bool snap, string inst)
        => _panel?.SelfTestConfigure(size, snap, inst);

    /// <summary>供截图巡游使用：按下几个键，让截图里有"按下态 + 最近演奏"。</summary>
    public void SelfTestPlayDemo() => _panel?.SelfTestPlayDemo();

    public string SelfTestInputRoundTrip() => _panel?.SelfTestInputRoundTrip() ?? "input=missing-panel";

    internal bool SelfTestRebuildKeepsPlayback() => _panel?.SelfTestRebuildKeepsPlayback() ?? false;
    internal bool SelfTestRecordingResizeStart() => _panel?.SelfTestRecordingResizeStart() ?? false;
    internal void SelfTestRecordingResizeEnd() => _panel?.SelfTestRecordingResizeEnd();
    internal bool SelfTestReplayPreservesSelection() => _panel?.SelfTestReplayPreservesSelection() ?? false;

    /// <summary>供截图巡游使用：收起面板（验证右下角音符小图标）。</summary>
    public void SelfTestCollapse() => _panel?.SetPanelVisible(false);

    /// <summary>供截图巡游使用：开合高级设置面板。</summary>
    public void SelfTestAdvanced(bool open) => _panel?.SetAdvancedOpen(open);

    /// <summary>供自检使用：起一个延音音色（循环采样）。</summary>
    public string SelfTestSustainStart() => _panel?.SelfTestSustainStart() ?? "sustain=missing";

    /// <summary>供自检使用：释放延音音色。</summary>
    public string SelfTestSustainRelease() => _panel?.SelfTestSustainRelease() ?? "sustain=missing";

    /// <summary>供自检使用：当前声部数。</summary>
    public int SelfTestVoices() => _panel?.SelfTestVoices() ?? -1;

    /// <summary>供自检使用：延音开始前的基线声部数。</summary>
    public int SelfTestSustainBaseline() => _panel?.SelfTestSustainBaseline() ?? -1;

    /// <summary>供网页面板调用：按下/松开一个琴键（semi = 相对主音的半音偏移）。</summary>
    public void WebKey(int semi, bool down) => _panel?.WebKey(semi, down);

    /// <summary>供自检使用：延音探针是否仍在发声。</summary>
    public bool SelfTestSustainAlive() => _panel?.SelfTestSustainAlive() ?? false;

    /// <summary>供自检使用：开始播放内置曲目。</summary>
    public string SelfTestSongStart() => _panel?.SelfTestSongStart() ?? "song=missing";

    /// <summary>供自检使用：停止播放并汇报调度统计。</summary>
    public string SelfTestSongStop() => _panel?.SelfTestSongStop() ?? "song=missing";

    /// <summary>供自检/截图使用：切到跟弹模式并开始播放。</summary>
    public string SelfTestLearnStart() => _panel?.SelfTestLearnStart() ?? "learn=missing";

    /// <summary>供自检使用：强制英文并重跑整树翻译，返回关键控件文案。</summary>
    public string SelfTestLocalizeProbe() => _panel?.SelfTestLocalizeProbe() ?? "localize=missing";

    /// <summary>供自检使用：视口尺寸与 UI 缩放系数。</summary>
    public string SelfTestUiScale()
    {
        if (_panel == null) return "ui=missing";
        // ★ 同步读到的是**布局前**的尺寸（证据：keyStage 宽度为 0，布局后不可能）✗
        //   延迟一帧再打一条，才是真实布局尺寸 ✓
        Callable.From(() =>
            GD.Print($"{SpireInstrumentMod.LogTag} [LAYOUT-REAL] {_panel.SelfTestUiScale()}")).CallDeferred();
        return _panel.SelfTestUiScale();
    }

    /// <summary>供自检使用：压力边界（密集发声 / 缓存淘汰）。</summary>
    public string SelfTestStress() => _panel?.SelfTestStress() ?? "stress=missing";

    /// <summary>供自检使用：播一首短曲以覆盖整曲收尾路径。</summary>
    public string SelfTestShortSong() => _panel?.SelfTestShortSong() ?? "shortsong=missing";

    /// <summary>供自检使用：短曲是否已自然播完。</summary>
    public string SelfTestShortSongState() => _panel?.SelfTestShortSongState() ?? "shortsong=missing";

    public static void Install()
    {
        if (_s_instance != null && GodotObject.IsInstanceValid(_s_instance)) return;

        var tree = Engine.GetMainLoop() as SceneTree;
        if (tree == null)
        {
            GD.PushError($"{SpireInstrumentMod.LogTag} SceneTree unavailable; cannot install panel host.");
            return;
        }

        var host = new PanelHost { Name = "SpireInstrumentHost", Layer = LayerIndex };
        _s_instance = host;

        if (tree.Root != null)
        {
            tree.Root.CallDeferred(Node.MethodName.AddChild, host);
            return;
        }

        // 极端情况下根节点还没就绪：逐帧重试，直到挂上为止。
        void Retry()
        {
            if (tree.Root == null) return;
            tree.ProcessFrame -= Retry;
            tree.Root.CallDeferred(Node.MethodName.AddChild, host);
        }
        tree.ProcessFrame += Retry;
    }

    public override void _Ready()
    {
        _audio = new InstrumentAudio { Name = "InstrumentAudio" };
        AddChild(_audio);
        _audio.SetVolume(Core.ModSettings.Volume);   // 应用存盘里的音量

        _player = new Songs.SongPlayer(_audio) { Name = "SongPlayer" };
        AddChild(_player);

        _net = new Net.InstrumentNet();

        var session = new Songs.PerformanceSession(_audio, _player, _net) { Name = "PerformanceSession" };
        Session = session;
        AddChild(session);
        _panel = new InstrumentPanel(_audio, _player, _net, session);
        AddChild(_panel);

        GD.Print($"{SpireInstrumentMod.LogTag} panel host ready. {Core.ModSettings.Describe()}");
    }

    /// <summary>每帧把"改了但还没落盘"的设置刷下去（防抖在 ModSettings 里）。</summary>
    public override void _Process(double delta)
    {
        Core.ModSettings.FlushIfDirty();
    }

    public override void _Input(InputEvent @event)
    {
        if (_panel == null) return;

        // ★ 输入优先级（v0.4 重设计）：
        //   面板**打开**时一切按键先给琴盘 —— 默认召唤键 P 正好是光遇布局顶行第 5 个音
        //   （Y U I O P），旧版在下面无条件抢走召唤键，导致面板打开后按 P 弹不响。
        //   现在的规则：关闭时召唤键负责唤出；打开时琴键优先，只有"不在当前琴盘键位上"
        //   的自定义召唤键才继续用来收起面板。
        bool open = _panel.PanelOpen;

        // 空格＝延音踏板（物理键优先；只在面板打开时截获，避免影响游戏操作）
        if (open && @event is InputEventKey pedalKey &&
            (pedalKey.PhysicalKeycode == Key.Space || pedalKey.Keycode == Key.Space))
        {
            if (!pedalKey.Echo) _panel.SetPedalHeld(pedalKey.Pressed);
            GetViewport()?.SetInputAsHandled();
            return;
        }

        if (@event is not InputEventKey key) return;
        var summon = Core.ModSettings.SummonKey;

        if (open)
        {
            // 琴键 / Esc / [ ] 走面板自己的键盘处理
            if (_panel.HandleKey(key))
            {
                GetViewport()?.SetInputAsHandled();
                return;
            }

            if (key.Pressed && !key.Echo && (key.PhysicalKeycode == summon || key.Keycode == summon))
            {
                _panel.SetPanelVisible(false);
                GetViewport()?.SetInputAsHandled();
            }
            return;
        }

        if (key.Pressed && !key.Echo && (key.PhysicalKeycode == summon || key.Keycode == summon))
        {
            // ★ 回退：网页面板（WRY）实测**无法作为游戏内浮层** ——
            //   游戏用 DXGI flip-model 交换链，flip 画面会盖住子窗口，
            //   结果是"吃了鼠标但画面不可见"。详见 DESIGN.md §21。
            //   所以主入口恢复为手搓面板；网页面板代码保留但不再挂热键（见下）。
            _panel.SetPanelVisible(true);
            GetViewport()?.SetInputAsHandled();
        }

        // ★ 已摘除 O 键入口：WRY 的 WebView 会创建一个**铺满全屏的透明原生窗口**，
        //   它吃掉所有鼠标输入、但画面被游戏的 DXGI flip 链盖住看不见 ——
        //   表现为"游戏卡死"。详见 DESIGN.md §21/§22 的结论。
        //   网页面板代码保留（WryLoader / WebPanel），但**不再挂任何热键**。
    }

    public override void _ExitTree()
    {
        if (_s_instance == this) _s_instance = null;
    }
}
