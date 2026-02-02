using Mono.Unix;

namespace BackupTool.Utils;

public static class LinuxPath
{
    public static string RealPath(string path)
    {
        return UnixPath.GetRealPath(path);
    }
    public static string CanonicalizePossiblyNonexistent(string path)
    {
        var abs = Path.GetFullPath(path);
        var cur = abs;

        var missing = new Stack<string>();
        while (!Directory.Exists(cur) && !File.Exists(cur))
        {
            var name = Path.GetFileName(cur);
            if (string.IsNullOrEmpty(name)) break;
            missing.Push(name);
            cur = Path.GetDirectoryName(cur) ?? "/";
        }

        string baseReal;
        try
        {
            baseReal = RealPath(cur);
        }
        catch
        {
            baseReal = abs;
        }

        while (missing.Count > 0)
        {
            baseReal = Path.Combine(baseReal, missing.Pop());
        }

        return baseReal;
    }

    public static bool IsSubPath(string parentReal, string childCanonical)
    {
        var p = EnsureTrailingSlash(parentReal);
        var c = EnsureTrailingSlash(childCanonical);
        return c.StartsWith(p, StringComparison.Ordinal);
    }

    private static string EnsureTrailingSlash(string p)
    {
        p = p.Replace('\\', '/');
        if (!p.EndsWith('/')) p += "/";
        return p;
    }

    public static string RelFromTo(string baseDirReal, string fullPathCanonical)
        => Path.GetRelativePath(baseDirReal, fullPathCanonical);
}
