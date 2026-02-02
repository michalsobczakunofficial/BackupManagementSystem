using BackupTool.Utils;

namespace BackupTool.Core;

public sealed class RestoreEngine
{
    private readonly string _sourceReal;
    private readonly string _targetReal;

    private sealed record Entry(string Rel, UnixFs.EntryKind Kind, string? LinkTarget, string? Hash, long? Size);

    public RestoreEngine(string sourceReal, string targetReal)
    {
        _sourceReal = sourceReal;
        _targetReal = targetReal;
    }

    public async Task RestoreAsync(CancellationToken ct)
    {
        var manifest = BuildManifest(ct);

        foreach (var e in manifest.Where(x => x.Kind == UnixFs.EntryKind.Directory).OrderBy(x => x.Rel.Length))
        {
            ct.ThrowIfCancellationRequested();
            var dst = Path.Combine(_sourceReal, e.Rel);
            Directory.CreateDirectory(dst);

            var srcMeta = Path.Combine(_targetReal, e.Rel);
            UnixFs.TryCopyPermissionsAndTimesFrom(srcMeta, dst, destIsSymlink: false);
        }

        foreach (var e in manifest.Where(x => x.Kind == UnixFs.EntryKind.Symlink))
        {
            ct.ThrowIfCancellationRequested();
            var src = Path.Combine(_targetReal, e.Rel);
            var dst = Path.Combine(_sourceReal, e.Rel);

            var linkText = UnixFs.ReadSymlinkTarget(src);

            if (Path.IsPathRooted(linkText))
            {
                var abs = LinuxPath.CanonicalizePossiblyNonexistent(linkText).Replace('\\', '/');
                var trgRoot = _targetReal.Replace('\\', '/');
                if (!trgRoot.EndsWith('/')) trgRoot += "/";

                if (abs.StartsWith(trgRoot, StringComparison.Ordinal))
                {
                    var suffix = abs.Substring(trgRoot.Length);
                    linkText = Path.Combine(_sourceReal, suffix).Replace('\\', '/');
                }
            }

            UnixFs.CreateSymlink(dst, linkText);

            var own = UnixFs.TryGetOwnership(src, lstat: true);
            if (own != null) UnixFs.TrySetOwnership(dst, own.Uid, own.Gid, lstat: true);
        }

        foreach (var e in manifest.Where(x => x.Kind == UnixFs.EntryKind.File))
        {
            ct.ThrowIfCancellationRequested();

            var src = Path.Combine(_targetReal, e.Rel);
            var dst = Path.Combine(_sourceReal, e.Rel);

            var needCopy = true;

            if (File.Exists(dst))
            {
                try
                {
                    var srcInfo = new FileInfo(src);
                    var dstInfo = new FileInfo(dst);
                    if (srcInfo.Length == dstInfo.Length)
                    {
                        var h1 = await Hasher.Sha256HexAsync(src, ct);
                        var h2 = await Hasher.Sha256HexAsync(dst, ct);
                        needCopy = !string.Equals(h1, h2, StringComparison.Ordinal);
                    }
                }
                catch
                {
                    needCopy = true;
                }
            }

            if (needCopy)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                await CopyFileAtomicAsync(src, dst, ct);
            }

            UnixFs.TryCopyPermissionsAndTimesFrom(src, dst, destIsSymlink: false);
        }

        DeleteExtrasInSource(manifest);
    }

    private List<Entry> BuildManifest(CancellationToken ct)
    {
        var list = new List<Entry>();
        var stack = new Stack<string>();
        stack.Push(_targetReal);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var cur = stack.Pop();
            var rel = LinuxPath.RelFromTo(_targetReal, cur);
            if (rel == ".") rel = "";

            var kind = UnixFs.GetKindLstat(cur);
            if (cur == _targetReal) kind = UnixFs.EntryKind.Directory; // root

            if (!string.IsNullOrEmpty(rel))
            {
                list.Add(new Entry(rel, kind, LinkTarget: null, Hash: null, Size: null));
            }

            if (kind == UnixFs.EntryKind.Directory)
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(cur))
                {
                    var k = UnixFs.GetKindLstat(entry);
                    if (k == UnixFs.EntryKind.Directory)
                        stack.Push(entry);
                    else
                    {
                        var r = LinuxPath.RelFromTo(_targetReal, entry);
                        if (k == UnixFs.EntryKind.File)
                        {
                            long sz = 0;
                            try { sz = new FileInfo(entry).Length; } catch { }
                            list.Add(new Entry(r, k, null, null, sz));
                        }
                        else if (k == UnixFs.EntryKind.Symlink)
                        {
                            list.Add(new Entry(r, k, UnixFs.ReadSymlinkTarget(entry), null, null));
                        }
                    }
                }
            }
        }

        return list;
    }

    private void DeleteExtrasInSource(List<Entry> manifest)
    {
        var keep = new HashSet<string>(manifest.Select(m => m.Rel.Replace('\\', '/')), StringComparer.Ordinal);
        keep.Add(""); // root

        // zbierz wszystko ze source (post-order)
        var all = new List<string>();
        var stack = new Stack<string>();
        stack.Push(_sourceReal);

        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            foreach (var entry in Directory.EnumerateFileSystemEntries(cur))
            {
                var kind = UnixFs.GetKindLstat(entry);
                var rel = LinuxPath.RelFromTo(_sourceReal, LinuxPath.CanonicalizePossiblyNonexistent(entry)).Replace('\\', '/');

                all.Add(entry);

                if (kind == UnixFs.EntryKind.Directory)
                    stack.Push(entry); // nie wejdziemy w symlink-dir
            }
        }

        // post-order: najpierw głębiej
        foreach (var path in all.OrderByDescending(p => p.Length))
        {
            var rel = LinuxPath.RelFromTo(_sourceReal, LinuxPath.CanonicalizePossiblyNonexistent(path)).Replace('\\', '/');
            if (!keep.Contains(rel))
            {
                UnixFs.DeleteAny(path);
            }
        }
    }

    private static async Task CopyFileAtomicAsync(string src, string dst, CancellationToken ct)
    {
        var tmp = dst + $".tmp.restore.{Environment.ProcessId}.{Guid.NewGuid():N}";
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
}
