namespace Batla.Server.Contracts;

public readonly record struct GameEndpoint(string Host, int UdpPort, string Token);

public interface IGameEndpointProvider
{
    GameEndpoint Current { get; }
}
