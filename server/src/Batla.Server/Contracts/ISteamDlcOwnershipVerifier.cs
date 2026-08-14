namespace Batla.Server.Contracts;

public interface ISteamDlcOwnershipVerifier
{
    Task<IReadOnlySet<int>> GetOwnedDlcAppIdsAsync(
        string steamId,
        CancellationToken cancellationToken);
}
