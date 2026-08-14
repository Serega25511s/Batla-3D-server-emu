using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Services;

public sealed class InMemoryRoomDirectory : IRoomDirectory
{
    private const int FirstCustomRoomId = 2000;
    private const int MaximumCustomRooms = 128;

    private readonly object _gate = new();
    private readonly Dictionary<string, RoomEntry> _rooms;
    private readonly Dictionary<string, string> _selectedRoomIds =
        new(StringComparer.Ordinal);
    private readonly string _defaultRoomId;
    private readonly TimeSpan _postMatchReplayRetention;
    private int _nextCustomRoomId = FirstCustomRoomId;

    public InMemoryRoomDirectory(BatlaServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _rooms = LobbyRoomCatalog.CreateMatrix()
            .ToDictionary(
                room => room.Id,
                room => new RoomEntry(room, passwordHash: null),
                StringComparer.Ordinal);

        var preferredRoomId = LobbyRoomCatalog.MatrixRoomId(
            options.Room.LevelId,
            options.Room.GameMode);
        _defaultRoomId = _rooms.ContainsKey(preferredRoomId)
            ? preferredRoomId
            : _rooms.Values
                .OrderBy(entry => entry.Snapshot.LevelId)
                .ThenBy(entry => entry.Snapshot.GameMode)
                .ThenBy(entry => NumericRoomId(entry.Snapshot.Id))
                .First()
                .Snapshot.Id;
        _postMatchReplayRetention = TimeSpan.FromSeconds(
            options.Room.PostMatchReplayRetentionSeconds);
    }

    public RoomSnapshot GetSelectedRoom(string? userId)
    {
        lock (_gate)
        {
            PruneExpiredReplayRooms();
            var roomId = NormalizeUserId(userId) is { } normalizedUserId &&
                         _selectedRoomIds.TryGetValue(normalizedUserId, out var selectedRoomId) &&
                         _rooms.ContainsKey(selectedRoomId)
                ? selectedRoomId
                : _defaultRoomId;

            return CopyRoom(_rooms[roomId].Snapshot);
        }
    }

    public IReadOnlyList<RoomSnapshot> GetRooms()
    {
        lock (_gate)
        {
            PruneExpiredReplayRooms();
            return _rooms.Values
                .Where(entry => !entry.ReplayPending)
                .Select(entry => entry.Snapshot)
                .Where(room => IsCustomRoom(room.Id))
                .OrderBy(room => room.LevelId)
                .ThenBy(room => room.GameMode)
                .ThenBy(room => NumericRoomId(room.Id))
                .Select(CopyRoom)
                .ToArray();
        }
    }

    public RoomSnapshot? SelectRoom(
        PlayerProfile profile,
        IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(parameters);

        var userId = NormalizeUserId(profile.UserId);
        if (userId is null)
        {
            return null;
        }

        lock (_gate)
        {
            PruneExpiredReplayRooms();
            var requestedId = NormalizeRoomId(Read(
                parameters,
                string.Empty,
                "game_id",
                "room_id",
                "id"));

            RoomEntry? destination;
            if (requestedId is not null)
            {
                _rooms.TryGetValue(requestedId, out destination);
            }
            else
            {
                var requestedLevel = ReadInt(
                    parameters,
                    int.MinValue,
                    "game_level_id",
                    "level_id",
                    "level",
                    "serv_lvl");
                var requestedMode = ReadInt(
                    parameters,
                    int.MinValue,
                    "game_mode",
                    "gm",
                    "serv_gm");

                destination = requestedLevel == int.MinValue &&
                              requestedMode == int.MinValue
                    ? GetSelectedEntry(userId)
                    : _rooms.Values
                        .Where(entry => !entry.ReplayPending)
                        .Where(entry =>
                            entry.Snapshot.LevelId == requestedLevel &&
                            entry.Snapshot.GameMode == requestedMode)
                        .OrderBy(entry => NumericRoomId(entry.Snapshot.Id))
                        .FirstOrDefault(entry => CanEnter(
                            entry,
                            userId,
                            profile.Id,
                            parameters));
            }

            if (destination is null ||
                !CanEnter(
                    destination,
                    userId,
                    profile.Id,
                    parameters))
            {
                return null;
            }

            return MoveUser(profile, destination);
        }
    }

    public RoomSnapshot? CreateRoom(
        PlayerProfile profile,
        IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(parameters);

        var userId = NormalizeUserId(profile.UserId);
        if (userId is null)
        {
            return null;
        }

        lock (_gate)
        {
            PruneExpiredReplayRooms();
            var previous = GetSelectedEntry(userId);
            var ownedCustomRoom = _rooms.Values.FirstOrDefault(entry =>
                IsCustomRoom(entry.Snapshot.Id) &&
                string.Equals(
                    entry.Snapshot.OwnerUserId,
                    userId,
                    StringComparison.Ordinal));
            if (ownedCustomRoom is not null)
            {
                var othersPresent = ownedCustomRoom.Snapshot.PlayerIds
                    .Any(id => !string.Equals(
                        id,
                        profile.Id,
                        StringComparison.Ordinal));
                if (othersPresent)
                {
                    ownedCustomRoom.Snapshot = ownedCustomRoom.Snapshot with
                    {
                        OwnerUserId = string.Empty
                    };
                }
                else
                {
                    RemoveRoom(ownedCustomRoom.Snapshot.Id);
                }
            }

            if (_rooms.Values.Count(entry =>
                    IsCustomRoom(entry.Snapshot.Id)) >=
                MaximumCustomRooms)
            {
                return null;
            }

            var password = ReadFirstNonEmpty(
                parameters,
                "game_pass",
                "server_pass",
                "serv_server_pass",
                "password");
            var levelId = Math.Max(
                1,
                ReadInt(
                    parameters,
                    previous.Snapshot.LevelId,
                    "game_level_id",
                    "level_id",
                    "level",
                    "serv_lvl"));
            var gameMode = Math.Clamp(
                ReadInt(
                    parameters,
                    previous.Snapshot.GameMode,
                    "game_mode",
                    "gm",
                    "serv_gm"),
                1,
                4);
            if (!LobbyRoomCatalog.TryGetDefinition(
                    levelId,
                    gameMode,
                    out var mapMaximumPlayers))
            {
                return null;
            }

            var maxPlayers = Math.Clamp(
                ReadInt(
                    parameters,
                    mapMaximumPlayers,
                    "max_players",
                    "serv_max_players"),
                1,
                mapMaximumPlayers);
            var name = Read(
                parameters,
                $"{profile.Name}'s game",
                "game_name",
                "server_name",
                "serv_name",
                "room_name",
                "name");
            var roomId = AllocateCustomRoomId(parameters);

            var room = new RoomSnapshot(
                roomId,
                LimitLength(name, 80),
                HasPassword: password.Length > 0,
                levelId,
                gameMode,
                maxPlayers,
                Array.Empty<string>(),
                OwnerUserId: userId,
                RoundId: 1);
            var entry = new RoomEntry(
                room,
                password.Length > 0 ? HashPassword(password) : null);

            _rooms.Add(roomId, entry);
            return MoveUser(profile, entry);
        }
    }

    private RoomSnapshot MoveUser(PlayerProfile profile, RoomEntry destination)
    {
        var userId = profile.UserId.Trim();
        _selectedRoomIds[userId] = destination.Snapshot.Id;
        return CopyRoom(destination.Snapshot);
    }

    private bool CanEnter(
        RoomEntry entry,
        string userId,
        string publicPlayerId,
        IReadOnlyDictionary<string, string> parameters)
    {
        var room = entry.Snapshot;
        if (!room.PlayerIds.Contains(publicPlayerId, StringComparer.Ordinal) &&
            room.PlayerIds.Count >= room.MaxPlayers)
        {
            return false;
        }

        if (entry.ReplayPending &&
            !entry.ReplayPlayerIds.Contains(publicPlayerId) &&
            !string.Equals(room.OwnerUserId, userId, StringComparison.Ordinal))
        {
            return false;
        }

        if (entry.PasswordHash is null ||
            string.Equals(room.OwnerUserId, userId, StringComparison.Ordinal))
        {
            return true;
        }

        var suppliedPassword = ReadFirstNonEmpty(
            parameters,
            "game_pass",
            "server_pass",
            "serv_server_pass",
            "password");
        return PasswordMatches(suppliedPassword, entry.PasswordHash);
    }

    public RoomSnapshot? ConfirmPresence(
        PlayerProfile profile,
        string roomId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var userId = NormalizeUserId(profile.UserId);
        var normalizedRoomId = NormalizeRoomId(roomId);
        if (userId is null || normalizedRoomId is null)
        {
            return null;
        }

        lock (_gate)
        {
            PruneExpiredReplayRooms();
            if (!_selectedRoomIds.TryGetValue(userId, out var selectedRoomId) ||
                !string.Equals(
                    selectedRoomId,
                    normalizedRoomId,
                    StringComparison.Ordinal) ||
                !_rooms.TryGetValue(normalizedRoomId, out var room))
            {
                return null;
            }

            var publicPlayerId = profile.Id;
            if (!room.Snapshot.PlayerIds.Contains(
                    publicPlayerId,
                    StringComparer.Ordinal))
            {
                if (room.Snapshot.PlayerIds.Count >= room.Snapshot.MaxPlayers)
                {
                    return null;
                }

                room.Snapshot = room.Snapshot with
                {
                    PlayerIds =
                    [
                        .. room.Snapshot.PlayerIds,
                        publicPlayerId
                    ]
                };
            }

            if (room.ReplayPending)
            {
                room.ReplayPending = false;
                room.ReplayPlayerIds.Clear();
            }

            return CopyRoom(room.Snapshot);
        }
    }

    public void PreserveCompletedRoundForReplay(string roomId)
    {
        var normalizedRoomId = NormalizeRoomId(roomId);
        if (normalizedRoomId is null ||
            !IsCustomRoom(normalizedRoomId))
        {
            return;
        }

        lock (_gate)
        {
            PruneExpiredReplayRooms();
            if (!_rooms.TryGetValue(normalizedRoomId, out var room) ||
                room.ReplayPending)
            {
                return;
            }

            room.ReplayPending = true;
            room.ReplayExpiresAtUtc =
                DateTimeOffset.UtcNow + _postMatchReplayRetention;
            room.ReplayPlayerIds.Clear();
            room.ReplayPlayerIds.UnionWith(room.Snapshot.PlayerIds);
            room.Snapshot = room.Snapshot with
            {
                RoundId = room.Snapshot.RoundId == int.MaxValue
                    ? 1
                    : room.Snapshot.RoundId + 1
            };
        }
    }

    public void Leave(
        PlayerProfile profile,
        string roomId)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var normalizedRoomId = NormalizeRoomId(roomId);
        if (normalizedRoomId is null)
        {
            return;
        }

        lock (_gate)
        {
            PruneExpiredReplayRooms();
            if (!_rooms.TryGetValue(normalizedRoomId, out var room))
            {
                return;
            }

            room.Snapshot = room.Snapshot with
            {
                PlayerIds = room.Snapshot.PlayerIds
                    .Where(id => !string.Equals(
                        id,
                        profile.Id,
                        StringComparison.Ordinal))
                    .ToArray()
            };
            if (IsCustomRoom(normalizedRoomId) &&
                room.Snapshot.PlayerIds.Count == 0 &&
                !room.ReplayPending)
            {
                RemoveRoom(normalizedRoomId);
            }
        }
    }

    private void PruneExpiredReplayRooms()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var roomId in _rooms.Values
                     .Where(entry =>
                         entry.ReplayPending &&
                         entry.ReplayExpiresAtUtc <= now)
                     .Select(entry => entry.Snapshot.Id)
                     .ToArray())
        {
            RemoveRoom(roomId);
        }
    }

    private void RemoveRoom(string roomId)
    {
        _rooms.Remove(roomId);
        foreach (var userId in _selectedRoomIds
                     .Where(pair => string.Equals(
                         pair.Value,
                         roomId,
                         StringComparison.Ordinal))
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _selectedRoomIds.Remove(userId);
        }
    }

    private RoomEntry GetSelectedEntry(string userId) =>
        _selectedRoomIds.TryGetValue(userId, out var roomId) &&
        _rooms.TryGetValue(roomId, out var selected)
            ? selected
            : _rooms[_defaultRoomId];

    private string AllocateCustomRoomId(IReadOnlyDictionary<string, string> parameters)
    {
        var requestedId = NormalizeRoomId(Read(
            parameters,
            string.Empty,
            "game_id",
            "room_id",
            "id"));
        if (requestedId is not null &&
            NumericRoomId(requestedId) >= FirstCustomRoomId &&
            !_rooms.ContainsKey(requestedId))
        {
            _nextCustomRoomId = Math.Max(_nextCustomRoomId, NumericRoomId(requestedId) + 1);
            return requestedId;
        }

        while (_rooms.ContainsKey(_nextCustomRoomId.ToString(CultureInfo.InvariantCulture)))
        {
            _nextCustomRoomId++;
        }

        return (_nextCustomRoomId++).ToString(CultureInfo.InvariantCulture);
    }

    private static string? NormalizeUserId(string? userId) =>
        string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();

    private static string? NormalizeRoomId(string? roomId) =>
        int.TryParse(
            roomId?.Trim(),
            NumberStyles.None,
        CultureInfo.InvariantCulture,
        out var numericId) &&
        numericId > 0
            ? (numericId < 1024
                ? checked(numericId + 1024)
                : numericId).ToString(CultureInfo.InvariantCulture)
            : null;

    private static int NumericRoomId(string roomId) =>
        int.TryParse(
            roomId,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var numericId)
            ? numericId
            : int.MaxValue;

    private static bool IsCustomRoom(string roomId) =>
        NumericRoomId(roomId) >= FirstCustomRoomId;

    private static RoomSnapshot CopyRoom(RoomSnapshot room) =>
        room with { PlayerIds = room.PlayerIds.ToArray() };

    private static string Read(
        IReadOnlyDictionary<string, string> parameters,
        string fallback,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (parameters.TryGetValue(name, out var value) &&
                !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return fallback;
    }

    private static string ReadAllowEmpty(
        IReadOnlyDictionary<string, string> parameters,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (parameters.TryGetValue(name, out var value))
            {
                return value?.Trim() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static string ReadFirstNonEmpty(
        IReadOnlyDictionary<string, string> parameters,
        params string[] names)
    {
        foreach (var name in names)
        {
            if (parameters.TryGetValue(name, out var value) &&
                !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private static int ReadInt(
        IReadOnlyDictionary<string, string> parameters,
        int fallback,
        params string[] names) =>
        int.TryParse(
            Read(parameters, string.Empty, names),
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : fallback;

    private static byte[] HashPassword(string password) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(password));

    private static bool PasswordMatches(string password, byte[] expectedHash) =>
        CryptographicOperations.FixedTimeEquals(HashPassword(password), expectedHash);

    private static string LimitLength(string value, int maximumLength) =>
        value.Length <= maximumLength ? value : value[..maximumLength];

    private sealed class RoomEntry(RoomSnapshot snapshot, byte[]? passwordHash)
    {
        public RoomSnapshot Snapshot { get; set; } = snapshot;

        public byte[]? PasswordHash { get; } = passwordHash;

        public bool ReplayPending { get; set; }

        public DateTimeOffset ReplayExpiresAtUtc { get; set; }

        public HashSet<string> ReplayPlayerIds { get; } =
            new(StringComparer.Ordinal);
    }
}
