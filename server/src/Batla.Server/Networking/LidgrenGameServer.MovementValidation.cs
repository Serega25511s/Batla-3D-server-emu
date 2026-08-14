using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private PlayerSession ResetMovementValidation(
        PlayerSession session,
        double? trustedMovementTickOffsetSeconds = null,
        bool trustedMovementTickOffsetConfirmed = false)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        var preservedOffset =
            trustedMovementTickOffsetSeconds is { } trustedOffset &&
            double.IsFinite(trustedOffset)
                ? trustedOffset
                : (double?)null;
        if (trustedMovementTickOffsetSeconds.HasValue &&
            !preservedOffset.HasValue)
        {
            logger.LogWarning(
                "Discarding non-finite trusted movement clock offset for {Name}",
                session.DisplayName);
        }

        var hasKnownPosition =
            session.PositionX.HasValue &&
            session.PositionY.HasValue &&
            session.PositionZ.HasValue;
        session.PoseHistory.Clear();
        if (session.PositionX is { } positionX &&
            session.PositionY is { } positionY &&
            session.PositionZ is { } positionZ)
        {
            session.PoseHistory.Add(
                GetRawMovementTick(session, preservedOffset),
                new WireVector3(positionX, positionY, positionZ),
                options.Gameplay.CombatValidation.PoseHistorySeconds);
        }

        var keepReanchorRun =
            preservedOffset.HasValue && trustedMovementTickOffsetConfirmed;
        return session with
        {
            LastClientTick = -1,
            LastInputState = 0,
            LastViewX = 0f,
            LastViewY = 0f,
            LastViewZ = 0f,
            HasAcceptedMovementBaseline = hasKnownPosition,
            MovementTickOffsetSeconds = preservedOffset,
            MovementTickOffsetConfirmed =
                preservedOffset.HasValue &&
                trustedMovementTickOffsetConfirmed,
            LastAcceptedPoseAtServerSeconds =
                hasKnownPosition ? now : 0d,
            ConsecutiveMovementViolations = 0,
            LastOwnerResyncAtServerSeconds = 0d,
            ReanchorCandidateCount = keepReanchorRun
                ? session.ReanchorCandidateCount
                : 0,
            ReanchorCandidateFirstSeconds = keepReanchorRun
                ? session.ReanchorCandidateFirstSeconds
                : 0d,
            ReanchorCandidateLastSeconds = keepReanchorRun
                ? session.ReanchorCandidateLastSeconds
                : 0d
        };
    }

    private PlayerSession BindMovementTickOffsetFromEnterToRoomAnchor(
        PlayerSession session,
        RoomRuntime runtime)
    {
        if (session.MovementTickOffsetSeconds is { } existingOffset &&
            double.IsFinite(existingOffset))
        {
            logger.LogDebug(
                "Preserved movement clock offset for {Name}: {Offset:F3}s",
                session.DisplayName,
                existingOffset);
            return session;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        if (session.EnterToRoomClockSeedSeconds is not { } clockSeed ||
            session.EnterToRoomClockSentAtServerSeconds is not { } sentAt ||
            !double.IsFinite(clockSeed) ||
            !double.IsFinite(sentAt) ||
            !double.IsFinite(now) ||
            !runtime.MatchStarted ||
            !double.IsFinite(runtime.MatchStartedAtServerSeconds))
        {
            logger.LogWarning(
                "Could not prebind movement clock for {Name}: " +
                "EnterToRoom anchor or match clock is unavailable; " +
                "falling back to validated first-pose binding",
                session.DisplayName);
            return session;
        }

        var elapsedSinceSeed = now - sentAt;
        var currentMatchClock = now - runtime.MatchStartedAtServerSeconds;
        if (!double.IsFinite(elapsedSinceSeed) ||
            elapsedSinceSeed < 0d ||
            !double.IsFinite(currentMatchClock) ||
            currentMatchClock < 0d)
        {
            logger.LogWarning(
                "Could not prebind movement clock for {Name}: invalid " +
                "anchor elapsed {Elapsed:F3}s or match clock {MatchClock:F3}s; " +
                "falling back to validated first-pose binding",
                session.DisplayName,
                elapsedSinceSeed,
                currentMatchClock);
            return session;
        }

        var expectedClientClock = clockSeed + elapsedSinceSeed;
        var offset = expectedClientClock - currentMatchClock;
        if (!double.IsFinite(expectedClientClock) ||
            !double.IsFinite(offset))
        {
            logger.LogWarning(
                "Could not prebind movement clock for {Name}: derived clock " +
                "values are non-finite; falling back to validated first-pose binding",
                session.DisplayName);
            return session;
        }

        logger.LogInformation(
            "Provisionally bound movement clock for {Name}: seed {Seed:F3}s, " +
            "load elapsed {Elapsed:F3}s, match clock {MatchClock:F3}s, " +
            "offset {Offset:F3}s",
            session.DisplayName,
            clockSeed,
            elapsedSinceSeed,
            currentMatchClock,
            offset);
        session = session with
        {
            MovementTickOffsetSeconds = offset,
            MovementTickOffsetConfirmed = false
        };
        ReseedMovementPoseHistory(session, offset);
        return session;
    }

    private bool TryValidateMovementSnapshotTimeline(
        PlayerSession session,
        UserSnapshotMessage snapshot,
        double currentMatchTime,
        out double? pendingOffsetSeconds)
    {
        pendingOffsetSeconds = null;
        var validation = options.Gameplay.CombatValidation;
        var snapshotTime = snapshot.Tick / 20d;
        if (snapshot.Tick < 0 ||
            !double.IsFinite(snapshotTime) ||
            !double.IsFinite(currentMatchTime))
        {
            return false;
        }

        double alignedSnapshotTime;
        if (session.MovementTickOffsetSeconds is { } boundOffset &&
            session.MovementTickOffsetConfirmed)
        {
            if (!double.IsFinite(boundOffset))
            {
                return false;
            }

            if (snapshot.Position.HasValue)
            {
                var trackedCandidate = snapshotTime - currentMatchTime;
                if (double.IsFinite(trackedCandidate))
                {
                    pendingOffsetSeconds = trackedCandidate;
                }
            }

            alignedSnapshotTime = snapshotTime - boundOffset;
        }
        else if (snapshot.Position.HasValue)
        {
            var candidateOffset = snapshotTime - currentMatchTime;
            if (!double.IsFinite(candidateOffset))
            {
                return false;
            }

            var isNormalFallbackCandidate =
                Math.Abs(candidateOffset) <=
                validation.MaximumSnapshotAgeSeconds;
            var isNearProvisionalAnchor =
                session.MovementTickOffsetSeconds is { } provisionalOffset &&
                double.IsFinite(provisionalOffset) &&
                Math.Abs(candidateOffset - provisionalOffset) <=
                validation.MaximumSnapshotAgeSeconds;
            if (!isNormalFallbackCandidate &&
                !isNearProvisionalAnchor)
            {
                return false;
            }

            pendingOffsetSeconds = candidateOffset;
            alignedSnapshotTime = currentMatchTime;
        }
        else if (session.MovementTickOffsetSeconds is { } provisionalOffset)
        {
            if (!double.IsFinite(provisionalOffset))
            {
                return false;
            }

            alignedSnapshotTime = snapshotTime - provisionalOffset;
        }
        else
        {
            alignedSnapshotTime = snapshotTime;
        }

        return alignedSnapshotTime >=
                   currentMatchTime -
                   validation.MaximumSnapshotAgeSeconds &&
               alignedSnapshotTime <=
                   currentMatchTime +
                   validation.MaximumSnapshotFutureLeadSeconds;
    }

    private PlayerSession BindMovementTickOffset(
        PlayerSession session,
        double? pendingOffsetSeconds)
    {
        if (pendingOffsetSeconds is not { } offset ||
            !double.IsFinite(offset))
        {
            return session;
        }

        if (session.MovementTickOffsetConfirmed &&
            session.MovementTickOffsetSeconds is { } confirmedOffset &&
            double.IsFinite(confirmedOffset))
        {
            _ = TryAccumulateClockReanchorCandidate(
                session,
                offset,
                out session);
            return session;
        }

        session = ClearReanchorCandidates(session) with
        {
            MovementTickOffsetSeconds = offset,
            MovementTickOffsetConfirmed = true
        };
        session.PoseHistory.Clear();
        logger.LogInformation(
            "Confirmed movement clock for {Name}: offset {Offset:F3}s",
            session.DisplayName,
            offset);
        return session;
    }

    private static PlayerSession ClearReanchorCandidates(
        PlayerSession session) =>
        session.ReanchorCandidateCount == 0
            ? session
            : session with
            {
                ReanchorCandidateCount = 0,
                ReanchorCandidateFirstSeconds = 0d,
                ReanchorCandidateLastSeconds = 0d
            };

    private bool TryReanchorMovementClockAfterPause(
        PlayerSession session,
        UserSnapshotMessage snapshot,
        double currentMatchTime,
        out PlayerSession updated)
    {
        updated = session;
        if (!session.MovementTickOffsetConfirmed ||
            session.MovementTickOffsetSeconds is not { } confirmedOffset ||
            !double.IsFinite(confirmedOffset) ||
            !snapshot.Position.HasValue ||
            snapshot.Tick < 0 ||
            !double.IsFinite(currentMatchTime))
        {
            return false;
        }

        var candidate = snapshot.Tick / 20d - currentMatchTime;
        if (!double.IsFinite(candidate))
        {
            return false;
        }

        return TryAccumulateClockReanchorCandidate(
            session,
            candidate,
            out updated);
    }

    private bool TryAccumulateClockReanchorCandidate(
        PlayerSession session,
        double candidate,
        out PlayerSession updated)
    {
        updated = session;
        var validation = options.Gameplay.CombatValidation;
        var requiredCount = validation.ClockPauseReanchorConsecutivePoses;
        if (requiredCount <= 0 ||
            session.MovementTickOffsetSeconds is not { } confirmedOffset ||
            !double.IsFinite(confirmedOffset) ||
            !double.IsFinite(candidate))
        {
            return false;
        }

        var error = candidate - confirmedOffset;
        var armed =
            error < -validation.ClockReanchorErrorThresholdSeconds ||
            error > validation.ClockReanchorFutureErrorThresholdSeconds;
        if (!armed)
        {
            updated = ClearReanchorCandidates(session);
            return false;
        }

        if (session.ReanchorCandidateCount > 0 &&
            Math.Abs(candidate - session.ReanchorCandidateLastSeconds) >
            validation.ClockPauseReanchorMaximumStepSeconds)
        {
            updated = session with
            {
                ReanchorCandidateCount = 1,
                ReanchorCandidateFirstSeconds = candidate,
                ReanchorCandidateLastSeconds = candidate
            };
            return false;
        }

        var first = session.ReanchorCandidateCount > 0
            ? session.ReanchorCandidateFirstSeconds
            : candidate;
        var count = session.ReanchorCandidateCount + 1;
        if (count < requiredCount)
        {
            updated = session with
            {
                ReanchorCandidateCount = count,
                ReanchorCandidateFirstSeconds = first,
                ReanchorCandidateLastSeconds = candidate
            };
            return false;
        }

        var reboundOffset = candidate;
        updated = session with
        {
            MovementTickOffsetSeconds = reboundOffset,
            MovementTickOffsetConfirmed = true,
            ReanchorCandidateCount = 0,
            ReanchorCandidateFirstSeconds = 0d,
            ReanchorCandidateLastSeconds = 0d
        };
        logger.LogInformation(
            "Re-anchored movement clock for {Name} after client clock " +
            "drift/pause: offset {OldOffset:F3}s -> {NewOffset:F3}s over " +
            "{Count} consistent poses",
            session.DisplayName,
            confirmedOffset,
            reboundOffset,
            count);
        return true;
    }

    private int GetRawMovementTick(
        PlayerSession session,
        double? offsetOverride = null)
    {
        var matchTime = (double)GetSessionTime(session);
        var offset = offsetOverride ??
                     session.MovementTickOffsetSeconds ??
                     0d;
        var rawTime =
            double.IsFinite(matchTime) &&
            double.IsFinite(offset)
                ? matchTime + offset
                : 0d;
        if (!double.IsFinite(rawTime) || rawTime <= 0d)
        {
            return 0;
        }

        return rawTime >= int.MaxValue / 20d
            ? int.MaxValue
            : (int)(rawTime * 20d);
    }

    private void ReseedMovementPoseHistory(
        PlayerSession session,
        double offset)
    {
        session.PoseHistory.Clear();
        if (session.PositionX is not { } positionX ||
            session.PositionY is not { } positionY ||
            session.PositionZ is not { } positionZ)
        {
            return;
        }

        session.PoseHistory.Add(
            GetRawMovementTick(session, offset),
            new WireVector3(positionX, positionY, positionZ),
            options.Gameplay.CombatValidation.PoseHistorySeconds);
    }

    private PlayerSession AcceptLegacyMovementSnapshot(
        PlayerSession session,
        UserSnapshotMessage snapshot)
    {
        if (options.Gameplay.CombatValidation.Enabled)
        {
            return session with
            {
                LastClientTick = snapshot.Tick,
                LastInputState = snapshot.InputState,
                LastViewX = snapshot.View.X,
                LastViewY = snapshot.View.Y,
                LastViewZ = snapshot.View.Z,
                ConsecutiveMovementViolations = 0
            };
        }

        session.PoseHistory.Clear();
        return session with
        {
            LastClientTick = snapshot.Tick,
            LastInputState = snapshot.InputState,
            LastViewX = snapshot.View.X,
            LastViewY = snapshot.View.Y,
            LastViewZ = snapshot.View.Z,
            PositionX = null,
            PositionY = null,
            PositionZ = null,
            HasAcceptedMovementBaseline = false,
            LastAcceptedPoseAtServerSeconds = 0d,
            ConsecutiveMovementViolations = 0
        };
    }

    private bool TryAcceptExtendedMovementSnapshot(
        NetServer server,
        NetConnection connection,
        PlayerSession session,
        UserSnapshotMessage snapshot,
        WireVector3 acceptedPosition,
        double now,
        out PlayerSession updated)
    {
        var movement = options.Gameplay.Movement;
        if (!movement.Enabled ||
            !session.HasAcceptedMovementBaseline ||
            session.PositionX is not { } previousX ||
            session.PositionY is not { } previousY ||
            session.PositionZ is not { } previousZ)
        {
            updated = AcceptExtendedMovementSnapshot(
                session,
                snapshot,
                acceptedPosition,
                now);
            return true;
        }

        var elapsed = now - session.LastAcceptedPoseAtServerSeconds;
        if (!double.IsFinite(elapsed) || elapsed < 0d)
        {
            elapsed = 0d;
        }

        elapsed = Math.Min(elapsed, movement.MaxElapsed);
        var allowedDistance = Math.Min(
            movement.HardViolationDistance,
            movement.InstantAllowance +
            movement.NormalHorizontalSpeed * elapsed);
        var allowedVerticalDistance = Math.Min(
            movement.VerticalHardViolationDistance,
            movement.VerticalInstantAllowance +
            movement.NormalVerticalSpeed * elapsed);
        var deltaX = (double)acceptedPosition.X - previousX;
        var deltaY = (double)acceptedPosition.Y - previousY;
        var deltaZ = (double)acceptedPosition.Z - previousZ;
        var horizontalDistance = Math.Sqrt(
            deltaX * deltaX +
            deltaZ * deltaZ);
        var movementPathIsClear =
            !options.Gameplay.CombatValidation.Enabled ||
            ((!options.Gameplay.CombatValidation
                    .EnforceSceneColliderMovement ||
              LevelSceneColliderCatalog.IsSegmentClear(
                  session.LevelId,
                  new WireVector3(previousX, previousY, previousZ),
                  acceptedPosition,
                  options.Gameplay.CombatValidation
                      .SceneColliderEndpointPaddingMeters,
                  layerMask: 1,
                  hitBackfaces: true)) &&
             (!options.Gameplay.CombatValidation
                    .EnforceRecoveredWalkMapMovement ||
              LevelCollisionCatalog.IsSegmentClear(
                  session.LevelId,
                  new WireVector3(previousX, previousY, previousZ),
                  acceptedPosition,
                  options.Gameplay.CombatValidation
                      .LineOfSightSampleStepMeters)));
        if (double.IsFinite(horizontalDistance) &&
            double.IsFinite(deltaY) &&
            horizontalDistance <= allowedDistance &&
            Math.Abs(deltaY) <= allowedVerticalDistance &&
            movementPathIsClear)
        {
            updated = AcceptExtendedMovementSnapshot(
                session,
                snapshot,
                acceptedPosition,
                now);
            return true;
        }

        var violationCount =
            session.ConsecutiveMovementViolations == int.MaxValue
                ? int.MaxValue
                : session.ConsecutiveMovementViolations + 1;
        updated = session with
        {
            LastClientTick = snapshot.Tick,
            ConsecutiveMovementViolations = violationCount
        };

        var cooldownElapsed =
            now - session.LastOwnerResyncAtServerSeconds;
        var cooldownReady =
            session.LastOwnerResyncAtServerSeconds <= 0d ||
            (double.IsFinite(cooldownElapsed) &&
             cooldownElapsed >= movement.OwnerResyncCooldown);
        if (violationCount >= movement.ConsecutiveViolations &&
            cooldownReady)
        {
            updated = updated with
            {
                ConsecutiveMovementViolations = 0,
                LastOwnerResyncAtServerSeconds = now
            };
            SendOwnerMovementResync(server, connection, updated);
        }

        logger.LogDebug(
            "Rejected movement pose from {Name}: {Distance:F2}m " +
            "(limit {Limit:F2}m, path clear {PathClear}, consecutive {Violations})",
            session.DisplayName,
            horizontalDistance,
            allowedDistance,
            movementPathIsClear,
            violationCount);
        return false;
    }

    private static PlayerSession AcceptExtendedMovementSnapshot(
        PlayerSession session,
        UserSnapshotMessage snapshot,
        WireVector3 acceptedPosition,
        double now) =>
        session with
        {
            LastClientTick = snapshot.Tick,
            LastInputState = snapshot.InputState,
            LastViewX = snapshot.View.X,
            LastViewY = snapshot.View.Y,
            LastViewZ = snapshot.View.Z,
            PositionX = acceptedPosition.X,
            PositionY = acceptedPosition.Y,
            PositionZ = acceptedPosition.Z,
            HasAcceptedMovementBaseline = true,
            LastAcceptedPoseAtServerSeconds = now,
            ConsecutiveMovementViolations = 0
        };

    private void SendOwnerMovementResync(
        NetServer server,
        NetConnection connection,
        PlayerSession session)
    {
        if (session.PositionX is not { } positionX ||
            session.PositionY is not { } positionY ||
            session.PositionZ is not { } positionZ)
        {
            return;
        }

        var outgoing = server.CreateMessage(64);
        outgoing.Write((byte)NetFlag.OwnerResync);
        outgoing.Write(session.NetworkId);
        outgoing.Write(GetSessionTime(session));
        outgoing.Write(session.LastClientTick);
        outgoing.Write(session.LastInputState);
        outgoing.Write(session.LastViewX);
        outgoing.Write(session.LastViewY);
        outgoing.Write(session.LastViewZ);
        outgoing.Write(positionX);
        outgoing.Write(positionY);
        outgoing.Write(positionZ);
        outgoing.Write((byte)1);
        outgoing.Write((byte)0);
        outgoing.Write(0f);
        outgoing.Write(0f);
        outgoing.Write(0f);
        outgoing.Write((byte)0);
        outgoing.Write(6f);
        outgoing.Write(0f);
        server.SendMessage(
            outgoing,
            connection,
            NetDeliveryMethod.ReliableOrdered,
            0);
    }
}
