using System.Globalization;
using System.Security.Cryptography;
using Batla.Server.Contracts;
using Batla.Server.Models;

namespace Batla.Server.Services;

public sealed class AdmissionTokenService : IAdmissionTokenService
{
    private const int TokenByteCount = 32;

    private readonly object _gate = new();
    private readonly TimeSpan _lifetime;
    private readonly TimeSpan _reconnectWindow;
    private readonly Dictionary<string, PendingCentralAdmission> _centralAdmissions =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, GameAdmission> _gameAdmissions =
        new(StringComparer.Ordinal);

    public AdmissionTokenService(BatlaServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _lifetime = TimeSpan.FromSeconds(
            options.Authentication.AdmissionLifetimeSeconds);
        _reconnectWindow = TimeSpan.FromSeconds(
            options.Authentication.AdmissionReconnectWindowSeconds);
    }

    public CentralRoomAdmission IssueCentral(
        PlayerProfile profile,
        RoomSnapshot room)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(room);

        var userId = NormalizeRequired(profile.UserId, nameof(profile.UserId));
        var roomId = NormalizeRequired(room.Id, nameof(room.Id));
        if (!long.TryParse(
                profile.Id,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var internalUserId) ||
            internalUserId <= 0)
        {
            throw new ArgumentException(
                "The profile internal ID must be a positive Int64 value.",
                nameof(profile));
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            RemoveExpired(now);
            RemovePendingForUser(userId);

            var signature = CreateUniqueToken(_centralAdmissions);
            var admission = new CentralRoomAdmission(
                signature,
                userId,
                roomId,
                now.Add(_lifetime));
            _centralAdmissions.Add(
                signature,
                new PendingCentralAdmission(admission, internalUserId));
            return admission;
        }
    }

    public GameAdmission? Exchange(
        string? userId,
        string? roomId,
        string? centralSignature)
    {
        var normalizedUserId = NormalizeOptional(userId);
        var normalizedRoomId = NormalizeOptional(roomId);
        if (normalizedUserId is null ||
            normalizedRoomId is null ||
            string.IsNullOrEmpty(centralSignature))
        {
            return null;
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            RemoveExpired(now);

            if (!_centralAdmissions.TryGetValue(
                    centralSignature,
                    out var pending) ||
                !string.Equals(
                    pending.Admission.UserId,
                    normalizedUserId,
                    StringComparison.Ordinal) ||
                !string.Equals(
                    pending.Admission.RoomId,
                    normalizedRoomId,
                    StringComparison.Ordinal) ||
                !SecretEquals(
                    pending.Admission.Signature,
                    centralSignature))
            {
                return null;
            }

            _centralAdmissions.Remove(centralSignature);

            var token = CreateUniqueToken(_gameAdmissions);
            var gameAdmission = new GameAdmission(
                token,
                pending.Admission.Signature,
                pending.Admission.UserId,
                pending.InternalUserId,
                pending.Admission.RoomId,
                now.Add(_lifetime));
            _gameAdmissions.Add(token, gameAdmission);
            return gameAdmission;
        }
    }

    public GameAdmission? Consume(
        long internalUserId,
        string? userId,
        string? centralSignature,
        string? gameToken)
    {
        var normalizedUserId = NormalizeOptional(userId);
        if (internalUserId <= 0 ||
            normalizedUserId is null ||
            string.IsNullOrEmpty(centralSignature) ||
            string.IsNullOrEmpty(gameToken))
        {
            return null;
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            RemoveExpired(now);

            if (!_gameAdmissions.TryGetValue(gameToken, out var admission) ||
                admission.InternalUserId != internalUserId ||
                !string.Equals(
                    admission.UserId,
                    normalizedUserId,
                    StringComparison.Ordinal) ||
                !SecretEquals(admission.Signature, centralSignature) ||
                !SecretEquals(admission.Token, gameToken))
            {
                return null;
            }

            var renewed = admission with
            {
                ExpiresAt = now.Add(_reconnectWindow)
            };
            _gameAdmissions[gameToken] = renewed;
            return renewed;
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (var signature in _centralAdmissions
                     .Where(pair => pair.Value.Admission.ExpiresAt <= now)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _centralAdmissions.Remove(signature);
        }

        foreach (var token in _gameAdmissions
                     .Where(pair => pair.Value.ExpiresAt <= now)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _gameAdmissions.Remove(token);
        }
    }

    private void RemovePendingForUser(string userId)
    {
        foreach (var signature in _centralAdmissions
                     .Where(pair => string.Equals(
                         pair.Value.Admission.UserId,
                         userId,
                         StringComparison.Ordinal))
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _centralAdmissions.Remove(signature);
        }

        foreach (var token in _gameAdmissions
                     .Where(pair => string.Equals(
                         pair.Value.UserId,
                         userId,
                         StringComparison.Ordinal))
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            _gameAdmissions.Remove(token);
        }
    }

    private static string CreateUniqueToken<T>(
        IReadOnlyDictionary<string, T> existingTokens)
    {
        while (true)
        {
            var token = Convert.ToBase64String(
                    RandomNumberGenerator.GetBytes(TokenByteCount))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            if (!existingTokens.ContainsKey(token))
            {
                return token;
            }
        }
    }

    private static bool SecretEquals(string expected, string supplied)
    {
        var expectedBytes = System.Text.Encoding.UTF8.GetBytes(expected);
        var suppliedBytes = System.Text.Encoding.UTF8.GetBytes(supplied);
        return expectedBytes.Length == suppliedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(
                   expectedBytes,
                   suppliedBytes);
    }

    private static string NormalizeRequired(string? value, string parameterName) =>
        NormalizeOptional(value) ??
        throw new ArgumentException("The value cannot be empty.", parameterName);

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private sealed record PendingCentralAdmission(
        CentralRoomAdmission Admission,
        long InternalUserId);
}
