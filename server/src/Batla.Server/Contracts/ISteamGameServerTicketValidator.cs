using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface ISteamGameServerTicketValidator
{
    Task<SteamTicketValidationResult> ValidateAsync(
        ulong claimedSteamId,
        byte[] ticket,
        CancellationToken cancellationToken);

    Task<IReadOnlySet<int>> GetOwnedDlcAppIdsAsync(
        ulong steamId,
        IReadOnlyCollection<int> appIds,
        CancellationToken cancellationToken);
}
