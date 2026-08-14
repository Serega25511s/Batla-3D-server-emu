using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void AuthenticateAndEnter(NetServer server, NetIncomingMessage message)
    {
        var requestedInternalUserId = message.ReadInt64();
        var requestedUserId = message.ReadString();
        var requestedRobotClass = NormalizeRobotClass(message.ReadByte());
        var clientValue1 = message.ReadString();
        var clientValue2 = message.ReadString();
        var centralSignature = message.ReadString();
        var gameToken = message.ReadString();

        var admission = admissions.Consume(
            requestedInternalUserId,
            requestedUserId,
            centralSignature,
            gameToken);
        var legacyCompatibility =
            admission is null &&
            options.Authentication.AllowLegacyStaticAdmission &&
            string.Equals(
                options.Authentication.Mode,
                "Development",
                StringComparison.Ordinal) &&
            string.Equals(
                centralSignature,
                options.SessionToken,
                StringComparison.Ordinal) &&
            string.Equals(
                gameToken,
                options.SessionToken,
                StringComparison.Ordinal);
        if (admission is null && !legacyCompatibility)
        {
            logger.LogWarning(
                "Rejected invalid, expired, or replayed UDP admission from {Endpoint}",
                message.SenderEndPoint);
            message.SenderConnection.Disconnect("Invalid or expired game admission");
            return;
        }

        var profile = state.FindProfile(
            requestedInternalUserId,
            admission?.UserId ?? requestedUserId);
        if (profile is null ||
            !long.TryParse(
                profile.Id,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var internalUserId))
        {
            logger.LogWarning(
                "Rejected UDP admission for an unknown account from {Endpoint}",
                message.SenderEndPoint);
            message.SenderConnection.Disconnect("Unknown Batla account");
            return;
        }

        foreach (var stale in _sessions
                     .Where(pair =>
                         string.Equals(
                             pair.Value.UserId,
                             profile.UserId,
                             StringComparison.Ordinal) &&
                         pair.Key != message.SenderConnection)
                     .ToArray())
        {
            logger.LogInformation(
                "Replacing a stale UDP session for account {AccountId}; the " +
                "reconnecting client keeps the seat",
                profile.Id);
            if (_sessions.TryRemove(stale.Key, out var previous))
            {
                state.LeaveRoom(previous.UserId, previous.RoomId);
                RemoveActorStatuses(previous, server, broadcast: false);
                RemoveOwnedMines(server, stale.Key, previous, broadcast: true);
                if (previous.IsInGame)
                {
                    BroadcastPlayerDisconnect(server, previous);
                }
            }

            stale.Key.Disconnect("Replaced by a newer connection");
        }

        var room = state.GetRoom(profile.UserId);
        if (admission is not null &&
            !string.Equals(room.Id, admission.RoomId, StringComparison.Ordinal))
        {
            logger.LogWarning(
                "Rejected UDP admission for account {AccountId}: selected room changed from {AdmittedRoomId} to {CurrentRoomId}",
                profile.Id,
                admission.RoomId,
                room.Id);
            message.SenderConnection.Disconnect("Room admission no longer matches");
            return;
        }

        var inventory = state.GetRobotInventory(profile.UserId);
        var robotClass = inventory.IsClassUnlocked(requestedRobotClass)
            ? requestedRobotClass
            : (byte)inventory.SelectedClass;
        var sessionStartedAt = _gameClock.Elapsed.TotalSeconds;
        var confirmedRoom = state.ConfirmRoomPresence(
            profile.UserId,
            room.Id);
        if (confirmedRoom is null)
        {
            logger.LogWarning(
                "Rejected UDP admission for account {AccountId}: room {RoomId} became full or was no longer selected",
                profile.Id,
                room.Id);
            message.SenderConnection.Disconnect(
                "Room is full or no longer selected");
            return;
        }

        room = confirmedRoom;
        var activeUpgradeIds = inventory.WeaponUpgrades
            .Where(upgrade => upgrade.Active)
            .Select(upgrade => upgrade.Id)
            .ToHashSet();
        var session = new PlayerSession(
            Interlocked.Increment(ref _nextNetworkId),
            internalUserId,
            profile.UserId,
            profile.Name,
            robotClass,
            Team: 0,
            room.Id,
            room.LevelId,
            room.GameMode,
            clientValue1,
            clientValue2,
            centralSignature,
            sessionStartedAt,
            LastClientTick: -1,
            LastInputState: 0,
            Health: 100,
            Armor: 100,
            SpecialEnergy: GetInitialSpecialEnergy(profile.UserId, robotClass),
            OwnedWeapons: new HashSet<byte> { 1 });
        session = session with
        {
            CurrentWeapon = 1,
            CurrentShootingState = 0,
            WeaponAmmo = WeaponAmmoCatalog.CreateStarterAmmo(),
            GrenadeAmmo = CreateInitialGrenadeAmmo(profile.UserId),
            WeaponProfiles = WeaponConfigurationSelector.SelectProfiles(
                robotClass,
                inventory.OwnedWeapons,
                activeUpgradeIds),
            ActiveUpgradeIds = activeUpgradeIds,
            ActiveShots = new Dictionary<string, ActiveShot>(StringComparer.Ordinal)
        };
        _sessions[message.SenderConnection] = session;

        EnsurePickables(room.Id, room.LevelId, room.GameMode);
        var enterToRoomClockSentAtServerSeconds =
            _gameClock.Elapsed.TotalSeconds;
        var serverTime = GetSessionTime(
            session,
            enterToRoomClockSentAtServerSeconds);
        session = session with
        {
            EnterToRoomClockSeedSeconds = serverTime,
            EnterToRoomClockSentAtServerSeconds =
                enterToRoomClockSentAtServerSeconds
        };
        _sessions[message.SenderConnection] = session;
        SendEnterToRoom(server, message.SenderConnection, session, serverTime);
        SendUserShortInfo(server, message.SenderConnection, session);
        SendRoomUserShortInfo(server, message.SenderConnection, session);
        SendUsersStats(server, message.SenderConnection, session, room.GameMode, serverTime);
        SendPlayerInvitation(server, message.SenderConnection, session);
        logger.LogDebug(
            "Sent EnterToRoom clock anchor to {Name}: seed {Seed:F3}s " +
            "at server clock {SentAt:F3}s",
            session.DisplayName,
            serverTime,
            enterToRoomClockSentAtServerSeconds);

        logger.LogInformation(
            "Authenticated UDP player {Name} (account {AccountId}), network id {NetworkId}, room {RoomId}, class {RobotClass}{CompatibilitySuffix}",
            session.DisplayName,
            session.InternalUserId,
            session.NetworkId,
            session.RoomId,
            session.RobotClass,
            legacyCompatibility ? " (legacy development admission)" : string.Empty);
    }

    private void EnterGame(NetServer server, NetIncomingMessage message)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            logger.LogWarning("Ignoring enter-game before UDP authentication from {Endpoint}", message.SenderEndPoint);
            return;
        }

        var requestedTeam = message.PositionInBytes < message.LengthBytes ? message.ReadByte() : (byte)0;
        if (session.IsInGame)
        {
            logger.LogDebug(
                "Ignoring duplicate enter-game from {Name}; use opcode {ChangeTeamOpcode} to change teams",
                session.DisplayName,
                (byte)NetFlag.TryChangeTeam);
            return;
        }

        var normalizedTeam = session.GameMode == 1
            ? (byte)0
            : ResolveEntryTeam(session, requestedTeam);
        if (session.Team != 0 && session.Team != normalizedTeam)
        {
            ReturnCarriedFlag(server, session, forcedReturnCue: true);
        }

        var spawn = LevelSpawnCatalog.SelectForRoom(
            session.RoomId,
            session.LevelId,
            session.GameMode,
            normalizedTeam);
        var now = _gameClock.Elapsed.TotalSeconds;
        session = session with
        {
            Team = normalizedTeam,
            IsInGame = true,
            SelectedTankModuleId = GetSelectedTankModuleIdForSpawn(
                session.UserId,
                session.RobotClass),
            NextTankRepairAtServerSeconds = now + 1d,
            Spawn = spawn,
            PositionX = spawn.PositionX,
            PositionY = spawn.PositionY,
            PositionZ = spawn.PositionZ,
            OutOfBoundsProtectionUntilServerSeconds =
                now + OutOfBoundsSpawnGraceSeconds
        };
        session = ResetMovementValidation(session);
        session = ResetSecondMachineGun(session);
        var runtime = EnsurePickables(
            session.RoomId,
            session.LevelId,
            session.GameMode);
        StartMatchIfNeeded(runtime);
        session = BindMovementTickOffsetFromEnterToRoomAnchor(
            session,
            runtime);
        _sessions[message.SenderConnection] = session;
        InitializeCombatDroid(session);
        if (runtime.MatchEnded)
        {
            runtime.MatchDisconnectAtServerSeconds =
                _gameClock.Elapsed.TotalSeconds + options.EndGameDisconnectDelaySeconds;
            runtime.MatchDisconnectIssued = false;
        }

        BroadcastCreateRobot(
            server,
            message.SenderConnection,
            session,
            includeUserInfo: true);
        SendExistingRobotsToNewPlayer(server, message.SenderConnection, session);
        SendActiveActorStatuses(server, message.SenderConnection, runtime);
        SendActiveMines(server, message.SenderConnection, runtime);
        BroadcastUsersStats(server, session.RoomId);
        SendInitialFlags(server, message.SenderConnection, session);
        SendActivePickables(server, message.SenderConnection, runtime);
        SendCurrentKothState(
            server,
            message.SenderConnection,
            session);
        logger.LogInformation(
            "UDP player {Name} selected team {Team}; sent CreateRobot for network id {NetworkId}",
            session.DisplayName,
            session.Team,
            session.NetworkId);
    }

    private void HandleTryChangeTeam(NetServer server, NetIncomingMessage message)
    {
        EnsureNoTrailingBytes(message, NetFlag.TryChangeTeam);
        if (!_sessions.TryGetValue(message.SenderConnection, out var session) ||
            session.GameMode is not (2 or 3 or 4) ||
            session.Team is not (1 or 2))
        {
            return;
        }

        if (!IsManualTeamChangeAllowed(session))
        {
            logger.LogDebug(
                "Refused unbalancing team change from {Name} in room {RoomId}",
                session.DisplayName,
                session.RoomId);
            return;
        }

        ReturnCarriedFlag(server, session, forcedReturnCue: true);
        RemoveActorStatuses(session, server, broadcast: true);
        RemoveOwnedMines(server, message.SenderConnection, session, broadcast: true);
        session = ResetScoutShieldState(server, message.SenderConnection, session);
        var newTeam = session.Team == 1 ? (byte)2 : (byte)1;
        var spawn = LevelSpawnCatalog.SelectForRoom(
            session.RoomId,
            session.LevelId,
            session.GameMode,
            newTeam);
        var now = _gameClock.Elapsed.TotalSeconds;
        session = session with
        {
            Team = newTeam,
            Health = 100,
            Armor = 100,
            SpecialEnergy = GetInitialSpecialEnergy(
                session.UserId,
                session.RobotClass),
            SelectedTankModuleId = GetSelectedTankModuleIdForSpawn(
                session.UserId,
                session.RobotClass),
            NextTankRepairAtServerSeconds = now + 1d,
            OwnedWeapons = new HashSet<byte> { 1 },
            WeaponAmmo = WeaponAmmoCatalog.CreateStarterAmmo(),
            GrenadeAmmo = CreateInitialGrenadeAmmo(session.UserId),
            CurrentWeapon = 1,
            CurrentShootingState = 0,
            ShieldActive = false,
            ActiveShots = new Dictionary<string, ActiveShot>(StringComparer.Ordinal),
            IsDead = false,
            Spawn = spawn,
            PositionX = spawn.PositionX,
            PositionY = spawn.PositionY,
            PositionZ = spawn.PositionZ,
            OutOfBoundsProtectionUntilServerSeconds =
                now + OutOfBoundsSpawnGraceSeconds,
            ShotCadenceStates = new Dictionary<byte, ShotCadenceState>()
        };
        session = ResetMovementValidation(
            session,
            session.MovementTickOffsetSeconds,
            session.MovementTickOffsetConfirmed);
        session = ResetSecondMachineGun(session);
        _sessions[message.SenderConnection] = session;
        InitializeCombatDroid(session);

        foreach (var connection in ActiveRoomConnections(session.RoomId))
        {
            var changed = server.CreateMessage(8);
            changed.Write((byte)NetFlag.TeamChanged);
            changed.Write(session.NetworkId);
            server.SendMessage(changed, connection, NetDeliveryMethod.ReliableOrdered, 0);
        }

        BroadcastCreateRobot(
            server,
            message.SenderConnection,
            session,
            includeUserInfo: true);
        BroadcastUsersStats(server, session.RoomId);

        logger.LogInformation(
            "UDP player {Name} changed team {OldTeam}->{NewTeam} in mode {GameMode}",
            session.DisplayName,
            newTeam == 1 ? 2 : 1,
            newTeam,
            session.GameMode);
    }

    private bool IsManualTeamChangeAllowed(PlayerSession session)
    {
        var balance = options.Gameplay.TeamBalance;
        if (!balance.Enabled || !balance.EnforceOnManualTeamChange)
        {
            return true;
        }

        var (blue, red) = CountRoomTeams(session.RoomId, session.NetworkId);
        var requestedTeam = session.Team == 1 ? 2 : 1;
        var projectedBlue = requestedTeam == 1 ? blue + 1 : blue;
        var projectedRed = requestedTeam == 2 ? red + 1 : red;
        var projectedDifference = Math.Abs(projectedBlue - projectedRed);

        var currentBlue = session.Team == 1 ? blue + 1 : blue;
        var currentRed = session.Team == 2 ? red + 1 : red;
        var currentDifference = Math.Abs(currentBlue - currentRed);

        return projectedDifference <= balance.MaximumTeamSizeDifference ||
               projectedDifference < currentDifference;
    }

    private (int Blue, int Red) CountRoomTeams(
        string roomId,
        int excludedNetworkId)
    {
        var blue = 0;
        var red = 0;
        foreach (var candidate in _sessions.Values)
        {
            if (!candidate.IsInGame ||
                candidate.NetworkId == excludedNetworkId ||
                !string.Equals(
                    candidate.RoomId,
                    roomId,
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (candidate.Team == 1)
            {
                blue++;
            }
            else if (candidate.Team == 2)
            {
                red++;
            }
        }

        return (blue, red);
    }

    private byte ResolveEntryTeam(PlayerSession session, byte requestedTeam)
    {
        var balance = options.Gameplay.TeamBalance;
        var hasValidRequest = requestedTeam is 1 or 2;
        if (!balance.Enabled)
        {
            return hasValidRequest ? requestedTeam : (byte)1;
        }

        var (blue, red) = CountRoomTeams(session.RoomId, session.NetworkId);
        if (hasValidRequest)
        {
            var projectedBlue = requestedTeam == 1 ? blue + 1 : blue;
            var projectedRed = requestedTeam == 2 ? red + 1 : red;
            if (Math.Abs(projectedBlue - projectedRed) <=
                balance.MaximumTeamSizeDifference)
            {
                return requestedTeam;
            }

            var balancedTeam = blue <= red ? (byte)1 : (byte)2;
            logger.LogInformation(
                "Auto-balanced {Name} from requested team {Requested} to {Assigned} in room {RoomId} ({Blue}v{Red})",
                session.DisplayName,
                requestedTeam,
                balancedTeam,
                session.RoomId,
                blue,
                red);
            return balancedTeam;
        }

        return red < blue ? (byte)2 : (byte)1;
    }

    private void HandleUserSnapshot(NetServer server, NetIncomingMessage message)
    {
        if (!_sessions.TryGetValue(message.SenderConnection, out var session))
        {
            logger.LogWarning(
                "Ignoring user snapshot before UDP authentication from {Endpoint}",
                message.SenderEndPoint);
            return;
        }

        var snapshot = CombatProtocol.ReadUserSnapshot(message);
        double? pendingMovementTickOffsetSeconds = null;
        if (session.IsInGame &&
            options.Gameplay.CombatValidation.Enabled)
        {
            var currentMatchTime = (double)GetSessionTime(session);
            if (!TryValidateMovementSnapshotTimeline(
                    session,
                    snapshot,
                    currentMatchTime,
                    out pendingMovementTickOffsetSeconds))
            {
                var rebound = TryReanchorMovementClockAfterPause(
                    session,
                    snapshot,
                    currentMatchTime,
                    out session);
                _sessions[message.SenderConnection] = session;
                if (!rebound ||
                    !TryValidateMovementSnapshotTimeline(
                        session,
                        snapshot,
                        currentMatchTime,
                        out pendingMovementTickOffsetSeconds))
                {
                    logger.LogWarning(
                        "Ignoring out-of-timeline pose from {Name}: tick {Tick} " +
                        "({SnapshotTime:F3}s), server match time {MatchTime:F3}s",
                        session.DisplayName,
                        snapshot.Tick,
                        snapshot.Tick / 20d,
                        currentMatchTime);
                    return;
                }
            }
        }

        var hasFreshPose = snapshot.Tick > session.LastClientTick;
        if (!hasFreshPose)
        {
            logger.LogTrace(
                "Ignoring stale pose from {Name}: tick {Tick} <= {LastTick}",
                session.DisplayName,
                snapshot.Tick,
                session.LastClientTick);
        }

        if (hasFreshPose && snapshot.InputState != session.LastInputState)
        {
            logger.LogInformation(
                "UDP input {Name}: tick {Tick}, state 0x{InputState:X2} " +
                "(forward={Forward}, back={Back}, left={Left}, right={Right}, jump={Jump}), " +
                "view=({ViewX:F3},{ViewY:F3},{ViewZ:F3})",
                session.DisplayName,
                snapshot.Tick,
                snapshot.InputState,
                (snapshot.InputState & 1) != 0,
                (snapshot.InputState & 2) != 0,
                (snapshot.InputState & 4) != 0,
                (snapshot.InputState & 8) != 0,
                (snapshot.InputState & 16) != 0,
                snapshot.View.X,
                snapshot.View.Y,
                snapshot.View.Z);
        }

        if (hasFreshPose)
        {
            var now = _gameClock.Elapsed.TotalSeconds;
            var reportedPosition = snapshot.Position;
            var protectedOutOfBoundsPose =
                reportedPosition is { } protectedPosition &&
                now < session.OutOfBoundsProtectionUntilServerSeconds &&
                LevelOutOfBoundsCatalog.IsOutOfBounds(
                    session.LevelId,
                    protectedPosition.Y);
            if (reportedPosition is { } outOfBoundsPosition &&
                session.IsInGame &&
                !session.IsDead &&
                !protectedOutOfBoundsPose &&
                (!TryGetRoomRuntime(session.RoomId, out var runtime) ||
                 !runtime.MatchEnded) &&
                LevelOutOfBoundsCatalog.IsOutOfBounds(
                    session.LevelId,
                    outOfBoundsPosition.Y))
            {
                ApplyOutOfBoundsDeath(
                    server,
                    message.SenderConnection,
                    session,
                    outOfBoundsPosition);
                return;
            }

            var acceptedExtendedPose = false;
            if (reportedPosition is not { } position)
            {
                session = AcceptLegacyMovementSnapshot(session, snapshot);
            }
            else
            {
                var acceptedPosition = protectedOutOfBoundsPose
                    ? new WireVector3(
                        session.PositionX ??
                        session.Spawn?.PositionX ??
                        position.X,
                        session.PositionY ??
                        session.Spawn?.PositionY ??
                        position.Y,
                        session.PositionZ ??
                        session.Spawn?.PositionZ ??
                        position.Z)
                    : position;
                if (session.IsInGame && !session.IsDead)
                {
                    acceptedExtendedPose =
                        TryAcceptExtendedMovementSnapshot(
                            server,
                            message.SenderConnection,
                            session,
                            snapshot,
                            acceptedPosition,
                            now,
                            out session);
                    if (acceptedExtendedPose)
                    {
                        session = BindMovementTickOffset(
                            session,
                            pendingMovementTickOffsetSeconds);
                    }

                    if (!acceptedExtendedPose)
                    {
                        _sessions[message.SenderConnection] = session;
                        return;
                    }
                }
                else
                {
                    session = session with
                    {
                        LastClientTick = snapshot.Tick,
                        LastInputState = snapshot.InputState,
                        LastViewX = snapshot.View.X,
                        LastViewY = snapshot.View.Y,
                        LastViewZ = snapshot.View.Z,
                        PositionX = acceptedPosition.X,
                        PositionY = acceptedPosition.Y,
                        PositionZ = acceptedPosition.Z,
                        HasAcceptedMovementBaseline = false,
                        LastAcceptedPoseAtServerSeconds = 0d,
                        ConsecutiveMovementViolations = 0
                    };
                }
            }

            _sessions[message.SenderConnection] = session;

            if (acceptedExtendedPose &&
                session.PositionX is { } positionX &&
                session.PositionY is { } positionY &&
                session.PositionZ is { } positionZ)
            {
                session.PoseHistory.Add(
                    snapshot.Tick,
                    new WireVector3(positionX, positionY, positionZ),
                    options.Gameplay.CombatValidation.PoseHistorySeconds);
                RelayUserSnapshot(
                    server,
                    message.SenderConnection,
                    session,
                    snapshot,
                    new WireVector3(positionX, positionY, positionZ));
            }
        }

        if (session.IsDead)
        {
            return;
        }

        foreach (var claim in snapshot.PickupClaims)
        {
            TryCollectPickable(
                server,
                message.SenderConnection,
                new PickupClaim(claim.ObjectId, claim.PreviousTick, claim.CurrentTick),
                snapshot.Tick);
        }
    }

    private void RelayUserSnapshot(
        NetServer server,
        NetConnection sender,
        PlayerSession session,
        UserSnapshotMessage snapshot,
        WireVector3 position)
    {
        foreach (var recipient in OtherPlayers(sender, session.RoomId))
        {
            var outgoing = server.CreateMessage(40);
            outgoing.Write((byte)NetFlag.SnapshotSync);
            outgoing.Write(session.NetworkId);
            outgoing.Write(snapshot.Tick);
            outgoing.Write(snapshot.InputState);
            outgoing.Write(snapshot.View.X);
            outgoing.Write(snapshot.View.Y);
            outgoing.Write(snapshot.View.Z);
            outgoing.Write(position.X);
            outgoing.Write(position.Y);
            outgoing.Write(position.Z);
            server.SendMessage(
                outgoing,
                recipient,
                NetDeliveryMethod.UnreliableSequenced,
                0);
        }
    }

}
