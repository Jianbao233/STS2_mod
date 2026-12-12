using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;

namespace SpireInstrument.Ui;

/// <summary>
/// 把本 mod 的主题安装进 RitsuLib 的 <c>shell_themes</c> 目录。
///
/// **为什么这么做（游戏内实测结论，不是推测）**：
///   RitsuLib 自带的 18 个主题是**内嵌在库里、运行时释放到磁盘目录**的
///   （见 <c>RitsuShellThemeCatalog.TryRestoreDiskThemeFromEmbedded</c>），
///   而 catalog 扫描的就是那个目录 —— 所以 mod 把自己的 <c>.theme.json</c>
///   写进去就会被一起认。
///   实测：手工拷入 <c>spireinstrument-darkwood.theme.json</c> 后，
///   <c>RegisteredThemeIds</c> 立刻多出该 id，**零注册代码**。
///
/// **为什么用内嵌资源而不是散文件**：
///   工坊分发时内容可能被打进 <c>.pck</c>，那时 <c>Assembly.Location</c>
///   拿不到真实路径；内嵌资源在任何打包方式下都能读出来。
///
/// 全程**反射调用**：RitsuLib 主题 API 是库内部的，直接引用会把编译绑死在
/// 某个版本上；反射 + 失败即返回字符串，最坏情况也只是"主题没装上"，不影响出声。
/// </summary>
public static class RitsuThemeInstaller
{
    private const string ThemeFileName = "spireinstrument-darkwood.theme.json";
    private const string ResourceSuffix = "SpireInstrument.theme.json";
    private const string UiAsmName = "STS2-RitsuLib.Ui";
    private const string PathsTypeName = "STS2RitsuLib.Ui.Shell.RitsuShellThemePaths";
    private const string CatalogTypeName = "STS2RitsuLib.Ui.Shell.Theme.RitsuShellThemeCatalog";

    /// <summary>安装主题；返回一句人类可读的结果（自检会打印它）。</summary>
    public static string Install()
    {
        try
        {
            var ui = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == UiAsmName);
            if (ui == null) return "ui-asm-missing";

            var pathsType = ui.GetType(PathsTypeName);
            var ensure = pathsType?.GetMethod("TryEnsureShellThemesDirectory",
                BindingFlags.Public | BindingFlags.Static);
            if (ensure == null) return "ensure-method-missing";

            object?[] args = { null };
            if (ensure.Invoke(null, args) is not true) return "ensure-failed";
            if (args[0] is not string dir || dir.Length == 0) return "dir-null";

            string json = ReadEmbedded();
            if (json.Length == 0) return "resource-missing";

            Directory.CreateDirectory(dir);
            string dst = Path.Combine(dir, ThemeFileName);
            // 内容一致就不重写，避免每次启动都动磁盘
            if (!File.Exists(dst) || File.ReadAllText(dst) != json) File.WriteAllText(dst, json);

            // 让 catalog 重扫（它内部有缓存）
            ui.GetType(CatalogTypeName)
              ?.GetMethod("InvalidateCache", BindingFlags.Public | BindingFlags.Static)
              ?.Invoke(null, null);

            GD.Print($"{SpireInstrumentMod.LogTag} theme installed -> {dst}");
            return $"ok {dst}";
        }
        catch (Exception ex)
        {
            GD.Print($"{SpireInstrumentMod.LogTag} theme install failed: {ex.Message}");
            return $"error {ex.Message}";
        }
    }

    /// <summary>读出内嵌的主题 JSON（找不到返回空串）。</summary>
    private static string ReadEmbedded()
    {
        var asm = typeof(RitsuThemeInstaller).Assembly;
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(ResourceSuffix, StringComparison.Ordinal));
        if (name == null) return "";

        using var stream = asm.GetManifestResourceStream(name);
        if (stream == null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
