using Batla.Server.Models;

namespace Batla.Server.Contracts;

public interface IAdmissionTokenService
{
    CentralRoomAdmission IssueCentral(PlayerProfile profile, RoomSnapshot room);

    GameAdmission? Exchange(
        string? userId,
        string? roomId,
        string? centralSignature);

    GameAdmission? Consume(
        long internalUserId,
        string? userId,
        string? centralSignature,
        string? gameToken);
}
