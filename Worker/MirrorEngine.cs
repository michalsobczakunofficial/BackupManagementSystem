using BackupTool.Utils;

namespace BackupTool.Worker;

public sealed class MirrorEngine
{
    private readonly string _sourceReal;
    private readonly string _targetReal;

    public MirrorEngine(string sourceReal, string targetReal)
    {
        _sourceReal = sourceReal;
        _targetReal = targetReal;
    }

    public async Task InitialCopyAsync(CancellationToken ct)
    {
        await CopyDirectoryRecursiveAsync(_sourceReal, ct);
        await Task.CompletedTask;
    }
    public async Task SyncRelativeAsync(string rel, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rel) || rel == "." || rel.StartsWith(".."))
            return;

        var src = Path.Combine(_sourceReal, rel);
        var dst = Path.Combine(_targetReal, rel);

        var kind = UnixFs.GetKindLstat(src);
        switch (kind)
        {
            case UnixFs.EntryKind.Missing:
                UnixFs.DeleteAny(dst);
                break;

            case UnixFs.EntryKind.Directory:
                EnsureDir(dst);
                UnixFs.TryCopyPermissionsAndTimesFrom(src, dst, destIsSymlink: false);
                break;

            case UnixFs.EntryKind.File:
                await CopyFileAtomicAsync(src, dst, ct);
                UnixFs.TryCopyPermissionsAndTimesFrom(src, dst, destIsSymlink: false);
                break;

            case UnixFs.EntryKind.Symlink:
                CopySymlink(src, dst);
                break;
        }
    }

    public async Task FullResyncAsync(CancellationToken ct)
    {
        await CopyDirectoryRecursiveAsync(_sourceReal, ct);

        DeleteExtrasInTarget(_targetReal, _sourceReal);
    }

    private void DeleteExtrasInTarget(string targetDir, string sourceDir)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(targetDir))
        {
            var name = Path.GetFileName(entry);
            var srcEntry = Path.Combine(sourceDir, name);

            var srcKind = UnixFs.GetKindLstat(srcEntry);
            var dstKind = UnixFs.GetKindLstat(entry);

            if (srcKind == UnixFs.EntryKind.Missing)
            {
                UnixFs.DeleteAny(entry);
                continue;
            }

            if (srcKind != dstKind)
            {
                UnixFs.DeleteAny(entry);
                continue;
            }

            if (dstKind == UnixFs.EntryKind.Directory)
            {
                DeleteExtrasInTarget(entry, srcEntry);
            }
        }
    }

    private async Task CopyDirectoryRecursiveAsync(string dir, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (UnixFs.GetKindLstat(dir) == UnixFs.EntryKind.Symlink)
        {
            var rel = LinuxPath.RelFromTo(_sourceReal, dir);
            var dst = Path.Combine(_targetReal, rel);
            CopySymlink(dir, dst);
            return;
        }

        var relDir = LinuxPath.RelFromTo(_sourceReal, dir);
        var targetDir = Path.Combine(_targetReal, relDir);

        EnsureDir(targetDir);
        UnixFs.TryCopyPermissionsAndTimesFrom(dir, targetDir, destIsSymlink: false);

        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            ct.ThrowIfCancellationRequested();

            var kind = UnixFs.GetKindLstat(entry);
            if (kind == UnixFs.EntryKind.Directory)
            {
                await CopyDirectoryRecursiveAsync(entry, ct);
            }
            else if (kind == UnixFs.EntryKind.File)
            {
                var rel = LinuxPath.RelFromTo(_sourceReal, entry);
                var dst = Path.Combine(_targetReal, rel);
                await CopyFileAtomicAsync(entry, dst, ct);
                UnixFs.TryCopyPermissionsAndTimesFrom(entry, dst, destIsSymlink: false);
            }
            else if (kind == UnixFs.EntryKind.Symlink)
            {
                var rel = LinuxPath.RelFromTo(_sourceReal, entry);
                var dst = Path.Combine(_targetReal, rel);
                CopySymlink(entry, dst);
            }
        }
    }

    private static void EnsureDir(string path)
    {
        Directory.CreateDirectory(path);
    }

    private async Task CopyFileAtomicAsync(string src, string dst, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);

        var tmp = dst + $".tmp.{Environment.ProcessId}.{Guid.NewGuid():N}";
        try
        {
            await using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await input.CopyToAsync(output, ct);
            }

            File.Move(tmp, dst, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private void CopySymlink(string srcLinkPath, string dstLinkPath)
    {
        var targetText = UnixFs.ReadSymlinkTarget(srcLinkPath);

        if (Path.IsPathRooted(targetText))
        {
            var abs = LinuxPath.CanonicalizePossiblyNonexistent(targetText).Replace('\\', '/');
            var srcRoot = _sourceReal.Replace('\\', '/');
            if (!srcRoot.EndsWith('/')) srcRoot += "/";

            if (abs.StartsWith(srcRoot, StringComparison.Ordinal))
            {
                var suffix = abs.Substring(srcRoot.Length);
                var newAbs = Path.Combine(_targetReal, suffix).Replace('\\', '/');
                targetText = newAbs;
            }
        }

        UnixFs.CreateSymlink(dstLinkPath, targetText);

        var own = UnixFs.TryGetOwnership(srcLinkPath, lstat: true);
        if (own != null) UnixFs.TrySetOwnership(dstLinkPath, own.Uid, own.Gid, lstat: true);
    }
}
