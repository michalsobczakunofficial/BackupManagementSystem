using System.Text.Json;

namespace BackupTool.Protocol;

public static class WorkerProtocol
{
    public sealed record WorkerMessage(string Type, string? State = null, string? Error = null);

    public static string State(string state) => JsonSerializer.Serialize(new WorkerMessage("state", State: state));
    public static string Error(string error) => JsonSerializer.Serialize(new WorkerMessage("error", Error: error));
    public static string Log(string msg) => JsonSerializer.Serialize(new WorkerMessage("log", Error: msg)); // reuse field

    public static bool TryParse(string line, out WorkerMessage? msg)
    {
        msg = null;
        try
        {
            msg = JsonSerializer.Deserialize<WorkerMessage>(line);
            return msg != null && !string.IsNullOrWhiteSpace(msg.Type);
        }
        catch
        {
            return false;
        }
    }
}
