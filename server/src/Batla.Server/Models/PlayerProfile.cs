namespace Batla.Server.Models;

public sealed record PlayerProfile(
    string Id,
    string UserId,
    string SteamId,
    string Name,
    string Settings,
    string Language,
    int Level,
    long Experience,
    long Gold,
    long Diamonds);
