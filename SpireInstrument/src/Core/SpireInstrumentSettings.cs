using System;
using System.Collections.Generic;

namespace SpireInstrument.Core;

/// <summary>
/// 设置数据模型（**纯 POCO，不引用 Godot**，因此可离线自检 JSON 往返与取值修正）。
/// 字段只放"需要存盘"的东西；运行时临时状态（当前按住哪些键等）不在这里。
/// </summary>
public sealed class SpireInstrumentSettings
{
    /// <summary>存档格式版本，便于以后迁移。</summary>
    public int Version { get; set; } = 1;

    /// <summary>默认音色 id。</summary>
    public string InstrumentId { get; set; } = "harp";

    /// <summary>五声音阶吸附（默认开：怎么按都不难听）。</summary>
    public bool ScaleSnap { get; set; } = true;

    /// <summary>八度（低八度起始，C4 = MIDI 60）。</summary>
    public int Octave { get; set; } = 4;

    /// <summary>音量百分比 0..100。</summary>
    public int VolumePercent { get; set; } = 80;

    /// <summary>浮窗尺寸档位名（Mini / Standard / Large）。</summary>
    public string PanelSize { get; set; } = "Standard";

    /// <summary>上次是否处于展开状态。</summary>
    public bool PanelVisible { get; set; } = true;

    /// <summary>唤出/收起浮窗的按键（Godot 键名，如 "P"）。</summary>
    public string SummonKey { get; set; } = "P";

    /// <summary>自动伴奏（M3 曲目播放用）。</summary>
    public bool Accompany { get; set; } = true;

    /// <summary>跟弹辅助补音（M3 用）。</summary>
    public bool Assist { get; set; } = true;

    // ---- 观众侧（我听队友演奏的音量/开关）----

    /// <summary>队友演奏的音量百分比 0..100（0 = 等同静音）。</summary>
    public int AudienceVolumePercent { get; set; } = 100;

    /// <summary>完全静音队友的演奏。</summary>
    public bool MuteAudience { get; set; }

    // ---- 上次会话的续接 ----

    /// <summary>上次的演奏模式："Free" / "Auto" / "Learn"。</summary>
    public string PlayMode { get; set; } = "Free";

    /// <summary>上次选中的曲目 id（内置曲 id；导入曲存 "file:" 前缀路径）。</summary>
    public string LastSongId { get; set; } = "";

    /// <summary>
    /// 联机同步补偿（毫秒，0–500）。
    /// 收到队友曲谱时，本机起拍再推迟这么多 —— 用于补偿跨地域网络延迟。
    /// 默认 0（不补偿）：同机/局域网本来就齐；跨地域若听出固定偏移，用这个手动校准。
    /// </summary>
    public int SyncCompensationMs { get; set; }

    /// <summary>面板与字号缩放百分比（100–200，默认 130）。高分屏上太小就往上调。</summary>
    public int UiScalePercent { get; set; } = 115;

    /// <summary>延音踏板（默认抬起＝松键制音；踩下＝松键后继续响，像钢琴踏板）。</summary>
    public bool SustainPedal { get; set; }

    /// <summary>我在战斗中时自动静音队友演奏（默认关；设置页可开）。</summary>
    public bool MuteAudienceInCombat { get; set; }

    // ---- 游戏背景音自动压低（演奏时把其他游戏声音压下去，让琴声听得更清）----

    /// <summary>演奏时自动压低其他游戏声音（默认开）。是否真的压低由音频层读取本项决定。</summary>
    public bool AutoDuckGameAudio { get; set; } = true;

    /// <summary>演奏时把其他游戏声音压低的百分比 0..90（默认 <see cref="DefaultGameDuckPercent"/>）。</summary>
    public int GameDuckPercent { get; set; } = DefaultGameDuckPercent;

    /// <summary>出厂默认压低强度（65%：琴声明显突出，又不至于把背景音完全抹掉）。</summary>
    public const int DefaultGameDuckPercent = 65;

    /// <summary>压低强度上限（90%：再往上等于静音其他游戏声音，失去"留点背景"的意义）。</summary>
    public const int MaxGameDuckPercent = 90;

    // ---- 琴盘（v0.4 起的主交互）----

    /// <summary>
    /// 琴盘布局："Sky15" = 光遇 3×5（15 键连续自然音，跨 2 八度，默认）/
    /// "Genshin21" = 原神 3×7（21 键，顶行最高，每行 1 个八度）。
    /// 两种琴盘都使用自然音阶；旧版 <see cref="ScaleSnap"/> 独立保留用于存档兼容。
    /// </summary>
    public string Layout { get; set; } = "Sky15";

    /// <summary>高级面板是否展开（首屏保持轻量，音色/MIDI/录音/节拍器等都收在里面）。</summary>
    public bool AdvancedOpen { get; set; }

    // ---- v0.3 首次体验 ----

    /// <summary>是否已经看过快速开始提示。</summary>
    public bool SeenWelcome { get; set; }

    /// <summary>是否已经在本机成功发出过第一个音。</summary>
    public bool FirstNotePlayed { get; set; }

    /// <summary>是否完成过一次快速开始演奏。</summary>
    public bool CompletedQuickStart { get; set; }

    /// <summary>
    /// **音色预设**（最多 4 个）—— 一键切回某套常用配置。
    /// 每项是一整套"音色 + 八度 + 吸附 + 音量"，切换时一起生效 ✓
    /// </summary>
    public List<InstrumentPreset> Presets { get; set; } = new();

    /// <summary>
    /// 预设数量上限。
    /// 选 4 是因为：面板左栏在 200% 缩放下空间紧张，
    /// 而 4 个槽（拨弦 / 键盘 / 管弦 / 打击 各一个）刚好覆盖最常用的组合 ✓
    /// </summary>
    public const int MaxPresets = 4;

    /// <summary>确保预设槽存在且合法（缺的补默认值）。</summary>
    public void EnsurePresets()
    {
        Presets ??= new List<InstrumentPreset>();
        while (Presets.Count < MaxPresets)
            Presets.Add(InstrumentPreset.MakeDefault(Presets.Count));
        if (Presets.Count > MaxPresets)
            Presets.RemoveRange(MaxPresets, Presets.Count - MaxPresets);
        foreach (var p in Presets) p.Normalize();
    }

    /// <summary>把取值收进合法范围，并修正无法识别的枚举名。</summary>
    public SpireInstrumentSettings Normalize()
    {
        if (string.IsNullOrWhiteSpace(InstrumentId)) InstrumentId = "harp";
        SummonKey = NormalizeKeyName(SummonKey);
        Octave = Math.Clamp(Octave, 2, 6);
        VolumePercent = Math.Clamp(VolumePercent, 0, 100);
        AudienceVolumePercent = Math.Clamp(AudienceVolumePercent, 0, 100);
        SyncCompensationMs = Math.Clamp(SyncCompensationMs, 0, 500);
        UiScalePercent = Math.Clamp(UiScalePercent, 100, 200);
        GameDuckPercent = Math.Clamp(GameDuckPercent, 0, MaxGameDuckPercent);

        if (PanelSize != "Mini" && PanelSize != "Standard" && PanelSize != "Large") PanelSize = "Standard";
        if (PlayMode != "Free" && PlayMode != "Auto" && PlayMode != "Learn") PlayMode = "Free";
        if (Layout != "Sky15" && Layout != "Genshin21") Layout = "Sky15";
        if (LastSongId == null) LastSongId = "";
        if (Version < 1) Version = 1;
        EnsurePresets();
        return this;
    }

    /// <summary>
    /// 键名归一：把 "Ctrl+Shift+P" 这类组合写法取成纯键名 "P"（纯逻辑，可离线自检）。
    /// 设置页的键位捕获可能写入带修饰键的写法，而我们要的是"哪个键唤出浮窗"。
    /// </summary>
    public static string NormalizeKeyName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "P";
        string s = raw.Trim();
        int plus = s.LastIndexOf('+');
        if (plus >= 0 && plus + 1 < s.Length) s = s.Substring(plus + 1).Trim();
        return s.Length == 0 ? "P" : s;
    }
}


/// <summary>浮窗尺寸档位（对应 UI 上的 迷你 / 标准 / 大）。</summary>
public enum PanelSize
{
    Mini,
    Standard,
    Large,
}

/// <summary>
/// **音色预设**（E3）—— 一整套"音色 + 八度 + 吸附 + 音量"。
///
/// 为什么一次存四项而不是只存音色：
/// 实际演奏里这几项总是**一起**调（比如"竖琴 + 五声吸附 + C4" vs "大钢琴 + 半音 + C3"），
/// 分开切换要按好几下 ✗ 做成预设就是一键 ✓
/// </summary>
public sealed class InstrumentPreset
{
    public string Name { get; set; } = "";
    public string InstrumentId { get; set; } = "harp";
    public int Octave { get; set; } = 4;
    public bool ScaleSnap { get; set; } = true;
    /// <summary>演奏琴盘布局。旧预设缺少此字段时，按原有 ScaleSnap 值迁移。</summary>
    public string Layout { get; set; } = "";
    public int VolumePercent { get; set; } = 80;

    /// <summary>四个槽的出厂默认（覆盖 拨弦 / 键盘 / 管弦 / 打击 四类）。</summary>
    public static InstrumentPreset MakeDefault(int slot) => slot switch
    {
        0 => new InstrumentPreset { Name = "竖琴·光遇", InstrumentId = "harp",    Octave = 4, ScaleSnap = true,  Layout = "Sky15", VolumePercent = 80 },
        1 => new InstrumentPreset { Name = "钢琴·光遇", InstrumentId = "piano",   Octave = 3, ScaleSnap = true,  Layout = "Sky15", VolumePercent = 78 },
        2 => new InstrumentPreset { Name = "长笛·光遇", InstrumentId = "flute",   Octave = 5, ScaleSnap = true,  Layout = "Sky15", VolumePercent = 82 },
        3 => new InstrumentPreset { Name = "钟琴·原神", InstrumentId = "bell",    Octave = 5, ScaleSnap = false, Layout = "Genshin21", VolumePercent = 76 },
        _ => new InstrumentPreset { Name = $"预设{slot + 1}" },
    };

    public InstrumentPreset Normalize()
    {
        if (string.IsNullOrWhiteSpace(InstrumentId)) InstrumentId = "harp";
        if (Name == null) Name = "";
        Name = Name switch
        {
            "竖琴·五声" => "竖琴·光遇",
            "钢琴·五声" => "钢琴·光遇",
            "长笛·五声" => "长笛·光遇",
            "钟琴·半音" => "钟琴·原神",
            _ => Name,
        };
        Octave = Math.Clamp(Octave, 2, 6);
        VolumePercent = Math.Clamp(VolumePercent, 0, 100);
        if (Layout != "Sky15" && Layout != "Genshin21") Layout = ScaleSnap ? "Sky15" : "Genshin21";
        return this;
    }
}
