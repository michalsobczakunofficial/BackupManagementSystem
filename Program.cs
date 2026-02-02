using BackupTool.Parent;
using BackupTool.Worker;

namespace BackupTool;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--worker"))
        {
            return await WorkerHost.RunAsync(args);
        }

        var loop = new CommandLoop();
        return await loop.RunAsync();
    }
}
