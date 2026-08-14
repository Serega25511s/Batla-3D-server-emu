namespace Batla.Server.Networking;

internal static class ThrownProjectileTrajectory
{
    private const float StepSeconds = 0.2f;
    private const float GravityPerStep = -14f;
    private const float HorizontalDampingPerSecond = 0.1f;
    private const float SurfaceOffsetMeters = 0.15f;
    private const float BounceRestitution = 0.7f;
    private const int BouncingStepLimit = 10;
    private const int NonBouncingStepLimit = 50;
    private const float MaximumFlightSeconds = 20f;
    private const float MinimumSpeed = 0.2f;

    public static bool TryGetThrowPower(byte shotType, out float power)
    {
        power = shotType switch
        {
            53 => 40f,
            54 => 45f,
            55 => 20f,
            _ => 0f
        };
        return power > 0f;
    }

    public static bool StopsOnFirstSurface(byte shotType) =>
        shotType is 53 or 54 or 55;

    public const float ProximityRadiusMeters = 1f;

    public const float ProximityAnchorHeightMeters = 0.205f;

    public static bool TryResolveImpact(
        int levelId,
        WireVector3 origin,
        WireVector3 direction,
        float throwPower,
        bool bounces,
        out WireVector3 impact,
        out float flightSeconds) =>
        TryResolveImpact(
            levelId,
            origin,
            direction,
            throwPower,
            bounces,
            path: null,
            out impact,
            out flightSeconds);

    public static bool TryResolveImpact(
        int levelId,
        WireVector3 origin,
        WireVector3 direction,
        float throwPower,
        bool bounces,
        List<ThrownProjectileWaypoint>? path,
        out WireVector3 impact,
        out float flightSeconds)
    {
        impact = origin;
        flightSeconds = 0f;
        path?.Clear();
        path?.Add(new ThrownProjectileWaypoint(origin, 0f));
        if (!IsFinite(origin) ||
            !IsFinite(direction) ||
            !float.IsFinite(throwPower) ||
            throwPower <= 0f)
        {
            return false;
        }

        var directionLength = MathF.Sqrt(
            direction.X * direction.X +
            direction.Y * direction.Y +
            direction.Z * direction.Z);
        if (!float.IsFinite(directionLength) || directionLength <= 0.000001f)
        {
            return false;
        }

        var velocity = new WireVector3(
            direction.X / directionLength * throwPower,
            direction.Y / directionLength * throwPower,
            direction.Z / directionLength * throwPower);
        var position = origin;
        var elapsed = 0f;
        var stepLimit = bounces ? BouncingStepLimit : NonBouncingStepLimit;

        for (var step = 0; step < stepLimit; step++)
        {
            var next = new WireVector3(
                position.X + (velocity.X * StepSeconds),
                position.Y + (velocity.Y * StepSeconds),
                position.Z + (velocity.Z * StepSeconds));
            var segment = Distance(position, next);
            if (!float.IsFinite(segment) || segment <= 0f)
            {
                break;
            }

            var speed = MathF.Sqrt(
                velocity.X * velocity.X +
                velocity.Y * velocity.Y +
                velocity.Z * velocity.Z);
            var heading = new WireVector3(
                velocity.X / speed,
                velocity.Y / speed,
                velocity.Z / speed);

            var stepFraction = 1f;
            var stopped = false;
            if (LevelSceneColliderCatalog.TryRaycast(
                    levelId,
                    position,
                    heading,
                    segment,
                    out var hit))
            {
                next = new WireVector3(
                    hit.Position.X - (heading.X * SurfaceOffsetMeters),
                    hit.Position.Y - (heading.Y * SurfaceOffsetMeters),
                    hit.Position.Z - (heading.Z * SurfaceOffsetMeters));
                if (bounces)
                {
                    velocity = Reflect(velocity, heading);
                    velocity = new WireVector3(
                        velocity.X * BounceRestitution,
                        velocity.Y * BounceRestitution,
                        velocity.Z * BounceRestitution);
                    var travelled = Distance(position, next);
                    stepFraction = segment > 0f ? travelled / segment : 1f;
                }
                else
                {
                    stopped = true;
                }
            }

            position = next;
            elapsed += StepSeconds * stepFraction;
            path?.Add(new ThrownProjectileWaypoint(position, elapsed));
            if (stopped)
            {
                break;
            }

            velocity = velocity with
            {
                Y = velocity.Y + (GravityPerStep * StepSeconds)
            };
            var damping = Math.Min(1f, StepSeconds * HorizontalDampingPerSecond);
            velocity = velocity with
            {
                X = velocity.X * (1f - damping),
                Z = velocity.Z * (1f - damping)
            };

            var remaining = MathF.Sqrt(
                velocity.X * velocity.X +
                velocity.Y * velocity.Y +
                velocity.Z * velocity.Z);
            if (elapsed > MaximumFlightSeconds || remaining < MinimumSpeed)
            {
                break;
            }
        }

        if (!IsFinite(position))
        {
            return false;
        }

        impact = position;
        flightSeconds = elapsed;
        return true;
    }

    private static WireVector3 Reflect(
        WireVector3 velocity,
        WireVector3 heading)
    {
        var projection =
            (velocity.X * heading.X) +
            (velocity.Y * heading.Y) +
            (velocity.Z * heading.Z);
        return new WireVector3(
            velocity.X - (2f * projection * heading.X),
            velocity.Y - (2f * projection * heading.Y),
            velocity.Z - (2f * projection * heading.Z));
    }

    private static float Distance(WireVector3 from, WireVector3 to)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var dz = to.Z - from.Z;
        return MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    private static bool IsFinite(WireVector3 value) =>
        float.IsFinite(value.X) &&
        float.IsFinite(value.Y) &&
        float.IsFinite(value.Z);
}

internal readonly record struct ThrownProjectileWaypoint(
    WireVector3 Position,
    float TimeSeconds);

internal static class ThrownProjectileSampling
{
    public static WireVector3 Sample(
        IReadOnlyList<ThrownProjectileWaypoint> path,
        float timeSeconds)
    {
        if (path.Count == 0)
        {
            return default;
        }

        for (var index = 1; index < path.Count; index++)
        {
            if (timeSeconds >= path[index].TimeSeconds)
            {
                continue;
            }

            var previous = path[index - 1];
            var current = path[index];
            var span = current.TimeSeconds - previous.TimeSeconds;
            if (span <= 0f)
            {
                return current.Position;
            }

            var t = (timeSeconds - previous.TimeSeconds) / span;
            t = Math.Clamp(t, 0f, 1f);
            return new WireVector3(
                previous.Position.X + ((current.Position.X - previous.Position.X) * t),
                previous.Position.Y + ((current.Position.Y - previous.Position.Y) * t),
                previous.Position.Z + ((current.Position.Z - previous.Position.Z) * t));
        }

        return path[^1].Position;
    }
}
