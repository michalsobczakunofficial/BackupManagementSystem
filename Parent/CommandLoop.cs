using BackupTool.Core;
using BackupTool.Parsing;
using BackupTool.Utils;
using System.Runtime.InteropServices;

namespace BackupTool.Parent;

public sealed class CommandLoop
{
    private readonly BackupRegistry _registry = new();
    private bool _exitRequested;

    private IDisposable? _sigIntReg;
    private IDisposable? _sigTermReg;

    public async Task<int> RunAsync()
    {
        HookSignals();

        while (!_exitRequested)
        {
            Console.Write("> ");
            var line = Console.ReadLine();
            if (line == null) break;
            if (string.IsNullOrWhiteSpace(line)) continue;

            if (!BashTokenizer.TryTokenize(line, out var tokens, out var err))
            {
                Console.Error.WriteLine(err);
                continue;
            }

            if (tokens.Count == 0) continue;

            var cmd = tokens[0];
            try
            {
                switch (cmd)
                {
                    case "add":
                        await CmdAdd(tokens);
                        break;
                    case "end":
                        await CmdEnd(tokens);
                        break;
                    case "list":
                        CmdList();
                        break;
                    case "restore":
                        await CmdRestore(tokens);
                        break;
                    case "exit":
                        await CmdExit();
                        break;
                    default:
                        Console.Error.WriteLine("Unknown command.");
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
            }
        }

        return 0;
    }

    private Task CmdAdd(List<string> t)
    {
        if (t.Count < 3) throw new ArgumentException("Usage: add <source> <target1> <target2> ...");

        var source = t[1];
        var targets = t.Skip(2).ToList();

        if (!Directory.Exists(source)) throw new IOException("Source directory does not exist.");

        var sourceReal = LinuxPath.RealPath(source);
        var canonicalTargets = new List<string>();

        foreach (var targ in targets)
        {
            var targCanon = LinuxPath.CanonicalizePossiblyNonexistent(targ);

            if (File.Exists(targCanon) && !Directory.Exists(targCanon))
                throw new IOException($"Target is not a directory: {targ}");

            if (Directory.Exists(targCanon))
            {
                if (!UnixFs.IsDirEmpty(targCanon))
                    throw new IOException($"Target not empty: {targ}");
            }

            if (LinuxPath.IsSubPath(sourceReal, targCanon) || LinuxPath.IsSubPath(targCanon, sourceReal))
                throw new IOException("Backup loop detected (source/target containment).");

            canonicalTargets.Add(targCanon);
        }

        foreach (var targCanon in canonicalTargets)
        {
            if (_registry.Contains(sourceReal, targCanon))
                throw new IOException("Backup already exists for this (source,target).");
        }

        var exePath = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine executable path.");

        foreach (var targ in canonicalTargets)
        {
            Directory.CreateDirectory(targ);
        }

        foreach (var targ in canonicalTargets)
        {
            var targReal = LinuxPath.RealPath(targ);

            var entry = new BackupEntry(sourceReal, targReal)
            {
                Status = BackupStatus.Copying
            };

            if (!_registry.TryAdd(entry))
                throw new IOException("Internal registry add failed.");

            var wp = WorkerProcess.Start(exePath, sourceReal, targReal, _registry);
            entry.Worker = wp;
        }

        return Task.CompletedTask;
    }

    private async Task CmdEnd(List<string> t)
    {
        if (t.Count < 3) throw new ArgumentException("Usage: end <source> <target1> <target2> ...");

        var sourceReal = LinuxPath.RealPath(t[1]);
        var targets = t.Skip(2).ToList();

        var entries = new List<BackupEntry>();
        foreach (var targ in targets)
        {
            var targReal = LinuxPath.RealPath(targ);

            if (!_registry.TryGet(sourceReal, targReal, out var e) || e == null || e.Worker == null)
                throw new IOException($"Target not active: {targ}");

            if (e.Status is BackupStatus.Stopped or BackupStatus.Error or BackupStatus.InactiveSourceMissing)
                throw new IOException($"Target not active: {targ}");

            entries.Add(e);
        }

        foreach (var e in entries)
        {
            e.Status = BackupStatus.Stopped;
            await e.Worker!.StopGracefullyAsync();
        }
    }
    private void CmdList()
    {
        var grouped = _registry.All()
            .GroupBy(e => e.SourceReal)
            .OrderBy(g => g.Key, StringComparer.Ordinal);

        foreach (var g in grouped)
        {
            Console.WriteLine(g.Key);
            foreach (var e in g.OrderBy(x => x.TargetReal, StringComparer.Ordinal))
            {
                var status = e.Status.ToString();
                var extra = e.LastError != null ? $" - {e.LastError}" : "";
                Console.WriteLine($"  -> {e.TargetReal} [{status}]{extra}");
            }
        }
    }

    private async Task CmdRestore(List<string> t)
    {
        if (t.Count != 3) throw new ArgumentException("Usage: restore <source> <target>");

        var sourceReal = LinuxPath.RealPath(t[1]);
        var targetReal = LinuxPath.RealPath(t[2]);

        var active = _registry.BySource(sourceReal)
            .Any(e => e.Status is BackupStatus.Copying or BackupStatus.Monitoring);

        if (active)
            throw new IOException("Restore refused: active backups exist for this source. Use end first.");

        if (!Directory.Exists(targetReal))
            throw new IOException("Target backup directory missing.");

        Directory.CreateDirectory(sourceReal);

        var engine = new RestoreEngine(sourceReal, targetReal);
        await engine.RestoreAsync(CancellationToken.None);
    }

    private async Task CmdExit()
    {
        if (_exitRequested) return;
        _exitRequested = true;

        var all = _registry.All().ToList();

        foreach (var e in all)
        {
            if (e.Worker != null && e.Status is BackupStatus.Copying or BackupStatus.Monitoring)
            {
                e.Status = BackupStatus.Stopped;
                await e.Worker.StopGracefullyAsync();
            }
        }

        foreach (var e in all)
        {
            if (e.Worker != null)
                await e.Worker.KillIfNeededAsync(TimeSpan.FromSeconds(2));
        }
    }

    private void HookSignals()
    {
        Console.CancelKeyPress += async (_, e) =>
        {
            e.Cancel = true;
            await CmdExit();
        };

        if (OperatingSystem.IsLinux())
        {
            try
            {
                _sigTermReg = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { _ = CmdExit(); });
                _sigIntReg = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { _ = CmdExit(); });
            }
            catch
            {
                // ignore
            }
        }
    }
}