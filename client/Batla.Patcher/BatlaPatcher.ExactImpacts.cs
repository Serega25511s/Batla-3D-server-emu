using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    private const byte ExactDelayedDamageOpcode = 58;
    private const byte ExactDelayedDamageVersion = 1;

    static string InjectExactDelayedImpactPayload(ModuleDefMD module)
    {
        const uint stockWriterToken = 0x060018CD;
        const string physicalHelperName = "BatlaOfflineReportFragmentation";

        var stockWriter = module.ResolveToken(stockWriterToken) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected delayed-impact writer token 0x{stockWriterToken:X8} was not found.");
        var grenadeType = RequireType(module, "GrenadeScript");
        var physicalHelper = grenadeType.Methods.SingleOrDefault(method =>
            method.Name == physicalHelperName &&
            method.HasBody)
            ?? throw new InvalidOperationException(
                $"Expected injected {physicalHelperName} helper was not found exactly once.");
        if (stockWriter.DeclaringType.FullName != "Game" ||
            stockWriter.Name != "MghNGNVd8KZUtFMzH" ||
            !stockWriter.HasBody ||
            stockWriter.Body.Variables.Count != 20 ||
            stockWriter.Body.Variables[9].Type.FullName != "UnityEngine.Vector3" ||
            stockWriter.Body.Variables[14].Type.FullName != "Lidgren.Network.NetOutgoingMessage")
        {
            throw new InvalidOperationException(
                "Stock delayed-impact writer no longer has the reviewed method/local layout.");
        }

        var reviewedMethods = module.GetTypes()
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody)
            .ToArray();
        var vectorFields = new[] { "x", "y", "z" }
            .Select(name => RequireReferencedField(
                reviewedMethods,
                $"UnityEngine.Vector3::{name}",
                field =>
                    field.DeclaringType.FullName == "UnityEngine.Vector3" &&
                    field.Name == name &&
                    field.FieldSig?.Type.ElementType == ElementType.R4))
            .ToArray();
        var writeByte = RequireReferencedMethod(
            new[] { stockWriter },
            "NetBuffer::Write(Byte)",
            method =>
                method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                method.Name == "Write" &&
                method.MethodSig?.Params.Count == 1 &&
                method.MethodSig.Params[0].ElementType == ElementType.U1);
        var writeFloat = RequireReferencedMethod(
            new[] { stockWriter },
            "NetBuffer::Write(Single)",
            method =>
                method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                method.Name == "Write" &&
                method.MethodSig?.Params.Count == 1 &&
                method.MethodSig.Params[0].ElementType == ElementType.R4);

        PatchExactImpactWriter(
            stockWriter,
            stockWriter.Body.Variables[14],
            stockWriter.Body.Variables[9],
            writeByte,
            writeFloat,
            vectorFields,
            physicalTargetFlags: false);

        var helperLocals = physicalHelper.Body.Variables;
        var helperMessage = helperLocals.SingleOrDefault(local =>
            local.Type.FullName == "Lidgren.Network.NetOutgoingMessage")
            ?? throw new InvalidOperationException(
                "Physical impact helper message local was not resolved exactly once.");
        var helperImpactPosition = helperLocals
            .Where(local => local.Type.FullName == "UnityEngine.Vector3")
            .FirstOrDefault(local =>
                physicalHelper.Body.Instructions.Any(instruction =>
                    instruction.OpCode == OpCodes.Stloc &&
                    instruction.Operand == local))
            ?? throw new InvalidOperationException(
                "Physical impact helper explosion-position local was not resolved.");
        PatchExactImpactWriter(
            physicalHelper,
            helperMessage,
            helperImpactPosition,
            writeByte,
            writeFloat,
            vectorFields,
            physicalTargetFlags: true);

        return
            $"0x{stockWriterToken:X8}/{physicalHelperName}: replace ambiguous opcode 22 with " +
            $"versioned exact-impact opcode {ExactDelayedDamageOpcode}/v{ExactDelayedDamageVersion}";
    }

    private static IField RequireReferencedField(
        IEnumerable<MethodDef> methods,
        string description,
        Func<IField, bool> predicate)
    {
        var matches = methods
            .SelectMany(method => method.Body.Instructions)
            .Select(instruction => instruction.Operand)
            .OfType<IField>()
            .Where(predicate)
            .GroupBy(field => field.FullName, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();
        if (matches.Length != 1)
        {
            throw new InvalidOperationException(
                $"Required reference {description} resolved to {matches.Length} distinct signatures.");
        }

        return matches[0];
    }

    private static void PatchExactImpactWriter(
        MethodDef method,
        Local messageLocal,
        Local impactPositionLocal,
        IMethod writeByte,
        IMethod writeFloat,
        IReadOnlyList<IField> vectorFields,
        bool physicalTargetFlags)
    {
        var instructions = method.Body.Instructions;
        var opcodeLoads = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.instruction.IsLdcI4() &&
                pair.instruction.GetLdcI4Value() == 22 &&
                pair.index > 0 &&
                pair.index + 1 < instructions.Count &&
                instructions[pair.index - 1].IsLdloc() &&
                instructions[pair.index - 1].Operand == messageLocal &&
                instructions[pair.index + 1].OpCode == OpCodes.Callvirt &&
                SameReferencedMethod(
                    instructions[pair.index + 1].Operand as IMethod,
                    writeByte))
            .ToArray();
        if (opcodeLoads.Length != 1)
        {
            throw new InvalidOperationException(
                $"{method.FullName} contains {opcodeLoads.Length} reviewed opcode-22 writes, expected one.");
        }

        var opcodeLoad = opcodeLoads[0].instruction;
        opcodeLoad.OpCode = OpCodes.Ldc_I4_S;
        opcodeLoad.Operand = (sbyte)ExactDelayedDamageOpcode;
        var opcodeWrite = instructions[opcodeLoads[0].index + 1];
        InsertAfter(
            instructions,
            opcodeWrite,
            [
                Instruction.Create(OpCodes.Ldloc, messageLocal),
                Instruction.Create(OpCodes.Ldc_I4_1),
                Instruction.Create(OpCodes.Callvirt, writeByte)
            ]);

        var collisionWrite = instructions
            .SkipWhile(instruction => instruction != opcodeWrite)
            .Skip(1)
            .FirstOrDefault(instruction =>
                instruction.OpCode == OpCodes.Callvirt &&
                SameReferencedMethod(instruction.Operand as IMethod, writeFloat))
            ?? throw new InvalidOperationException(
                $"{method.FullName} collision-time write was not found after the opcode.");
        var positionWrites = new List<Instruction>();
        foreach (var component in vectorFields)
        {
            positionWrites.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
            positionWrites.Add(Instruction.Create(OpCodes.Ldloca, impactPositionLocal));
            positionWrites.Add(Instruction.Create(OpCodes.Ldfld, component));
            positionWrites.Add(Instruction.Create(OpCodes.Callvirt, writeFloat));
        }

        InsertAfter(instructions, collisionWrite, positionWrites);

        if (physicalTargetFlags)
        {
            var targetSnapshotWrite = instructions
                .Select((instruction, index) => (instruction, index))
                .Where(pair =>
                    pair.index >= 3 &&
                    pair.instruction.OpCode == OpCodes.Callvirt &&
                    SameReferencedMethod(pair.instruction.Operand as IMethod, writeFloat) &&
                    instructions[pair.index - 1].OpCode == OpCodes.Ldfld &&
                    (instructions[pair.index - 1].Operand as IField)?.Name ==
                    "yzwbokjjx7E1RoNWT6eV")
                .Select(pair => pair.instruction)
                .SingleOrDefault()
                ?? throw new InvalidOperationException(
                    "Physical impact helper target-snapshot write was not resolved exactly once.");
            InsertAfter(
                instructions,
                targetSnapshotWrite,
                [
                    Instruction.Create(OpCodes.Ldloc, messageLocal),
                    Instruction.Create(OpCodes.Ldc_I4_0),
                    Instruction.Create(OpCodes.Callvirt, writeByte)
                ]);
        }

        method.Body.KeepOldMaxStack = false;
    }

    private static void InsertAfter(
        IList<Instruction> instructions,
        Instruction anchor,
        IEnumerable<Instruction> extension)
    {
        var insertAt = instructions.IndexOf(anchor);
        if (insertAt < 0)
        {
            throw new InvalidOperationException("IL insertion anchor is no longer present.");
        }

        insertAt++;
        foreach (var instruction in extension)
        {
            instructions.Insert(insertAt++, instruction);
        }
    }

    static string? VerifyExactDelayedImpactPayload(ModuleDefMD module)
    {
        var writers = new[]
        {
            module.ResolveToken(0x060018CD) as MethodDef,
            module.Find("GrenadeScript", isReflectionName: false)?.Methods.SingleOrDefault(method =>
                method.Name == "BatlaOfflineReportFragmentation")
        };
        if (writers.Any(method => method?.Body is null))
        {
            return "One or both exact-impact writers were not found after write.";
        }

        foreach (var writer in writers.Cast<MethodDef>())
        {
            var instructions = writer.Body.Instructions;
            var opcodeMatches = instructions.Count(instruction =>
                instruction.IsLdcI4() &&
                instruction.GetLdcI4Value() == ExactDelayedDamageOpcode);
            var legacyOpcodeMatches = instructions.Count(instruction =>
                instruction.IsLdcI4() &&
                instruction.GetLdcI4Value() == 22);
            if (opcodeMatches != 1 || legacyOpcodeMatches != 0)
            {
                return $"{writer.FullName} has exact/legacy opcode counts " +
                       $"{opcodeMatches}/{legacyOpcodeMatches}, expected 1/0.";
            }

            var componentLoads = instructions
                .Where(instruction =>
                    instruction.OpCode == OpCodes.Ldfld &&
                    (instruction.Operand as IField)?.DeclaringType.FullName ==
                    "UnityEngine.Vector3" &&
                    (instruction.Operand as IField)?.Name.String is "x" or "y" or "z")
                .Select(instruction => ((IField)instruction.Operand).Name.String)
                .ToArray();
            foreach (var component in new[] { "x", "y", "z" })
            {
                if (componentLoads.Count(name => name == component) < 1)
                {
                    return $"{writer.FullName} does not serialize exact impact component {component}.";
                }
            }

            var versionWrites = instructions
                .Select((instruction, index) => (instruction, index))
                .Count(pair =>
                    pair.index > 0 &&
                    pair.index + 1 < instructions.Count &&
                    pair.instruction.IsLdcI4() &&
                    pair.instruction.GetLdcI4Value() == ExactDelayedDamageVersion &&
                    instructions[pair.index - 1].IsLdloc() &&
                    instructions[pair.index + 1].OpCode == OpCodes.Callvirt &&
                    (instructions[pair.index + 1].Operand as IMethod)?.MethodSig?
                        .Params.Count == 1 &&
                    (instructions[pair.index + 1].Operand as IMethod)?.MethodSig?
                        .Params[0].ElementType == ElementType.U1);
            if (versionWrites < 1)
            {
                return $"{writer.FullName} does not write exact-impact version 1.";
            }
        }

        var physicalHelper = writers[1]!;
        var physicalFalseFlags = physicalHelper.Body.Instructions
            .Select((instruction, index) => (instruction, index))
            .Count(pair =>
                pair.index > 0 &&
                pair.index + 1 < physicalHelper.Body.Instructions.Count &&
                pair.instruction.IsLdcI4() &&
                pair.instruction.GetLdcI4Value() == 0 &&
                physicalHelper.Body.Instructions[pair.index - 1].IsLdloc() &&
                physicalHelper.Body.Instructions[pair.index + 1].OpCode == OpCodes.Callvirt &&
                (physicalHelper.Body.Instructions[pair.index + 1].Operand as IMethod)?
                    .MethodSig?.Params.Count == 1 &&
                (physicalHelper.Body.Instructions[pair.index + 1].Operand as IMethod)?
                    .MethodSig?.Params[0].ElementType == ElementType.U1);
        return physicalFalseFlags >= 1
            ? null
            : "Physical exact-impact writer does not append the reserved zero target flag.";
    }
}
