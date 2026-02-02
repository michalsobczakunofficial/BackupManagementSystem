using Mono.Unix;
using Mono.Unix.Native;

namespace BackupTool.Utils;

public static class UnixFs
{
    public enum EntryKind { Missing, File, Directory, Symlink }

    public sealed record Ownership(long Uid, long Gid);

    public static EntryKind GetKindLstat(string path)
    {
        try
        {
            var e = UnixFileSystemInfo.GetFileSystemEntry(path);
            return e switch
            {
                UnixSymbolicLinkInfo => EntryKind.Symlink,
                UnixDirectoryInfo => EntryKind.Directory,
                UnixFileInfo => EntryKind.File,
                _ => EntryKind.Missing
            };
        }
        catch
        {
            return EntryKind.Missing;
        }
    }

    public static string ReadSymlinkTarget(string linkPath)
    {
        var info = new UnixSymbolicLinkInfo(linkPath);
        return info.ContentsPath;
    }

    public static void CreateSymlink(string linkPath, string targetText)
    {
        DeleteAny(linkPath);

        int r = Syscall.symlink(targetText, linkPath);
        if (r != 0)
        {
            var errno = Stdlib.GetLastError();
            throw new IOException($"symlink() failed: {errno}");
        }
    }

    public static bool IsDirEmpty(string dir)
        => Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any();

    public static void DeleteAny(string path)
    {
        var kind = GetKindLstat(path);
        try
        {
            if (kind == EntryKind.Directory)
                Directory.Delete(path, recursive: true);
            else if (kind == EntryKind.File || kind == EntryKind.Symlink)
                File.Delete(path);
        }
        catch
        {

        }
    }

    public static Ownership? TryGetOwnership(string path, bool lstat = false)
    {
        try
        {
            Stat st;
            int r = lstat ? Syscall.lstat(path, out st) : Syscall.stat(path, out st);
            if (r != 0) return null;
            return new Ownership((long)st.st_uid, (long)st.st_gid);
        }
        catch
        {
            return null;
        }
    }

    public static void TrySetOwnership(string path, long uid, long gid, bool lstat = false)
    {
        try
        {
            int r = lstat ? Syscall.lchown(path, (uint)uid, (uint)gid) : Syscall.chown(path, (uint)uid, (uint)gid);
            _ = r; // ignore
        }
        catch
        {
            // ignore
        }
    }

    public static void TryCopyPermissionsAndTimesFrom(string sourcePath, string destPath, bool destIsSymlink = false)
    {
        if (destIsSymlink) return;

        try
        {
            var mode = File.GetUnixFileMode(sourcePath);
            File.SetUnixFileMode(destPath, mode);
        }
        catch { /* ignore */ }

        try
        {
            var mtime = File.GetLastWriteTimeUtc(sourcePath);
            File.SetLastWriteTimeUtc(destPath, mtime);
        }
        catch { /* ignore */ }

        var own = TryGetOwnership(sourcePath, lstat: false);
        if (own != null) TrySetOwnership(destPath, own.Uid, own.Gid, lstat: false);
    }
}
