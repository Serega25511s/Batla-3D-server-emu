using System.Buffers.Binary;

namespace Batla.Server.Networking;

internal sealed class ClientSpreadRandom
{
    private static readonly ushort[] Values = DecodeValues();
    private int _currentSeed;

    public void SetSeed(int seed)
    {
        if (seed >= 1024)
        {
            _currentSeed = seed % 1024;
        }
    }

    public float NextValue()
    {
        _currentSeed += 3;
        if (_currentSeed >= 1024)
        {
            _currentSeed -= 1024;
        }

        return Values[_currentSeed] / 1024f;
    }

    public static WireVector3 ApplyReportedPelletSpread(
        WireVector3 direction,
        float scatter,
        int reportedSeed,
        int pelletNumber)
    {
        if (!(scatter > float.Epsilon) || pelletNumber < 0)
        {
            return direction;
        }

        var random = new ClientSpreadRandom
        {
            _currentSeed = PositiveModulo(reportedSeed, 1024)
        };
        for (var index = 0; index < pelletNumber * 4; index++)
        {
            _ = random.NextValue();
        }

        return ApplyNextSpread(direction, scatter, random);
    }

    public static WireVector3 ApplySpread(WireVector3 direction, float scatter, int seed)
    {
        if (!(scatter > float.Epsilon))
        {
            return direction;
        }

        var random = new ClientSpreadRandom();
        random.SetSeed(seed);
        return ApplyNextSpread(direction, scatter, random);
    }

    private static WireVector3 ApplyNextSpread(
        WireVector3 direction,
        float scatter,
        ClientSpreadRandom random)
    {
        var tangent = new WireVector3(-direction.Z, 0f, direction.X);
        var bitangent = Cross(direction, tangent);
        _ = random.NextValue();
        var tangentScale = 1f - random.NextValue() * 2f;
        var bitangentScale = 1f - random.NextValue() * 2f;
        var radialScale = random.NextValue();
        var spreadScale = scatter * 0.01f * radialScale;
        return Normalize(new WireVector3(
            direction.X + tangent.X * spreadScale * tangentScale +
            bitangent.X * spreadScale * bitangentScale,
            direction.Y + tangent.Y * spreadScale * tangentScale +
            bitangent.Y * spreadScale * bitangentScale,
            direction.Z + tangent.Z * spreadScale * tangentScale +
            bitangent.Z * spreadScale * bitangentScale));
    }

    private static int PositiveModulo(int value, int divisor)
    {
        var result = value % divisor;
        return result < 0 ? result + divisor : result;
    }

    private static WireVector3 Cross(WireVector3 left, WireVector3 right) =>
        new(
            left.Y * right.Z - left.Z * right.Y,
            left.Z * right.X - left.X * right.Z,
            left.X * right.Y - left.Y * right.X);

    private static WireVector3 Normalize(WireVector3 value)
    {
        var length = MathF.Sqrt(value.X * value.X + value.Y * value.Y + value.Z * value.Z);
        return length > 0.000001f && float.IsFinite(length)
            ? new WireVector3(value.X / length, value.Y / length, value.Z / length)
            : value;
    }

    private static ushort[] DecodeValues()
    {
        var packed = Convert.FromBase64String(EncodedValues);
        if (packed.Length != 2048)
        {
            throw new InvalidOperationException("Batla client random table has an invalid embedded length.");
        }

        var values = new ushort[1024];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = BinaryPrimitives.ReadUInt16LittleEndian(
                packed.AsSpan(index * sizeof(ushort), sizeof(ushort)));
        }

        return values;
    }

    private const string EncodedValues = """
rgCNAXIDFQLdA3UAnwDcACMA5AHXAF8C8QBNAl4AsAGHAlICuQOrAO0ChgBLAKwBKwNNARkAQwESAhsB/gItApACpwOuAy4A
jwP+AcUBWwNQA/QCMgF4AkQCEwM2AvoBrwKCAWAB6gN3A8cCVwMnAD8ByAHqApQCWwBgA8wCDQPlAqoC0wNFAZwCMQAbAocA
jQBfAFkB9wNUA9QBaAMWABYDHAKRAowAtwMSA7ICxQNPAIYD6ALAARADMQP7AvEDKAAeAo4DlgM8A+wAXANyAmQD2ABYAxED
ZwFeA9AAawNXAsgCfQMxAskANAJNA9UD+QMMAPcACwM7AVcAbwFUAVgBYwHNAycBPQLPA9QAGQK1AhQAHgHRArMDmQNLAuoA
pQJ/A10DPgCxA7wAHAPbAcACugObAyUD9ANFAC8B/AJZA/ABqwEEAIwDoAMZAX4C6QFOAXYDsQARAXgAHgBhAKoBCQBoALgB
8wAxAZ4BnQA4At0BWAKBAjUAnQEmAm4C0wIKAnMDpwHVAUcCVgEEA1UCzAA5AlQCOQFnAsYASgKcAzYDdAHrA+EDcAMGAh8C
WQASAbUBmwE2AYwCWgJSAB0D/QDLAfYC+wBlAncCXwOkAksBWgMhAOQCPwNOA9QDDAELAOIC6AAtADUCjgJlA/8DPQFQAboA
jgCwA74ByANmAuEBLAM/AJUAuwFIASMBuAAEAjABgwIRAOsBMwMGAbMB4wGPACoBowNpASkA1gBoAmsC+AK9AwgBrgHLAvEC
iAOaA6AB9gAQABUDMANEA64CtgE3AAcCAAENAEkD+QH9AUoA9QKYAhgDlAAqAP4AvwFPAscBGgK9AokBHQD9AjoDMAL3AnkA
TQAsAvUAnQKsAjgBdALRASwBAgLZA1MCFwPtAJkBwQC0AjoA4APjAnkDpAA0A6MBQgEHAYMAFwGVASQBzgLCAgEB1gKyAdYD
RQNjAO4D0gENAjwCzgO7A30CeAMFA7kB6QNIA04AAQNRAg8A8gChA/ICQANPAYsBrQBSATsABwA1A/wASgFCADID0AF5AUkC
UADyAcgAIAHPAIQDKAPMAfYBswIrAUgC0gDLA2sA5wDOARQCvgD+A/8CPwIWAbQAAwLEA3sAdgEWAsYCiQL8Ab0B5wG7AmYA
OwPcA7kCiQMYAIUDpAPsASIAzwEhA3QDmwBdAF4CDgEEAXoBTwPvAcsAFQAPAw8B8AKcAbgDKQMzACQDhQDbAvgAAQCoAfQB
ZgNEAegDiwOeAh4DmgA2AJgAAgHNALcBcABwAesATACZAr0AkQMgA7MAlwGAAGIC0QNxAMYB5gBdAUAAbQKhAJYCbACxAcoD
kQHQA1EDpQF7A9wCfwD1AdoA6AG8Aq0CKwJGAFQARACBAJICSQGpAcQAfwG/A0ACYQGyA9ICaQCbAjkALQMGAMADNQGjAs8C
dQHXAbYD0wEpAYQCgQHgAZYBDAO6AhMB8gMoAiYAAwAfAwUA+QIgABsAFQFtAMkDGgArAGMDrAC+ArcC+gIKAZABewHJAqEC
3gKAA5YAPgL8A9wBpQBDAu4AxAGCAIQAFwAvA+kAtQMvAogCwQJ0AHwB8APBARwBOAPiACMD5gIfALwBhwN1AmwDfQEtAa0D
igPDADAAOgKKABgC1QJOAqsD3wKjAJ4D2QFMA8UCBgOmAmECOgHrAqIBgwMKAxkDoAKUASICPQM3AvMBFAGAAgACPgFIAGoB
aQKRAO8DbgMQAX4DZAFYAGIAlwMaAccA3QJ9ANID9ABgACQC+AEAAJ8BCwGUA7gC7AOsAwIAmgHWAQUChQGmABQDZQGoACoC
eQLNAeUBRQIRAsoCwwI+A6IAYgFWAN4BOwIvAFAC4wNSA0cAzANmAf8AJgGNA20BegPCA3ECVgL7AZAAmAF+AeIDhAF7An8C
ZQC+A+0B4AIyAmoAJwKCAmkDIAJ8A5IBxgOPAUYB2QKDATkDIQFRAVsCfADUAmMCZwCLACgBJADBA7ECAQKyAIoB2gOYA50D
QgLZACoDtQDuAuQACwJAAVMAwACTAlUAQQPXAvUDrwB2AB8BOADmA98AlQOKArQBIgMQAsQCqgAyAM0CEwD6AyECrwGpAM4A
CgCcAHACXAFsAoABFwKlA+YB8ADlAOAA6QJoAVwAmQCoA7QDqQKwAmACbAGHAd0AMwJxATMBdwG7AKcCJQJrAVwCRwOwAO0D
2ALzAngBZwNyAQkD5AMuAjQB8QHKAeECjwKfA28AhgIuA9oBdgKfAg4DhgFKA94AdwCgAAMDagPsApMDlwLDA8IAbgC6AcUA
HQJvAzcBcQNzAW0DvANBAK8DWQIAAwkBIwKpA0ECZAC5AOoB4wAdAdcDiQDvAtMADgCTAGEDpAFTAwkC9wEPAqYBpgNJAN4D
ngAaAwUBogPfAdoCRwEIAo4BrQH6AEYDIgFdAgcDqwKCA5cAAwGIAXIAcwBWA/kACAD/Ae8AbgFRANEAdQOoAmIDjQLnA6EB
DQFXAUIDvwBDA9UAJwNkAscDJQCIADwBNwNLA5oCQQF8AosCgQM0APMDEgDbA/0D4gHlA5MB4QBqAkYC+ANzAm8CTAHCAQwC
VQFDAHoCkgMuAdsAXgH2A1oB3wNMAsoA7gETAiwAkgAbA5ADyQG2AMMBAgO2AlUD0ALYAdgDtwA8AIwBhQJbASUBWgCqAykC
HAAmA78ClQIOAvsDXwEYAX4AegDnAj0AogIIA1MBpwA=
""";
}
