using System.Collections.Generic;
using Godot;
using SpireInstrument.Core;

namespace SpireInstrument.Ui;

/// <summary>
/// 本地化的 Godot 侧：注入系统语言 + 建好 UI 后遍历控件树翻译静态文案。
///
/// 文案分两层：
///  * <see cref="Core.Strings"/> 是公共/旧文案表（键＝中文原文）；
///  * <see cref="Extra"/> 是**新演奏面板专用**表（键同样是中文原文）。
///    查表顺序 = Extra 优先 → Strings → 原样返回：新面板的文案在这里集中维护，
///    旧文案继续走 Strings，两边不会互相覆盖，也不用去动 Strings.cs。
/// </summary>
public static class Localizer
{
    private static bool _localeHooked;

    /// <summary>新演奏面板的英文文案（中文原文 → 英文）。key 必须与代码里的字面量完全一致。</summary>
    private static readonly Dictionary<string, string> Extra = new()
    {
        // 标题栏 / 尺寸
        ["演奏"] = "Play",
        ["篝火回响 · 余烬"] = "Campfire · Embers",
        ["篝火回响 · 星火"] = "Campfire · Sparks",
        ["布局"] = "Layout",
        ["导入 MIDI"] = "Import MIDI",
        ["小星星"] = "Twinkle, Twinkle, Little Star",
        ["欢乐颂"] = "Ode to Joy",
        ["铃儿响叮当"] = "Jingle Bells",
        ["送别（片段）"] = "Farewell (excerpt)",
        ["卡农和声进行（练习）"] = "Canon progression (practice)",
        ["两只老虎"] = "Frere Jacques",
        ["玛丽有只小羊羔"] = "Mary Had a Little Lamb",
        ["绿袖子"] = "Greensleeves",
        ["生日快乐"] = "Happy Birthday",
        ["伦敦桥"] = "London Bridge",
        ["音阶练习（五声）"] = "Pentatonic scale practice",
        ["划船歌"] = "Row, Row, Row Your Boat",
        ["老麦克唐纳"] = "Old MacDonald",
        ["圣诞祝福歌"] = "We Wish You a Merry Christmas",
        ["平安夜"] = "Silent Night",
        ["摇篮曲"] = "Lullaby",
        ["奇异恩典"] = "Amazing Grace",
        ["光遇 3×5"] = "Sky 3×5",
        ["原神 3×7"] = "Genshin 3×7",
        ["迷你"] = "Mini",
        ["标准"] = "Standard",
        ["大"] = "Large",
        ["收起"] = "Collapse",
        ["关闭"] = "Close",
        ["关闭（Esc）"] = "Close (Esc)",
        ["收起为音符图标"] = "Collapse to the note icon",
        ["拖动这里可以移动面板"] = "Drag here to move the panel",
        ["作者：@Bilibili我叫煎包"] = "by @Bilibili我叫煎包",

        // 首屏：模式 / 曲目 / 琴盘
        ["模式"] = "Mode",
        ["自由弹"] = "Free play",
        ["自动演奏"] = "Auto-play",
        ["跟弹"] = "Learn",
        ["曲目"] = "Song",
        ["未选择曲目"] = "No song selected",
        ["▶ 播放"] = "▶ Play",
        ["■ 停止"] = "■ Stop",
        ["📂 文件夹"] = "📂 Folder",
        ["打开歌曲文件夹：把 .mid 放进去就能导入"] =
            "Open the songs folder — drop a .mid in to import",
        ["音色音量"] = "Timbre volume",
        ["八度"] = "Octave",
        ["高级设置"] = "Advanced",
        ["收起高级设置"] = "Hide advanced",
        ["键位"] = "Keys",
        ["最近演奏"] = "Recently played",
        ["按下琴键开始演奏"] = "Press a key to start playing",
        ["键盘和鼠标都能弹；Esc 关闭"] = "Keyboard and mouse both play — Esc to close",
        ["跟弹：照着亮起的键按下"] = "Learn: press the lit key",
        ["自由弹：随便按"] = "Free play: just press keys",
        ["自动演奏：选好曲目按播放"] = "Auto-play: pick a song and press Play",
        ["跟弹引导：目标键亮起，辅助补音兜底"] =
            "Learn: the target key lights up; assists cover missed notes",

        // 高级面板
        ["乐器 / 音色"] = "Instruments",
        ["预设"] = "Presets",
        ["保存到槽位"] = "Save to slot",
        ["节拍器"] = "Metronome",
        ["节拍"] = "Beat",
        ["● 录音"] = "● Record",
        ["■ 停止录音"] = "■ Stop recording",
        ["▶ 回放录音"] = "▶ Replay",
        ["复制演奏码"] = "Copy performance code",
        ["导入演奏码"] = "Import performance code",
        ["👏 鼓掌"] = "👏 Applause",
        ["录音"] = "Recording",
        ["自动伴奏"] = "Accompaniment",
        ["辅助补音"] = "Assist",
        ["延音踏板（空格）"] = "Sustain pedal (Space)",
        ["界面缩放"] = "UI scale",
        ["听众音量"] = "Audience volume",
        ["静音听众"] = "Mute audience",
        ["战斗中静音"] = "Mute in combat",
        ["同步补偿"] = "Sync offset",
        ["队友演奏"] = "Teammates",
        ["静音队友"] = "Mute teammate",
        ["状态"] = "Status",
        ["音阶"] = "Scale",
        ["五声"] = "Pentatonic",
        ["半音"] = "Chromatic",

        // 演奏时压低游戏背景音（高级面板一行）
        ["演奏时压低游戏声音"] = "Duck game audio",
        ["压低强度"] = "Duck strength",
        ["演奏时把其他游戏声音压低，让琴声听得更清楚"] =
            "Lower other game audio while playing so your instrument stands out",
        ["演奏时把其他游戏声音压低的百分比（0–90）"] =
            "How much to lower other game audio while playing (0–90%)",
        ["关闭开关后仍可调整强度，开启后生效"] =
            "Strength stays adjustable while the switch is off — it applies once you turn it on",

        // 第一分钟快速开始
        ["第一次来？先用 30 秒听懂它"] = "New here? Get it in 30 seconds",
        ["听示范"] = "Listen first",
        ["跟弹引导"] = "Guided learn",
        ["听示范：点 ▶ 就自动弹给你听，一句都不用按"] =
            "Listen: press ▶ and the mod plays it for you — no keys needed",
        ["自由弹：随便按"] = "Free play: just press keys",
        ["五声音阶：怎么按都不会难听"] = "Pentatonic: nothing you press sounds wrong",
    };

    /// <summary>新面板文案条数（自检用）。</summary>
    public static int Count => Extra.Count;

    /// <summary>翻译一条文案：Extra → Strings → 原样。</summary>
    public static string Tr(string zh)
    {
        if (string.IsNullOrEmpty(zh)) return zh;
        if (!Strings.UseEnglish) return zh;
        return Extra.TryGetValue(zh, out var en) ? en : Strings.Tr(zh);
    }

    /// <summary>动态拼接文案用：按当前语言二选一（en 直接写英文原文）。</summary>
    public static string Pick(string zh, string en) => Strings.UseEnglish ? en : zh;

    /// <summary>布局名（光遇 3×5 / 原神 3×7）。</summary>
    public static string LayoutName(LyreKind kind)
        => kind == LyreKind.Genshin21 ? Pick("原神 3×7", "Genshin 3×7") : Pick("光遇 3×5", "Sky 3×5");

    /// <summary>模式名。</summary>
    public static string ModeName(Songs.PlayMode mode) => mode switch
    {
        Songs.PlayMode.Auto => Pick("自动演奏", "Auto-play"),
        Songs.PlayMode.Learn => Pick("跟弹", "Learn"),
        _ => Pick("自由弹", "Free play"),
    };

    /// <summary>把 Godot 的语言探测接进纯逻辑层（只接一次）。</summary>
    public static void HookLocale()
    {
        if (_localeHooked) return;
        _localeHooked = true;
        Strings.SystemLocale = () =>
        {
            // 真相源是**游戏自己的语言设置**（user://default/1/settings.save 里的 "language": "zhs"）。
            // TranslationServer.GetLocale() 与 OS.GetLocale() 都不可靠：
            // 前者游戏可能没同步，后者是 Windows 系统语言 —— 用错了就会出现"游戏中文、面板英文"。
            try
            {
                using var f = Godot.FileAccess.Open("user://default/1/settings.save", Godot.FileAccess.ModeFlags.Read);
                if (f != null)
                {
                    string text = f.GetAsText();
                    var m = System.Text.RegularExpressions.Regex.Match(text, "\"language\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { /* 落到下面的回退 */ }

            try
            {
                string loc = TranslationServer.GetLocale();
                if (!string.IsNullOrEmpty(loc)) return loc;
            }
            catch { /* 落到系统语言 */ }

            try { return OS.GetLocale(); }
            catch { return "en"; }
        };
    }

    /// <summary>
    /// 整棵树走一遍，把 Label / Button 的静态文案翻掉（含所有 Control 的 tooltip）。
    /// 只处理能精确命中表的文案；动态拼接的由各自生成函数显式调用 <see cref="Pick"/>。
    /// </summary>
    public static void LocalizeTree(Node root)
    {
        HookLocale();
        if (!Strings.UseEnglish) return;
        Walk(root);
    }

    private static void Walk(Node node)
    {
        switch (node)
        {
            case Label label:
                label.Text = Tr(label.Text);
                break;
            case Button button:
                button.Text = Tr(button.Text);
                break;
        }

        if (node is Control control && !string.IsNullOrEmpty(control.TooltipText))
            control.TooltipText = Tr(control.TooltipText);

        foreach (var child in node.GetChildren()) Walk(child);
    }
}
