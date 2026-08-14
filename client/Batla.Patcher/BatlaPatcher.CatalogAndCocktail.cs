using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    static string AppendHiddenLevelCatalogue(ModuleDefMD module)
    {
        var catalogueType = module.Find("MtlwMbnQ4uP1zLY5tD8svm7zz03n", isReflectionName: false)
            ?? throw new InvalidOperationException("Level catalogue type was not found.");
        var levelType = module.Find("TqBjfPHcGLKrhlAxtYLkFdz", isReflectionName: false)
            ?? throw new InvalidOperationException("Level record type was not found.");
        var parser = catalogueType.Methods.Single(method => method.MDToken.Raw == 0x060018D7);
        var listField = catalogueType.Fields.Single(field => field.Name == "UvQKCZSQOLL04oU");
        var constructor = levelType.Methods.Single(method => method.IsInstanceConstructor && method.Parameters.Count == 1);
        var fields = levelType.Fields.ToDictionary(field => field.Name.String, StringComparer.Ordinal);
        var addMethod = parser.Body.Instructions
            .Select(instruction => instruction.Operand)
            .OfType<IMethod>()
            .Single(method => method.Name == "Add" && method.MethodSig?.Params.Count == 1);
        var returnInstruction = parser.Body.Instructions.Single(instruction => instruction.OpCode == OpCodes.Ret);

        returnInstruction.OpCode = OpCodes.Nop;
        returnInstruction.Operand = null;

        var hiddenLevels = new[]
        {
            new HiddenLevel("15", "level_015", 12, Dm: 0, Tdm: 0, Ctf: 1, Koth: 0, PreferredMode: 3),
            new HiddenLevel("26", "level_026", 12, Dm: 0, Tdm: 0, Ctf: 1, Koth: 0, PreferredMode: 3),
            new HiddenLevel("34", "level_034", 12, Dm: 1, Tdm: 1, Ctf: 0, Koth: 0, PreferredMode: 1)
        };

        foreach (var level in hiddenLevels)
        {
            var instructions = parser.Body.Instructions;
            instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
            instructions.Add(Instruction.Create(OpCodes.Ldfld, listField));
            instructions.Add(Instruction.Create(OpCodes.Newobj, constructor));
            AddStringField(instructions, fields["YlD4BJM1uWD4Nmd2"], level.Id);
            AddStringField(instructions, fields["kkQJ5Ob7wZijgiDNxd"], level.SceneName);
            AddIntField(instructions, fields["PAOHYTrwQK6z8vmA99"], level.MaxPlayers);
            AddIntField(instructions, fields["rzLuJ0k9UwfCMRNIV"], level.Dm);
            AddIntField(instructions, fields["ATqY8qazlWPHraP1W"], level.Tdm);
            AddIntField(instructions, fields["cmkBhtBuzXWFOLoVuPTPjk8Usxo"], level.Ctf);
            AddIntField(instructions, fields["MlBRSqlQup543T6VQBn"], level.Koth);
            AddIntField(instructions, fields["AKp84yhE0IzEQyMt87vA0yxRY8bKa"], level.PreferredMode);
            AddStringField(instructions, fields["levgxUC5iRiT77SvMO"], string.Empty);
            AddStringField(instructions, fields["W7Fqn086OZi1iEVjwKNx"], $"{level.SceneName}.png");
            AddIntField(instructions, fields["BrjEyJCCCOqlvvpL9iJW"], 0);
            instructions.Add(Instruction.Create(OpCodes.Callvirt, addMethod));
        }

        parser.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        parser.Body.KeepOldMaxStack = false;
        return "0x060018D7: append hidden level records 15/26/34 to the parsed client catalogue";
    }

    static string InjectCocktailRemoteReplication(ModuleDefMD module)
    {
        const uint classifierToken = 0x0600170B;
        const uint dispatcherToken = 0x06001894;

        var validationError = ValidateCocktailRemoteReplication(
            module,
            expectPatchedClassifierAndGate: false,
            expectTeamChangedHook: false);
        if (validationError is not null)
        {
            throw new InvalidOperationException(
                $"Original cocktail-replication IL is no longer the reviewed SHA-256 build: {validationError}");
        }

        var classifier = (MethodDef)module.ResolveToken(classifierToken);
        var classifierInstructions = classifier.Body.Instructions;
        classifierInstructions[32].OpCode = OpCodes.Sub;
        classifierInstructions[32].Operand = null;
        classifierInstructions[33].OpCode = OpCodes.Ldc_I4_2;
        classifierInstructions[33].Operand = null;
        classifierInstructions[34].OpCode = OpCodes.Clt_Un;
        classifierInstructions[34].Operand = null;
        classifierInstructions[35].OpCode = OpCodes.Nop;
        classifierInstructions[35].Operand = null;
        classifierInstructions[36].OpCode = OpCodes.Ret;
        classifierInstructions[36].Operand = null;
        classifier.Body.KeepOldMaxStack = false;

        var dispatcher = (MethodDef)module.ResolveToken(dispatcherToken);
        var dispatcherInstructions = dispatcher.Body.Instructions;
        var shotTypeLocal = (Local)dispatcherInstructions[3432].Operand;
        var grenadeHandler = (Instruction)dispatcherInstructions[3434].Operand;
        dispatcherInstructions[3432].OpCode = OpCodes.Ldloc_S;
        dispatcherInstructions[3432].Operand = shotTypeLocal;
        dispatcherInstructions[3433].OpCode = OpCodes.Ldc_I4_S;
        dispatcherInstructions[3433].Operand = (sbyte)53;
        dispatcherInstructions[3434].OpCode = OpCodes.Sub;
        dispatcherInstructions[3434].Operand = null;
        dispatcherInstructions[3435].OpCode = OpCodes.Ldc_I4_2;
        dispatcherInstructions[3435].Operand = null;
        dispatcherInstructions[3436].OpCode = OpCodes.Ble_Un;
        dispatcherInstructions[3436].Operand = grenadeHandler;
        dispatcherInstructions[3437].OpCode = OpCodes.Nop;
        dispatcherInstructions[3437].Operand = null;
        dispatcher.Body.KeepOldMaxStack = false;

        return
            $"0x{classifierToken:X8}/0x{dispatcherToken:X8}: type 55 writes/reads its opcode-19/20 unique id " +
            "and enters the stock grenade_55 remote prefab branch";
    }

    static string? VerifyCocktailRemoteReplication(ModuleDefMD module) =>
        ValidateCocktailRemoteReplication(
            module,
            expectPatchedClassifierAndGate: true,
            expectTeamChangedHook: true);

    static string? ValidateCocktailRemoteReplication(
        ModuleDefMD module,
        bool expectPatchedClassifierAndGate,
        bool expectTeamChangedHook)
    {
        const uint classifierToken = 0x0600170B;
        const uint dispatcherToken = 0x06001894;

        var classifier = module.ResolveToken(classifierToken) as MethodDef;
        if (classifier is null ||
            classifier.DeclaringType.FullName != "BatlaWorldHelper.lltbhZ1mUdCPAfTfMhd" ||
            classifier.Name != "oJrMKtMpnO0g9Coh84vUBnMA4Ncb" ||
            !classifier.IsStatic ||
            classifier.MethodSig is null ||
            classifier.MethodSig.Params.Count != 1 ||
            classifier.MethodSig.Params[0].ElementType != ElementType.U1 ||
            classifier.MethodSig.RetType.ElementType != ElementType.Boolean ||
            !classifier.HasBody)
        {
            return $"Unique-id classifier token 0x{classifierToken:X8} lost its reviewed identity/signature/body.";
        }

        var classifierShapeError = ValidateCocktailClassifierShape(
            classifier,
            expectPatchedClassifierAndGate);
        if (classifierShapeError is not null)
        {
            return classifierShapeError;
        }

        var postWriteTokenDelta = expectPatchedClassifierAndGate ? 1u : 0u;
        var postWriteInstructionDelta = expectPatchedClassifierAndGate ? 4 : 0;
        var writerSpecs = new (uint Token, string TypeName, int InstructionCount, int ClassifierCallIndex)[]
        {
            (0x060019B3 + postWriteTokenDelta, "RobotNetUpdateScout", 204 + postWriteInstructionDelta, 88),
            (0x060019F0 + postWriteTokenDelta, "RobotNetUpdateSoldier", 204 + postWriteInstructionDelta, 88),
            (0x06001A33 + postWriteTokenDelta, "RobotNetUpdateTank", 213 + postWriteInstructionDelta, 97)
        };
        foreach (var spec in writerSpecs)
        {
            var writerError = ValidateCocktailOpcode19Writer(module, classifier, spec);
            if (writerError is not null)
            {
                return writerError;
            }
        }

        var dispatcher = module.ResolveToken(dispatcherToken) as MethodDef;
        if (dispatcher is null ||
            dispatcher.DeclaringType.FullName != "Game" ||
            dispatcher.Name != "db4GCSbCv4NOvUs" ||
            dispatcher.IsStatic ||
            dispatcher.MethodSig is null ||
            dispatcher.MethodSig.Params.Count != 1 ||
            dispatcher.MethodSig.Params[0].FullName != "Lidgren.Network.NetIncomingMessage" ||
            dispatcher.MethodSig.RetType.ElementType != ElementType.Void ||
            !dispatcher.HasBody)
        {
            return $"Network dispatcher token 0x{dispatcherToken:X8} lost its reviewed identity/signature/body.";
        }

        var body = dispatcher.Body;
        var instructions = body.Instructions;
        var teamChangedDelta = expectTeamChangedHook ? 4 : 0;
        if (instructions.Count != 4104 + teamChangedDelta ||
            body.Variables.Count != 306 ||
            body.ExceptionHandlers.Count != 5 ||
            body.Variables[155].Type.ElementType != ElementType.U1 ||
            body.Variables[157].Type.ElementType != ElementType.String)
        {
            return
                $"Game dispatcher shape is {instructions.Count} instructions/{body.Variables.Count} locals/" +
                $"{body.ExceptionHandlers.Count} handlers; expected {4104 + teamChangedDelta}/306/5 with byte local 155 and string local 157.";
        }

        var shotTypeLocal = body.Variables[155];
        var uniqueIdLocal = body.Variables[157];
        var readerCallIndex = 2515 + teamChangedDelta;
        if (instructions[readerCallIndex - 1].OpCode != OpCodes.Ldloc_S ||
            instructions[readerCallIndex - 1].Operand != shotTypeLocal ||
            instructions[readerCallIndex].OpCode != OpCodes.Call ||
            instructions[readerCallIndex].Operand != classifier ||
            instructions[readerCallIndex + 1].OpCode != OpCodes.Brfalse ||
            instructions[readerCallIndex + 1].Operand != instructions[readerCallIndex + 5] ||
            instructions[readerCallIndex + 2].OpCode != OpCodes.Ldarg_1 ||
            instructions[readerCallIndex + 3].OpCode != OpCodes.Callvirt ||
            instructions[readerCallIndex + 3].Operand is not IMethod readString ||
            readString.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            readString.Name != "ReadString" ||
            readString.MethodSig?.Params.Count != 0 ||
            readString.MethodSig.RetType.ElementType != ElementType.String ||
            instructions[readerCallIndex + 4].OpCode != OpCodes.Stloc_S ||
            instructions[readerCallIndex + 4].Operand != uniqueIdLocal)
        {
            return "Game opcode-20 reader no longer uses the shared classifier before ReadString into local 157.";
        }

        var grenadeHandlerIndex = 3441 + teamChangedDelta;
        var grenadeHandler = instructions[grenadeHandlerIndex];
        for (var gate = 0; gate < 3; gate++)
        {
            var gateIndex = 3423 + teamChangedDelta + gate * 3;
            if (instructions[gateIndex].OpCode != OpCodes.Ldloc_S ||
                instructions[gateIndex].Operand != shotTypeLocal ||
                !instructions[gateIndex + 1].IsLdcI4() ||
                instructions[gateIndex + 1].GetLdcI4Value() != 50 + gate ||
                instructions[gateIndex + 2].OpCode != OpCodes.Beq ||
                instructions[gateIndex + 2].Operand != grenadeHandler)
            {
                return $"Game opcode-20 grenade gate for runtime type {50 + gate} moved or changed.";
            }
        }

        var cocktailGateIndex = 3432 + teamChangedDelta;
        if (expectPatchedClassifierAndGate)
        {
            if (instructions[cocktailGateIndex].OpCode != OpCodes.Ldloc_S ||
                instructions[cocktailGateIndex].Operand != shotTypeLocal ||
                !instructions[cocktailGateIndex + 1].IsLdcI4() ||
                instructions[cocktailGateIndex + 1].GetLdcI4Value() != 53 ||
                instructions[cocktailGateIndex + 2].OpCode != OpCodes.Sub ||
                !instructions[cocktailGateIndex + 3].IsLdcI4() ||
                instructions[cocktailGateIndex + 3].GetLdcI4Value() != 2 ||
                instructions[cocktailGateIndex + 4].OpCode != OpCodes.Ble_Un ||
                instructions[cocktailGateIndex + 4].Operand != grenadeHandler ||
                instructions[cocktailGateIndex + 5].OpCode != OpCodes.Nop)
            {
                return "Game opcode-20 range gate no longer accepts exactly runtime grenade types 53 through 55.";
            }
        }
        else
        {
            for (var gate = 0; gate < 2; gate++)
            {
                var gateIndex = cocktailGateIndex + gate * 3;
                if (instructions[gateIndex].OpCode != OpCodes.Ldloc_S ||
                    instructions[gateIndex].Operand != shotTypeLocal ||
                    !instructions[gateIndex + 1].IsLdcI4() ||
                    instructions[gateIndex + 1].GetLdcI4Value() != 53 + gate ||
                    instructions[gateIndex + 2].OpCode != OpCodes.Beq ||
                    instructions[gateIndex + 2].Operand != grenadeHandler)
                {
                    return $"Original Game opcode-20 grenade gate for runtime type {53 + gate} moved or changed.";
                }
            }
        }

        var type14GateIndex = 3438 + teamChangedDelta;
        if (instructions[type14GateIndex].OpCode != OpCodes.Ldloc_S ||
            instructions[type14GateIndex].Operand != shotTypeLocal ||
            !instructions[type14GateIndex + 1].IsLdcI4() ||
            instructions[type14GateIndex + 1].GetLdcI4Value() != 14 ||
            instructions[type14GateIndex + 2].OpCode != OpCodes.Bne_Un)
        {
            return "Game opcode-20 type-14 gate after the grenade branch moved or changed.";
        }

        var remoteSpawnCallIndex = 3453 + teamChangedDelta;
        if (instructions[remoteSpawnCallIndex - 2].OpCode != OpCodes.Ldloc_S ||
            instructions[remoteSpawnCallIndex - 2].Operand != shotTypeLocal ||
            instructions[remoteSpawnCallIndex - 1].OpCode != OpCodes.Ldloc_S ||
            instructions[remoteSpawnCallIndex - 1].Operand != uniqueIdLocal ||
            instructions[remoteSpawnCallIndex].OpCode != OpCodes.Callvirt ||
            instructions[remoteSpawnCallIndex].Operand is not IMethod remoteSpawn ||
            remoteSpawn.DeclaringType.FullName != "RobotNetUpdate" ||
            remoteSpawn.Name != "PNg7mstKJPjQ0P2oznDE3ZhZeAx" ||
            remoteSpawn.MethodSig is null ||
            remoteSpawn.MethodSig.Params.Count != 4 ||
            remoteSpawn.MethodSig.Params[2].ElementType != ElementType.U1 ||
            remoteSpawn.MethodSig.Params[3].ElementType != ElementType.String ||
            remoteSpawn.MethodSig.RetType.ElementType != ElementType.Void)
        {
            return "Game opcode-20 grenade handler no longer forwards runtime type/local 155 and unique id/local 157 to RobotNetUpdate.";
        }

        return ValidateCocktailPrefabMappings(module, expectPostWriteTokenShift: expectPatchedClassifierAndGate);
    }

    static string? ValidateCocktailClassifierShape(MethodDef classifier, bool expectPatched)
    {
        var instructions = classifier.Body.Instructions;
        if (instructions.Count != 37 || classifier.Body.Variables.Count != 0)
        {
            return $"Unique-id classifier shape is {instructions.Count} instructions/{classifier.Body.Variables.Count} locals; expected 37/0.";
        }

        var unchangedTypes = new[] { 13, 14, 50, 51, 52, 53 };
        for (var index = 0; index < unchangedTypes.Length; index++)
        {
            var blockIndex = index * 5;
            if (instructions[blockIndex].OpCode != OpCodes.Ldarg_0 ||
                !instructions[blockIndex + 1].IsLdcI4() ||
                instructions[blockIndex + 1].GetLdcI4Value() != unchangedTypes[index] ||
                instructions[blockIndex + 2].OpCode != OpCodes.Bne_Un ||
                instructions[blockIndex + 2].Operand != instructions[blockIndex + 5] ||
                instructions[blockIndex + 3].OpCode != OpCodes.Ldc_I4_1 ||
                instructions[blockIndex + 4].OpCode != OpCodes.Ret)
            {
                return $"Unique-id classifier block for runtime type {unchangedTypes[index]} moved or changed.";
            }
        }

        if (instructions[30].OpCode != OpCodes.Ldarg_0 ||
            !instructions[31].IsLdcI4() ||
            instructions[31].GetLdcI4Value() != 54)
        {
            return "Unique-id classifier tail no longer begins with the reviewed runtime type 54 check.";
        }

        if (expectPatched)
        {
            return instructions[32].OpCode == OpCodes.Sub &&
                   instructions[33].OpCode == OpCodes.Ldc_I4_2 &&
                   instructions[34].OpCode == OpCodes.Clt_Un &&
                   instructions[35].OpCode == OpCodes.Nop &&
                   instructions[36].OpCode == OpCodes.Ret
                ? null
                : "Unique-id classifier tail no longer returns true only for the unsigned range 54..55.";
        }

        return instructions[32].OpCode == OpCodes.Bne_Un &&
               instructions[32].Operand == instructions[35] &&
               instructions[33].OpCode == OpCodes.Ldc_I4_1 &&
               instructions[34].OpCode == OpCodes.Ret &&
               instructions[35].OpCode == OpCodes.Ldc_I4_0 &&
               instructions[36].OpCode == OpCodes.Ret
            ? null
            : "Original unique-id classifier type-54-only tail moved or changed.";
    }

    static string? ValidateCocktailOpcode19Writer(
        ModuleDefMD module,
        MethodDef classifier,
        (uint Token, string TypeName, int InstructionCount, int ClassifierCallIndex) spec)
    {
        var writer = module.ResolveToken(spec.Token) as MethodDef;
        if (writer is null ||
            writer.DeclaringType.FullName != spec.TypeName ||
            writer.Name != "fzcwEWBHqipkNuxlqBmJFL0" ||
            writer.IsStatic ||
            writer.MethodSig is null ||
            writer.MethodSig.Params.Count != 0 ||
            writer.MethodSig.RetType.ElementType != ElementType.Void ||
            !writer.HasBody ||
            writer.Body.Instructions.Count != spec.InstructionCount)
        {
            return
                $"Opcode-19 writer token 0x{spec.Token:X8} no longer has the reviewed {spec.TypeName} identity/body " +
                $"(resolved={writer is not null}, type={writer?.DeclaringType.FullName ?? "null"}, " +
                $"name={writer?.Name.String ?? "null"}, static={writer?.IsStatic.ToString() ?? "null"}, " +
                $"params={writer?.MethodSig?.Params.Count.ToString() ?? "null"}, " +
                $"instructions={writer?.Body?.Instructions.Count.ToString() ?? "null"}, " +
                $"expected={spec.InstructionCount}).";
        }

        var instructions = writer.Body.Instructions;
        var callIndex = spec.ClassifierCallIndex;
        if (instructions[callIndex - 2].OpCode != OpCodes.Ldloc_1 ||
            instructions[callIndex - 1].OpCode != OpCodes.Ldfld ||
            instructions[callIndex - 1].Operand is not IField shotTypeField ||
            shotTypeField.DeclaringType.FullName != "NC_Shoot" ||
            shotTypeField.Name != "stype" ||
            shotTypeField.FieldSig?.Type.ElementType != ElementType.U1 ||
            instructions[callIndex].OpCode != OpCodes.Call ||
            instructions[callIndex].Operand != classifier ||
            instructions[callIndex + 1].OpCode != OpCodes.Brfalse ||
            instructions[callIndex + 1].Operand != instructions[callIndex + 6] ||
            instructions[callIndex + 2].OpCode != OpCodes.Ldloc_2 ||
            instructions[callIndex + 3].OpCode != OpCodes.Ldloc_1 ||
            instructions[callIndex + 4].OpCode != OpCodes.Ldfld ||
            instructions[callIndex + 4].Operand is not IField uniqueIdField ||
            uniqueIdField.DeclaringType.FullName != "NC_Shoot" ||
            uniqueIdField.Name != "unique_id" ||
            uniqueIdField.FieldSig?.Type.ElementType != ElementType.String ||
            instructions[callIndex + 5].OpCode != OpCodes.Callvirt ||
            instructions[callIndex + 5].Operand is not IMethod writeString ||
            writeString.DeclaringType.FullName != "Lidgren.Network.NetBuffer" ||
            writeString.Name != "Write" ||
            writeString.MethodSig is null ||
            writeString.MethodSig.Params.Count != 1 ||
            writeString.MethodSig.Params[0].ElementType != ElementType.String ||
            writeString.MethodSig.RetType.ElementType != ElementType.Void)
        {
            return $"0x{spec.Token:X8} no longer conditionally writes NC_Shoot.unique_id through the shared classifier.";
        }

        return null;
    }

    static string? ValidateCocktailPrefabMappings(ModuleDefMD module, bool expectPostWriteTokenShift)
    {
        var tokenDelta = expectPostWriteTokenShift ? 1u : 0u;
        var soldierProfileDelta = expectPostWriteTokenShift ? 15 : 0;
        var scoutProfileDelta = expectPostWriteTokenShift ? 10 : 0;
        var spawnSpecs = new (
            uint Token,
            string TypeName,
            int InstructionCount,
            int TypeCheckIndex,
            int PrefabLoadIndex,
            int GrenadeIdStoreIndex)[]
        {
            (0x060019D4 + tokenDelta, "RobotNetUpdateSoldier", 275 + soldierProfileDelta, 115, 119, 145 + soldierProfileDelta),
            (0x06001996 + tokenDelta, "RobotNetUpdateScout", 289 + scoutProfileDelta, 122, 126, 153 + scoutProfileDelta),
            (0x06001A17 + tokenDelta, "RobotNetUpdateTank", 275, 116, 120, 156)
        };

        foreach (var spec in spawnSpecs)
        {
            var spawn = module.ResolveToken(spec.Token) as MethodDef;
            if (spawn is null ||
                spawn.DeclaringType.FullName != spec.TypeName ||
                spawn.Name != "PNg7mstKJPjQ0P2oznDE3ZhZeAx" ||
                spawn.IsStatic ||
                spawn.MethodSig is null ||
                spawn.MethodSig.Params.Count != 4 ||
                spawn.MethodSig.Params[0].FullName != "UnityEngine.Vector3" ||
                spawn.MethodSig.Params[1].FullName != "UnityEngine.Vector3" ||
                spawn.MethodSig.Params[2].ElementType != ElementType.U1 ||
                spawn.MethodSig.Params[3].ElementType != ElementType.String ||
                spawn.MethodSig.RetType.ElementType != ElementType.Void ||
                !spawn.HasBody ||
                spawn.Body.Instructions.Count != spec.InstructionCount ||
                spawn.Parameters.Count <= 4)
            {
                return $"Remote grenade spawn token 0x{spec.Token:X8} no longer has the reviewed {spec.TypeName} identity/body.";
            }

            var instructions = spawn.Body.Instructions;
            var typeCheckIndex = spec.TypeCheckIndex;
            var prefabLoadIndex = spec.PrefabLoadIndex;
            if (instructions[typeCheckIndex].OpCode != OpCodes.Ldarg_3 ||
                !instructions[typeCheckIndex + 1].IsLdcI4() ||
                instructions[typeCheckIndex + 1].GetLdcI4Value() != 55 ||
                instructions[typeCheckIndex + 2].OpCode != OpCodes.Bne_Un ||
                instructions[typeCheckIndex + 2].Operand != instructions[prefabLoadIndex + 4] ||
                instructions[prefabLoadIndex - 1].OpCode != OpCodes.Ldarg_0 ||
                instructions[prefabLoadIndex].OpCode != OpCodes.Ldfld ||
                instructions[prefabLoadIndex].Operand is not IField prefabField ||
                prefabField.DeclaringType.FullName != spec.TypeName ||
                prefabField.Name != "granade_type_55_prefab" ||
                prefabField.FieldSig?.Type.FullName != "UnityEngine.Transform" ||
                instructions[prefabLoadIndex + 2].OpCode != OpCodes.Ldc_I4_0)
            {
                return $"0x{spec.Token:X8} no longer maps runtime type 55 to {spec.TypeName}.granade_type_55_prefab with collision disabled.";
            }

            var grenadeIdStoreIndex = spec.GrenadeIdStoreIndex;
            if (instructions[grenadeIdStoreIndex - 1].OpCode != OpCodes.Ldarg_S ||
                instructions[grenadeIdStoreIndex - 1].Operand != spawn.Parameters[4] ||
                instructions[grenadeIdStoreIndex].OpCode != OpCodes.Stfld ||
                instructions[grenadeIdStoreIndex].Operand is not IField grenadeIdField ||
                grenadeIdField.DeclaringType.FullName != "GrenadeScript" ||
                grenadeIdField.Name != "granade_id" ||
                grenadeIdField.FieldSig?.Type.ElementType != ElementType.String)
            {
                return $"0x{spec.Token:X8} no longer copies its unique-id argument into GrenadeScript.granade_id.";
            }
        }

        return null;
    }

}
