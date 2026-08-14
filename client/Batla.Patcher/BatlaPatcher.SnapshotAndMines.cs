using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    static string InjectUserSnapshotPositionPayload(ModuleDefMD module)
    {
        const uint writerToken = 0x0600198C;
        const uint physicsStepToken = 0x06001AA7;

        var robotType = RequireType(module, "RobotNetUpdate");
        var snapshotType = RequireType(module, "ysObJ9msqlj81jq38V5WhL8yHuqF");
        var positionField = RequireField(snapshotType, "zGgiIqLprtONa5RTKNr");
        if (positionField.FieldType.FullName != "UnityEngine.Vector3")
        {
            throw new InvalidOperationException(
                "User-snapshot position field no longer has the reviewed UnityEngine.Vector3 type.");
        }

        var physicsStep = module.ResolveToken(physicsStepToken) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected local physics-step token 0x{physicsStepToken:X8} was not found.");
        GuardReviewedSnapshotPositionSource(physicsStep, snapshotType, positionField);

        var writer = module.ResolveToken(writerToken) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected user-snapshot writer token 0x{writerToken:X8} was not found.");
        if (writer.DeclaringType != robotType ||
            writer.Name != "G3VKSYiaG6YMixG8kLGmPNqHIC" ||
            writer.IsStatic ||
            writer.MethodSig is null ||
            writer.MethodSig.Params.Count != 1 ||
            writer.MethodSig.Params[0].FullName != snapshotType.FullName ||
            writer.MethodSig.RetType.ElementType != ElementType.Void ||
            !writer.HasBody)
        {
            throw new InvalidOperationException(
                "User-snapshot writer no longer has the reviewed RobotNetUpdate instance signature/body.");
        }

        var body = writer.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 76 ||
            body.Variables.Count != 3 ||
            body.ExceptionHandlers.Count != 0 ||
            body.Variables[0].Type.FullName != "Lidgren.Network.NetOutgoingMessage" ||
            body.Variables[1].Type.ElementType != ElementType.I4 ||
            body.Variables[2].Type.FullName != "D3OBgdpxqIh9WZuZuLymIj9C1GYtA")
        {
            throw new InvalidOperationException(
                "User-snapshot writer no longer has the reviewed 76-instruction/3-local/no-handler shape.");
        }

        var message = body.Variables[0];
        var pickupIndex = body.Variables[1];
        var writeFloat = instructions[19].Operand as IMethod;
        var vectorX = instructions[17].Operand as IField;
        var vectorY = instructions[23].Operand as IField;
        var vectorZ = instructions[29].Operand as IField;
        if (writeFloat?.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            writeFloat.Name != "Write" ||
            writeFloat.MethodSig?.Params.SingleOrDefault()?.ElementType != ElementType.R4 ||
            vectorX?.DeclaringType.FullName != "UnityEngine.Vector3" ||
            vectorX.Name != "x" ||
            vectorX.FieldSig?.Type.ElementType != ElementType.R4 ||
            vectorY?.DeclaringType.FullName != "UnityEngine.Vector3" ||
            vectorY.Name != "y" ||
            vectorY.FieldSig?.Type.ElementType != ElementType.R4 ||
            vectorZ?.DeclaringType.FullName != "UnityEngine.Vector3" ||
            vectorZ.Name != "z" ||
            vectorZ.FieldSig?.Type.ElementType != ElementType.R4)
        {
            throw new InvalidOperationException(
                "User-snapshot writer float/vector references no longer match the reviewed wire primitives.");
        }

        if (instructions[62].OpCode != OpCodes.Ldloc_1 ||
            instructions[62].Operand is not null ||
            instructions[63].OpCode != OpCodes.Ldarg_1 ||
            instructions[64].OpCode != OpCodes.Ldfld ||
            (instructions[64].Operand as IField)?.Name != "z3h0teQiab8UeRXITvBiPZ" ||
            instructions[65].OpCode != OpCodes.Callvirt ||
            (instructions[65].Operand as IMethod)?.Name != "get_Count" ||
            instructions[66].OpCode != OpCodes.Blt ||
            instructions[66].Operand != instructions[41] ||
            instructions[67].OpCode != OpCodes.Ldsfld ||
            (instructions[67].Operand as IField)?.DeclaringType.FullName != "Game" ||
            (instructions[67].Operand as IField)?.Name != "peer" ||
            instructions[68].OpCode != OpCodes.Callvirt ||
            (instructions[68].Operand as IMethod)?.Name != "get_ServerConnection" ||
            instructions[69].OpCode != OpCodes.Brfalse ||
            instructions[69].Operand != instructions[75] ||
            instructions[75].OpCode != OpCodes.Ret)
        {
            throw new InvalidOperationException(
                "User-snapshot writer pickup-loop exit/send boundary no longer matches the reviewed layout.");
        }

        var extension = new[]
        {
            Instruction.Create(OpCodes.Ldloc, message),
            Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldflda, positionField),
            Instruction.Create(OpCodes.Ldfld, vectorX),
            Instruction.Create(OpCodes.Conv_R4),
            Instruction.Create(OpCodes.Callvirt, writeFloat),
            Instruction.Create(OpCodes.Ldloc, message),
            Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldflda, positionField),
            Instruction.Create(OpCodes.Ldfld, vectorY),
            Instruction.Create(OpCodes.Conv_R4),
            Instruction.Create(OpCodes.Callvirt, writeFloat),
            Instruction.Create(OpCodes.Ldloc, message),
            Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldflda, positionField),
            Instruction.Create(OpCodes.Ldfld, vectorZ),
            Instruction.Create(OpCodes.Conv_R4),
            Instruction.Create(OpCodes.Callvirt, writeFloat)
        };
        for (var index = 0; index < extension.Length; index++)
        {
            instructions.Insert(67 + index, extension[index]);
        }

        body.KeepOldMaxStack = false;
        return $"0x{writerToken:X8}: append post-physics local world position to opcode 52";
    }

    static void GuardReviewedSnapshotPositionSource(
        MethodDef physicsStep,
        TypeDef snapshotType,
        FieldDef positionField)
    {
        if (physicsStep.DeclaringType.FullName != "CJ7hM1jM5tXCy7Fqnp0GjfiAUom" ||
            physicsStep.Name != "H3HozQoI9dJPNfkdihjMBLq" ||
            physicsStep.IsStatic ||
            physicsStep.MethodSig is null ||
            physicsStep.MethodSig.Params.Count != 2 ||
            physicsStep.MethodSig.Params[0].FullName != snapshotType.FullName ||
            physicsStep.MethodSig.Params[1].ElementType != ElementType.Boolean ||
            physicsStep.MethodSig.RetType.ElementType != ElementType.Void ||
            !physicsStep.HasBody)
        {
            throw new InvalidOperationException(
                "Local physics-step method no longer has the reviewed identity/signature/body.");
        }

        var body = physicsStep.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 148 ||
            body.Variables.Count != 10 ||
            body.ExceptionHandlers.Count != 0 ||
            instructions[121].OpCode != OpCodes.Ldarg_1 ||
            instructions[122].OpCode != OpCodes.Ldarg_0 ||
            instructions[123].OpCode != OpCodes.Ldfld ||
            (instructions[123].Operand as IField)?.FieldSig?.Type.FullName != "YEb2dVkQ5dCPTGlNW5" ||
            instructions[124].OpCode != OpCodes.Callvirt ||
            (instructions[124].Operand as IMethod)?.Name != "fTjn6l6pq1Y7tco7ly" ||
            (instructions[124].Operand as IMethod)?.MethodSig?.Params.Count != 0 ||
            (instructions[124].Operand as IMethod)?.MethodSig?.RetType.FullName != "UnityEngine.Vector3" ||
            instructions[125].OpCode != OpCodes.Stfld ||
            instructions[125].Operand != positionField)
        {
            throw new InvalidOperationException(
                "Local physics step no longer stores its resolved mover position in the reviewed snapshot field.");
        }
    }

    static string? VerifyUserSnapshotPositionPayload(ModuleDefMD module)
    {
        var writer = module.Find("RobotNetUpdate", isReflectionName: false)?.Methods.SingleOrDefault(method =>
            method.Name == "G3VKSYiaG6YMixG8kLGmPNqHIC" &&
            !method.IsStatic &&
            method.MethodSig?.Params.Count == 1 &&
            method.MethodSig.Params[0].FullName == "ysObJ9msqlj81jq38V5WhL8yHuqF");
        if (writer?.Body is null)
        {
            return "RobotNetUpdate user-snapshot writer was not found after write.";
        }

        var body = writer.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 94 ||
            body.Variables.Count != 3 ||
            body.ExceptionHandlers.Count != 0)
        {
            return $"User-snapshot writer shape is {instructions.Count} instructions/" +
                   $"{body.Variables.Count} locals/{body.ExceptionHandlers.Count} handlers; expected 94/3/0.";
        }

        var message = body.Variables[0];
        var expectedComponents = new[] { "x", "y", "z" };
        for (var component = 0; component < expectedComponents.Length; component++)
        {
            var start = 67 + component * 6;
            if (instructions[start].OpCode != OpCodes.Ldloc ||
                instructions[start].Operand != message ||
                instructions[start + 1].OpCode != OpCodes.Ldarg_1 ||
                instructions[start + 2].OpCode != OpCodes.Ldflda ||
                (instructions[start + 2].Operand as IField)?.Name != "zGgiIqLprtONa5RTKNr" ||
                instructions[start + 3].OpCode != OpCodes.Ldfld ||
                (instructions[start + 3].Operand as IField)?.DeclaringType.FullName != "UnityEngine.Vector3" ||
                (instructions[start + 3].Operand as IField)?.Name != expectedComponents[component] ||
                instructions[start + 4].OpCode != OpCodes.Conv_R4 ||
                instructions[start + 5].OpCode != OpCodes.Callvirt ||
                (instructions[start + 5].Operand as IMethod)?.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
                (instructions[start + 5].Operand as IMethod)?.Name != "Write" ||
                (instructions[start + 5].Operand as IMethod)?.MethodSig?.Params.SingleOrDefault()?.ElementType != ElementType.R4)
            {
                return $"Position component {expectedComponents[component]} is missing or moved from the pickup-loop boundary.";
            }
        }

        if (instructions[66].OpCode != OpCodes.Blt ||
            instructions[66].Operand != instructions[41] ||
            instructions[85].OpCode != OpCodes.Ldsfld ||
            (instructions[85].Operand as IField)?.Name != "peer" ||
            instructions[87].OpCode != OpCodes.Brfalse ||
            instructions[87].Operand != instructions[93] ||
            instructions[93].OpCode != OpCodes.Ret)
        {
            return "Position payload is not strictly between the pickup loop and the existing send guard.";
        }

        return null;
    }

    static string InjectExactMinePlacementPayload(ModuleDefMD module)
    {
        var patchedMethods = 0;
        foreach (var typeName in new[] { "RobotNetUpdateSoldier", "RobotNetUpdateScout", "RobotNetUpdateTank" })
        {
            var type = RequireType(module, typeName);
            foreach (var method in type.Methods.Where(candidate => candidate.HasBody))
            {
                if (!TryFindMinePlacementSequence(method, out var sequence))
                {
                    continue;
                }

                var instructions = method.Body.Instructions;
                instructions[sequence.WirePositionLoadIndex].OpCode = OpCodes.Ldloc;
                instructions[sequence.WirePositionLoadIndex].Operand = sequence.PlacementPosition;
                instructions[sequence.WireNormalLoadIndex].OpCode = OpCodes.Ldloc;
                instructions[sequence.WireNormalLoadIndex].Operand = sequence.PlacementNormal;
                method.Body.KeepOldMaxStack = false;
                patchedMethods++;
            }
        }

        if (patchedMethods != 3)
        {
            throw new InvalidOperationException(
                $"Found {patchedMethods} reviewed mine-placement serializers, expected exactly three.");
        }

        return "all three class type-13 packets now carry resolved mine position/surface normal";
    }

    static string? VerifyExactMinePlacementPayload(ModuleDefMD module)
    {
        var verifiedMethods = 0;
        foreach (var typeName in new[] { "RobotNetUpdateSoldier", "RobotNetUpdateScout", "RobotNetUpdateTank" })
        {
            var type = module.Find(typeName, isReflectionName: false);
            if (type is null)
            {
                return $"Type {typeName} was not found after write.";
            }

            foreach (var method in type.Methods.Where(candidate => candidate.HasBody))
            {
                if (!TryFindMinePlacementSequence(method, out var sequence))
                {
                    continue;
                }

                var instructions = method.Body.Instructions;
                if (!instructions[sequence.WirePositionLoadIndex].IsLdloc() ||
                    instructions[sequence.WirePositionLoadIndex].Operand != sequence.PlacementPosition ||
                    !instructions[sequence.WireNormalLoadIndex].IsLdloc() ||
                    instructions[sequence.WireNormalLoadIndex].Operand != sequence.PlacementNormal)
                {
                    return $"0x{method.MDToken.Raw:X8} does not serialize its resolved mine transform.";
                }

                verifiedMethods++;
            }
        }

        return verifiedMethods == 3
            ? null
            : $"Verified {verifiedMethods} mine-placement serializers, expected exactly three.";
    }

    static bool TryFindMinePlacementSequence(
        MethodDef method,
        out MinePlacementSequence sequence)
    {
        sequence = default;
        var instructions = method.Body.Instructions;
        var placementCalls = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.index >= 4 &&
                pair.instruction.OpCode == OpCodes.Callvirt &&
                pair.instruction.Operand is IMethod called &&
                called.Name == "LepkYE88JtvVeVI78u4WTvPGwh8jx" &&
                called.MethodSig?.Params.Count == 3 &&
                called.MethodSig.Params[0].FullName == "System.String" &&
                called.MethodSig.Params[1].FullName == "UnityEngine.Vector3" &&
                called.MethodSig.Params[2].FullName == "UnityEngine.Vector3" &&
                instructions[pair.index - 3].IsLdloc() &&
                instructions[pair.index - 2].IsLdloc() &&
                instructions[pair.index - 1].IsLdloc())
            .ToArray();
        if (placementCalls.Length == 0)
        {
            return false;
        }

        if (placementCalls.Length != 1)
        {
            throw new InvalidOperationException(
                $"0x{method.MDToken.Raw:X8} has {placementCalls.Length} mine-placement calls, expected one.");
        }

        var callIndex = placementCalls[0].index;
        var placementPosition = instructions[callIndex - 2].Operand as Local
            ?? throw new InvalidOperationException(
                $"0x{method.MDToken.Raw:X8} mine placement position is no longer a reviewed local.");
        var placementNormal = instructions[callIndex - 1].Operand as Local
            ?? throw new InvalidOperationException(
                $"0x{method.MDToken.Raw:X8} mine placement normal is no longer a reviewed local.");
        if (placementPosition.Type.FullName != "UnityEngine.Vector3" ||
            placementNormal.Type.FullName != "UnityEngine.Vector3")
        {
            throw new InvalidOperationException(
                $"0x{method.MDToken.Raw:X8} mine placement locals are no longer Vector3 values.");
        }

        var uniqueIdStoreIndex = -1;
        Local? commandLocal = null;
        for (var index = callIndex - 1; index >= Math.Max(2, callIndex - 80); index--)
        {
            if (instructions[index].OpCode != OpCodes.Stfld ||
                instructions[index].Operand is not IField field ||
                field.DeclaringType.FullName != "NC_Shoot" ||
                field.Name != "unique_id" ||
                !instructions[index - 2].IsLdloc() ||
                instructions[index - 2].Operand is not Local candidate)
            {
                continue;
            }

            uniqueIdStoreIndex = index;
            commandLocal = candidate;
            break;
        }

        if (uniqueIdStoreIndex < 0 || commandLocal?.Type.FullName != "NC_Shoot")
        {
            throw new InvalidOperationException(
                $"0x{method.MDToken.Raw:X8} reviewed mine NC_Shoot command was not found.");
        }

        var wirePositionLoadIndex = FindMineVectorStoreLoad(
            method,
            commandLocal,
            "h_spoint",
            uniqueIdStoreIndex);
        var wireNormalLoadIndex = FindMineVectorStoreLoad(
            method,
            commandLocal,
            "h_dir",
            uniqueIdStoreIndex);
        sequence = new MinePlacementSequence(
            wirePositionLoadIndex,
            wireNormalLoadIndex,
            placementPosition,
            placementNormal);
        return true;
    }

    static int FindMineVectorStoreLoad(
        MethodDef method,
        Local commandLocal,
        string fieldName,
        int beforeIndex)
    {
        var instructions = method.Body.Instructions;
        for (var index = beforeIndex - 1; index >= Math.Max(2, beforeIndex - 40); index--)
        {
            if (instructions[index].OpCode != OpCodes.Stfld ||
                instructions[index].Operand is not IField field ||
                field.DeclaringType.FullName != "NC_Shoot" ||
                field.Name != fieldName ||
                !instructions[index - 2].IsLdloc() ||
                instructions[index - 2].Operand != commandLocal ||
                !instructions[index - 1].IsLdloc() ||
                instructions[index - 1].Operand is not Local vectorLocal ||
                vectorLocal.Type.FullName != "UnityEngine.Vector3")
            {
                continue;
            }

            return index - 1;
        }

        throw new InvalidOperationException(
            $"0x{method.MDToken.Raw:X8} reviewed NC_Shoot.{fieldName} local store was not found.");
    }

    static string RepairSoldierMineArmingConfiguration(ModuleDefMD module)
    {
        var method = RequireType(module, "RobotNetUpdateSoldier")
            .Methods.SingleOrDefault(candidate =>
                candidate.Name == "LepkYE88JtvVeVI78u4WTvPGwh8jx" &&
                candidate.MethodSig?.Params.Count == 3)
            ?? throw new InvalidOperationException(
                "Expected reviewed Soldier mine-spawn method was not found.");
        var error = ValidateSoldierMineArmingConfiguration(method, expectedConfiguration: 12);
        if (error is not null)
        {
            throw new InvalidOperationException(error);
        }

        method.Body.Instructions[6].OpCode = OpCodes.Ldc_I4_S;
        method.Body.Instructions[6].Operand = (sbyte)13;
        return $"0x{method.MDToken.Raw:X8}: Soldier mine visual uses Mine00 config 13 (3 s arming cue), not flamethrower config 12";
    }

    static string? VerifySoldierMineArmingConfiguration(ModuleDefMD module)
    {
        var method = module.Find("RobotNetUpdateSoldier", isReflectionName: false)?
            .Methods.SingleOrDefault(candidate =>
                candidate.Name == "LepkYE88JtvVeVI78u4WTvPGwh8jx" &&
                candidate.MethodSig?.Params.Count == 3);
        return method is null
            ? "Reviewed Soldier mine-spawn method was not found."
            : ValidateSoldierMineArmingConfiguration(method, expectedConfiguration: 13);
    }

    static string? ValidateSoldierMineArmingConfiguration(
        MethodDef method,
        int expectedConfiguration)
    {
        if (method.DeclaringType.FullName != "RobotNetUpdateSoldier" ||
            method.Name != "LepkYE88JtvVeVI78u4WTvPGwh8jx" ||
            method.MethodSig is null ||
            method.MethodSig.Params.Count != 3 ||
            method.MethodSig.Params[0].FullName != "System.String" ||
            method.MethodSig.Params[1].FullName != "UnityEngine.Vector3" ||
            method.MethodSig.Params[2].FullName != "UnityEngine.Vector3" ||
            !method.HasBody)
        {
            return
                $"0x{method.MDToken.Raw:X8} no longer has the reviewed Soldier mine-spawn shape " +
                $"(type={method.DeclaringType.FullName}, name={method.Name}, " +
                $"params={method.MethodSig?.Params.Count.ToString() ?? "null"}, " +
                $"signature={method.MethodSig}, body={method.HasBody}).";
        }

        var instructions = method.Body.Instructions;
        if (instructions.Count != 46 ||
            instructions[6].GetLdcI4Value() != expectedConfiguration ||
            instructions[7].OpCode != OpCodes.Callvirt ||
            (instructions[7].Operand as IMethod)?.Name != "get_Item" ||
            (instructions[7].Operand as IMethod)?.DeclaringType.FullName !=
                "System.Collections.Generic.Dictionary`2<System.Byte,cK9CWzB7Rk2ZuGKx5vRXDip>" ||
            instructions[13].OpCode != OpCodes.Callvirt ||
            (instructions[13].Operand as IMethod)?.Name != "v8Tpulaa4Kskg6QQOiCX" ||
            (instructions[13].Operand as IMethod)?.DeclaringType.FullName != "Game")
        {
            return $"0x{method.MDToken.Raw:X8} Soldier mine configuration lookup moved or changed.";
        }

        return null;
    }

}
