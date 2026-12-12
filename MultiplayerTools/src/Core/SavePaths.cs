namespace MultiplayerTools.Core;

internal static class SavePaths
{
    internal static readonly StringComparison Comparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal static bool Within(string path, string root)
    {
        string full = Path.GetFullPath(path);
        string parent = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return full.StartsWith(parent, Comparison);
    }

    internal static void RejectLinks(string path)
    {
        for (string? p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked save/backup paths are not supported.");
    }

    internal static string RelativeRunPath(string path)
    {
        RejectLinks(path);
        foreach (string root in SaveManagerHelper.EnumerateSaveRoots())
        {
            if (!Within(path, root)) continue;
            string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            if (ValidRelativeRun(relative)) return relative;
        }
        throw new IOException(Loc.Get("error.save_path", "The target is not a recognized multiplayer save path."));
    }

    internal static bool IsAccount(string id) => id.Length > 0 && id.All(char.IsAsciiDigit)
        && ulong.TryParse(id, out _);

    internal static bool ValidRelativeRun(string path)
    {
        var p = path.Replace('\\', '/').Split('/');
        if (p.Length is not (5 or 6) || p.Any(x => x is "" or "." or "..")) return false;
        if (p[0] is not ("steam" or "default" or "editor")) return false;
        if (!IsAccount(p[1])) return false;
        int i = 2;
        if (p.Length == 6 && p[i++] != "modded") return false;
        if (!p[i].StartsWith("profile", StringComparison.Ordinal) ||
            !p[i][7..].All(char.IsAsciiDigit) || !int.TryParse(p[i++][7..], out int n) || n < 1) return false;
        return p[i++] == "saves" && p[i] == "current_run_mp.save";
    }

    internal static string ResolveRunPath(string relative)
    {
        if (!ValidRelativeRun(relative)) throw new IOException("Invalid backup identity.");
        string path = Path.GetFullPath(Path.Combine(SaveManagerHelper.GetPrimarySaveRoot(), relative));
        if (!Within(path, SaveManagerHelper.GetPrimarySaveRoot())) throw new IOException("Invalid backup target.");
        RejectLinks(path);
        return path;
    }
}
