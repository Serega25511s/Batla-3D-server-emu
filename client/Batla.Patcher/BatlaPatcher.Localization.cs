using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    private const string DeathHeaderLocalizationKey = "unity_st_death";
    private const string EnglishLanguageName = "English";
    private const string CorrectEnglishDeathHeader = "Deaths";

    static string RepairEnglishDeathHeader(ModuleDefMD module)
    {
        var localizationType = RequireType(module, "Localization");
        var getText = RequireMethod(
            localizationType,
            "Get",
            parameterCount: 1,
            isStatic: true);
        var getLanguage = RequireMethod(
            localizationType,
            "get_language",
            parameterCount: 0,
            isStatic: true);
        if (getText.Body is null)
        {
            throw new InvalidOperationException("Localization.Get has no method body.");
        }

        var stringEquality = getText.Body.Instructions
            .Select(instruction => instruction.Operand)
            .OfType<IMethod>()
            .SingleOrDefault(method =>
                method.DeclaringType?.FullName == "System.String" &&
                method.Name == "op_Equality" &&
                method.MethodSig?.Params.Count == 2)
            ?? throw new InvalidOperationException(
                "Localization.Get does not reference System.String.op_Equality.");

        var originalFirst = getText.Body.Instructions[0];
        var prefix = new[]
        {
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldstr, DeathHeaderLocalizationKey),
            Instruction.Create(OpCodes.Call, stringEquality),
            Instruction.Create(OpCodes.Brfalse, originalFirst),
            Instruction.Create(OpCodes.Call, getLanguage),
            Instruction.Create(OpCodes.Ldstr, EnglishLanguageName),
            Instruction.Create(OpCodes.Call, stringEquality),
            Instruction.Create(OpCodes.Brfalse, originalFirst),
            Instruction.Create(OpCodes.Ldstr, CorrectEnglishDeathHeader),
            Instruction.Create(OpCodes.Ret)
        };

        for (var index = prefix.Length - 1; index >= 0; index--)
        {
            getText.Body.Instructions.Insert(0, prefix[index]);
        }

        getText.Body.MaxStack = Math.Max(getText.Body.MaxStack, (ushort)2);
        return
            $"Localization.Get: English '{DeathHeaderLocalizationKey}' header " +
            $"'Kills' -> '{CorrectEnglishDeathHeader}'";
    }

    static string? VerifyEnglishDeathHeader(ModuleDefMD module)
    {
        var localizationType = module.Find("Localization", isReflectionName: false);
        var getText = localizationType?.Methods.SingleOrDefault(method =>
            method.Name == "Get" &&
            method.IsStatic &&
            method.MethodSig?.Params.Count == 1);
        if (getText?.Body is null)
        {
            return "Localization.Get is missing.";
        }

        var instructions = getText.Body.Instructions;
        if (instructions.Count < 10 ||
            instructions[0].OpCode != OpCodes.Ldarg_0 ||
            instructions[1].OpCode != OpCodes.Ldstr ||
            !string.Equals(
                instructions[1].Operand as string,
                DeathHeaderLocalizationKey,
                StringComparison.Ordinal) ||
            instructions[4].Operand is not IMethod languageGetter ||
            languageGetter.Name != "get_language" ||
            instructions[5].OpCode != OpCodes.Ldstr ||
            !string.Equals(
                instructions[5].Operand as string,
                EnglishLanguageName,
                StringComparison.Ordinal) ||
            instructions[8].OpCode != OpCodes.Ldstr ||
            !string.Equals(
                instructions[8].Operand as string,
                CorrectEnglishDeathHeader,
                StringComparison.Ordinal) ||
            instructions[9].OpCode != OpCodes.Ret)
        {
            return "expected English death-header guard was not found at method entry.";
        }

        return null;
    }
}
