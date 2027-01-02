using System.Security.Cryptography;
using WaveLab.Mcp.Contracts.Errors;

namespace WaveLab.Mcp.Carrier.Live;

/// <summary>
/// A written script that Windows keeps from being changed or deleted until it is disposed. Others can read it. The handle itself
/// only reads, so a reader that allows no writers can open the file too.
/// </summary>
public sealed class LockedScript : IDisposable
{
    private readonly Stream file;

    private LockedScript(Stream file, string sha256)
    {
        this.file = file;
        Sha256 = sha256;
    }

    /// <summary>Of the locked content, in upper case hexadecimal digits.</summary>
    public string Sha256 { get; }

    /// <summary>
    /// Locks first and compares then, so a change after the writing is noticed. Conflict: other content, or the path no longer
    /// leads to the script in the folder of this order.
    /// </summary>
    public static ErrorCode? Open(CarrierWorkspace workspace, byte[] written, out LockedScript? script)
    {
        LockedScript? locked = null;
        ErrorCode? failure = CarrierWorkspace.Attempt(() => Lock(workspace, written, out locked));
        script = locked;
        return failure;
    }

    public void Dispose() => file.Dispose();

    private static ErrorCode? Lock(CarrierWorkspace workspace, byte[] written, out LockedScript? script)
    {
        script = null;
        var opened = workspace.OpenScript();
        if (opened is null)
            return ErrorCode.Conflict;
        try
        {
            string actual = Convert.ToHexString(SHA256.HashData(opened));
            if (actual != Convert.ToHexString(SHA256.HashData(written)))
                return ErrorCode.Conflict;
            script = new LockedScript(opened, actual);
            return null;
        }
        finally
        {
            if (script is null)
                opened.Dispose();
        }
    }
}
