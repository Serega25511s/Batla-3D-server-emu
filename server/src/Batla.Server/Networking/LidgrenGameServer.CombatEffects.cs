using Lidgren.Network;

namespace Batla.Server.Networking;

public sealed partial class LidgrenGameServer
{
    private void ApplyClusterDamagePolicy(
        NetServer server,
        PlayerSession ownerSnapshot,
        WireVector3 center)
    {
        var policy = options.Gameplay.CombatEffects.ClusterDamage;
        if (!policy.Enabled ||
            !IsFiniteVector(center))
        {
            return;
        }

        var ownerPair = _sessions.FirstOrDefault(pair =>
            pair.Value.NetworkId == ownerSnapshot.NetworkId &&
            string.Equals(
                pair.Value.RoomId,
                ownerSnapshot.RoomId,
                StringComparison.Ordinal));
        if (ownerPair.Key is null)
        {
            return;
        }

        var radiusSquared = policy.RadiusMeters * policy.RadiusMeters;
        var targets = _sessions.Values
            .Where(candidate =>
                candidate.IsInGame &&
                !candidate.IsDead &&
                candidate.NetworkId != ownerSnapshot.NetworkId &&
                string.Equals(
                    candidate.RoomId,
                    ownerSnapshot.RoomId,
                    StringComparison.Ordinal) &&
                candidate.PositionX.HasValue &&
                candidate.PositionY.HasValue &&
                candidate.PositionZ.HasValue &&
                (policy.AffectsAllies ||
                 ownerSnapshot.GameMode == 1 ||
                 ownerSnapshot.Team == 0 ||
                 candidate.Team == 0 ||
                 candidate.Team != ownerSnapshot.Team))
            .ToArray();

        foreach (var target in targets)
        {
            var offset = new WireVector3(
                target.PositionX!.Value - center.X,
                target.PositionY!.Value - center.Y,
                target.PositionZ!.Value - center.Z);
            var distanceSquared =
                offset.X * offset.X +
                offset.Y * offset.Y +
                offset.Z * offset.Z;
            if (!float.IsFinite(distanceSquared) ||
                distanceSquared > radiusSquared ||
                !HasAuthoritativeLineOfSight(
                    ownerSnapshot.LevelId,
                    center,
                    new WireVector3(
                        target.PositionX.Value,
                        target.PositionY.Value,
                        target.PositionZ.Value)))
            {
                continue;
            }

            var distance = MathF.Sqrt(MathF.Max(0f, distanceSquared));
            var falloff = Math.Clamp(
                distance / policy.RadiusMeters,
                0f,
                1f);
            var damage = (short)Math.Clamp(
                (int)MathF.Round(
                    policy.MaximumDamage +
                    (policy.MinimumDamage - policy.MaximumDamage) * falloff),
                policy.MinimumDamage,
                policy.MaximumDamage);
            var direction = NormalizeDirection(
                offset,
                new WireVector3(0f, 1f, 0f));

            ApplyDamage(
                server,
                ownerPair.Key,
                ownerSnapshot,
                target.NetworkId,
                damage,
                policy.ArmorPenetrationPercent,
                shotType: 14,
                isHeadshot: false,
                shotOrigin: center,
                shotDirection: direction,
                impactPosition: center);
        }
    }
}
