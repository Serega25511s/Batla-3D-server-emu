namespace Batla.Server.Models;

public sealed record RoomSnapshot(
    string Id,
    string Name,
    bool HasPassword,
    int LevelId,
    int GameMode,
    int MaxPlayers,
    IReadOnlyList<string> PlayerIds,
    string OwnerUserId = "",
    int RoundId = 1);
