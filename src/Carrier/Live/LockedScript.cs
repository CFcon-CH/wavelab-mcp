using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Live;

/// <summary>
/// A written script that Windows keeps from being changed or deleted until it is disposed. Others can read it. The handle itself
/// only reads, so a reader that allows no writers can open the file too.
/// </summary>
public sealed class LockedScript : IDisposable
{
    private readonly FileStream file;

    private LockedScript(FileStream file, string sha256)
    {
        this.file = file;
        Sha256 = sha256;
    }

    /// <summary>Of the locked content, in upper case hexadecimal digits.</summary>
    public string Sha256 { get; }

    /// <summary>Locks first and compares then, so a change after the writing is noticed. Conflict: other content.</summary>
    public static ErrorCode? Open(string path, byte[] written, out LockedScript? script)
    {
        script = null;
        string expected = Convert.ToHexString(SHA256.HashData(written));
        string actual = string.Empty;
        FileStream? opened = null;
        ErrorCode? failure = CarrierWorkspace.Attempt(() =>
        {
            opened = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            actual = Convert.ToHexString(SHA256.HashData(opened));
            return null;
        });
        if (failure is null && actual == expected)
        {
            script = new LockedScript(opened!, actual);
            return null;
        }
        opened?.Dispose();
        return failure ?? ErrorCode.Conflict;
    }

    public void Dispose() => file.Dispose();
}
