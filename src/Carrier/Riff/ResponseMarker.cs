namespace WaveLab.Mcp.Carrier.Riff;

/// <summary>The exact JSON bytes and the opaque marker ID. The ID is not a request ID.</summary>
public readonly ref struct ResponseMarker(ReadOnlySpan<byte> json, string id)
{
    public ReadOnlySpan<byte> Json { get; } = json;
    public string? Id { get; } = id;
}
