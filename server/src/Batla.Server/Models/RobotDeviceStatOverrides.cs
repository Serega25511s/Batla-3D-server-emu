using System.Globalization;

namespace Batla.Server.Models;

public sealed class RobotDeviceStatOverride
{
    public int? Defence { get; set; }

    public int? DamagePercent { get; set; }

    public int? SpeedPercent { get; set; }

    public int? CriticalPercent { get; set; }

    public int? DodgePercent { get; set; }

    public int? Zoom { get; set; }

    public int? AmmoPercent { get; set; }

    public int? ShieldEnergy { get; set; }

    internal RobotDeviceStats ApplyTo(RobotDeviceStats baseline) => new(
        Defence ?? baseline.Defence,
        DamagePercent ?? baseline.DamagePercent,
        SpeedPercent ?? baseline.SpeedPercent,
        CriticalPercent ?? baseline.CriticalPercent,
        DodgePercent ?? baseline.DodgePercent,
        Zoom ?? baseline.Zoom,
        AmmoPercent ?? baseline.AmmoPercent,
        ShieldEnergy ?? baseline.ShieldEnergy);

    internal string Describe()
    {
        var parts = new List<string>(8);
        Add(parts, nameof(Defence), Defence);
        Add(parts, nameof(DamagePercent), DamagePercent);
        Add(parts, nameof(SpeedPercent), SpeedPercent);
        Add(parts, nameof(CriticalPercent), CriticalPercent);
        Add(parts, nameof(DodgePercent), DodgePercent);
        Add(parts, nameof(Zoom), Zoom);
        Add(parts, nameof(AmmoPercent), AmmoPercent);
        Add(parts, nameof(ShieldEnergy), ShieldEnergy);
        return parts.Count == 0 ? "<nothing set>" : string.Join(", ", parts);

        static void Add(List<string> into, string name, int? value)
        {
            if (value is { } set)
            {
                into.Add(
                    $"{name}={set.ToString(CultureInfo.InvariantCulture)}");
            }
        }
    }
}
