using System.Diagnostics;
using BackupTool.Core;
using BackupTool.Protocol;

namespace BackupTool.Parent;

public sealed class WorkerProcess
{
    private readonly Process _proc;
    private readonly string _sourceReal;
    private readonly string _targetReal;
    private readonly BackupTool.Core.BackupRegistry _registry;

    public int Pid => _proc.Id;

    private WorkerProcess(Process proc, string sourceReal, string targetReal, BackupTool.Core.BackupRegistry registry)
    {
        _proc = proc;
        _sourceReal = sourceReal;
        _targetReal = targetReal;
        _registry = registry;
    }

    public static WorkerProcess Start(string exePath, string sourceReal, string targetReal, BackupTool.Core.BackupRegistry registry)
    {
        var psi = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        psi.ArgumentList.Add("--worker");
        psi.ArgumentList.Add("--source"); psi.ArgumentList.Add(sourceReal);
        psi.ArgumentList.Add("--target"); psi.ArgumentList.Add(targetReal);
        psi.ArgumentList.Add("--parentPid"); psi.ArgumentList.Add(Environment.ProcessId.ToString());

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.Start();

        var wp = new WorkerProcess(p, sourceReal, targetReal, registry);
        wp.HookIO();
        return wp;
    }

    private void HookIO()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_proc.HasExited)
                {
                    var line = await _proc.StandardOutput.ReadLineAsync();
                    if (line == null) break;

                    if (WorkerProtocol.TryParse(line, out var msg) && msg != null)
                    {
                        if (msg.Type == "state" && msg.State != null)
                        {
                            var st = msg.State switch
                            {
                                "copying" => BackupStatus.Copying,
                                "monitoring" => BackupStatus.Monitoring,
                                "stopped" => BackupStatus.Stopped,
                                "inactive_source_missing" => BackupStatus.InactiveSourceMissing,
                                _ => BackupStatus.Monitoring
                            };
                            _registry.UpdateStatus(_sourceReal, _targetReal, st);
                        }
                        else if (msg.Type == "error" && msg.Error != null)
                        {
                            _registry.UpdateStatus(_sourceReal, _targetReal, BackupStatus.Error, msg.Error);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _registry.UpdateStatus(_sourceReal, _targetReal, BackupStatus.Error, ex.Message);
            }
        });

        _proc.Exited += (_, __) =>
        {
            if (_registry.TryGet(_sourceReal, _targetReal, out var e) && e != null)
            {
                if (e.Status is BackupStatus.Copying or BackupStatus.Monitoring)
                    e.Status = BackupStatus.Stopped;
            }
        };
    }

    public async Task StopGracefullyAsync()
    {
        try
        {
            await _proc.StandardInput.WriteLineAsync("STOP");
            await _proc.StandardInput.FlushAsync();
        }
        catch { }
    }

    public async Task KillIfNeededAsync(TimeSpan timeout)
    {
        try
        {
            if (_proc.HasExited) return;
            await Task.Delay(timeout);
            if (_proc.HasExited) return;

            _proc.Kill(entireProcessTree: true);
        }
        catch { }
    }
}
