using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface ISteamTicketValidator
{
    Task<SteamTicketValidationResult> ValidateAsync(
        string? claimedSteamId,
        string? base64Ticket,
        CancellationToken cancellationToken);
}
