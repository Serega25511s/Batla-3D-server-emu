namespace Batla.Server;

public sealed class TeamBalanceOptions
{
    public bool Enabled { get; set; } = true;

    public int MaximumTeamSizeDifference { get; set; } = 1;

    public bool EnforceOnManualTeamChange { get; set; } = true;

    internal void Validate()
    {
        if (MaximumTeamSizeDifference is < 1 or > 64)
        {
            throw new InvalidOperationException(
                "BatlaServer:Gameplay:TeamBalance:" +
                "MaximumTeamSizeDifference must be between 1 and 64.");
        }
    }
}
