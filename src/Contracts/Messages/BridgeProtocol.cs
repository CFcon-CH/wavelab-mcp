namespace WaveLab.Mcp.Contracts.Messages;

public static class BridgeProtocol
{
    public const int Version = 1;

    /// <summary>
    /// UTF-8 bytes of one message in either direction, without the length prefix, inclusive. Start value: the carrier
    /// budget of 1,024 bytes needs about 6 KiB when every byte is escaped, which leaves room for the envelope.
    /// </summary>
    public const int MaxMessageBytes = 64 * 1024;
}
