using System.Globalization;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    static string InjectFragmentationReport(
        ModuleDefMD module,
        float fragmentationRadius,
        float grenadeLauncherRadius)
    {
        const string helperName = "BatlaOfflineReportFragmentation";
        const uint explosionToken = 0x06001919;
        const uint referenceWriterToken = 0x060018CD;

        var grenadeType = RequireType(module, "GrenadeScript");
        var gameType = RequireType(module, "Game");
        var guiRootType = RequireType(module, "ITmGPZGD0EmRBWbYip");
        var guiManagerType = RequireType(module, "GUIManager");
        var playerType = RequireType(module, "CJ7hM1jM5tXCy7Fqnp0GjfiAUom");
        var playerStateType = RequireType(module, "tZgGRKsU81rn9578C7N9DtZ5zNj60");

        if (grenadeType.Methods.Any(method => method.Name == helperName))
        {
            throw new InvalidOperationException($"{grenadeType.FullName} already contains {helperName}; refusing a duplicate injection.");
        }

        var explosion = module.ResolveToken(explosionToken) as MethodDef
            ?? throw new InvalidOperationException($"Expected grenade explosion method token 0x{explosionToken:X8} was not found.");
        if (explosion.DeclaringType != grenadeType ||
            explosion.Name != "s1CQc87eBKYQXpf" ||
            explosion.MethodSig is null ||
            explosion.MethodSig.Params.Count != 0 ||
            explosion.MethodSig.RetType.ElementType != ElementType.Void ||
            !explosion.HasBody)
        {
            throw new InvalidOperationException("Grenade explosion token no longer has the reviewed type/name/signature/body.");
        }

        var typeField = RequireField(grenadeType, "type");
        var ownerClassField = RequireField(grenadeType, "owner_class");
        var clusterField = RequireField(grenadeType, "cluster");
        var ownerField = RequireField(grenadeType, "isOwner");
        var grenadeIdField = RequireField(grenadeType, "granade_id");
        var grenadeTimerField = RequireField(grenadeType, "ZPynMRLqmfmeh0IQRD4");
        var weaponProfileField = RequireField(grenadeType, "wp");
        var weaponProfileType = RequireType(module, "cK9CWzB7Rk2ZuGKx5vRXDip");
        var outerDamageRadiusField = RequireField(
            weaponProfileType,
            "G2k6XjYS6mzUFJnP");
        if (weaponProfileField.FieldType.FullName != weaponProfileType.FullName ||
            outerDamageRadiusField.FieldType.ElementType != ElementType.R4)
        {
            throw new InvalidOperationException(
                "Grenade selected-profile/outer-radius fields no longer have the reviewed types.");
        }
        GuardReviewedExplosionShape(explosion, typeField);

        var referenceWriter = module.ResolveToken(referenceWriterToken) as MethodDef
            ?? throw new InvalidOperationException($"Expected opcode-22 writer token 0x{referenceWriterToken:X8} was not found.");
        if (referenceWriter.DeclaringType != gameType ||
            referenceWriter.Name != "MghNGNVd8KZUtFMzH" ||
            !referenceWriter.HasBody)
        {
            throw new InvalidOperationException("Opcode-22 reference writer no longer has the reviewed type/name/body.");
        }

        var guiManagerField = RequireField(guiRootType, "uDJCqmrA0Gfsskn1aYBy0gGZ");
        var gameInstanceField = RequireField(guiManagerType, "GameInstance");
        var playersField = RequireField(gameType, "PlayersList");
        var peerField = RequireField(gameType, "peer");
        var playerNetworkIdField = RequireField(playerType, "AGs1VAEp0KbMPVUTThSKRK");
        var playerDeadField = RequireField(playerType, "EJP8DXQzbhLafdRo");
        var playerSnapshotField = RequireField(playerType, "yzwbokjjx7E1RoNWT6eV");
        var stateSnapshotField = RequireField(playerStateType, "QRBZpIz6ejFQMX2TISJ");

        var getHistoricalPose = RequireMethod(
            playerType,
            "CPB5XdTbDIRWV21MgCKAIgGySH",
            parameterCount: 3,
            isStatic: false);
        var needsCurrentSnapshot = RequireMethod(
            playerStateType,
            "f7ys9oRxqKh2Tf5eXKJBNc8tva",
            parameterCount: 0,
            isStatic: false);
        var getCurrentSnapshot = RequireMethod(
            playerStateType,
            "srCSFw10nzZY5kQh3",
            parameterCount: 0,
            isStatic: true);
        var squaredDistance = RequireMethod(
            guiRootType,
            "zlkHQehtOmX6kzZi2oV0UYVP",
            parameterCount: 2,
            isStatic: true);

        var allReviewedMethods = module.GetTypes().SelectMany(type => type.Methods);
        var stringIsNullOrEmpty = RequireReferencedMethod(
            allReviewedMethods,
            "System.String::IsNullOrEmpty(System.String)",
            method => method.DeclaringType.FullName == "System.String" &&
                      method.Name == "IsNullOrEmpty" &&
                      method.MethodSig?.Params.Count == 1 &&
                      method.MethodSig.Params[0].ElementType == ElementType.String);
        var getTransform = RequireReferencedMethod(
            allReviewedMethods,
            "UnityEngine.Component::get_transform()",
            method => method.DeclaringType.FullName == "UnityEngine.Component" &&
                      method.Name == "get_transform" &&
                      method.MethodSig?.Params.Count == 0);
        var getPosition = RequireReferencedMethod(
            allReviewedMethods,
            "UnityEngine.Transform::get_position()",
            method => method.DeclaringType.FullName == "UnityEngine.Transform" &&
                      method.Name == "get_position" &&
                      method.MethodSig?.Params.Count == 0);

        bool IsPlayerListReference(IMethod method) =>
            method.DeclaringType.FullName.Contains(playerType.FullName, StringComparison.Ordinal);

        var listConstructor = RequireReferencedMethod(
            new[] { referenceWriter },
            "List<Player>::.ctor()",
            method => IsPlayerListReference(method) &&
                      method.Name == ".ctor" &&
                      method.MethodSig?.Params.Count == 0);
        var listCount = RequireReferencedMethod(
            new[] { referenceWriter },
            "List<Player>::get_Count()",
            method => IsPlayerListReference(method) &&
                      method.Name == "get_Count" &&
                      method.MethodSig?.Params.Count == 0);
        var listItem = RequireReferencedMethod(
            new[] { referenceWriter },
            "List<Player>::get_Item(Int32)",
            method => IsPlayerListReference(method) &&
                      method.Name == "get_Item" &&
                      method.MethodSig?.Params.Count == 1 &&
                      method.MethodSig.Params[0].ElementType == ElementType.I4);
        var listAdd = RequireReferencedMethod(
            new[] { referenceWriter },
            "List<Player>::Add(Player)",
            method => IsPlayerListReference(method) &&
                      method.Name == "Add" &&
                      method.MethodSig?.Params.Count == 1);

        var createMessage = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetPeer::CreateMessage()",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetPeer" &&
                      method.Name == "CreateMessage" &&
                      method.MethodSig?.Params.Count == 0);
        var getServerConnection = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetClient::get_ServerConnection()",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetClient" &&
                      method.Name == "get_ServerConnection" &&
                      method.MethodSig?.Params.Count == 0);
        var writeByte = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetBuffer::Write(Byte)",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                      method.Name == "Write" &&
                      method.MethodSig?.Params.Count == 1 &&
                      method.MethodSig.Params[0].ElementType == ElementType.U1);
        var writeString = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetBuffer::Write(String)",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                      method.Name == "Write" &&
                      method.MethodSig?.Params.Count == 1 &&
                      method.MethodSig.Params[0].ElementType == ElementType.String);
        var writeFloat = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetBuffer::Write(Single)",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                      method.Name == "Write" &&
                      method.MethodSig?.Params.Count == 1 &&
                      method.MethodSig.Params[0].ElementType == ElementType.R4);
        var writeInt = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetBuffer::Write(Int32)",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                      method.Name == "Write" &&
                      method.MethodSig?.Params.Count == 1 &&
                      method.MethodSig.Params[0].ElementType == ElementType.I4);
        var sendMessage = RequireReferencedMethod(
            new[] { referenceWriter },
            "NetClient::SendMessage(NetOutgoingMessage, NetDeliveryMethod)",
            method => method.DeclaringType.FullName == "Lidgren.Network.NetClient" &&
                      method.Name == "SendMessage" &&
                      method.MethodSig?.Params.Count == 2);

        GuardReferenceWriterShape(referenceWriter, writeByte, peerField);

        var helper = new MethodDefUser(
            helperName,
            MethodSig.CreateInstance(module.CorLibTypes.Void),
            dnlib.DotNet.MethodImplAttributes.IL | dnlib.DotNet.MethodImplAttributes.Managed,
            dnlib.DotNet.MethodAttributes.Private | dnlib.DotNet.MethodAttributes.HideBySig)
        {
            Body = new CilBody
            {
                InitLocals = true,
                KeepOldMaxStack = false
            }
        };
        grenadeType.Methods.Add(helper);

        var body = helper.Body;
        var gameLocal = new Local(gameType.ToTypeSig());
        var playersLocal = new Local(playersField.FieldSig.Type);
        var explosionPositionLocal = new Local(getPosition.MethodSig!.RetType);
        var targetsLocal = new Local(playersField.FieldSig.Type);
        var indexLocal = new Local(module.CorLibTypes.Int32);
        var playerLocal = new Local(playerType.ToTypeSig());
        var stateLocal = new Local(playerStateType.ToTypeSig());
        var snapshotLocal = new Local(module.CorLibTypes.Single);
        var playerPositionLocal = new Local(getPosition.MethodSig.RetType);
        var playerDirectionLocal = new Local(getPosition.MethodSig.RetType);
        var messageLocal = new Local(createMessage.MethodSig!.RetType);
        var writeIndexLocal = new Local(module.CorLibTypes.Int32);
        var radiusSquaredLocal = new Local(module.CorLibTypes.Single);
        foreach (var local in new[]
                 {
                     gameLocal,
                     playersLocal,
                     explosionPositionLocal,
                     targetsLocal,
                     indexLocal,
                     playerLocal,
                     stateLocal,
                     snapshotLocal,
                     playerPositionLocal,
                     playerDirectionLocal,
                     messageLocal,
                     writeIndexLocal,
                     radiusSquaredLocal
                 })
        {
            body.Variables.Add(local);
        }

        var instructions = body.Instructions;
        var tryStart = Instruction.Create(OpCodes.Nop);
        var checkType14 = Instruction.Create(OpCodes.Nop);
        var checkScoutAcid = Instruction.Create(OpCodes.Nop);
        var checkTankClusterChild = Instruction.Create(OpCodes.Nop);
        var useSelectedType14Profile = Instruction.Create(OpCodes.Nop);
        var typeAccepted = Instruction.Create(OpCodes.Nop);
        var snapshotReady = Instruction.Create(OpCodes.Nop);
        var selectionLoop = Instruction.Create(OpCodes.Nop);
        var nextPlayer = Instruction.Create(OpCodes.Nop);
        var selectionDone = Instruction.Create(OpCodes.Nop);
        var writeLoop = Instruction.Create(OpCodes.Nop);
        var writeDone = Instruction.Create(OpCodes.Nop);
        var leaveTry = Instruction.Create(OpCodes.Leave, Instruction.Create(OpCodes.Ret));
        var catchStart = Instruction.Create(OpCodes.Pop);
        var finalRet = (Instruction)leaveTry.Operand;

        instructions.Add(tryStart);

        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, typeField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4, 50));
        instructions.Add(Instruction.Create(OpCodes.Bne_Un, checkType14));
        instructions.Add(Instruction.Create(OpCodes.Ldc_R4, fragmentationRadius * fragmentationRadius));
        instructions.Add(Instruction.Create(OpCodes.Stloc, radiusSquaredLocal));
        instructions.Add(Instruction.Create(OpCodes.Br, typeAccepted));

        instructions.Add(checkType14);
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, typeField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4, 14));
        instructions.Add(Instruction.Create(OpCodes.Bne_Un, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, ownerClassField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        instructions.Add(Instruction.Create(OpCodes.Bne_Un, checkScoutAcid));
        instructions.Add(Instruction.Create(OpCodes.Ldc_R4, grenadeLauncherRadius * grenadeLauncherRadius));
        instructions.Add(Instruction.Create(OpCodes.Stloc, radiusSquaredLocal));
        instructions.Add(Instruction.Create(OpCodes.Br, useSelectedType14Profile));

        instructions.Add(checkScoutAcid);
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, ownerClassField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_2));
        instructions.Add(Instruction.Create(OpCodes.Bne_Un, checkTankClusterChild));
        instructions.Add(Instruction.Create(OpCodes.Ldc_R4, ScoutAcidRadius * ScoutAcidRadius));
        instructions.Add(Instruction.Create(OpCodes.Stloc, radiusSquaredLocal));
        instructions.Add(Instruction.Create(OpCodes.Br, useSelectedType14Profile));

        instructions.Add(checkTankClusterChild);
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, ownerClassField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_3));
        instructions.Add(Instruction.Create(OpCodes.Bne_Un, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, clusterField));
        instructions.Add(Instruction.Create(OpCodes.Brtrue, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldc_R4, TankClusterChildRadius * TankClusterChildRadius));
        instructions.Add(Instruction.Create(OpCodes.Stloc, radiusSquaredLocal));

        instructions.Add(useSelectedType14Profile);
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, weaponProfileField));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, typeAccepted));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, weaponProfileField));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, outerDamageRadiusField));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, weaponProfileField));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, outerDamageRadiusField));
        instructions.Add(Instruction.Create(OpCodes.Mul));
        instructions.Add(Instruction.Create(OpCodes.Stloc, radiusSquaredLocal));

        instructions.Add(typeAccepted);
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, ownerField));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, grenadeIdField));
        instructions.Add(Instruction.Create(OpCodes.Call, stringIsNullOrEmpty));
        instructions.Add(Instruction.Create(OpCodes.Brtrue, leaveTry));

        instructions.Add(Instruction.Create(OpCodes.Ldsfld, guiManagerField));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldsfld, guiManagerField));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, gameInstanceField));
        instructions.Add(Instruction.Create(OpCodes.Stloc, gameLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, gameLocal));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, gameLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, playersField));
        instructions.Add(Instruction.Create(OpCodes.Stloc, playersLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playersLocal));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));

        instructions.Add(Instruction.Create(OpCodes.Ldsfld, peerField));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldsfld, peerField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, getServerConnection));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));

        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Call, getTransform));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, getPosition));
        instructions.Add(Instruction.Create(OpCodes.Stloc, explosionPositionLocal));
        instructions.Add(Instruction.Create(OpCodes.Newobj, listConstructor));
        instructions.Add(Instruction.Create(OpCodes.Stloc, targetsLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
        instructions.Add(Instruction.Create(OpCodes.Stloc, indexLocal));
        instructions.Add(Instruction.Create(OpCodes.Br, selectionLoop));

        instructions.Add(nextPlayer);
        instructions.Add(Instruction.Create(OpCodes.Ldloc, indexLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        instructions.Add(Instruction.Create(OpCodes.Add));
        instructions.Add(Instruction.Create(OpCodes.Stloc, indexLocal));

        instructions.Add(selectionLoop);
        instructions.Add(Instruction.Create(OpCodes.Ldloc, indexLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playersLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listCount));
        instructions.Add(Instruction.Create(OpCodes.Bge, selectionDone));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, targetsLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listCount));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4, 255));
        instructions.Add(Instruction.Create(OpCodes.Bge, selectionDone));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playersLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, indexLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listItem));
        instructions.Add(Instruction.Create(OpCodes.Stloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, nextPlayer));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, playerDeadField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        instructions.Add(Instruction.Create(OpCodes.Beq, nextPlayer));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Isinst, playerStateType));
        instructions.Add(Instruction.Create(OpCodes.Stloc, stateLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, stateLocal));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, nextPlayer));

        instructions.Add(Instruction.Create(OpCodes.Ldloc, stateLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, stateSnapshotField));
        instructions.Add(Instruction.Create(OpCodes.Stloc, snapshotLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, stateLocal));
        instructions.Add(Instruction.Create(OpCodes.Call, needsCurrentSnapshot));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, snapshotReady));
        instructions.Add(Instruction.Create(OpCodes.Call, getCurrentSnapshot));
        instructions.Add(Instruction.Create(OpCodes.Stloc, snapshotLocal));
        instructions.Add(snapshotReady);
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, snapshotLocal));
        instructions.Add(Instruction.Create(OpCodes.Stfld, playerSnapshotField));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, snapshotLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloca, playerPositionLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloca, playerDirectionLocal));
        instructions.Add(Instruction.Create(OpCodes.Call, getHistoricalPose));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, nextPlayer));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerPositionLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, explosionPositionLocal));
        instructions.Add(Instruction.Create(OpCodes.Call, squaredDistance));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, radiusSquaredLocal));
        instructions.Add(Instruction.Create(OpCodes.Bgt_Un, nextPlayer));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, targetsLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listAdd));
        instructions.Add(Instruction.Create(OpCodes.Br, nextPlayer));

        instructions.Add(selectionDone);
        instructions.Add(Instruction.Create(OpCodes.Ldsfld, peerField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, createMessage));
        instructions.Add(Instruction.Create(OpCodes.Stloc, messageLocal));

        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4, 22));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, writeByte));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, grenadeIdField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, writeString));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldarg_0));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, grenadeTimerField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, writeFloat));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, targetsLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listCount));
        instructions.Add(Instruction.Create(OpCodes.Conv_U1));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, writeByte));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
        instructions.Add(Instruction.Create(OpCodes.Stloc, writeIndexLocal));
        instructions.Add(Instruction.Create(OpCodes.Br, writeLoop));

        instructions.Add(writeLoop);
        instructions.Add(Instruction.Create(OpCodes.Ldloc, writeIndexLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, targetsLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listCount));
        instructions.Add(Instruction.Create(OpCodes.Bge, writeDone));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, targetsLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, writeIndexLocal));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, listItem));
        instructions.Add(Instruction.Create(OpCodes.Stloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, playerNetworkIdField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, writeInt));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, playerLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldfld, playerSnapshotField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, writeFloat));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, writeIndexLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        instructions.Add(Instruction.Create(OpCodes.Add));
        instructions.Add(Instruction.Create(OpCodes.Stloc, writeIndexLocal));
        instructions.Add(Instruction.Create(OpCodes.Br, writeLoop));

        instructions.Add(writeDone);
        instructions.Add(Instruction.Create(OpCodes.Ldsfld, peerField));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldsfld, peerField));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, getServerConnection));
        instructions.Add(Instruction.Create(OpCodes.Brfalse, leaveTry));
        instructions.Add(Instruction.Create(OpCodes.Ldsfld, peerField));
        instructions.Add(Instruction.Create(OpCodes.Ldloc, messageLocal));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1));
        instructions.Add(Instruction.Create(OpCodes.Callvirt, sendMessage));
        instructions.Add(Instruction.Create(OpCodes.Pop));
        instructions.Add(leaveTry);
        instructions.Add(catchStart);
        instructions.Add(Instruction.Create(OpCodes.Leave, finalRet));
        instructions.Add(finalRet);

        body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Catch)
        {
            CatchType = module.CorLibTypes.GetTypeRef("System", "Exception"),
            TryStart = tryStart,
            TryEnd = catchStart,
            HandlerStart = catchStart,
            HandlerEnd = finalRet
        });

        explosion.Body.Instructions.Insert(0, Instruction.Create(OpCodes.Ldarg_0));
        explosion.Body.Instructions.Insert(1, Instruction.Create(OpCodes.Call, helper));
        explosion.Body.KeepOldMaxStack = false;

        return $"0x{explosionToken:X8}: report owner type-50 and class-specific type-14 " +
               "explosions with selected-profile outer radii " +
               $"(type50 radius {fragmentationRadius.ToString("R", CultureInfo.InvariantCulture)}, " +
               $"fallback Soldier {grenadeLauncherRadius.ToString("R", CultureInfo.InvariantCulture)}, " +
               $"Scout {ScoutAcidRadius.ToString("R", CultureInfo.InvariantCulture)}, " +
               $"Tank-child {TankClusterChildRadius.ToString("R", CultureInfo.InvariantCulture)})";
    }

    static void GuardReviewedExplosionShape(MethodDef explosion, FieldDef typeField)
    {
        var instructions = explosion.Body.Instructions;
        if (instructions.Count != 35 ||
            explosion.Body.ExceptionHandlers.Count != 0 ||
            instructions[0].OpCode != OpCodes.Ldarg_0 ||
            instructions[1].OpCode != OpCodes.Ldfld ||
            instructions[1].Operand != typeField ||
            !instructions[2].IsLdcI4() ||
            instructions[2].GetLdcI4Value() != 14 ||
            instructions[8].OpCode != OpCodes.Ldarg_0 ||
            instructions[9].OpCode != OpCodes.Call ||
            instructions[9].Operand is not IMethod localEffect ||
            localEffect.DeclaringType.FullName != "GrenadeScript" ||
            localEffect.Name != "huBcLyqXsvShPk1k2LMFBuT6eMhy" ||
            instructions[^1].OpCode != OpCodes.Ret)
        {
            throw new InvalidOperationException(
                "Grenade explosion IL no longer matches the reviewed 35-instruction wrapper; refusing injection.");
        }
    }

    static void GuardReferenceWriterShape(MethodDef writer, IMethod writeByte, FieldDef peerField)
    {
        var instructions = writer.Body.Instructions;
        if (instructions.Count != 263 ||
            instructions[148].OpCode != OpCodes.Ldsfld ||
            instructions[148].Operand != peerField ||
            !instructions[152].IsLdcI4() ||
            instructions[152].GetLdcI4Value() != 22 ||
            instructions[153].OpCode != OpCodes.Callvirt ||
            !SameReferencedMethod(instructions[153].Operand as IMethod, writeByte) ||
            instructions[227].OpCode != OpCodes.Ldsfld ||
            instructions[227].Operand != peerField ||
            instructions[^1].OpCode != OpCodes.Ret)
        {
            throw new InvalidOperationException(
                "Game opcode-22 writer IL no longer matches the reviewed reference shape; refusing injection.");
        }
    }

    static string? VerifyFragmentationReport(
        ModuleDefMD module,
        float fragmentationRadius,
        float grenadeLauncherRadius)
    {
        const string helperName = "BatlaOfflineReportFragmentation";
        var grenadeType = module.Find("GrenadeScript", isReflectionName: false);
        if (grenadeType is null)
        {
            return "GrenadeScript was not found.";
        }

        var helpers = grenadeType.Methods.Where(method => method.Name == helperName).ToArray();
        if (helpers.Length != 1 || !helpers[0].HasBody)
        {
            return $"Expected exactly one body for {helperName}, found {helpers.Length}.";
        }

        var helper = helpers[0];
        var explosion = module.ResolveToken(0x06001919) as MethodDef;
        if (explosion?.Body is null ||
            explosion.Body.Instructions.Count < 3 ||
            explosion.Body.Instructions[0].OpCode != OpCodes.Ldarg_0 ||
            explosion.Body.Instructions[1].OpCode != OpCodes.Call ||
            explosion.Body.Instructions[1].Operand is not IMethod hookCall ||
            hookCall.Name != helperName ||
            hookCall.DeclaringType.FullName != grenadeType.FullName)
        {
            return "The reviewed explosion wrapper does not start with the helper call.";
        }

        var instructions = helper.Body.Instructions;
        if (instructions.Count < 155 ||
            instructions[0].OpCode != OpCodes.Nop ||
            instructions[1].OpCode != OpCodes.Ldarg_0 ||
            instructions[2].OpCode != OpCodes.Ldfld ||
            (instructions[2].Operand as IField)?.Name != "type" ||
            !instructions[3].IsLdcI4() ||
            instructions[3].GetLdcI4Value() != 50 ||
            instructions[4].OpCode != OpCodes.Bne_Un ||
            instructions[4].Operand != instructions[8] ||
            instructions[5].OpCode != OpCodes.Ldc_R4 ||
            instructions[5].Operand is not float fragmentationRadiusSquared ||
            !fragmentationRadiusSquared.Equals(fragmentationRadius * fragmentationRadius) ||
            instructions[6].OpCode != OpCodes.Stloc ||
            instructions[6].Operand is not Local radiusSquaredLocal ||
            instructions[7].OpCode != OpCodes.Br ||
            instructions[7].Operand != instructions[50] ||
            instructions[8].OpCode != OpCodes.Nop ||
            instructions[9].OpCode != OpCodes.Ldarg_0 ||
            instructions[10].OpCode != OpCodes.Ldfld ||
            (instructions[10].Operand as IField)?.Name != "type" ||
            !instructions[11].IsLdcI4() ||
            instructions[11].GetLdcI4Value() != 14 ||
            instructions[12].OpCode != OpCodes.Bne_Un ||
            instructions[12].Operand != instructions[53].Operand ||
            instructions[13].OpCode != OpCodes.Ldarg_0 ||
            instructions[14].OpCode != OpCodes.Ldfld ||
            (instructions[14].Operand as IField)?.Name != "owner_class" ||
            !instructions[15].IsLdcI4() ||
            instructions[15].GetLdcI4Value() != 1 ||
            instructions[16].OpCode != OpCodes.Bne_Un ||
            instructions[16].Operand != instructions[20] ||
            instructions[17].OpCode != OpCodes.Ldc_R4 ||
            instructions[17].Operand is not float grenadeLauncherRadiusSquared ||
            !grenadeLauncherRadiusSquared.Equals(grenadeLauncherRadius * grenadeLauncherRadius) ||
            instructions[18].OpCode != OpCodes.Stloc ||
            instructions[18].Operand != radiusSquaredLocal ||
            instructions[19].OpCode != OpCodes.Br ||
            instructions[19].Operand != instructions[38] ||
            instructions[20].OpCode != OpCodes.Nop ||
            instructions[21].OpCode != OpCodes.Ldarg_0 ||
            instructions[22].OpCode != OpCodes.Ldfld ||
            (instructions[22].Operand as IField)?.Name != "owner_class" ||
            !instructions[23].IsLdcI4() ||
            instructions[23].GetLdcI4Value() != 2 ||
            instructions[24].OpCode != OpCodes.Bne_Un ||
            instructions[24].Operand != instructions[28] ||
            instructions[25].OpCode != OpCodes.Ldc_R4 ||
            instructions[25].Operand is not float scoutAcidRadiusSquared ||
            !scoutAcidRadiusSquared.Equals(ScoutAcidRadius * ScoutAcidRadius) ||
            instructions[26].OpCode != OpCodes.Stloc ||
            instructions[26].Operand != radiusSquaredLocal ||
            instructions[27].OpCode != OpCodes.Br ||
            instructions[27].Operand != instructions[38] ||
            instructions[28].OpCode != OpCodes.Nop ||
            instructions[29].OpCode != OpCodes.Ldarg_0 ||
            instructions[30].OpCode != OpCodes.Ldfld ||
            (instructions[30].Operand as IField)?.Name != "owner_class" ||
            !instructions[31].IsLdcI4() ||
            instructions[31].GetLdcI4Value() != 3 ||
            instructions[32].OpCode != OpCodes.Bne_Un ||
            instructions[32].Operand != instructions[53].Operand ||
            instructions[33].OpCode != OpCodes.Ldarg_0 ||
            instructions[34].OpCode != OpCodes.Ldfld ||
            (instructions[34].Operand as IField)?.Name != "cluster" ||
            instructions[35].OpCode != OpCodes.Brtrue ||
            instructions[35].Operand != instructions[53].Operand ||
            instructions[36].OpCode != OpCodes.Ldc_R4 ||
            instructions[36].Operand is not float tankChildRadiusSquared ||
            !tankChildRadiusSquared.Equals(TankClusterChildRadius * TankClusterChildRadius) ||
            instructions[37].OpCode != OpCodes.Stloc ||
            instructions[37].Operand != radiusSquaredLocal ||
            instructions[38].OpCode != OpCodes.Nop ||
            instructions[39].OpCode != OpCodes.Ldarg_0 ||
            instructions[40].OpCode != OpCodes.Ldfld ||
            (instructions[40].Operand as IField)?.Name != "wp" ||
            instructions[41].OpCode != OpCodes.Brfalse ||
            instructions[41].Operand != instructions[50] ||
            instructions[42].OpCode != OpCodes.Ldarg_0 ||
            instructions[43].OpCode != OpCodes.Ldfld ||
            (instructions[43].Operand as IField)?.Name != "wp" ||
            instructions[44].OpCode != OpCodes.Ldfld ||
            (instructions[44].Operand as IField)?.Name != "G2k6XjYS6mzUFJnP" ||
            instructions[45].OpCode != OpCodes.Ldarg_0 ||
            instructions[46].OpCode != OpCodes.Ldfld ||
            (instructions[46].Operand as IField)?.Name != "wp" ||
            instructions[47].OpCode != OpCodes.Ldfld ||
            (instructions[47].Operand as IField)?.Name != "G2k6XjYS6mzUFJnP" ||
            instructions[48].OpCode != OpCodes.Mul ||
            instructions[49].OpCode != OpCodes.Stloc ||
            instructions[49].Operand != radiusSquaredLocal ||
            instructions[50].OpCode != OpCodes.Nop ||
            instructions[51].OpCode != OpCodes.Ldarg_0 ||
            instructions[52].OpCode != OpCodes.Ldfld ||
            (instructions[52].Operand as IField)?.Name != "isOwner" ||
            instructions[53].OpCode != OpCodes.Brfalse ||
            (instructions[53].Operand as Instruction)?.OpCode != OpCodes.Leave)
        {
            return "The helper's strict owner/type-50 or selected-profile type-14 entry guard is missing or moved.";
        }

        var radiusUseIndices = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair => pair.instruction.OpCode == OpCodes.Ldloc &&
                           pair.instruction.Operand == radiusSquaredLocal)
            .Select(pair => pair.index)
            .ToArray();
        if (radiusUseIndices.Length != 1 ||
            radiusUseIndices[0] == 0 ||
            radiusUseIndices[0] + 1 >= instructions.Count ||
            instructions[radiusUseIndices[0] - 1].OpCode != OpCodes.Call ||
            instructions[radiusUseIndices[0] - 1].Operand is not IMethod distanceCall ||
            distanceCall.Name != "zlkHQehtOmX6kzZi2oV0UYVP" ||
            instructions[radiusUseIndices[0] + 1].OpCode != OpCodes.Bgt_Un)
        {
            return "The selected per-type squared radius is not consumed exactly once by the target-distance check.";
        }

        var writeCalls = instructions
            .Where(instruction => instruction.OpCode == OpCodes.Callvirt &&
                                  instruction.Operand is IMethod method &&
                                  method.DeclaringType.FullName == "Lidgren.Network.NetBuffer" &&
                                  method.Name == "Write")
            .Select(instruction => (IMethod)instruction.Operand)
            .ToArray();
        var byteWrites = writeCalls.Count(method => method.MethodSig?.Params.Count == 1 &&
                                                    method.MethodSig.Params[0].ElementType == ElementType.U1);
        var stringWrites = writeCalls.Count(method => method.MethodSig?.Params.Count == 1 &&
                                                      method.MethodSig.Params[0].ElementType == ElementType.String);
        var floatWrites = writeCalls.Count(method => method.MethodSig?.Params.Count == 1 &&
                                                     method.MethodSig.Params[0].ElementType == ElementType.R4);
        var intWrites = writeCalls.Count(method => method.MethodSig?.Params.Count == 1 &&
                                                   method.MethodSig.Params[0].ElementType == ElementType.I4);
        if (byteWrites != 4 || stringWrites != 1 || floatWrites != 5 || intWrites != 1)
        {
            return $"Opcode-58 v1 write shape is {byteWrites}/{stringWrites}/{floatWrites}/{intWrites}, expected 4/1/5/1.";
        }

        var opcodeIndex = instructions
            .Select((instruction, index) => (instruction, index))
            .SingleOrDefault(pair => pair.instruction.IsLdcI4() && pair.instruction.GetLdcI4Value() == ExactDelayedDamageOpcode)
            .index;
        if (opcodeIndex <= 0 ||
            opcodeIndex + 1 >= instructions.Count ||
            instructions[opcodeIndex + 1].OpCode != OpCodes.Callvirt ||
            instructions[opcodeIndex + 1].Operand is not IMethod opcodeWrite ||
            opcodeWrite.MethodSig?.Params.Count != 1 ||
            opcodeWrite.MethodSig.Params[0].ElementType != ElementType.U1)
        {
            return "Opcode 58 is not immediately written as a byte.";
        }

        if (helper.Body.ExceptionHandlers.Count != 1 ||
            helper.Body.ExceptionHandlers[0].HandlerType != ExceptionHandlerType.Catch ||
            helper.Body.ExceptionHandlers[0].CatchType?.FullName != "System.Exception")
        {
            return "The fail-closed System.Exception guard is missing.";
        }

        var sendCalls = instructions.Count(instruction =>
            instruction.OpCode == OpCodes.Callvirt &&
            instruction.Operand is IMethod method &&
            method.DeclaringType.FullName == "Lidgren.Network.NetClient" &&
            method.Name == "SendMessage" &&
            method.MethodSig?.Params.Count == 2);
        if (sendCalls != 1)
        {
            return $"Expected one Lidgren SendMessage call, found {sendCalls}.";
        }

        if (!instructions.Any(instruction =>
                instruction.Operand is IField field && field.Name == "EJP8DXQzbhLafdRo") ||
            !instructions.Any(instruction =>
                instruction.Operand is IField field && field.Name == "AGs1VAEp0KbMPVUTThSKRK") ||
            !instructions.Any(instruction =>
                instruction.Operand is IField field && field.Name == "yzwbokjjx7E1RoNWT6eV") ||
            instructions.Any(instruction =>
                instruction.Operand is IField field && field.Name == "LocalPlayer"))
        {
            return "Alive/network-id/snapshot fields are incomplete, or a self-excluding LocalPlayer dependency appeared.";
        }

        return null;
    }

}
