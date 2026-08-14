namespace Batla.Server;

public sealed class CtfOptions
{
    public double DroppedFlagReturnSeconds { get; set; } = 20d;

    internal void Validate()
    {
        if (!double.IsFinite(DroppedFlagReturnSeconds) ||
            DroppedFlagReturnSeconds is < 0.1d or > 600d)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:Ctf:DroppedFlagReturnSeconds " +
                "must be between 0.1 and 600.");
        }
    }
}
