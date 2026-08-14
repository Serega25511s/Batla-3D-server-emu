using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private readonly Dictionary<string, KothRoomState> _kothRuntimes =
        new(StringComparer.Ordinal);

    private KothOptions _kothOptions => options.Gameplay.Koth;

    private void TickKoth(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var activeRooms = _sessions.Values
            .Where(session =>
                session.IsInGame &&
                session.GameMode == 4)
            .GroupBy(session => session.RoomId, StringComparer.Ordinal)
            .ToArray();
        var activeRoomIds = activeRooms
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var staleRoomId in _kothRuntimes.Keys
                     .Where(roomId => !activeRoomIds.Contains(roomId))
                     .ToArray())
        {
            _kothRuntimes.Remove(staleRoomId);
        }

        foreach (var room in activeRooms)
        {
            var participants = room
                .OrderBy(session => session.NetworkId)
                .ToArray();
            var sample = participants[0];
            if (!LevelKothCatalog.TryGet(
                    sample.LevelId,
                    out var controlPoint) ||
                !TryGetRoomRuntime(sample.RoomId, out var roomRuntime) ||
                roomRuntime.MatchEnded)
            {
                continue;
            }

            if (!_kothRuntimes.TryGetValue(
                    sample.RoomId,
                    out var kothRuntime))
            {
                var matchStartedAt = roomRuntime.MatchStarted
                    ? roomRuntime.MatchStartedAtServerSeconds
                    : now;
                kothRuntime = new KothRoomState(
                    controlPoint,
                    matchStartedAt + _kothOptions.ActivationDelaySeconds,
                    now);
                _kothRuntimes.Add(sample.RoomId, kothRuntime);
            }

            if (now - kothRuntime.LastTickAtServerSeconds <
                _kothOptions.TickIntervalSeconds)
            {
                continue;
            }

            var elapsedSeconds = Math.Clamp(
                now - kothRuntime.LastTickAtServerSeconds,
                0d,
                0.25d);
            kothRuntime.LastTickAtServerSeconds = now;

            if (!kothRuntime.Activated)
            {
                if (now < kothRuntime.ActivatesAtServerSeconds)
                {
                    continue;
                }

                kothRuntime.Activated = true;
                kothRuntime.Value = 0f;
                BroadcastKothState(
                    server,
                    sample.RoomId,
                    kothRuntime,
                    now,
                    force: true);
                continue;
            }

            var (bluePlayers, redPlayers) = CountKothOccupants(
                kothRuntime,
                participants,
                now);
            AdvanceKothCapture(
                kothRuntime,
                bluePlayers,
                redPlayers,
                elapsedSeconds,
                now);
            var scoreChanged = AdvanceKothScore(
                kothRuntime,
                roomRuntime,
                bluePlayers,
                redPlayers,
                elapsedSeconds);

            if (!float.IsFinite(kothRuntime.LastBroadcastValue) ||
                MathF.Abs(
                    kothRuntime.Value -
                    kothRuntime.LastBroadcastValue) > 0.00001f)
            {
                BroadcastKothState(
                    server,
                    sample.RoomId,
                    kothRuntime,
                    now,
                    force: false);
            }

            if (scoreChanged)
            {
                BroadcastUsersStats(server, sample.RoomId);
            }

            if (roomRuntime.BlueScore >= _kothOptions.ScoreLimit ||
                roomRuntime.RedScore >= _kothOptions.ScoreLimit)
            {
                if (!float.IsFinite(kothRuntime.LastBroadcastValue) ||
                    MathF.Abs(
                        kothRuntime.Value -
                        kothRuntime.LastBroadcastValue) > 0.00001f)
                {
                    BroadcastKothState(
                        server,
                        sample.RoomId,
                        kothRuntime,
                        now,
                        force: true);
                }

                EndKothMatch(server, roomRuntime, now);
            }
        }
    }

    private void SendCurrentKothState(
        NetServer server,
        NetConnection connection,
        PlayerSession session)
    {
        if (session.GameMode != 4 ||
            !_kothRuntimes.TryGetValue(
                session.RoomId,
                out var runtime) ||
            !runtime.Activated)
        {
            return;
        }

        SendKothState(server, connection, runtime.Value);
    }

    private void CleanupKothRoom(string roomId)
    {
        if (!string.IsNullOrWhiteSpace(roomId))
        {
            _kothRuntimes.Remove(roomId);
        }
    }

    private void CleanupKothRuntimes() => _kothRuntimes.Clear();

    private void FlushKothStateBeforeMatchEnd(
        NetServer server,
        RoomRuntime roomRuntime,
        double now)
    {
        if (roomRuntime.GameMode != 4 ||
            !_kothRuntimes.TryGetValue(
                roomRuntime.RoomId,
                out var kothRuntime) ||
            !kothRuntime.Activated ||
            (float.IsFinite(kothRuntime.LastBroadcastValue) &&
             MathF.Abs(
                 kothRuntime.Value -
                 kothRuntime.LastBroadcastValue) <= 0.00001f))
        {
            return;
        }

        BroadcastKothState(
            server,
            roomRuntime.RoomId,
            kothRuntime,
            now,
            force: true);
    }

    private (int BluePlayers, int RedPlayers) CountKothOccupants(
        KothRoomState runtime,
        IReadOnlyList<PlayerSession> participants,
        double now)
    {
        var radiusSquared =
            _kothOptions.CaptureRadius * _kothOptions.CaptureRadius;
        var bluePlayers = 0;
        var redPlayers = 0;

        foreach (var participant in participants)
        {
            if (participant.IsDead ||
                participant.Team is not (1 or 2) ||
                participant.PositionX is not { } positionX ||
                participant.PositionY is not { } positionY ||
                participant.PositionZ is not { } positionZ ||
                !float.IsFinite(positionX) ||
                !float.IsFinite(positionY) ||
                !float.IsFinite(positionZ) ||
                !participant.HasAcceptedMovementBaseline ||
                now - participant.LastAcceptedPoseAtServerSeconds >
                _kothOptions.PoseFreshnessSeconds)
            {
                continue;
            }

            var offsetX = positionX - runtime.ControlPoint.X;
            var offsetY = positionY - runtime.ControlPoint.Y;
            var offsetZ = positionZ - runtime.ControlPoint.Z;
            if (MathF.Abs(offsetY) > _kothOptions.VerticalTolerance ||
                offsetX * offsetX + offsetZ * offsetZ > radiusSquared)
            {
                continue;
            }

            if (participant.Team == 1)
            {
                bluePlayers++;
            }
            else
            {
                redPlayers++;
            }
        }

        return (bluePlayers, redPlayers);
    }

    private void AdvanceKothCapture(
        KothRoomState runtime,
        int bluePlayers,
        int redPlayers,
        double elapsedSeconds,
        double now)
    {
        if (bluePlayers > 0 && redPlayers == 0)
        {
            runtime.EmptySinceServerSeconds = 0d;
            runtime.Value = MoveKothValue(
                runtime.Value,
                -_kothOptions.ControlValue,
                CaptureStep(bluePlayers, elapsedSeconds));
            return;
        }

        if (redPlayers > 0 && bluePlayers == 0)
        {
            runtime.EmptySinceServerSeconds = 0d;
            runtime.Value = MoveKothValue(
                runtime.Value,
                _kothOptions.ControlValue,
                CaptureStep(redPlayers, elapsedSeconds));
            return;
        }

        if (bluePlayers > 0 && redPlayers > 0)
        {
            runtime.EmptySinceServerSeconds = 0d;
            return;
        }

        if (MathF.Abs(runtime.Value) > 1f ||
            runtime.Value == 0f)
        {
            runtime.EmptySinceServerSeconds = 0d;
            return;
        }

        if (runtime.EmptySinceServerSeconds <= 0d)
        {
            runtime.EmptySinceServerSeconds = now;
            return;
        }

        if (now - runtime.EmptySinceServerSeconds <
            _kothOptions.EmptyDecayDelaySeconds)
        {
            return;
        }

        var decayStep =
            elapsedSeconds /
            _kothOptions.CaptureSeconds *
            _kothOptions.ControlValue *
            _kothOptions.EmptyDecayMultiplier;
        runtime.Value = MoveKothValue(
            runtime.Value,
            0f,
            decayStep);
    }

    private double CaptureStep(
        int playerCount,
        double elapsedSeconds)
    {
        var multiplier = Math.Min(
            _kothOptions.MaximumCaptureMultiplier,
            1d +
            Math.Max(0, playerCount - 1) *
            _kothOptions.ExtraPlayerCaptureMultiplier);
        return elapsedSeconds /
               _kothOptions.CaptureSeconds *
               _kothOptions.ControlValue *
               multiplier;
    }

    private bool AdvanceKothScore(
        KothRoomState runtime,
        RoomRuntime roomRuntime,
        int bluePlayers,
        int redPlayers,
        double elapsedSeconds)
    {
        var controllingTeam = runtime.Value < -1f
            ? (byte)1
            : runtime.Value > 1f
                ? (byte)2
                : (byte)0;
        if (controllingTeam == 0)
        {
            runtime.ScoringTeam = 0;
            runtime.ScoreAccumulatorSeconds = 0d;
            return false;
        }

        if (runtime.ScoringTeam != controllingTeam)
        {
            runtime.ScoringTeam = controllingTeam;
            runtime.ScoreAccumulatorSeconds = 0d;
        }

        var enemyPresent = controllingTeam == 1
            ? redPlayers > 0
            : bluePlayers > 0;
        if (enemyPresent)
        {
            return false;
        }

        runtime.ScoreAccumulatorSeconds += elapsedSeconds;
        var scoreChanged = false;
        while (runtime.ScoreAccumulatorSeconds >=
               _kothOptions.ScoreIntervalSeconds)
        {
            runtime.ScoreAccumulatorSeconds -=
                _kothOptions.ScoreIntervalSeconds;
            if (controllingTeam == 1)
            {
                if (roomRuntime.BlueScore >= _kothOptions.ScoreLimit)
                {
                    break;
                }

                roomRuntime.BlueScore++;
            }
            else
            {
                if (roomRuntime.RedScore >= _kothOptions.ScoreLimit)
                {
                    break;
                }

                roomRuntime.RedScore++;
            }

            scoreChanged = true;
        }

        return scoreChanged;
    }

    private void BroadcastKothState(
        NetServer server,
        string roomId,
        KothRoomState runtime,
        double now,
        bool force)
    {
        if (!force &&
            now - runtime.LastBroadcastAtServerSeconds <
            _kothOptions.StateBroadcastIntervalSeconds)
        {
            return;
        }

        runtime.LastBroadcastAtServerSeconds = now;
        runtime.LastBroadcastValue = runtime.Value;
        foreach (var recipient in _sessions
                     .Where(pair =>
                         pair.Value.IsInGame &&
                         string.Equals(
                             pair.Value.RoomId,
                             roomId,
                             StringComparison.Ordinal))
                     .Select(pair => pair.Key))
        {
            SendKothState(server, recipient, runtime.Value);
        }
    }

    private static void SendKothState(
        NetServer server,
        NetConnection connection,
        float value)
    {
        var outgoing = server.CreateMessage(5);
        outgoing.Write((byte)NetFlag.UpdateKoth);
        outgoing.Write(value);
        server.SendMessage(
            outgoing,
            connection,
            NetDeliveryMethod.ReliableOrdered,
            0);
    }

    private void EndKothMatch(
        NetServer server,
        RoomRuntime roomRuntime,
        double now)
    {
        if (roomRuntime.MatchEnded)
        {
            return;
        }

        var participants = _sessions
            .Where(pair =>
                pair.Value.IsInGame &&
                string.Equals(
                    pair.Value.RoomId,
                    roomRuntime.RoomId,
                    StringComparison.Ordinal))
            .ToArray();
        if (participants.Length == 0)
        {
            return;
        }

        roomRuntime.MatchEnded = true;
        roomRuntime.MatchDisconnectAtServerSeconds =
            now + options.EndGameDisconnectDelaySeconds;
        state.PreserveCompletedRoomForReplay(roomRuntime.RoomId);
        PersistCombatResults(
            roomRuntime,
            participants.Select(pair => pair.Value).ToArray());
        logger.LogInformation(
            "Ended KOTH match for room {RoomId} at score {BlueScore}:{RedScore}; " +
            "disconnecting clients in {DelaySeconds:F1}s",
            roomRuntime.RoomId,
            roomRuntime.BlueScore,
            roomRuntime.RedScore,
            options.EndGameDisconnectDelaySeconds);

        TickMatch(server, roomRuntime);
    }

    private static float MoveKothValue(
        float current,
        float target,
        double maximumDelta)
    {
        if (maximumDelta <= 0d || current == target)
        {
            return current;
        }

        var delta = target - current;
        if (Math.Abs(delta) <= maximumDelta)
        {
            return target;
        }

        return current + MathF.CopySign(
            (float)maximumDelta,
            delta);
    }

    private sealed class KothRoomState(
        KothControlPoint controlPoint,
        double activatesAtServerSeconds,
        double now)
    {
        public KothControlPoint ControlPoint { get; } = controlPoint;

        public double ActivatesAtServerSeconds { get; } =
            activatesAtServerSeconds;

        public double LastTickAtServerSeconds { get; set; } = now;

        public double LastBroadcastAtServerSeconds { get; set; }

        public float LastBroadcastValue { get; set; } = float.NaN;

        public double EmptySinceServerSeconds { get; set; }

        public double ScoreAccumulatorSeconds { get; set; }

        public float Value { get; set; }

        public byte ScoringTeam { get; set; }

        public bool Activated { get; set; }
    }

}
