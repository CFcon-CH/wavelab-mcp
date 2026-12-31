namespace WaveLab.Mcp.Contracts.Ports;

/// <summary>
/// The only way to the platform, one call at a time. There is no cancellation: a deadline does not stop a running call,
/// and a call that has not returned must not be replaced by a second one.
/// </summary>
public interface IPlatformAccess
{
    Task<PlatformReply> ActivateAsync();

    Task<PlatformReply> CheckReadyAsync();

    Task<PlatformReply> ExecuteAsync(Order order);
}
