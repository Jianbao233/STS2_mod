namespace SpireInstrument.Songs;

/// <summary>
/// 内置曲库。
///
/// **版权红线**：工坊发布的 mod 不能内置受版权保护的曲目。
/// 因此这里全部是公有领域民歌/练习曲，且每条都带 <see cref="SongDefinition.PublicDomain"/>
/// 与 <see cref="SongDefinition.Credit"/> 标注，发布审核时逐条核对。
/// 玩家想弹流行曲，请用「导入 MIDI」自己导入（文件不进 mod 包）。
/// </summary>
public static class SongLibrary
{
    private static readonly SongDefinition[] All =
    {
        new SongDefinition
        {
            Id = "twinkle", Name = "小星星", Bpm = 104, PublicDomain = true,
            Credit = "法国民谣《Ah! vous dirai-je, maman》，公有领域",
            Melody =
                "C4:1 C4:1 G4:1 G4:1 A4:1 A4:1 G4:2 " +
                "F4:1 F4:1 E4:1 E4:1 D4:1 D4:1 C4:2 " +
                "G4:1 G4:1 F4:1 F4:1 E4:1 E4:1 D4:2 " +
                "G4:1 G4:1 F4:1 F4:1 E4:1 E4:1 D4:2 " +
                "C4:1 C4:1 G4:1 G4:1 A4:1 A4:1 G4:2 " +
                "F4:1 F4:1 E4:1 E4:1 D4:1 D4:1 C4:2",
        },
        new SongDefinition
        {
            Id = "ode", Name = "欢乐颂", Bpm = 112, PublicDomain = true,
            Credit = "贝多芬第九交响曲第四乐章主题，公有领域",
            Melody =
                "E4:1 E4:1 F4:1 G4:1 G4:1 F4:1 E4:1 D4:1 " +
                "C4:1 C4:1 D4:1 E4:1 E4:1.5 D4:0.5 D4:2 " +
                "E4:1 E4:1 F4:1 G4:1 G4:1 F4:1 E4:1 D4:1 " +
                "C4:1 C4:1 D4:1 E4:1 D4:1.5 C4:0.5 C4:2",
        },
        new SongDefinition
        {
            Id = "jingle", Name = "铃儿响叮当", Bpm = 126, PublicDomain = true,
            Credit = "James Lord Pierpont (1857)，公有领域",
            Melody =
                "E4:1 E4:1 E4:2 E4:1 E4:1 E4:2 " +
                "E4:1 G4:1 C4:1 D4:1 E4:4 " +
                "F4:1 F4:1 F4:1.5 F4:0.5 F4:1 E4:1 E4:1 E4:0.5 E4:0.5 " +
                "E4:1 D4:1 D4:1 E4:1 D4:2 G4:2",
        },
        new SongDefinition
        {
            Id = "farewell", Name = "送别（片段）", Bpm = 76, PublicDomain = true,
            Credit = "李叔同《送别》（曲调为美国作曲家 J.P. Ordway《Dreaming of Home and Mother》，公有领域）",
            Melody =
                "G4:1 E4:1 G4:1 C5:2 B4:0.5 C5:0.5 A4:2 " +
                "G4:1 E4:1 G4:1 C5:2 B4:0.5 C5:0.5 A4:2 " +
                "A4:1 G4:1 E4:1 G4:2 C5:1 B4:1 C5:2 A4:4",
        },
        new SongDefinition
        {
            Id = "canon", Name = "卡农和声进行（练习）", Bpm = 96, PublicDomain = true,
            Credit = "Pachelbel 卡农常用和声进行的自编简化练习句，公有领域",
            Melody =
                "C5:1 G4:1 A4:1 E4:1 F4:1 C4:1 F4:1 G4:1 " +
                "C5:1 G4:1 A4:1 E4:1 F4:1 C4:1 F4:1 G4:1 " +
                "C5:1 G4:1 A4:1 E4:1 F4:1 C4:1 F4:1 G4:1 C4:4",
        },
        new SongDefinition
        {
            Id = "frere", Name = "两只老虎", Bpm = 104, PublicDomain = true,
            Credit = "法国童谣《Frère Jacques》，公有领域",
            Melody =
                "C4:1 D4:1 E4:1 C4:1 C4:1 D4:1 E4:1 C4:1 " +
                "E4:1 F4:1 G4:2 E4:1 F4:1 G4:2 " +
                "G4:0.5 A4:0.5 G4:0.5 F4:0.5 E4:1 C4:1 G4:0.5 A4:0.5 G4:0.5 F4:0.5 E4:1 C4:1 " +
                "C4:1 G3:1 C4:2 C4:1 G3:1 C4:2",
        },
        new SongDefinition
        {
            Id = "mary", Name = "玛丽有只小羊羔", Bpm = 104, PublicDomain = true,
            Credit = "美国童谣（1830 年代），公有领域",
            Melody =
                "E4:1 D4:1 C4:1 D4:1 E4:1 E4:1 E4:2 " +
                "D4:1 D4:1 D4:2 E4:1 G4:1 G4:2 " +
                "E4:1 D4:1 C4:1 D4:1 E4:1 E4:1 E4:1 E4:1 " +
                "D4:1 D4:1 E4:1 D4:1 C4:4",
        },
        new SongDefinition
        {
            Id = "greensleeves", Name = "绿袖子", Bpm = 92, PublicDomain = true,
            Credit = "英格兰传统民谣《Greensleeves》，公有领域",
            Melody =
                "A4:1 C5:2 D5:1 E5:1.5 F5:0.5 E5:1 D5:2 " +
                "B4:1 G4:1 A4:1 B4:1 C5:1.5 A4:0.5 A4:2 " +
                "A4:1 C5:2 D5:1 E5:1.5 F5:0.5 E5:1 D5:2 " +
                "B4:1 G4:1 A4:1 B4:1 C5:1.5 A4:0.5 A4:2",
        },
        new SongDefinition
        {
            Id = "birthday", Name = "生日快乐", Bpm = 108, PublicDomain = true,
            Credit = "《Happy Birthday to You》（1935 年版权已于 2016 年判定失效，公有领域）",
            Melody =
                "G4:0.5 G4:0.5 A4:1 G4:1 C5:1 B4:2 " +
                "G4:0.5 G4:0.5 A4:1 G4:1 D5:1 C5:2 " +
                "G4:0.5 G4:0.5 G5:1 E5:1 C5:1 B4:1 A4:2 " +
                "F5:0.5 F5:0.5 E5:1 C5:1 D5:1 C5:2",
        },
        new SongDefinition
        {
            Id = "londonbridge", Name = "伦敦桥", Bpm = 112, PublicDomain = true,
            Credit = "英格兰传统童谣《London Bridge Is Falling Down》，公有领域",
            Melody =
                "G4:1.5 A4:0.5 G4:1 F4:1 E4:1 F4:1 G4:1 " +
                "D4:1 E4:1 F4:2 E4:1 F4:1 G4:1 " +
                "G4:1.5 A4:0.5 G4:1 F4:1 E4:1 F4:1 G4:1 " +
                "D4:2 G4:2 E4:1 C4:1",
        },
        new SongDefinition
        {
            Id = "scale", Name = "音阶练习（五声）", Bpm = 100, PublicDomain = true,
            Credit = "自编练习句",
            Melody =
                "C4:1 D4:1 E4:1 G4:1 A4:1 C5:1 A4:1 G4:1 E4:1 D4:1 C4:2 " +
                "C4:1 E4:1 G4:1 C5:1 G4:1 E4:1 C4:2",
        },

        // ============ E4 扩充：新增 6 首公有领域曲目 ============
        // 选取标准：① 版权明确属公有领域；② 旋律在 C4~C5 内（默认八度就能弹）；
        //           ③ 尽量贴合五声音阶（默认吸附开着时不会"跑调"）。
        new SongDefinition
        {
            Id = "rowboat", Name = "划船歌", Bpm = 96, PublicDomain = true,
            Credit = "美国传统童谣《Row, Row, Row Your Boat》(1852)，公有领域",
            Melody =
                "C4:1 C4:1 C4:1 D4:1 E4:2 " +
                "E4:1 D4:1 E4:1 F4:1 G4:4 " +
                "C5:1 C5:1 C5:1 G4:1 G4:1 G4:1 E4:1 E4:1 E4:1 C4:1 C4:1 C4:1 " +
                "G4:1 F4:1 E4:1 D4:1 C4:4",
        },
        new SongDefinition
        {
            Id = "oldmac", Name = "老麦克唐纳", Bpm = 116, PublicDomain = true,
            Credit = "美国传统童谣《Old MacDonald Had a Farm》，公有领域",
            Melody =
                "C4:1 C4:1 C4:1 G4:1 A4:1 A4:1 G4:2 " +
                "E4:1 E4:1 D4:1 D4:1 C4:4 " +
                "G4:1 G4:1 C4:1 C4:1 C4:1 G4:1 A4:1 A4:1 G4:2 " +
                "E4:1 E4:1 D4:1 D4:1 C4:4",
        },
        new SongDefinition
        {
            Id = "merrychristmas", Name = "圣诞祝福歌", Bpm = 120, PublicDomain = true,
            Credit = "英国传统圣诞颂歌《We Wish You a Merry Christmas》，公有领域",
            Melody =
                "C4:1 F4:1 F4:1 G4:1 F4:1 E4:1 D4:2 " +
                "D4:1 G4:1 G4:1 A4:1 G4:1 F4:1 E4:2 " +
                "E4:1 A4:1 A4:1 B4:1 A4:1 G4:1 F4:2 " +
                "D4:1 C4:1 D4:1 G4:1 E4:1 C4:2",
        },
        new SongDefinition
        {
            Id = "silentnight", Name = "平安夜", Bpm = 72, PublicDomain = true,
            Credit = "Gruber / Mohr《Silent Night》(1818)，公有领域",
            Melody =
                "G4:1.5 A4:0.5 G4:1 E4:3 " +
                "G4:1.5 A4:0.5 G4:1 E4:3 " +
                "D5:2 D5:1 B4:3 " +
                "C5:2 C5:1 G4:3 " +
                "A4:2 A4:1 C5:1 B4:1 A4:1 G4:1 A4:1 B4:1 C5:1 E4:1 " +
                "G4:1 A4:1 G4:1 E4:1 D4:1 C4:1 E4:2",
        },
        new SongDefinition
        {
            Id = "lullaby", Name = "摇篮曲", Bpm = 76, PublicDomain = true,
            Credit = "勃拉姆斯《Wiegenlied》(1868)，公有领域",
            Melody =
                "E4:1 E4:1 G4:2 E4:1 E4:1 G4:2 " +
                "E4:1 G4:1 C5:1 B4:1 A4:1 A4:1 G4:2 " +
                "D4:1 E4:1 F4:1 D4:1 D4:1 E4:1 F4:2 " +
                "D4:1 F4:1 B4:1 A4:1 G4:1 B4:1 C5:2",
        },
        new SongDefinition
        {
            Id = "amazinggrace", Name = "奇异恩典", Bpm = 84, PublicDomain = true,
            Credit = "英国传统圣诗《Amazing Grace》(1779)，公有领域",
            Melody =
                "C4:1 F4:2 A4:0.5 F4:0.5 A4:2 G4:1 F4:2 D4:2 " +
                "C4:1 F4:2 A4:0.5 F4:0.5 A4:2 G4:1 C5:3 " +
                "C5:1 D5:2 C5:0.5 A4:0.5 F4:2 G4:1 F4:2 D4:2 " +
                "C4:1 F4:2 G4:0.5 F4:0.5 A4:2 G4:1 F4:2 C4:2",
        },
    };

    public static System.Collections.Generic.IReadOnlyList<SongDefinition> Items => All;

    public static SongDefinition? Get(string id)
    {
        foreach (var d in All) if (d.Id == id) return d;
        return null;
    }
}
