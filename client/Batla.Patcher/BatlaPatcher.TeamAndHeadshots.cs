using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    static string InjectTeamChangedActorReset(ModuleDefMD module)
    {
        const uint handlerToken = 0x06001894;
        const uint lookupToken = 0x06001896;
        const uint cleanupToken = 0x06001941;

        var handler = module.ResolveToken(handlerToken) as MethodDef
            ?? throw new InvalidOperationException($"Expected network dispatcher token 0x{handlerToken:X8} was not found.");
        var lookup = module.ResolveToken(lookupToken) as MethodDef
            ?? throw new InvalidOperationException($"Expected player lookup token 0x{lookupToken:X8} was not found.");
        var cleanup = module.ResolveToken(cleanupToken) as MethodDef
            ?? throw new InvalidOperationException($"Expected actor cleanup token 0x{cleanupToken:X8} was not found.");

        if (handler.DeclaringType.FullName != "Game" ||
            handler.Name != "db4GCSbCv4NOvUs" ||
            handler.IsStatic ||
            handler.MethodSig is null ||
            handler.MethodSig.Params.Count != 1 ||
            handler.MethodSig.Params[0].FullName != "Lidgren.Network.NetIncomingMessage" ||
            handler.MethodSig.RetType.ElementType != ElementType.Void ||
            !handler.HasBody)
        {
            throw new InvalidOperationException("Network dispatcher token no longer has the reviewed type/name/signature/body.");
        }

        if (lookup.DeclaringType != handler.DeclaringType ||
            lookup.Name != "xEiyldII2bCFGayp8b" ||
            lookup.IsStatic ||
            lookup.MethodSig is null ||
            lookup.MethodSig.Params.Count != 1 ||
            lookup.MethodSig.Params[0].ElementType != ElementType.I4 ||
            lookup.MethodSig.RetType.FullName != "tZgGRKsU81rn9578C7N9DtZ5zNj60")
        {
            throw new InvalidOperationException("Player lookup token no longer has the reviewed type/name/signature.");
        }

        if (cleanup.DeclaringType.FullName != "tZgGRKsU81rn9578C7N9DtZ5zNj60" ||
            cleanup.Name != "e8Cyy1XrKd6In9n5K7Evi" ||
            cleanup.IsStatic ||
            cleanup.MethodSig is null ||
            cleanup.MethodSig.Params.Count != 0 ||
            cleanup.MethodSig.RetType.ElementType != ElementType.Void ||
            !cleanup.HasBody)
        {
            throw new InvalidOperationException("Actor cleanup token no longer has the reviewed type/name/signature/body.");
        }

        GuardReviewedTeamChangedShape(handler, lookup);

        var instructions = handler.Body.Instructions;
        var actorLocal = (Local)instructions[2030].Operand;
        var originalExitBranch = instructions[2031];
        var hook = new[]
        {
            Instruction.Create(OpCodes.Ldloc_S, actorLocal),
            Instruction.Create(OpCodes.Brfalse_S, originalExitBranch),
            Instruction.Create(OpCodes.Ldloc_S, actorLocal),
            Instruction.Create(OpCodes.Callvirt, cleanup)
        };
        for (var index = 0; index < hook.Length; index++)
        {
            instructions.Insert(2031 + index, hook[index]);
        }

        handler.Body.KeepOldMaxStack = false;
        return $"0x{handlerToken:X8} opcode 31: quietly dispose the existing actor via 0x{cleanupToken:X8} before CreateRobot rebuild";
    }

    static void GuardReviewedTeamChangedShape(MethodDef handler, MethodDef lookup)
    {
        var body = handler.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 4104 ||
            body.Variables.Count != 306 ||
            body.ExceptionHandlers.Count != 5 ||
            body.Variables[122].Type.FullName != "tZgGRKsU81rn9578C7N9DtZ5zNj60" ||
            instructions[2023].OpCode != OpCodes.Ldloc_0 ||
            !instructions[2024].IsLdcI4() ||
            instructions[2024].GetLdcI4Value() != 31 ||
            instructions[2025].OpCode != OpCodes.Bne_Un ||
            instructions[2025].Operand != instructions[2032] ||
            instructions[2026].OpCode != OpCodes.Ldarg_0 ||
            instructions[2027].OpCode != OpCodes.Ldarg_1 ||
            instructions[2028].OpCode != OpCodes.Callvirt ||
            instructions[2028].Operand is not IMethod readInt32 ||
            readInt32.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            readInt32.Name != "ReadInt32" ||
            readInt32.MethodSig is null ||
            readInt32.MethodSig.Params.Count != 0 ||
            readInt32.MethodSig.RetType.ElementType != ElementType.I4 ||
            instructions[2029].OpCode != OpCodes.Call ||
            instructions[2029].Operand != lookup ||
            instructions[2030].OpCode != OpCodes.Stloc_S ||
            instructions[2030].Operand != body.Variables[122] ||
            instructions[2031].OpCode != OpCodes.Br ||
            instructions[2031].Operand != instructions[4097] ||
            instructions[2032].OpCode != OpCodes.Ldloc_0 ||
            !instructions[2033].IsLdcI4() ||
            instructions[2033].GetLdcI4Value() != 32)
        {
            throw new InvalidOperationException(
                "Game opcode-31 dispatcher IL no longer matches the reviewed lookup-only branch; refusing injection.");
        }

        var outerCatch = body.ExceptionHandlers.SingleOrDefault(handler =>
            handler.HandlerType == ExceptionHandlerType.Catch &&
            handler.CatchType?.FullName == "System.Exception");
        if (outerCatch is null ||
            outerCatch.TryStart != instructions[2] ||
            outerCatch.TryEnd != instructions[4098] ||
            outerCatch.HandlerStart != instructions[4098] ||
            outerCatch.HandlerEnd != instructions[4103])
        {
            throw new InvalidOperationException(
                "Game dispatcher outer exception boundary no longer matches the reviewed opcode-31 context; refusing injection.");
        }
    }

    static string? VerifyTeamChangedActorReset(ModuleDefMD module)
    {
        const uint handlerToken = 0x06001894;
        const uint lookupToken = 0x06001896;

        var handler = module.ResolveToken(handlerToken) as MethodDef;
        var lookup = module.ResolveToken(lookupToken) as MethodDef;
        var cleanupType = module.Find("tZgGRKsU81rn9578C7N9DtZ5zNj60", isReflectionName: false);
        var cleanupCandidates = cleanupType?.Methods
            .Where(method => method.Name == "e8Cyy1XrKd6In9n5K7Evi")
            .ToArray() ?? [];
        if (handler is null || lookup is null || cleanupCandidates.Length != 1)
        {
            return $"The dispatcher/lookup tokens did not resolve, or actor cleanup resolved {cleanupCandidates.Length} times.";
        }

        var cleanup = cleanupCandidates[0];

        if (handler.DeclaringType.FullName != "Game" ||
            handler.Name != "db4GCSbCv4NOvUs" ||
            handler.IsStatic ||
            handler.MethodSig is null ||
            handler.MethodSig.Params.Count != 1 ||
            handler.MethodSig.Params[0].FullName != "Lidgren.Network.NetIncomingMessage" ||
            handler.MethodSig.RetType.ElementType != ElementType.Void ||
            !handler.HasBody)
        {
            return "The dispatcher no longer has the reviewed type/name/signature/body.";
        }

        if (lookup.DeclaringType != handler.DeclaringType ||
            lookup.Name != "xEiyldII2bCFGayp8b" ||
            lookup.IsStatic ||
            lookup.MethodSig is null ||
            lookup.MethodSig.Params.Count != 1 ||
            lookup.MethodSig.Params[0].ElementType != ElementType.I4 ||
            lookup.MethodSig.RetType.FullName != "tZgGRKsU81rn9578C7N9DtZ5zNj60" ||
            cleanup.DeclaringType.FullName != "tZgGRKsU81rn9578C7N9DtZ5zNj60" ||
            cleanup.Name != "e8Cyy1XrKd6In9n5K7Evi" ||
            cleanup.IsStatic ||
            cleanup.MethodSig is null ||
            cleanup.MethodSig.Params.Count != 0 ||
            cleanup.MethodSig.RetType.ElementType != ElementType.Void ||
            !cleanup.HasBody)
        {
            return "The lookup or actor-cleanup method no longer has the reviewed identity/signature/body.";
        }

        var body = handler.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 4108 ||
            body.Variables.Count != 306 ||
            body.ExceptionHandlers.Count != 5 ||
            body.Variables[122].Type.FullName != "tZgGRKsU81rn9578C7N9DtZ5zNj60")
        {
            return $"Dispatcher body shape is {instructions.Count} instructions/{body.Variables.Count} locals/" +
                   $"{body.ExceptionHandlers.Count} handlers; expected 4108/306/5 with actor local 122.";
        }

        var actorLocal = body.Variables[122];
        if (instructions[2023].OpCode != OpCodes.Ldloc_0 ||
            !instructions[2024].IsLdcI4() ||
            instructions[2024].GetLdcI4Value() != 31 ||
            instructions[2025].OpCode != OpCodes.Bne_Un ||
            instructions[2025].Operand != instructions[2036] ||
            instructions[2026].OpCode != OpCodes.Ldarg_0 ||
            instructions[2027].OpCode != OpCodes.Ldarg_1 ||
            instructions[2028].OpCode != OpCodes.Callvirt ||
            instructions[2028].Operand is not IMethod readInt32 ||
            readInt32.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            readInt32.Name != "ReadInt32" ||
            readInt32.MethodSig is null ||
            readInt32.MethodSig.Params.Count != 0 ||
            readInt32.MethodSig.RetType.ElementType != ElementType.I4 ||
            instructions[2029].OpCode != OpCodes.Call ||
            instructions[2029].Operand != lookup ||
            instructions[2030].OpCode != OpCodes.Stloc_S ||
            instructions[2030].Operand != actorLocal ||
            instructions[2031].OpCode != OpCodes.Ldloc_S ||
            instructions[2031].Operand != actorLocal ||
            instructions[2032].OpCode != OpCodes.Brfalse_S ||
            instructions[2032].Operand != instructions[2035] ||
            instructions[2033].OpCode != OpCodes.Ldloc_S ||
            instructions[2033].Operand != actorLocal ||
            instructions[2034].OpCode != OpCodes.Callvirt ||
            instructions[2034].Operand != cleanup ||
            instructions[2035].OpCode != OpCodes.Br ||
            instructions[2035].Operand != instructions[4101] ||
            instructions[2036].OpCode != OpCodes.Ldloc_0 ||
            !instructions[2037].IsLdcI4() ||
            instructions[2037].GetLdcI4Value() != 32 ||
            instructions[4101].OpCode != OpCodes.Leave ||
            instructions[4101].Operand != instructions[4107] ||
            instructions[4107].OpCode != OpCodes.Ret)
        {
            return "The opcode-31 null guard/cleanup call/exit branch is missing, duplicated, or moved.";
        }

        var outerCatch = body.ExceptionHandlers.SingleOrDefault(exceptionHandler =>
            exceptionHandler.HandlerType == ExceptionHandlerType.Catch &&
            exceptionHandler.CatchType?.FullName == "System.Exception");
        if (outerCatch is null ||
            outerCatch.TryStart != instructions[2] ||
            outerCatch.TryEnd != instructions[4102] ||
            outerCatch.HandlerStart != instructions[4102] ||
            outerCatch.HandlerEnd != instructions[4107])
        {
            return "The dispatcher outer exception boundary no longer encloses the TeamChanged hook.";
        }

        return null;
    }

    static string InjectHeadshotTargetPayload(ModuleDefMD module)
    {
        uint[] serializerTokens = [0x060019F0, 0x060019B3, 0x06001A33];
        var hitType = RequireField(RequireType(module, "BatlaHit"), "hit_object_type");
        var patched = new List<string>();

        foreach (var token in serializerTokens)
        {
            var serializer = module.ResolveToken(token) as MethodDef
                ?? throw new InvalidOperationException($"Expected shot serializer token 0x{token:X8} was not found.");
            if (serializer.Name != "fzcwEWBHqipkNuxlqBmJFL0" ||
                serializer.IsStatic ||
                serializer.MethodSig is null ||
                serializer.MethodSig.Params.Count != 0 ||
                serializer.MethodSig.RetType.ElementType != ElementType.Void ||
                !serializer.HasBody ||
                serializer.DeclaringType.FullName is not (
                    "RobotNetUpdateSoldier" or "RobotNetUpdateScout" or "RobotNetUpdateTank"))
            {
                throw new InvalidOperationException(
                    $"Shot serializer 0x{token:X8} no longer has the reviewed type/name/signature/body.");
            }

            var instructions = serializer.Body.Instructions;
            var expectedCount = serializer.DeclaringType.FullName == "RobotNetUpdateTank" ? 213 : 204;
            if (instructions.Count != expectedCount || serializer.Body.ExceptionHandlers.Count != 0)
            {
                throw new InvalidOperationException(
                    $"Shot serializer 0x{token:X8} no longer has the reviewed instruction/handler count.");
            }

            var branchIndices = instructions
                .Select((instruction, index) => (instruction, index))
                .Where(pair =>
                    pair.instruction.OpCode == OpCodes.Brtrue &&
                    pair.index > 1 &&
                    instructions[pair.index - 1].OpCode == OpCodes.Ldfld &&
                    instructions[pair.index - 1].Operand == hitType &&
                    instructions[pair.index - 2].IsLdloc() &&
                    pair.index + 9 < instructions.Count &&
                    instructions[pair.index + 1].IsLdloc() &&
                    instructions[pair.index + 2].IsLdloc() &&
                    instructions[pair.index + 3].OpCode == OpCodes.Ldfld &&
                    (instructions[pair.index + 3].Operand as IField)?.Name == "NR")
                .Select(pair => pair.index)
                .ToArray();
            if (branchIndices.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Shot serializer 0x{token:X8} has {branchIndices.Length} reviewed actor-payload branches, expected one.");
            }

            var branchIndex = branchIndices[0];
            var actorPayloadStart = instructions[branchIndex + 1];
            var hitLocal = instructions[branchIndex - 2].Operand as Local
                ?? throw new InvalidOperationException(
                    $"Shot serializer 0x{token:X8} actor-payload hit local was not resolved.");
            var extension = new[]
            {
                Instruction.Create(OpCodes.Ldc_I4_5),
                Instruction.Create(OpCodes.Beq, actorPayloadStart),
                Instruction.Create(OpCodes.Ldloc, hitLocal),
                Instruction.Create(OpCodes.Ldfld, hitType)
            };
            for (var index = 0; index < extension.Length; index++)
            {
                instructions.Insert(branchIndex + index, extension[index]);
            }

            serializer.Body.KeepOldMaxStack = false;
            patched.Add($"0x{token:X8}");
        }

        return $"{string.Join('/', patched)}: include target id/snapshot for headshot object type 5";
    }

    static string? VerifyHeadshotTargetPayload(ModuleDefMD module)
    {
        (uint Token, string TypeName)[] serializers =
        [
            (0x060019F0, "RobotNetUpdateSoldier"),
            (0x060019B3, "RobotNetUpdateScout"),
            (0x06001A33, "RobotNetUpdateTank")
        ];
        foreach (var (token, typeName) in serializers)
        {
            var serializer = module.Find(typeName, isReflectionName: false)?.Methods.SingleOrDefault(method =>
                method.Name == "fzcwEWBHqipkNuxlqBmJFL0" &&
                method.MethodSig?.Params.Count == 0);
            if (serializer?.Body is null)
            {
                return $"Serializer 0x{token:X8} ({typeName}) was not found after write.";
            }

            var instructions = serializer.Body.Instructions;
            var expectedCount = serializer.DeclaringType.FullName == "RobotNetUpdateTank" ? 217 : 208;
            if (instructions.Count != expectedCount)
            {
                return $"Serializer 0x{token:X8} has {instructions.Count} instructions, expected {expectedCount}.";
            }

            var matches = instructions
                .Select((instruction, index) => (instruction, index))
                .Where(pair =>
                    pair.index + 6 < instructions.Count &&
                    pair.instruction.OpCode == OpCodes.Ldfld &&
                    (pair.instruction.Operand as IField)?.Name == "hit_object_type" &&
                    instructions[pair.index + 1].IsLdcI4() &&
                    instructions[pair.index + 1].GetLdcI4Value() == 5 &&
                    instructions[pair.index + 2].OpCode == OpCodes.Beq &&
                    instructions[pair.index + 2].Operand == instructions[pair.index + 6] &&
                    instructions[pair.index + 3].IsLdloc() &&
                    instructions[pair.index + 4].OpCode == OpCodes.Ldfld &&
                    (instructions[pair.index + 4].Operand as IField)?.Name == "hit_object_type" &&
                    instructions[pair.index + 5].OpCode == OpCodes.Brtrue)
                .ToArray();
            if (matches.Length != 1)
            {
                return $"Serializer 0x{token:X8} has {matches.Length} verified type-5 payload branches, expected one.";
            }

            var matchIndex = matches[0].index;
            var hitLocal = instructions[matchIndex - 1].Operand;
            if (instructions[matchIndex + 3].Operand != hitLocal)
            {
                return $"Serializer 0x{token:X8} reloads a different BatlaHit local in its type-5 branch.";
            }
        }

        return null;
    }

    static string InjectDelayedHeadshotPayload(ModuleDefMD module)
    {
        const uint writerToken = 0x060018CD;
        var gameType = RequireType(module, "Game");
        var writer = module.ResolveToken(writerToken) as MethodDef
            ?? throw new InvalidOperationException($"Expected delayed-damage writer token 0x{writerToken:X8} was not found.");
        if (writer.DeclaringType != gameType ||
            writer.Name != "MghNGNVd8KZUtFMzH" ||
            writer.IsStatic ||
            writer.MethodSig is null ||
            writer.MethodSig.Params.Count != 0 ||
            writer.MethodSig.RetType.ElementType != ElementType.Void ||
            !writer.HasBody)
        {
            throw new InvalidOperationException(
                "Delayed-damage writer no longer has the reviewed Game instance signature/body.");
        }

        var body = writer.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 263 ||
            body.Variables.Count != 20 ||
            body.ExceptionHandlers.Count != 1 ||
            body.ExceptionHandlers[0].HandlerType != ExceptionHandlerType.Finally)
        {
            throw new InvalidOperationException(
                "Delayed-damage writer no longer has the reviewed 263-instruction/20-local/finally shape.");
        }

        var primaryTarget = body.Variables[5];
        var headshot = body.Variables[10];
        var message = body.Variables[14];
        var target = body.Variables[18];
        if (primaryTarget.Type.FullName != "CJ7hM1jM5tXCy7Fqnp0GjfiAUom" ||
            headshot.Type.ElementType != ElementType.Boolean ||
            message.Type.FullName != "Lidgren.Network.NetOutgoingMessage" ||
            target.Type.FullName != "CJ7hM1jM5tXCy7Fqnp0GjfiAUom")
        {
            throw new InvalidOperationException(
                "Delayed-damage writer local 5/10/14/18 types no longer match the reviewed target/headshot/message layout.");
        }

        var writeFloat = instructions[218].Operand as IMethod;
        var writeByte = instructions[153].Operand as IMethod;
        if (instructions[210].OpCode != OpCodes.Ldloc_S ||
            instructions[210].Operand != message ||
            instructions[211].OpCode != OpCodes.Ldloc_S ||
            instructions[211].Operand != target ||
            instructions[212].OpCode != OpCodes.Ldfld ||
            (instructions[212].Operand as IField)?.Name != "AGs1VAEp0KbMPVUTThSKRK" ||
            instructions[213].OpCode != OpCodes.Callvirt ||
            (instructions[213].Operand as IMethod)?.MethodSig?.Params.SingleOrDefault()?.ElementType != ElementType.I4 ||
            instructions[214].OpCode != OpCodes.Ldloc_S ||
            instructions[214].Operand != message ||
            instructions[215].OpCode != OpCodes.Ldloc_S ||
            instructions[215].Operand != target ||
            instructions[216].OpCode != OpCodes.Ldfld ||
            (instructions[216].Operand as IField)?.Name != "yzwbokjjx7E1RoNWT6eV" ||
            instructions[217].OpCode != OpCodes.Conv_R4 ||
            instructions[218].OpCode != OpCodes.Callvirt ||
            writeFloat?.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            writeFloat.Name != "Write" ||
            writeFloat.MethodSig?.Params.SingleOrDefault()?.ElementType != ElementType.R4 ||
            writeByte?.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            writeByte.Name != "Write" ||
            writeByte.MethodSig?.Params.SingleOrDefault()?.ElementType != ElementType.U1 ||
            instructions[219].OpCode != OpCodes.Ldloc_S ||
            instructions[219].Operand != body.Variables[17])
        {
            throw new InvalidOperationException(
                "Delayed-damage target write loop no longer matches the reviewed id/snapshot sequence.");
        }

        var extension = new[]
        {
            Instruction.Create(OpCodes.Ldloc, message),
            Instruction.Create(OpCodes.Ldloc, headshot),
            Instruction.Create(OpCodes.Ldloc, target),
            Instruction.Create(OpCodes.Ldloc, primaryTarget),
            Instruction.Create(OpCodes.Ceq),
            Instruction.Create(OpCodes.And),
            Instruction.Create(OpCodes.Conv_U1),
            Instruction.Create(OpCodes.Callvirt, writeByte)
        };
        for (var index = 0; index < extension.Length; index++)
        {
            instructions.Insert(219 + index, extension[index]);
        }

        body.KeepOldMaxStack = false;
        return $"0x{writerToken:X8}: append per-target headshot flag to delayed-damage opcode 22";
    }

    static string? VerifyDelayedHeadshotPayload(ModuleDefMD module)
    {
        var writer = module.Find("Game", isReflectionName: false)?.Methods.SingleOrDefault(method =>
            method.Name == "MghNGNVd8KZUtFMzH" &&
            !method.IsStatic &&
            method.MethodSig?.Params.Count == 0);
        if (writer?.Body is null)
        {
            return "Game delayed-damage writer was not found after write.";
        }

        var body = writer.Body;
        var instructions = body.Instructions;
        if (instructions.Count != 286 ||
            body.Variables.Count != 20 ||
            body.ExceptionHandlers.Count != 1 ||
            body.ExceptionHandlers[0].HandlerType != ExceptionHandlerType.Finally)
        {
            return $"Delayed-damage writer shape is {instructions.Count} instructions/{body.Variables.Count} locals/" +
                   $"{body.ExceptionHandlers.Count} handlers; expected 286/20/1-finally.";
        }

        var primaryTarget = body.Variables[5];
        var headshot = body.Variables[10];
        var message = body.Variables[14];
        var target = body.Variables[18];
        var matches = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.index >= 1 &&
                pair.index + 7 < instructions.Count &&
                pair.instruction.OpCode == OpCodes.Ldloc &&
                pair.instruction.Operand == message &&
                instructions[pair.index - 1].OpCode == OpCodes.Callvirt &&
                (instructions[pair.index - 1].Operand as IMethod)?.MethodSig?.Params.SingleOrDefault()?.ElementType == ElementType.R4 &&
                instructions[pair.index + 1].OpCode == OpCodes.Ldloc &&
                instructions[pair.index + 1].Operand == headshot &&
                instructions[pair.index + 2].OpCode == OpCodes.Ldloc &&
                instructions[pair.index + 2].Operand == target &&
                instructions[pair.index + 3].OpCode == OpCodes.Ldloc &&
                instructions[pair.index + 3].Operand == primaryTarget &&
                instructions[pair.index + 4].OpCode == OpCodes.Ceq &&
                instructions[pair.index + 5].OpCode == OpCodes.And &&
                instructions[pair.index + 6].OpCode == OpCodes.Conv_U1 &&
                instructions[pair.index + 7].OpCode == OpCodes.Callvirt &&
                (instructions[pair.index + 7].Operand as IMethod)?.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                (instructions[pair.index + 7].Operand as IMethod)?.Name == "Write" &&
                (instructions[pair.index + 7].Operand as IMethod)?.MethodSig?.Params.SingleOrDefault()?.ElementType == ElementType.U1)
            .ToArray();
        if (matches.Length != 1)
        {
            return $"Found {matches.Length} strict delayed-headshot target flag sequences, expected one.";
        }

        var flagWriteEnd = matches[0].index + 7;
        if (flagWriteEnd + 1 >= instructions.Count ||
            instructions[flagWriteEnd + 1].OpCode != OpCodes.Ldloc_S ||
            instructions[flagWriteEnd + 1].Operand != body.Variables[17])
        {
            return "Delayed-headshot flag is not immediately followed by the reviewed target-loop increment.";
        }

        return null;
    }

}
