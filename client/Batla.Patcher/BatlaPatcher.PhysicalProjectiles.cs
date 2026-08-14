using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    static string InjectPhysicalWeaponProfilePropagation(ModuleDefMD module)
    {
        const uint soldierSpawnToken = 0x060019D4;
        const uint scoutSpawnToken = 0x06001996;
        const uint tankSpawnToken = 0x06001A17;
        const uint tankClusterExplosionToken = 0x06001917;

        var grenadeType = RequireType(module, "GrenadeScript");
        var robotNetUpdateType = RequireType(module, "RobotNetUpdate");
        var playerType = RequireType(module, "CJ7hM1jM5tXCy7Fqnp0GjfiAUom");
        var profileType = RequireType(module, "cK9CWzB7Rk2ZuGKx5vRXDip");
        var grenadeTypeField = RequireField(grenadeType, "type");
        var grenadeOwnerClassField = RequireField(grenadeType, "owner_class");
        var grenadeProfileField = RequireField(grenadeType, "wp");
        var playerField = RequireField(robotNetUpdateType, "p");
        var playerClassField = RequireField(playerType, "Q9gU4A9W39pjlU3YYgrgWmB6rC5u");
        var playerProfilesField = RequireField(playerType, "xZRZARf3DF57ToXMFh");
        if (grenadeProfileField.FieldType.FullName != profileType.FullName ||
            !playerProfilesField.FieldType.FullName.Contains(
                profileType.FullName,
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Grenade/profile dictionary types no longer match the reviewed physical-projectile layout.");
        }

        var soldierSpawn = RequirePhysicalSpawn(
            module,
            soldierSpawnToken,
            "RobotNetUpdateSoldier");
        var scoutSpawn = RequirePhysicalSpawn(
            module,
            scoutSpawnToken,
            "RobotNetUpdateScout");
        var tankSpawn = RequirePhysicalSpawn(
            module,
            tankSpawnToken,
            "RobotNetUpdateTank");
        var clusterExplosion = module.ResolveToken(tankClusterExplosionToken) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected Tank cluster explosion token 0x{tankClusterExplosionToken:X8} was not found.");
        if (clusterExplosion.DeclaringType != grenadeType ||
            clusterExplosion.Name != "huBcLyqXsvShPk1k2LMFBuT6eMhy" ||
            !clusterExplosion.HasBody)
        {
            throw new InvalidOperationException(
                "Tank cluster explosion method no longer has the reviewed identity/body.");
        }

        var profileDictionaryLoads = tankSpawn.Body.Instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.instruction.OpCode == OpCodes.Ldfld &&
                pair.instruction.Operand == playerProfilesField)
            .ToArray();
        if (profileDictionaryLoads.Length != 1)
        {
            throw new InvalidOperationException(
                $"Tank type-14 spawn contains {profileDictionaryLoads.Length} selected-profile dictionary loads, expected one.");
        }

        var profileLookup = tankSpawn.Body.Instructions
            .Skip(profileDictionaryLoads[0].index + 1)
            .Take(3)
            .Where(instruction => instruction.OpCode == OpCodes.Callvirt)
            .Select(instruction => instruction.Operand as IMethod)
            .SingleOrDefault(method =>
                method?.Name == "get_Item" &&
                method.MethodSig?.Params.Count == 1)
            ?? throw new InvalidOperationException(
                "Tank selected-profile dictionary lookup was not resolved after its reviewed field load.");

        InjectParentProfile(
            soldierSpawn,
            grenadeTypeField,
            grenadeOwnerClassField,
            grenadeProfileField,
            playerField,
            playerClassField,
            playerProfilesField,
            profileLookup,
            setOwnerClass: true);
        InjectParentProfile(
            scoutSpawn,
            grenadeTypeField,
            grenadeOwnerClassField,
            grenadeProfileField,
            playerField,
            playerClassField,
            playerProfilesField,
            profileLookup,
            setOwnerClass: false);
        InjectTankChildProfile(
            clusterExplosion,
            grenadeOwnerClassField,
            grenadeProfileField);

        return
            $"0x{soldierSpawnToken:X8}/0x{scoutSpawnToken:X8}/0x{tankClusterExplosionToken:X8}: " +
            "propagate the selected type-14 profile to Soldier/Scout parents and every Tank RPG child";
    }

    private static MethodDef RequirePhysicalSpawn(
        ModuleDefMD module,
        uint token,
        string expectedType)
    {
        var method = module.ResolveToken(token) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected physical-projectile spawn token 0x{token:X8} was not found.");
        if (method.DeclaringType.FullName != expectedType ||
            method.Name != "PNg7mstKJPjQ0P2oznDE3ZhZeAx" ||
            method.MethodSig is null ||
            method.MethodSig.Params.Count != 4 ||
            method.MethodSig.Params[0].FullName != "UnityEngine.Vector3" ||
            method.MethodSig.Params[1].FullName != "UnityEngine.Vector3" ||
            method.MethodSig.Params[2].FullName != "System.Byte" ||
            method.MethodSig.Params[3].FullName != "System.String" ||
            !method.HasBody)
        {
            throw new InvalidOperationException(
                $"Physical-projectile spawn token 0x{token:X8} no longer has the reviewed identity/signature/body.");
        }

        return method;
    }

    private static void InjectParentProfile(
        MethodDef spawn,
        FieldDef grenadeTypeField,
        FieldDef grenadeOwnerClassField,
        FieldDef grenadeProfileField,
        IField playerField,
        FieldDef playerClassField,
        FieldDef playerProfilesField,
        IMethod profileLookup,
        bool setOwnerClass)
    {
        var instructions = spawn.Body.Instructions;
        var typeStores = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.instruction.OpCode == OpCodes.Stfld &&
                pair.instruction.Operand == grenadeTypeField)
            .ToArray();
        var grenadeLocal = typeStores.Length == 1
            ? instructions
                .Skip(Math.Max(0, typeStores[0].index - 4))
                .Take(Math.Min(4, typeStores[0].index))
                .Where(instruction => instruction.IsLdloc())
                .Select(instruction => instruction.Operand as Local)
                .LastOrDefault(local => local is not null)
            : null;
        if (typeStores.Length != 1 || grenadeLocal is null)
        {
            throw new InvalidOperationException(
                $"{spawn.DeclaringType.FullName} type-14 grenade local/type assignment was not resolved exactly once.");
        }

        var insertAt = typeStores[0].index + 1;
        var continueInstruction = instructions[insertAt];
        var extension = new List<Instruction>
        {
            Instruction.Create(OpCodes.Ldarg_3),
            Instruction.Create(OpCodes.Ldc_I4_S, (sbyte)14),
            Instruction.Create(OpCodes.Bne_Un, continueInstruction)
        };
        if (setOwnerClass)
        {
            extension.Add(Instruction.Create(OpCodes.Ldloc, grenadeLocal));
            extension.Add(Instruction.Create(OpCodes.Ldarg_0));
            extension.Add(Instruction.Create(OpCodes.Ldfld, playerField));
            extension.Add(Instruction.Create(OpCodes.Ldfld, playerClassField));
            extension.Add(Instruction.Create(OpCodes.Stfld, grenadeOwnerClassField));
        }

        extension.Add(Instruction.Create(OpCodes.Ldloc, grenadeLocal));
        extension.Add(Instruction.Create(OpCodes.Ldarg_0));
        extension.Add(Instruction.Create(OpCodes.Ldfld, playerField));
        extension.Add(Instruction.Create(OpCodes.Ldfld, playerProfilesField));
        extension.Add(Instruction.Create(OpCodes.Ldc_I4_S, (sbyte)14));
        extension.Add(Instruction.Create(OpCodes.Callvirt, profileLookup));
        extension.Add(Instruction.Create(OpCodes.Stfld, grenadeProfileField));

        for (var index = 0; index < extension.Count; index++)
        {
            instructions.Insert(insertAt + index, extension[index]);
        }

        spawn.Body.KeepOldMaxStack = false;
    }

    private static void InjectTankChildProfile(
        MethodDef clusterExplosion,
        FieldDef grenadeOwnerClassField,
        FieldDef grenadeProfileField)
    {
        var instructions = clusterExplosion.Body.Instructions;
        var ownerStores = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.instruction.OpCode == OpCodes.Stfld &&
                pair.instruction.Operand == grenadeOwnerClassField &&
                pair.index >= 2 &&
                instructions[pair.index - 2].IsLdloc() &&
                instructions[pair.index - 1].IsLdcI4() &&
                instructions[pair.index - 1].GetLdcI4Value() == 3)
            .ToArray();
        if (ownerStores.Length != 1 ||
            instructions[ownerStores[0].index - 2].Operand is not Local childLocal)
        {
            throw new InvalidOperationException(
                "Tank RPG child owner-class assignment was not resolved exactly once.");
        }

        var insertAt = ownerStores[0].index + 1;
        Instruction[] extension =
        [
            Instruction.Create(OpCodes.Ldloc, childLocal),
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, grenadeProfileField),
            Instruction.Create(OpCodes.Stfld, grenadeProfileField)
        ];
        for (var index = 0; index < extension.Length; index++)
        {
            instructions.Insert(insertAt + index, extension[index]);
        }

        clusterExplosion.Body.KeepOldMaxStack = false;
    }

    static string? VerifyPhysicalWeaponProfilePropagation(ModuleDefMD module)
    {
        var grenadeType = module.Find("GrenadeScript", isReflectionName: false);
        if (grenadeType is null)
        {
            return "GrenadeScript was not found.";
        }

        string[] expected =
        {
            "RobotNetUpdateSoldier",
            "RobotNetUpdateScout"
        };
        foreach (var typeName in expected)
        {
            var method = module.Find(typeName, isReflectionName: false)?.Methods.SingleOrDefault(candidate =>
                candidate.Name == "PNg7mstKJPjQ0P2oznDE3ZhZeAx" &&
                candidate.MethodSig?.Params.Count == 4);
            if (method?.Body is null)
            {
                return $"{typeName} physical parent was not found after write.";
            }

            var profileStores = method.Body.Instructions.Count(instruction =>
                instruction.OpCode == OpCodes.Stfld &&
                (instruction.Operand as IField)?.DeclaringType.FullName == "GrenadeScript" &&
                (instruction.Operand as IField)?.Name == "wp");
            if (profileStores != 1)
            {
                return $"{typeName} contains {profileStores} GrenadeScript.wp stores, expected one.";
            }
        }

        var cluster = module.ResolveToken(0x06001917) as MethodDef;
        if (cluster?.Body is null)
        {
            return "Tank cluster explosion method was not found after write.";
        }

        var childProfileCopies = cluster.Body.Instructions
            .Select((instruction, index) => (instruction, index))
            .Count(pair =>
                pair.index >= 3 &&
                pair.instruction.OpCode == OpCodes.Stfld &&
                (pair.instruction.Operand as IField)?.Name == "wp" &&
                cluster.Body.Instructions[pair.index - 1].OpCode == OpCodes.Ldfld &&
                (cluster.Body.Instructions[pair.index - 1].Operand as IField)?.Name == "wp" &&
                cluster.Body.Instructions[pair.index - 2].OpCode == OpCodes.Ldarg_0 &&
                cluster.Body.Instructions[pair.index - 3].IsLdloc());
        return childProfileCopies == 1
            ? null
            : $"Tank RPG children contain {childProfileCopies} selected-profile copies, expected one.";
    }
}
