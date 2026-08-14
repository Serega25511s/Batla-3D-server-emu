namespace Batla.Server.Models;

public sealed record CentralRoomAdmission(
    string Signature,
    string UserId,
    string RoomId,
    DateTimeOffset ExpiresAt);

public sealed record GameAdmission(
    string Token,
    string Signature,
    string UserId,
    long InternalUserId,
    string RoomId,
    DateTimeOffset ExpiresAt);

public sealed record SteamTicketValidationResult(
    bool Success,
    string? SteamId,
    string? Error)
{
    public static SteamTicketValidationResult Accepted(string steamId) =>
        new(true, steamId, null);

    public static SteamTicketValidationResult Rejected(string error) =>
        new(false, null, error);
}
