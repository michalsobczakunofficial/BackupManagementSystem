namespace BackupTool.Core;

public enum BackupStatus
{
    Copying,
    Monitoring,
    Stopped,
    Error,
    InactiveSourceMissing
}

public sealed class BackupEntry
{
    public string SourceReal { get; }
    public string TargetReal { get; }

    public BackupStatus Status { get; set; } = BackupStatus.Copying;
    public string? LastError { get; set; }

    public Parent.WorkerProcess? Worker { get; set; }

    public BackupEntry(string sourceReal, string targetReal)
    {
        SourceReal = sourceReal;
        TargetReal = targetReal;
    }
}
