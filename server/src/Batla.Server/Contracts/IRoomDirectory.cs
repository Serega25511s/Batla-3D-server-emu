using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface IRoomDirectory
{
    RoomSnapshot GetSelectedRoom(string? userId);

    IReadOnlyList<RoomSnapshot> GetRooms();

    RoomSnapshot? SelectRoom(
        PlayerProfile profile,
        IReadOnlyDictionary<string, string> parameters);

    RoomSnapshot? CreateRoom(
        PlayerProfile profile,
        IReadOnlyDictionary<string, string> parameters);

    RoomSnapshot? ConfirmPresence(
        PlayerProfile profile,
        string roomId);

    void PreserveCompletedRoundForReplay(string roomId);

    void Leave(
        PlayerProfile profile,
        string roomId);
}
