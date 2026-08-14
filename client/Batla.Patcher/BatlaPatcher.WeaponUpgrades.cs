using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    private const uint ProjectileSpeedMethodToken = 0x06001902;

    static string RepairPassiveProjectileSpeedReturn(ModuleDefMD module)
    {
        var method = module.ResolveToken(ProjectileSpeedMethodToken) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected projectile-speed method token 0x{ProjectileSpeedMethodToken:X8} was not found.");
        if (method.DeclaringType.FullName != "cK9CWzB7Rk2ZuGKx5vRXDip" ||
            method.Name != "slgue9jX0rDtxwdlLoppMR0cI79" ||
            method.IsStatic ||
            method.MethodSig is null ||
            method.MethodSig.Params.Count != 1 ||
            method.MethodSig.RetType.ElementType != ElementType.R4 ||
            !method.HasBody)
        {
            throw new InvalidOperationException(
                "Projectile-speed method no longer has the reviewed type/name/signature/body.");
        }

        var body = method.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 61 ||
            body.Variables.Count != 1 ||
            body.Variables[0].Type.ElementType != ElementType.R4 ||
            body.ExceptionHandlers.Count != 0 ||
            instructions[58].OpCode != OpCodes.Ldarg_0 ||
            instructions[59].OpCode != OpCodes.Ldfld ||
            (instructions[59].Operand as IField)?.Name != "vkdWve0zrMH2HzR3EWDFE0RX9pZ" ||
            instructions[60].OpCode != OpCodes.Ret)
        {
            throw new InvalidOperationException(
                "Projectile-speed return no longer matches the reviewed 61-instruction broken shape.");
        }

        var expectedUpgradeConstants = new[] { 18, 19, 20 };
        var actualUpgradeConstants = instructions
            .Where(instruction => instruction.IsLdcI4())
            .Select(instruction => instruction.GetLdcI4Value())
            .Where(value => expectedUpgradeConstants.Contains(value))
            .ToArray();
        if (!actualUpgradeConstants.SequenceEqual(expectedUpgradeConstants))
        {
            throw new InvalidOperationException(
                "Projectile-speed method no longer contains the reviewed upgrade ID sequence 18/19/20.");
        }

        var expectedMultipliers = new[] { 1.2f, 2f, 1.1f };
        var actualMultipliers = instructions
            .Where(instruction => instruction.OpCode == OpCodes.Ldc_R4)
            .Select(instruction => (float)instruction.Operand)
            .ToArray();
        if (!actualMultipliers.SequenceEqual(expectedMultipliers))
        {
            throw new InvalidOperationException(
                "Projectile-speed method no longer contains the reviewed multipliers 1.2/2/1.1.");
        }

        instructions[58].OpCode = OpCodes.Ldloc_0;
        instructions[58].Operand = null;
        instructions[59].OpCode = OpCodes.Nop;
        instructions[59].Operand = null;
        return $"0x{ProjectileSpeedMethodToken:X8}: return calculated passive-upgrade projectile speed";
    }

    static string? VerifyPassiveProjectileSpeedReturn(ModuleDefMD module)
    {
        var method = module.ResolveToken(ProjectileSpeedMethodToken) as MethodDef;
        if (method?.Body is null)
        {
            return "Projectile-speed method was not found after write.";
        }

        var instructions = method.Body.Instructions;
        if (instructions.Count != 61 ||
            method.Body.Variables.Count != 1 ||
            method.Body.Variables[0].Type.ElementType != ElementType.R4 ||
            method.Body.ExceptionHandlers.Count != 0 ||
            instructions[58].OpCode != OpCodes.Ldloc_0 ||
            instructions[59].OpCode != OpCodes.Nop ||
            instructions[60].OpCode != OpCodes.Ret)
        {
            return "Projectile-speed return is not the verified ldloc.0/nop/ret sequence.";
        }

        var returnTarget = instructions[58];
        var exitBranches = instructions
            .Count(instruction => ReferenceEquals(instruction.Operand, returnTarget));
        if (exitBranches != 6)
        {
            return $"Projectile-speed method has {exitBranches} exit branches to its calculated return, expected 6.";
        }

        return null;
    }
}
