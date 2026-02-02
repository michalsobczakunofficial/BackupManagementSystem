using System.Threading.Channels;
using BackupTool.Protocol;
using BackupTool.Utils;

namespace BackupTool.Worker;

public static class WorkerHost
{
    public static async Task<int> RunAsync(string[] args)
    {
        string? source = null, target = null;
        int parentPid = -1;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--source" && i + 1 < args.Length) source = args[++i];
            else if (args[i] == "--target" && i + 1 < args.Length) target = args[++i];
            else if (args[i] == "--parentPid" && i + 1 < args.Length && int.TryParse(args[++i], out var p)) parentPid = p;
        }

        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target) || parentPid <= 0)
        {
            Console.Out.WriteLine(WorkerProtocol.Error("Worker args invalid."));
            return 2;
        }

        var sourceReal = LinuxPath.RealPath(source);
        var targetReal = LinuxPath.RealPath(target);

        var cts = new CancellationTokenSource();
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var line = await Console.In.ReadLineAsync();
                    if (line == null) break;
                    if (line.Trim() == "STOP")
                    {
                        cts.Cancel();
                        break;
                    }
                }
            }
            catch { }
        });

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var proc = System.Diagnostics.Process.GetProcessById(parentPid);
                    if (proc.HasExited) { cts.Cancel(); break; }
                }
                catch
                {
                    cts.Cancel();
                    break;
                }

                await Task.Delay(1000, ct).ContinueWith(_ => { });
            }
        });

        try
        {
            var engine = new MirrorEngine(sourceReal, targetReal);

            Console.Out.WriteLine(WorkerProtocol.State("copying"));
            await engine.InitialCopyAsync(ct);

            if (!Directory.Exists(sourceReal))
            {
                Console.Out.WriteLine(WorkerProtocol.State("inactive_source_missing"));
                return 0;
            }

            Console.Out.WriteLine(WorkerProtocol.State("monitoring"));

            var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

            using var fsw = new FileSystemWatcher(sourceReal)
            {
                IncludeSubdirectories = true,
                EnableRaisingEvents = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };

            void EnqueueFullPath(string fullPath)
            {
                try
                {
                    var canon = LinuxPath.CanonicalizePossiblyNonexistent(fullPath);
                    var rel = LinuxPath.RelFromTo(sourceReal, canon);
                    _ = channel.Writer.TryWrite(rel);
                }
                catch { }
            }

            fsw.Created += (_, e) => EnqueueFullPath(e.FullPath);
            fsw.Changed += (_, e) => EnqueueFullPath(e.FullPath);
            fsw.Deleted += (_, e) => EnqueueFullPath(e.FullPath);
            fsw.Renamed += (_, e) =>
            {
                _ = channel.Writer.TryWrite("**FULL_RESYNC**");
            };
            fsw.Error += (_, __) =>
            {
                _ = channel.Writer.TryWrite("**FULL_RESYNC**");
            };

            var consumer = Task.Run(async () =>
            {
                while (await channel.Reader.WaitToReadAsync(ct))
                {
                    while (channel.Reader.TryRead(out var rel))
                    {
                        ct.ThrowIfCancellationRequested();

                        if (!Directory.Exists(sourceReal))
                        {
                            Console.Out.WriteLine(WorkerProtocol.State("inactive_source_missing"));
                            cts.Cancel();
                            return;
                        }

                        if (rel == "**FULL_RESYNC**")
                        {
                            await engine.FullResyncAsync(ct);
                            continue;
                        }

                        await engine.SyncRelativeAsync(rel, ct);
                    }
                }
            }, ct);

            var resync = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15), ct).ContinueWith(_ => { });
                    if (ct.IsCancellationRequested) break;

                    if (!Directory.Exists(sourceReal))
                    {
                        Console.Out.WriteLine(WorkerProtocol.State("inactive_source_missing"));
                        cts.Cancel();
                        break;
                    }

                    await engine.FullResyncAsync(ct);
                }
            }, ct);

            await Task.WhenAll(consumer, resync);
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Out.WriteLine(WorkerProtocol.State("stopped"));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Out.WriteLine(WorkerProtocol.Error(ex.Message));
            return 1;
        }
    }
}
