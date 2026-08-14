using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private static void EnsureNoTrailingBytes(NetIncomingMessage message, NetFlag opcode)
    {
        if (message.PositionInBytes != message.LengthBytes)
        {
            throw new InvalidDataException(
                $"Opcode {(byte)opcode} has {message.LengthBytes - message.PositionInBytes} trailing bytes.");
        }
    }

    private RoomRuntime EnsurePickables(
        string roomId,
        int levelId,
        int gameMode,
        bool forceReset = false)
    {
        var runtime = GetOrCreateRoomRuntime(roomId, levelId, gameMode);
        if (!forceReset && runtime.WorldInitialized)
        {
            return runtime;
        }

        runtime.Pickables.Clear();
        runtime.DroppedWeaponObjectIds.Clear();
        runtime.Flags.Clear();
        runtime.ActiveMines.Clear();
        runtime.CombatDroids.Clear();
        runtime.ActiveActorStatuses.Clear();
        runtime.LastLevelEffectTimes.Clear();
        foreach (var spawn in LevelPickableCatalog.Get(levelId))
        {
            var pickable = new PickableRuntime(spawn);
            if (spawn.Type == PickableType.SuperBonus)
            {
                pickable.Variant = options.Gameplay.SuperBonus.InitialVariant;
            }

            runtime.Pickables.Add(spawn.ObjectId, pickable);
        }

        if (gameMode == 3)
        {
            foreach (var flagSpawn in LevelFlagCatalog.Get(levelId))
            {
                var objectId = checked(FlagObjectIdBase + (levelId * 10) + flagSpawn.Team);
                var marker = new PickableRuntime(new PickableSpawn(
                    objectId,
                    PickableType.Flag,
                    flagSpawn.X,
                    flagSpawn.Y,
                    flagSpawn.Z,
                    RespawnSeconds: 0f));
                runtime.Pickables.Add(objectId, marker);
                runtime.Flags.Add(objectId, new FlagRuntime(flagSpawn, marker));
            }
        }

        runtime.BlueScore = 0;
        runtime.RedScore = 0;
        runtime.MatchStartedAtServerSeconds = 0d;
        runtime.MatchDisconnectAtServerSeconds = 0d;
        runtime.MatchStarted = false;
        runtime.MatchEnded = false;
        runtime.MatchDisconnectIssued = false;
        runtime.WorldInitialized = true;
        logger.LogInformation(
            "Loaded {Count} scene-derived pickables ({FlagCount} CTF flag markers) for room {RoomId}, level {LevelId}, mode {GameMode}",
            runtime.Pickables.Count,
            runtime.Flags.Count,
            roomId,
            levelId,
            gameMode);
        return runtime;
    }

    private static void SendActivePickables(
        NetServer server,
        NetConnection connection,
        RoomRuntime runtime)
    {
        foreach (var pickable in runtime.Pickables.Values)
        {
            if (pickable.Active)
            {
                SendPickableAdd(server, connection, pickable);
            }
        }
    }

    private void TickPickables(NetServer server)
    {
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            TickPickables(server, runtime);
        }
    }

    private void TickPickables(NetServer server, RoomRuntime runtime)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        ExpireDroppedWeapons(server, runtime, now);
        foreach (var pickable in runtime.Pickables.Values)
        {
            if (pickable.IsTransient ||
                pickable.Spawn.Type == PickableType.Flag ||
                pickable.Active ||
                now < pickable.RespawnAtServerSeconds)
            {
                continue;
            }

            if (pickable.Spawn.Type == PickableType.SuperBonus)
            {
                pickable.Variant = (byte)(pickable.Variant == 0 ? 1 : 0);
            }

            pickable.Active = true;
            foreach (var connection in RoomConnections(runtime.RoomId))
            {
                SendPickableAdd(server, connection, pickable);
            }
        }
    }

    private void TryCollectPickable(
        NetServer server,
        NetConnection connection,
        PickupClaim claim,
        int packetTick)
    {
        if (!_sessions.TryGetValue(connection, out var session) ||
            !TryGetRoomRuntime(session.RoomId, out var runtime) ||
            !runtime.Pickables.TryGetValue(claim.ObjectId, out var pickable) ||
            !pickable.Active ||
            !session.IsInGame ||
            session.IsDead ||
            runtime.MatchEnded)
        {
            return;
        }

        if (claim.PreviousTick < 0 ||
            claim.CurrentTick <= claim.PreviousTick ||
            Math.Abs(claim.CurrentTick - packetTick) > 1)
        {
            logger.LogDebug(
                "Rejected pickable {ObjectId} claim from {Name}: segment {PreviousTick}->{CurrentTick}, packet {PacketTick}",
                claim.ObjectId,
                session.DisplayName,
                claim.PreviousTick,
                claim.CurrentTick,
                packetTick);
            return;
        }

        if (pickable.Spawn.Type == PickableType.Flag)
        {
            TryCollectFlag(server, session, runtime, pickable);
            return;
        }

        WeaponPickupGrant weaponPickupGrant = default;
        if (pickable.Spawn.Type == PickableType.Weapon)
        {
            if (!WeaponInventoryRules.TryResolvePickup(
                    session.RobotClass,
                    session.OwnedWeapons,
                    session.WeaponAmmo,
                    pickable.Variant,
                    pickable.Spawn.Amount,
                    RobotDeviceStats.Aggregate(
                        state.GetRobotInventory(session.UserId).GetLoadout(session.RobotClass)).AmmoPercent +
                        state.GetPremiumEffects(session.UserId).BonusAmmoPercent,
                    session.WeaponProfiles.GetValueOrDefault(pickable.Variant),
                    out weaponPickupGrant))
            {
                return;
            }
        }
        else if (pickable.Spawn.Type == PickableType.HPBox && session.Health >= 100)
        {
            return;
        }
        else if (pickable.Spawn.Type == PickableType.ArmorBox && session.Armor >= 100)
        {
            return;
        }

        var collectedAtServerSeconds = _gameClock.Elapsed.TotalSeconds;
        pickable.Active = false;
        if (!pickable.IsTransient)
        {
            pickable.RespawnAtServerSeconds =
                collectedAtServerSeconds +
                (pickable.Spawn.Type == PickableType.SuperBonus
                    ? options.Gameplay.SuperBonus.RespawnSeconds
                    : pickable.Spawn.RespawnSeconds);
        }

        var bonusDuration = pickable.Spawn.Type == PickableType.SuperBonus
            ? (float)options.Gameplay.SuperBonus.DurationSeconds
            : 0f;
        if (pickable.Spawn.Type == PickableType.SuperBonus)
        {
            session = session with
            {
                ActiveSuperBonusVariant = pickable.Variant,
                ActiveSuperBonusExpiresAtServerSeconds =
                    collectedAtServerSeconds +
                    options.Gameplay.SuperBonus.DurationSeconds,
                NextSuperBonusRegenAtServerSeconds =
                    pickable.Variant == 1
                        ? collectedAtServerSeconds +
                          options.Gameplay.SuperBonus.RegenIntervalSeconds
                        : 0d
            };
            _sessions[connection] = session;
        }

        foreach (var recipient in RoomConnections(session.RoomId))
        {
            SendPickableDel(server, recipient, pickable, session.NetworkId, bonusDuration);
        }

        switch (pickable.Spawn.Type)
        {
            case PickableType.HPBox:
                session = session with
                {
                    Health = (short)Math.Min(100, session.Health + pickable.Spawn.Amount)
                };
                _sessions[connection] = session;
                BroadcastPlayerVitals(server, session);
                break;

            case PickableType.ArmorBox:
                session = session with
                {
                    Armor = (short)Math.Min(100, session.Armor + pickable.Spawn.Amount)
                };
                _sessions[connection] = session;
                BroadcastPlayerVitals(server, session);
                break;

            case PickableType.Weapon:
                session.WeaponAmmo[pickable.Variant] = weaponPickupGrant.ResultingAmmo;
                if (weaponPickupGrant.UnlockWeapon)
                {
                    session.OwnedWeapons.Add(pickable.Variant);
                    SendWeaponOwnership(server, connection, pickable.Variant, 1);
                }

                _sessions[connection] = session;
                SendAmmoDelta(
                    server,
                    connection,
                    pickable.Variant,
                    weaponPickupGrant.AmmoDelta,
                    autoSwitch: true);
                break;
        }

        if (pickable.IsTransient)
        {
            runtime.Pickables.Remove(claim.ObjectId);
            runtime.DroppedWeaponObjectIds.Remove(claim.ObjectId);
            logger.LogInformation(
                "UDP player {Name} picked transient object {ObjectId} ({Type}); removed without respawn",
                session.DisplayName,
                claim.ObjectId,
                pickable.Spawn.Type);
        }
        else
        {
            logger.LogInformation(
                "UDP player {Name} picked object {ObjectId} ({Type}); respawn in {RespawnSeconds:F0}s",
                session.DisplayName,
                claim.ObjectId,
                pickable.Spawn.Type,
                pickable.Spawn.RespawnSeconds);
        }
    }

    private void DropCurrentWeapon(
        NetServer server,
        PlayerSession victim,
        RoomRuntime runtime)
    {
        var weaponId = victim.CurrentWeapon;
        if (weaponId == 1)
        {
            return;
        }

        if (!victim.OwnedWeapons.Contains(weaponId) ||
            !TryGetWeaponProfile(victim, weaponId, out var profile) ||
            profile.InitialAmmo <= 0)
        {
            logger.LogDebug(
                "Skipped weapon drop for {Name}: weapon {WeaponId} is not an owned ammunition-backed weapon",
                victim.DisplayName,
                weaponId);
            return;
        }

        if (victim.PositionX is not { } x ||
            victim.PositionY is not { } y ||
            victim.PositionZ is not { } z ||
            !float.IsFinite(x) ||
            !float.IsFinite(y) ||
            !float.IsFinite(z) ||
            LevelOutOfBoundsCatalog.IsOutOfBounds(victim.LevelId, y))
        {
            logger.LogDebug(
                "Skipped weapon {WeaponId} drop for {Name}: no finite in-bounds accepted pose",
                weaponId,
                victim.DisplayName);
            return;
        }

        if (!TryAllocateDroppedWeaponObjectId(runtime, out var objectId))
        {
            logger.LogWarning(
                "Skipped weapon {WeaponId} drop for {Name}: transient object ID range is exhausted in room {RoomId}",
                weaponId,
                victim.DisplayName,
                runtime.RoomId);
            return;
        }

        var dropTuning = options.Gameplay.Tuning.WeaponDrops;
        var droppedAt = _gameClock.Elapsed.TotalSeconds;
        var droppedWeapon = new PickableRuntime(
            new PickableSpawn(
                objectId,
                PickableType.Weapon,
                x,
                y,
                z,
                Amount: 0,
                Variant: weaponId,
                RespawnSeconds: 0f),
            isTransient: true)
        {
            DroppedAtServerSeconds = droppedAt,
            ExpiresAtServerSeconds =
                droppedAt + dropTuning.TimeToLiveSeconds
        };
        runtime.Pickables.Add(objectId, droppedWeapon);
        runtime.DroppedWeaponObjectIds.Add(objectId);
        foreach (var connection in RoomConnections(runtime.RoomId))
        {
            SendPickableAdd(server, connection, droppedWeapon);
        }

        while (runtime.DroppedWeaponObjectIds.Count > dropTuning.MaximumPerRoom)
        {
            ExpireDroppedWeapon(
                server,
                runtime,
                runtime.DroppedWeaponObjectIds[0],
                "per-room drop ceiling");
        }

        logger.LogInformation(
            "UDP player {Name} dropped weapon {WeaponId} as transient object {ObjectId} at ({X:F2}, {Y:F2}, {Z:F2}) in room {RoomId}",
            victim.DisplayName,
            weaponId,
            objectId,
            x,
            y,
            z,
            runtime.RoomId);
    }

    private void ExpireDroppedWeapons(
        NetServer server,
        RoomRuntime runtime,
        double now)
    {
        if (runtime.DroppedWeaponObjectIds.Count == 0)
        {
            return;
        }

        foreach (var objectId in runtime.DroppedWeaponObjectIds.ToArray())
        {
            if (!runtime.Pickables.TryGetValue(objectId, out var pickable))
            {
                runtime.DroppedWeaponObjectIds.Remove(objectId);
                continue;
            }

            if (pickable.ExpiresAtServerSeconds <= 0d ||
                now < pickable.ExpiresAtServerSeconds)
            {
                continue;
            }

            ExpireDroppedWeapon(server, runtime, objectId, "lifetime elapsed");
        }
    }

    private void ExpireDroppedWeapon(
        NetServer server,
        RoomRuntime runtime,
        int objectId,
        string reason)
    {
        runtime.DroppedWeaponObjectIds.Remove(objectId);
        if (!runtime.Pickables.Remove(objectId, out var pickable))
        {
            return;
        }

        if (!pickable.Active)
        {
            return;
        }

        pickable.Active = false;

        foreach (var connection in RoomConnections(runtime.RoomId))
        {
            SendPickableDel(
                server,
                connection,
                pickable,
                UncollectedPickerNetworkId,
                bonusDuration: 0f);
        }

        logger.LogInformation(
            "Expired transient weapon drop {ObjectId} (weapon {WeaponId}) in room {RoomId}: {Reason}",
            objectId,
            pickable.Variant,
            runtime.RoomId,
            reason);
    }

    private static bool TryAllocateDroppedWeaponObjectId(
        RoomRuntime runtime,
        out int objectId)
    {
        var maximumSequence = int.MaxValue - (long)DroppedWeaponObjectIdBase;
        while (runtime.NextDroppedWeaponSequence <= maximumSequence)
        {
            var candidate = checked(
                DroppedWeaponObjectIdBase +
                (int)runtime.NextDroppedWeaponSequence);
            runtime.NextDroppedWeaponSequence++;
            if (!runtime.Pickables.ContainsKey(candidate))
            {
                objectId = candidate;
                return true;
            }
        }

        objectId = 0;
        return false;
    }

    private void TryCollectFlag(
        NetServer server,
        PlayerSession session,
        RoomRuntime runtime,
        PickableRuntime marker)
    {
        if (session.GameMode != 3 ||
            session.Team is not (1 or 2) ||
            !runtime.Flags.TryGetValue(marker.Spawn.ObjectId, out var flag))
        {
            return;
        }

        var carriedFlag = FindCarriedFlag(runtime, session.InternalUserId);
        if (flag.Spawn.Team == session.Team)
        {
            if (flag.State == FlagState.Dropped)
            {
                marker.Active = false;
                BroadcastPickableDel(server, session, marker);
                ResetFlagAtBase(server, runtime, flag, forcedReturnCue: true);
                logger.LogInformation(
                    "UDP player {Name} returned team {Team} flag",
                    session.DisplayName,
                    flag.Spawn.Team);
            }
            else if (flag.State == FlagState.AtBase && carriedFlag is not null)
            {
                ScoreCarriedFlag(server, session, runtime, carriedFlag);
            }

            return;
        }

        if (carriedFlag is not null || flag.State == FlagState.Carried)
        {
            return;
        }

        marker.Active = false;
        BroadcastPickableDel(server, session, marker);
        flag.State = FlagState.Carried;
        flag.CarrierInternalUserId = session.InternalUserId;
        flag.DropReturnAtServerSeconds = 0d;
        BroadcastFlagInfo(server, runtime, flag, forcedReturnCue: false);
        logger.LogInformation(
            "UDP player {Name} took team {FlagTeam} flag for team {PlayerTeam}",
            session.DisplayName,
            flag.Spawn.Team,
            session.Team);
    }

    private static FlagRuntime? FindCarriedFlag(
        RoomRuntime runtime,
        long internalUserId) =>
        runtime.Flags.Values.FirstOrDefault(flag =>
            flag.State == FlagState.Carried &&
            flag.CarrierInternalUserId == internalUserId);

    private void ScoreCarriedFlag(
        NetServer server,
        PlayerSession session,
        RoomRuntime runtime,
        FlagRuntime carriedFlag)
    {
        if (carriedFlag.Spawn.Team == session.Team)
        {
            return;
        }

        if (session.Team == 1)
        {
            runtime.BlueScore = (short)Math.Min(short.MaxValue, runtime.BlueScore + 1);
        }
        else
        {
            runtime.RedScore = (short)Math.Min(short.MaxValue, runtime.RedScore + 1);
        }

        ResetFlagAtBase(server, runtime, carriedFlag, forcedReturnCue: false);
        foreach (var pair in _sessions.Where(pair =>
                     string.Equals(
                         pair.Value.RoomId,
                         session.RoomId,
                         StringComparison.Ordinal)))
        {
            SendUsersStats(
                server,
                pair.Key,
                pair.Value,
                pair.Value.GameMode,
                GetSessionTime(pair.Value));
        }

        logger.LogInformation(
            "UDP player {Name} captured the team {FlagTeam} flag; score blue {BlueScore}, red {RedScore}",
            session.DisplayName,
            carriedFlag.Spawn.Team,
            runtime.BlueScore,
            runtime.RedScore);
    }

    private void ReturnCarriedFlag(
        NetServer server,
        PlayerSession session,
        bool forcedReturnCue)
    {
        if (!TryGetRoomRuntime(session.RoomId, out var runtime))
        {
            return;
        }

        var flag = FindCarriedFlag(runtime, session.InternalUserId);
        if (flag is null)
        {
            return;
        }

        ResetFlagAtBase(server, runtime, flag, forcedReturnCue);
        logger.LogInformation(
            "Returned team {FlagTeam} flag after carrier {Name} left or respawned",
            flag.Spawn.Team,
            session.DisplayName);
    }

    private void DropCarriedFlag(
        NetServer server,
        PlayerSession carrier)
    {
        if (!TryGetRoomRuntime(carrier.RoomId, out var runtime))
        {
            return;
        }

        var flag = FindCarriedFlag(runtime, carrier.InternalUserId);
        if (flag is null)
        {
            return;
        }

        if (!TryResolveFlagDropPosition(carrier, out var dropPosition))
        {
            ResetFlagAtBase(server, runtime, flag, forcedReturnCue: true);
            logger.LogInformation(
                "Returned team {FlagTeam} flag because carrier {Name} had no reachable drop pose",
                flag.Spawn.Team,
                carrier.DisplayName);
            return;
        }

        flag.State = FlagState.Dropped;
        flag.CarrierInternalUserId = 0;
        flag.DropReturnAtServerSeconds =
            _gameClock.Elapsed.TotalSeconds +
            options.Gameplay.Ctf.DroppedFlagReturnSeconds;
        flag.Marker.MoveTo(
            dropPosition.X,
            dropPosition.Y,
            dropPosition.Z);
        flag.Marker.Active = true;

        BroadcastFlagInfo(server, runtime, flag, forcedReturnCue: false);
        foreach (var connection in RoomConnections(runtime.RoomId))
        {
            SendPickableAdd(server, connection, flag.Marker);
        }

        logger.LogInformation(
            "Dropped team {FlagTeam} flag after carrier {Name} died at " +
            "({X:F3},{Y:F3},{Z:F3}); auto-return in {ReturnSeconds:F1}s",
            flag.Spawn.Team,
            carrier.DisplayName,
            dropPosition.X,
            dropPosition.Y,
            dropPosition.Z,
            options.Gameplay.Ctf.DroppedFlagReturnSeconds);
    }

    private static bool TryResolveFlagDropPosition(
        PlayerSession carrier,
        out WireVector3 position)
    {
        if (carrier.PositionX is not { } x ||
            carrier.PositionY is not { } y ||
            carrier.PositionZ is not { } z ||
            !float.IsFinite(x) ||
            !float.IsFinite(y) ||
            !float.IsFinite(z) ||
            LevelOutOfBoundsCatalog.IsOutOfBounds(carrier.LevelId, y))
        {
            position = default;
            return false;
        }

        position = new WireVector3(x, y, z);
        return true;
    }

    private void TickDroppedFlags(NetServer server)
    {
        var now = _gameClock.Elapsed.TotalSeconds;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            foreach (var flag in runtime.Flags.Values.ToArray())
            {
                if (flag.State != FlagState.Dropped ||
                    flag.DropReturnAtServerSeconds <= 0d ||
                    now < flag.DropReturnAtServerSeconds)
                {
                    continue;
                }

                ResetFlagAtBase(
                    server,
                    runtime,
                    flag,
                    forcedReturnCue: true);
                logger.LogInformation(
                    "Auto-returned dropped team {FlagTeam} flag in room {RoomId}",
                    flag.Spawn.Team,
                    runtime.RoomId);
            }
        }
    }

    private void ResetFlagAtBase(
        NetServer server,
        RoomRuntime runtime,
        FlagRuntime flag,
        bool forcedReturnCue)
    {
        var repositionExistingMarker =
            flag.State == FlagState.Dropped &&
            flag.Marker.Active;
        flag.State = FlagState.AtBase;
        flag.CarrierInternalUserId = 0;
        flag.DropReturnAtServerSeconds = 0d;
        flag.Marker.MoveTo(flag.Spawn.X, flag.Spawn.Y, flag.Spawn.Z);
        flag.Marker.Active = true;
        BroadcastFlagInfo(server, runtime, flag, forcedReturnCue);
        foreach (var connection in RoomConnections(runtime.RoomId))
        {
            if (repositionExistingMarker)
            {
                SendPickableUpdatePosition(server, connection, flag.Marker);
            }
            else
            {
                SendPickableAdd(server, connection, flag.Marker);
            }
        }
    }

    private void BroadcastPickableDel(
        NetServer server,
        PlayerSession picker,
        PickableRuntime marker)
    {
        foreach (var connection in RoomConnections(picker.RoomId))
        {
            SendPickableDel(server, connection, marker, picker.NetworkId, bonusDuration: 0f);
        }
    }

    private void BroadcastFlagInfo(
        NetServer server,
        RoomRuntime runtime,
        FlagRuntime flag,
        bool forcedReturnCue)
    {
        foreach (var connection in RoomConnections(runtime.RoomId))
        {
            SendFlagInfo(server, connection, flag, forcedReturnCue);
        }
    }

    private IEnumerable<NetConnection> RoomConnections(string roomId)
    {
        foreach (var connection in _sessions.ConnectionsInRoom(roomId))
        {
            if (_sessions.TryGetValue(connection, out var session) &&
                session.IsInGame &&
                string.Equals(session.RoomId, roomId, StringComparison.Ordinal))
            {
                yield return connection;
            }
        }
    }

    private IEnumerable<NetConnection> ActiveRoomConnections(string roomId) =>
        RoomConnections(roomId);

    private void BroadcastCreateRobot(
        NetServer server,
        NetConnection ownerConnection,
        PlayerSession player,
        bool includeUserInfo)
    {
        foreach (var pair in _sessions.Where(pair =>
                     pair.Value.IsInGame &&
                     string.Equals(
                         pair.Value.RoomId,
                         player.RoomId,
                         StringComparison.Ordinal)))
        {
            if (includeUserInfo)
            {
                SendUserShortInfo(server, pair.Key, player);
            }

            SendCreateRobot(
                server,
                pair.Key,
                player,
                includeInitialGrenades: pair.Key == ownerConnection);
        }
    }

    private void SendRoomUserShortInfo(
        NetServer server,
        NetConnection connection,
        PlayerSession newPlayer)
    {
        foreach (var candidate in _sessions.ConnectionsInRoom(newPlayer.RoomId))
        {
            if (candidate != connection &&
                _sessions.TryGetValue(candidate, out var session) &&
                string.Equals(
                    session.RoomId,
                    newPlayer.RoomId,
                    StringComparison.Ordinal))
            {
                SendUserShortInfo(server, connection, session);
            }
        }
    }

    private void SendExistingRobotsToNewPlayer(
        NetServer server,
        NetConnection newConnection,
        PlayerSession newPlayer)
    {
        foreach (var pair in _sessions.Where(pair =>
                     pair.Key != newConnection &&
                     pair.Value.IsInGame &&
                     !pair.Value.IsDead &&
                     string.Equals(
                         pair.Value.RoomId,
                         newPlayer.RoomId,
                         StringComparison.Ordinal)))
        {
            SendUserShortInfo(server, newConnection, pair.Value);
            SendCreateRobot(
                server,
                newConnection,
                pair.Value,
                includeInitialGrenades: false,
                replayCurrentPose: true);
        }
    }

    private void BroadcastPlayerDisconnect(NetServer server, PlayerSession disconnected)
    {
        foreach (var connection in RoomConnections(disconnected.RoomId))
        {
            var outgoing = server.CreateMessage(8);
            outgoing.Write((byte)NetFlag.Disconnect);
            outgoing.Write(disconnected.NetworkId);
            server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private static void SendPickableAdd(
        NetServer server,
        NetConnection connection,
        PickableRuntime pickable)
    {
        var spawn = pickable.Spawn;
        var outgoing = server.CreateMessage(32);
        outgoing.Write((byte)NetFlag.PickableAdd);
        outgoing.Write((byte)spawn.Type);
        outgoing.Write(spawn.ObjectId);
        outgoing.Write(pickable.X);
        outgoing.Write(pickable.Y);
        outgoing.Write(pickable.Z);

        if (spawn.Type == PickableType.Weapon)
        {
            outgoing.Write(pickable.Variant);
            outgoing.Write(checked((short)spawn.Amount));
        }
        else if (spawn.Type == PickableType.SuperBonus)
        {
            outgoing.Write(pickable.Variant);
        }

        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private static void SendPickableDel(
        NetServer server,
        NetConnection connection,
        PickableRuntime pickable,
        int pickerNetworkId,
        float bonusDuration)
    {
        var outgoing = server.CreateMessage(24);
        outgoing.Write((byte)NetFlag.PickableDel);
        outgoing.Write(pickable.Spawn.ObjectId);
        outgoing.Write(pickerNetworkId);
        if (pickable.Spawn.Type == PickableType.SuperBonus)
        {
            outgoing.Write(pickable.Variant);
            outgoing.Write(bonusDuration);
        }

        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private static void SendPickableUpdatePosition(
        NetServer server,
        NetConnection connection,
        PickableRuntime pickable)
    {
        var outgoing = server.CreateMessage(20);
        outgoing.Write((byte)NetFlag.PickableUpdatePosition);
        outgoing.Write(pickable.Spawn.ObjectId);
        outgoing.Write(pickable.X);
        outgoing.Write(pickable.Y);
        outgoing.Write(pickable.Z);
        server.SendMessage(
            outgoing,
            connection,
            NetDeliveryMethod.ReliableOrdered,
            0);
    }

    private void BroadcastPlayerVitals(NetServer server, PlayerSession session, byte causeFlag = 0)
    {
        foreach (var connection in RoomConnections(session.RoomId))
        {
            var outgoing = server.CreateMessage(20);
            outgoing.Write((byte)NetFlag.UpdateHP);
            outgoing.Write(session.NetworkId);
            outgoing.Write(session.Health);
            outgoing.Write(session.Armor);
            outgoing.Write(session.SpecialEnergy);
            outgoing.Write(causeFlag);
            server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
        }
    }

    private static void SendWeaponOwnership(
        NetServer server,
        NetConnection connection,
        byte weaponId,
        byte ownership)
    {
        var outgoing = server.CreateMessage(4);
        outgoing.Write((byte)NetFlag.UpdateWeapons);
        outgoing.Write(weaponId);
        outgoing.Write(ownership);
        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private static void SendAmmoDelta(
        NetServer server,
        NetConnection connection,
        byte weaponId,
        short amount,
        bool autoSwitch)
    {
        var outgoing = server.CreateMessage(8);
        outgoing.Write((byte)NetFlag.UpdateAmmo);
        outgoing.Write(weaponId);
        outgoing.Write(amount);
        outgoing.Write((byte)(autoSwitch ? 1 : 0));
        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private static void SendEnterToRoom(
        NetServer server,
        NetConnection connection,
        PlayerSession session,
        float serverTime)
    {
        var outgoing = server.CreateMessage(16);
        outgoing.Write((byte)NetFlag.EnterToRoom);
        outgoing.Write(session.NetworkId);
        outgoing.Write(serverTime);
        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private void SendUserShortInfo(NetServer server, NetConnection connection, PlayerSession session)
    {
        var loadout = state.GetRobotInventory(session.UserId)
            .GetLoadout(session.RobotClass);
        var outgoing = server.CreateMessage(128);
        outgoing.Write((byte)25);
        outgoing.Write(session.NetworkId);
        outgoing.Write(session.DisplayName);
        outgoing.Write(string.Empty);
        outgoing.Write(loadout.Smile);
        outgoing.Write(session.Team);
        outgoing.Write((byte)0);
        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private void SendUsersStats(
        NetServer server,
        NetConnection connection,
        PlayerSession session,
        int gameMode,
        float serverTime)
    {
        var runtime = GetRoomRuntime(session);
        var players = _sessions.Values
            .Where(player =>
                string.Equals(
                    player.RoomId,
                    session.RoomId,
                    StringComparison.Ordinal))
            .OrderBy(player => player.NetworkId)
            .ToArray();
        var outgoing = server.CreateMessage(32 + (players.Length * 20));
        outgoing.Write((byte)NetFlag.UsersStats);
        outgoing.Write(serverTime);
        outgoing.Write(checked((byte)players.Length));
        foreach (var player in players)
        {
            outgoing.Write(checked((short)player.NetworkId));
            outgoing.Write(player.Frags);
            outgoing.Write(player.Deaths);
            outgoing.Write(GetScoreboardTimeSeconds(player, runtime));
            outgoing.Write(player.Team);
            outgoing.Write(0f);
            outgoing.Write((short)0);
        }

        if (gameMode is 2 or 3 or 4)
        {
            outgoing.Write(runtime.BlueScore);
            outgoing.Write(runtime.RedScore);
        }

        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private short GetScoreboardTimeSeconds(
        PlayerSession player,
        RoomRuntime runtime)
    {
        if (!player.IsInGame || !runtime.MatchStarted)
        {
            return 0;
        }

        var enteredAt = Math.Max(
            player.StartedAtServerSeconds,
            runtime.MatchStartedAtServerSeconds);
        var elapsed = _gameClock.Elapsed.TotalSeconds - enteredAt;
        return !double.IsFinite(elapsed) || elapsed <= 0d
            ? (short)0
            : (short)Math.Clamp(elapsed, 0d, short.MaxValue);
    }

    private byte GetScoreboardLevel(PlayerSession session)
    {
        var profile = state.FindProfile(
            session.InternalUserId,
            session.UserId);
        return profile is null
            ? (byte)0
            : (byte)Math.Clamp(profile.Level, 0, byte.MaxValue);
    }

    private void TickUsersStats(NetServer server)
    {
        var interval = options.Gameplay.Tuning.UsersStatsBroadcastIntervalSeconds;
        if (interval <= 0d)
        {
            return;
        }

        var now = _gameClock.Elapsed.TotalSeconds;
        foreach (var runtime in _roomRuntimes.Values.ToArray())
        {
            if (now - runtime.LastUsersStatsBroadcastAtServerSeconds < interval)
            {
                continue;
            }

            runtime.LastUsersStatsBroadcastAtServerSeconds = now;
            BroadcastUsersStats(server, runtime.RoomId);
        }
    }

    private void BroadcastUsersStats(NetServer server, string roomId)
    {
        foreach (var pair in _sessions.Where(pair =>
                     string.Equals(
                         pair.Value.RoomId,
                         roomId,
                         StringComparison.Ordinal)))
        {
            SendUsersStats(
                server,
                pair.Key,
                pair.Value,
                pair.Value.GameMode,
                GetSessionTime(pair.Value));
        }
    }

    private static void SendPlayerInvitation(NetServer server, NetConnection connection, PlayerSession session)
    {
        var outgoing = server.CreateMessage(8);
        outgoing.Write((byte)NetFlag.PlayerInvitation);
        outgoing.Write((byte)50);
        outgoing.Write(session.RobotClass);
        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private void SendInitialFlags(NetServer server, NetConnection connection, PlayerSession session)
    {
        if (session.GameMode != 3)
        {
            return;
        }

        var runtime = GetRoomRuntime(session);
        foreach (var flag in runtime.Flags.Values.OrderBy(flag => flag.Spawn.Team))
        {
            SendFlagInfo(server, connection, flag, forcedReturnCue: false);
        }

        logger.LogInformation(
            "Sent {Count} initial CTF flags for level {LevelId}",
            runtime.Flags.Count,
            session.LevelId);
    }

    private static void SendFlagInfo(
        NetServer server,
        NetConnection connection,
        FlagRuntime flag,
        bool forcedReturnCue)
    {
        var outgoing = server.CreateMessage(32);
        outgoing.Write((byte)NetFlag.FlagInfo);
        outgoing.Write(flag.Spawn.Team);
        outgoing.Write((byte)flag.State);
        outgoing.Write((byte)(forcedReturnCue ? 1 : 0));
        outgoing.Write(flag.State == FlagState.Carried ? flag.CarrierInternalUserId : 0L);
        outgoing.Write(flag.Marker.X);
        outgoing.Write(flag.Marker.Y);
        outgoing.Write(flag.Marker.Z);
        server.SendMessage(outgoing, connection, NetDeliveryMethod.ReliableOrdered, 0);
    }

    private static int GetSelectedTankModuleId(RobotLoadout loadout)
    {
        var selected = loadout.GetDeviceId(5);
        return selected is >= 9_920_000 and <= 9_920_006
            ? selected
            : 9_920_000;
    }

    private int GetSelectedTankModuleIdForSpawn(string userId, byte robotClass) =>
        robotClass == 3
            ? GetSelectedTankModuleId(
                state.GetRobotInventory(userId).GetLoadout(robotClass))
            : 0;

}
