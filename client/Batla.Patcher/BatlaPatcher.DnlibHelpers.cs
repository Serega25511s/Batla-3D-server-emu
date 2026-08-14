using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    static TypeDef RequireType(ModuleDefMD module, string fullName) =>
        module.Find(fullName, isReflectionName: false)
        ?? throw new InvalidOperationException($"Required type {fullName} was not found.");

    static FieldDef RequireField(TypeDef type, string name) =>
        type.Fields.SingleOrDefault(field => field.Name == name)
        ?? throw new InvalidOperationException($"Required field {type.FullName}::{name} was not found exactly once.");

    static MethodDef RequireMethod(TypeDef type, string name, int parameterCount, bool isStatic) =>
        type.Methods.SingleOrDefault(method =>
            method.Name == name &&
            method.MethodSig?.Params.Count == parameterCount &&
            method.IsStatic == isStatic)
        ?? throw new InvalidOperationException(
            $"Required method {type.FullName}::{name}({parameterCount} params, static={isStatic}) was not found exactly once.");

    static IMethod RequireReferencedMethod(
        IEnumerable<MethodDef> methods,
        string description,
        Func<IMethod, bool> predicate)
    {
        var matches = methods
            .Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions)
            .Select(instruction => instruction.Operand)
            .OfType<IMethod>()
            .Where(predicate)
            .GroupBy(method => method.FullName, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidOperationException(
                $"Required reference {description} resolved to {matches.Length} distinct signatures.");
        }

        return matches[0];
    }

    static bool SameReferencedMethod(IMethod? left, IMethod right) =>
        left is not null && string.Equals(left.FullName, right.FullName, StringComparison.Ordinal);

    static void AddStringField(IList<Instruction> instructions, IField field, string value)
    {
        instructions.Add(Instruction.Create(OpCodes.Dup));
        instructions.Add(Instruction.Create(OpCodes.Ldstr, value));
        instructions.Add(Instruction.Create(OpCodes.Stfld, field));
    }

    static void AddIntField(IList<Instruction> instructions, IField field, int value)
    {
        instructions.Add(Instruction.Create(OpCodes.Dup));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4, value));
        instructions.Add(Instruction.Create(OpCodes.Stfld, field));
    }

    static Dictionary<string, string> ParseArguments(string[] values)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < values.Length; index++)
        {
            var current = values[index];
            if (!current.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Unexpected argument: {current}");
            }

            var name = current[2..];
            if (name == "allow-unknown")
            {
                result[name] = "true";
                continue;
            }

            if (++index >= values.Length)
            {
                throw new ArgumentException($"Missing value for --{name}");
            }

            result[name] = values[index];
        }

        return result;
    }

    readonly record struct HiddenLevel(
        string Id,
        string SceneName,
        int MaxPlayers,
        int Dm,
        int Tdm,
        int Ctf,
        int Koth,
        int PreferredMode);

    readonly record struct MinePlacementSequence(
        int WirePositionLoadIndex,
        int WireNormalLoadIndex,
        Local PlacementPosition,
        Local PlacementNormal);
}
