using System.Security.Cryptography;

namespace BackupTool.Utils;

public static class Hasher
{
    public static async Task<string> Sha256HexAsync(string filePath, CancellationToken ct)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(fs, ct);
        return Convert.ToHexString(hash);
    }
}
