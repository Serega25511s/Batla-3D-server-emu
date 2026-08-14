using Batla.Server.Contracts;

namespace Batla.Server.Services;

public sealed class ConfiguredGameEndpointProvider(BatlaServerOptions options) : IGameEndpointProvider
{
    public GameEndpoint Current { get; } = new(
        options.PublicHost,
        options.UdpPort,
        options.SessionToken);
}
