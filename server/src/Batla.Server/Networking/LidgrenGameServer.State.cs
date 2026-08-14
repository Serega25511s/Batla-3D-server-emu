using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Batla.Server.Contracts;
using Batla.Server.Models;
using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private static byte NormalizeRobotClass(byte requested) => requested is >= 1 and <= 3 ? requested : (byte)1;

    private static bool IsPoseFreshForTargeting(
        PlayerSession actor,
        double now,
        double freshnessSeconds)
    {
        if (actor.LastAcceptedPoseAtServerSeconds <= 0d)
        {
            return false;
        }

        var poseAge = now - actor.LastAcceptedPoseAtServerSeconds;
        return double.IsFinite(poseAge) && poseAge <= freshnessSeconds;
    }

    private static bool TryGetWeaponProfile(
        PlayerSession session,
        byte shotType,
        out WeaponDamageProfile profile) =>
        session.WeaponProfiles.TryGetValue(shotType, out profile) ||
        WeaponDamageCatalog.TryGetProfile(
            session.RobotClass,
            shotType,
            out profile);

    private Dictionary<byte, short> CreateInitialGrenadeAmmo(string userId)
    {
        var storedItems = state.GetRobotInventory(userId).InventoryItems;
        return HandGrenadeCatalog.All
            .Select(item => (
                item.RuntimeId,
                Count: storedItems.TryGetValue(
                        GetGrenadeInventoryItemId(item.RuntimeId),
                        out var count)
                    ? (short)Math.Clamp(count, 0, short.MaxValue)
                    : (short)0))
            .ToDictionary(item => item.RuntimeId, item => item.Count);
    }

    private static int GetGrenadeInventoryItemId(byte runtimeId)
    {
        if (TryGetGrenadeInventoryItemId(runtimeId, out var itemId))
        {
            return itemId;
        }

        throw new ArgumentOutOfRangeException(
            nameof(runtimeId),
            runtimeId,
            "Unknown grenade runtime ID.");
    }

    private static bool TryGetGrenadeInventoryItemId(
        byte runtimeId,
        out int itemId)
    {
        if (HandGrenadeCatalog.TryGet(runtimeId, out var profile))
        {
            itemId = profile.InventoryItemId;
            return true;
        }

        itemId = 0;
        return false;
    }

    private sealed record PlayerSession(
        int NetworkId,
        long InternalUserId,
        string UserId,
        string DisplayName,
        byte RobotClass,
        byte Team,
        string RoomId,
        int LevelId,
        int GameMode,
        string ClientValue1,
        string ClientValue2,
        string CentralSignature,
        double StartedAtServerSeconds,
        int LastClientTick,
        byte LastInputState,
        short Health,
        short Armor,
        short SpecialEnergy,
        HashSet<byte> OwnedWeapons)
    {
        public byte CurrentWeapon { get; init; }

        public byte CurrentShootingState { get; init; }

        public bool ShieldActive { get; init; }

        public int SelectedTankModuleId { get; init; }

        public double NextTankRepairAtServerSeconds { get; init; }

        public double LastShieldDamageAtServerSeconds { get; init; }

        public byte ActiveSuperBonusVariant { get; init; } = byte.MaxValue;

        public double ActiveSuperBonusExpiresAtServerSeconds { get; init; }

        public double NextSuperBonusRegenAtServerSeconds { get; init; }

        public int EnemyKillsThisLife { get; init; }

        public bool SecondMachineGunActive { get; init; }

        public Dictionary<byte, short> WeaponAmmo { get; init; } =
            WeaponAmmoCatalog.CreateStarterAmmo();

        public Dictionary<byte, short> GrenadeAmmo { get; init; } =
            new();

        public IReadOnlyDictionary<byte, WeaponDamageProfile> WeaponProfiles { get; init; } =
            new Dictionary<byte, WeaponDamageProfile>();

        public IReadOnlySet<int> ActiveUpgradeIds { get; init; } =
            new HashSet<int>();

        public PoseHistoryBuffer PoseHistory { get; init; } = new();

        public Dictionary<string, ActiveShot> ActiveShots { get; init; } = new(StringComparer.Ordinal);

        public Dictionary<string, double> RecentShotIds { get; init; } =
            new(StringComparer.Ordinal);

        public Dictionary<byte, ShotCadenceState> ShotCadenceStates { get; init; } = new();

        public bool IsInGame { get; init; }

        public bool IsDead { get; init; }

        public bool EndGameSent { get; init; }

        public LevelSpawn? Spawn { get; init; }

        public double OutOfBoundsProtectionUntilServerSeconds { get; init; }

        public bool HasAcceptedMovementBaseline { get; init; }

        public double? EnterToRoomClockSeedSeconds { get; init; }

        public double? EnterToRoomClockSentAtServerSeconds { get; init; }

        public double? MovementTickOffsetSeconds { get; init; }

        public bool MovementTickOffsetConfirmed { get; init; }

        public double LastAcceptedPoseAtServerSeconds { get; init; }

        public int ReanchorCandidateCount { get; init; }

        public double ReanchorCandidateFirstSeconds { get; init; }

        public double ReanchorCandidateLastSeconds { get; init; }

        public int ConsecutiveMovementViolations { get; init; }

        public double LastOwnerResyncAtServerSeconds { get; init; }

        public float LastViewX { get; init; }

        public float LastViewY { get; init; }

        public float LastViewZ { get; init; }

        public float? PositionX { get; init; }

        public float? PositionY { get; init; }

        public float? PositionZ { get; init; }

        public short Frags { get; init; }

        public short Deaths { get; init; }

        public short AuxiliaryStat { get; init; }
    }

    private sealed record ActiveShot(
        byte ShotType,
        byte RobotClass,
        double ReceivedAtServerSeconds,
        double SegmentStartedAtServerSeconds,
        float ClientShotTime,
        WireVector3 Origin,
        WireVector3 Direction,
        WeaponDamageProfile Profile,
        int RemainingImpactReports,
        int RemainingRicochets);

    private readonly record struct DelayedImpactSegment(
        bool HasRay,
        float StartDistance,
        float EndDistance);

    private readonly record struct ActorStatusKey(int NetworkId, NetFlag StatusFlag);

    private readonly record struct LevelEffectKey(int NetworkId, byte ShotType);

    private sealed record ActiveMine(
        NetConnection OwnerConnection,
        int OwnerNetworkId,
        byte OwnerRobotClass,
        byte OwnerTeam,
        WireVector3 Position,
        WireVector3 SurfaceNormal,
        float ClientShotTime,
        double PlacedAtServerSeconds);

    private sealed class RoomRuntime(
        string roomId,
        int levelId,
        int gameMode)
    {
        public string RoomId { get; } = roomId;

        public int LevelId { get; } = levelId;

        public int GameMode { get; } = gameMode;

        public string RewardId { get; } = Guid.NewGuid().ToString("N");

        public Dictionary<int, PickableRuntime> Pickables { get; } = new();

        public long NextDroppedWeaponSequence { get; set; }

        public List<int> DroppedWeaponObjectIds { get; } = [];

        public Dictionary<int, FlagRuntime> Flags { get; } = new();

        public Dictionary<string, ActiveMine> ActiveMines { get; } =
            new(StringComparer.Ordinal);

        public Dictionary<int, CombatDroidState> CombatDroids { get; } = new();

        public Dictionary<ActorStatusKey, double> ActiveActorStatuses { get; } = new();

        public Dictionary<LevelEffectKey, double> LastLevelEffectTimes { get; } = new();

        public HitRegistrationCounters HitRegistration { get; } = new();

        public double LastHitRegistrationSummaryAtServerSeconds { get; set; }

        public double LastUsersStatsBroadcastAtServerSeconds { get; set; }

        public short BlueScore { get; set; }

        public short RedScore { get; set; }

        public double MatchStartedAtServerSeconds { get; set; }

        public double MatchDisconnectAtServerSeconds { get; set; }

        public double LastActiveShotSweepAtServerSeconds { get; set; }

        public double LastMineSweepAtServerSeconds { get; set; }

        public double LastCombatDroidTickAtServerSeconds { get; set; }

        public double LastTankSupportTickAtServerSeconds { get; set; }

        public double LastScoutShieldEnergyTickAtServerSeconds { get; set; }

        public long NextDroidShotId;

        public bool MatchStarted { get; set; }

        public bool MatchEnded { get; set; }

        public bool MatchDisconnectIssued { get; set; }

        public bool WorldInitialized { get; set; }
    }

    private RoomRuntime GetOrCreateRoomRuntime(
        string roomId,
        int levelId,
        int gameMode)
    {
        if (_roomRuntimes.TryGetValue(roomId, out var existing))
        {
            if (existing.LevelId != levelId || existing.GameMode != gameMode)
            {
                throw new InvalidOperationException(
                    $"Room {roomId} runtime is {existing.LevelId}/{existing.GameMode}, " +
                    $"not {levelId}/{gameMode}.");
            }

            return existing;
        }

        var runtime = new RoomRuntime(roomId, levelId, gameMode);
        _roomRuntimes.Add(roomId, runtime);
        return runtime;
    }

    private bool TryGetRoomRuntime(
        string roomId,
        out RoomRuntime runtime) =>
        _roomRuntimes.TryGetValue(roomId, out runtime!);

    private RoomRuntime GetRoomRuntime(PlayerSession session) =>
        GetOrCreateRoomRuntime(session.RoomId, session.LevelId, session.GameMode);

    private sealed class CombatDroidState(
        int ownerNetworkId,
        int moduleId,
        int health,
        WireVector3 position,
        WireVector3 aim,
        double nextShotAtServerSeconds)
    {
        public int OwnerNetworkId { get; } = ownerNetworkId;

        public int ModuleId { get; } = moduleId;

        public int Health { get; set; } = health;

        public WireVector3 Position { get; set; } = position;

        public WireVector3 Aim { get; set; } = aim;

        public double NextShotAtServerSeconds { get; set; } = nextShotAtServerSeconds;
    }

    private sealed class PickableRuntime(
        PickableSpawn spawn,
        bool isTransient = false)
    {
        public PickableSpawn Spawn { get; } = spawn;

        public bool IsTransient { get; } = isTransient;

        public bool Active { get; set; } = true;

        public byte Variant { get; set; } = spawn.Variant;

        public double RespawnAtServerSeconds { get; set; }

        public double DroppedAtServerSeconds { get; set; }

        public double ExpiresAtServerSeconds { get; set; }

        public float X { get; private set; } = spawn.X;

        public float Y { get; private set; } = spawn.Y;

        public float Z { get; private set; } = spawn.Z;

        public void MoveTo(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }
    }

    private sealed class FlagRuntime(LevelFlagSpawn spawn, PickableRuntime marker)
    {
        public LevelFlagSpawn Spawn { get; } = spawn;

        public PickableRuntime Marker { get; } = marker;

        public FlagState State { get; set; } = FlagState.AtBase;

        public long CarrierInternalUserId { get; set; }

        public double DropReturnAtServerSeconds { get; set; }
    }

    private enum FlagState : byte
    {
        AtBase = 0,
        Carried = 1,
        Dropped = 2
    }

    private readonly record struct PickupClaim(
        int ObjectId,
        int PreviousTick,
        int CurrentTick);
}
