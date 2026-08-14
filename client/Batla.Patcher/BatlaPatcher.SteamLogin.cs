using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{
    private const uint SteamLoginMoveNextToken = 0x060015AF;

    static string InjectSteamLoginResponseGuard(ModuleDefMD module)
    {
        var moveNext = RequireSteamLoginMoveNext(module);
        var shape = ReadSteamLoginShape(moveNext, expectGuard: false);
        var body = moveNext.Body;
        var instructions = body.Instructions;

        var parsedId = new Local(module.CorLibTypes.UInt64);
        body.Variables.Add(parsedId);

        var tryParse = new MemberRefUser(
            module,
            "TryParse",
            MethodSig.CreateStatic(
                module.CorLibTypes.Boolean,
                module.CorLibTypes.String,
                new ByRefSig(module.CorLibTypes.UInt64)),
            module.CorLibTypes.UInt64.TypeDefOrRef);

        var failureStart = Instruction.Create(OpCodes.Ldarg_0);
        var guard = new[]
        {
            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, shape.WordsField),
            Instruction.Create(OpCodes.Brfalse, failureStart),

            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, shape.WordsField),
            Instruction.Create(OpCodes.Ldlen),
            Instruction.Create(OpCodes.Conv_I4),
            Instruction.Create(OpCodes.Ldc_I4_5),
            Instruction.Create(OpCodes.Blt, failureStart),

            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, shape.WordsField),
            Instruction.Create(OpCodes.Ldc_I4_0),
            Instruction.Create(OpCodes.Ldelem_Ref),
            Instruction.Create(OpCodes.Ldloca, parsedId),
            Instruction.Create(OpCodes.Call, tryParse),
            Instruction.Create(OpCodes.Brfalse, failureStart),
            Instruction.Create(OpCodes.Ldloc, parsedId),
            Instruction.Create(OpCodes.Brfalse, failureStart),

            Instruction.Create(OpCodes.Ldarg_0),
            Instruction.Create(OpCodes.Ldfld, shape.WordsField),
            Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Ldelem_Ref),
            Instruction.Create(OpCodes.Ldloca, parsedId),
            Instruction.Create(OpCodes.Call, tryParse),
            Instruction.Create(OpCodes.Brfalse, failureStart),
            Instruction.Create(OpCodes.Ldloc, parsedId),
            Instruction.Create(OpCodes.Brfalse, failureStart)
        };

        for (var index = 0; index < guard.Length; index++)
        {
            instructions.Insert(shape.ResponseContinuationIndex + index, guard[index]);
        }

        instructions.Add(failureStart);
        instructions.Add(Instruction.Create(OpCodes.Ldfld, shape.ThisField));
        instructions.Add(Instruction.Create(OpCodes.Ldc_I4_0));
        instructions.Add(Instruction.Create(OpCodes.Stfld, shape.IsLoginnedField));
        instructions.Add(Instruction.Create(OpCodes.Br, shape.ReturnFalse));

        body.KeepOldMaxStack = false;
        return
            $"0x{SteamLoginMoveNextToken:X8}: reject short, malformed, or zero-id Steam-login responses before field indexing";
    }

    static string? VerifySteamLoginResponseGuard(ModuleDefMD module)
    {
        MethodDef moveNext;
        SteamLoginShape shape;
        try
        {
            moveNext = RequireSteamLoginMoveNext(module);
            shape = ReadSteamLoginShape(moveNext, expectGuard: true);
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }

        var body = moveNext.Body;
        var instructions = body.Instructions;
        var guardStart = shape.ResponseContinuationIndex;
        var parsedId = body.Variables[4];
        var failureStart = instructions[519];

        if (parsedId.Type.ElementType != ElementType.U8)
        {
            return $"Guard local 4 is {parsedId.Type.FullName}, expected System.UInt64.";
        }

        if (instructions[guardStart].OpCode != OpCodes.Ldarg_0 ||
            instructions[guardStart + 1].OpCode != OpCodes.Ldfld ||
            instructions[guardStart + 1].Operand != shape.WordsField ||
            instructions[guardStart + 2].OpCode != OpCodes.Brfalse ||
            instructions[guardStart + 2].Operand != failureStart ||
            instructions[guardStart + 3].OpCode != OpCodes.Ldarg_0 ||
            instructions[guardStart + 4].OpCode != OpCodes.Ldfld ||
            instructions[guardStart + 4].Operand != shape.WordsField ||
            instructions[guardStart + 5].OpCode != OpCodes.Ldlen ||
            instructions[guardStart + 6].OpCode != OpCodes.Conv_I4 ||
            !instructions[guardStart + 7].IsLdcI4() ||
            instructions[guardStart + 7].GetLdcI4Value() != 5 ||
            instructions[guardStart + 8].OpCode != OpCodes.Blt ||
            instructions[guardStart + 8].Operand != failureStart)
        {
            return "The null/length validation is missing or no longer guards the parsed response.";
        }

        var firstIdError = ValidatePositiveUInt64Parse(
            instructions,
            guardStart + 9,
            expectedElementIndex: 0,
            shape.WordsField,
            parsedId,
            failureStart);
        if (firstIdError is not null)
        {
            return $"Account-id guard: {firstIdError}";
        }

        var publicIdError = ValidatePositiveUInt64Parse(
            instructions,
            guardStart + 18,
            expectedElementIndex: 1,
            shape.WordsField,
            parsedId,
            failureStart);
        if (publicIdError is not null)
        {
            return $"Public user-id guard: {publicIdError}";
        }

        if (instructions[519].OpCode != OpCodes.Ldarg_0 ||
            instructions[520].OpCode != OpCodes.Ldfld ||
            instructions[520].Operand != shape.ThisField ||
            !instructions[521].IsLdcI4() ||
            instructions[521].GetLdcI4Value() != 0 ||
            instructions[522].OpCode != OpCodes.Stfld ||
            instructions[522].Operand != shape.IsLoginnedField ||
            instructions[523].OpCode != OpCodes.Br ||
            instructions[523].Operand != shape.ReturnFalse)
        {
            return "The failure path no longer clears isLoginned and returns false.";
        }

        var normalContinuation = instructions[guardStart + 27];
        if (normalContinuation.OpCode != OpCodes.Ldarg_0 ||
            instructions[guardStart + 28].OpCode != OpCodes.Ldarg_0 ||
            instructions[guardStart + 29].OpCode != OpCodes.Ldfld ||
            instructions[guardStart + 29].Operand != shape.WordsField ||
            !instructions[guardStart + 30].IsLdcI4() ||
            instructions[guardStart + 30].GetLdcI4Value() != 0 ||
            instructions[guardStart + 31].OpCode != OpCodes.Ldelem_Ref)
        {
            return "The success path no longer resumes at the original account-id assignment.";
        }

        return null;
    }

    static string? ValidatePositiveUInt64Parse(
        IList<Instruction> instructions,
        int start,
        int expectedElementIndex,
        IField wordsField,
        Local parsedId,
        Instruction failureStart)
    {
        if (instructions[start].OpCode != OpCodes.Ldarg_0 ||
            instructions[start + 1].OpCode != OpCodes.Ldfld ||
            instructions[start + 1].Operand != wordsField ||
            !instructions[start + 2].IsLdcI4() ||
            instructions[start + 2].GetLdcI4Value() != expectedElementIndex ||
            instructions[start + 3].OpCode != OpCodes.Ldelem_Ref ||
            instructions[start + 4].OpCode != OpCodes.Ldloca ||
            instructions[start + 4].Operand != parsedId ||
            instructions[start + 5].OpCode != OpCodes.Call ||
            instructions[start + 5].Operand is not IMethod tryParse ||
            tryParse.DeclaringType.FullName != "System.UInt64" ||
            tryParse.Name != "TryParse" ||
            tryParse.MethodSig is null ||
            tryParse.MethodSig.Params.Count != 2 ||
            tryParse.MethodSig.Params[0].ElementType != ElementType.String ||
            tryParse.MethodSig.Params[1] is not ByRefSig byRef ||
            byRef.Next.ElementType != ElementType.U8 ||
            tryParse.MethodSig.RetType.ElementType != ElementType.Boolean ||
            instructions[start + 6].OpCode != OpCodes.Brfalse ||
            instructions[start + 6].Operand != failureStart ||
            !instructions[start + 7].IsLdloc() ||
            instructions[start + 7].Operand != parsedId ||
            instructions[start + 8].OpCode != OpCodes.Brfalse ||
            instructions[start + 8].Operand != failureStart)
        {
            return $"element {expectedElementIndex} is not parsed as a positive UInt64.";
        }

        return null;
    }

    static MethodDef RequireSteamLoginMoveNext(ModuleDefMD module)
    {
        var method = module.ResolveToken(SteamLoginMoveNextToken) as MethodDef
            ?? throw new InvalidOperationException(
                $"Expected Steam login iterator token 0x{SteamLoginMoveNextToken:X8} was not found.");
        if (method.DeclaringType.FullName != "SteamLogin/<Login>c__Iterator30" ||
            method.Name != "MoveNext" ||
            method.IsStatic ||
            method.MethodSig is null ||
            method.MethodSig.Params.Count != 0 ||
            method.MethodSig.RetType.ElementType != ElementType.Boolean ||
            !method.HasBody)
        {
            throw new InvalidOperationException(
                "Steam login iterator token no longer has the reviewed type/name/signature/body.");
        }

        return method;
    }

    static SteamLoginShape ReadSteamLoginShape(MethodDef moveNext, bool expectGuard)
    {
        var body = moveNext.Body;
        var instructions = body.Instructions;
        var expectedInstructionCount = expectGuard ? 524 : 492;
        var expectedLocalCount = expectGuard ? 5 : 4;
        if (instructions.Count != expectedInstructionCount ||
            body.Variables.Count != expectedLocalCount ||
            body.ExceptionHandlers.Count != 1 ||
            body.ExceptionHandlers[0].HandlerType != ExceptionHandlerType.Finally)
        {
            throw new InvalidOperationException(
                $"Steam login iterator shape is {instructions.Count} instructions/" +
                $"{body.Variables.Count} locals/{body.ExceptionHandlers.Count} handlers; expected " +
                $"{expectedInstructionCount}/{expectedLocalCount}/1.");
        }

        var iteratorType = moveNext.DeclaringType;
        var parentType = iteratorType.DeclaringType
            ?? throw new InvalidOperationException("Steam login iterator has no declaring SteamLogin type.");
        var wordsField = RequireField(iteratorType, "<words>__13");
        var thisField = RequireField(iteratorType, "<>f__this");
        var programCounterField = RequireField(iteratorType, "$PC");
        var isLoginnedField = RequireField(parentType, "isLoginned");
        if (wordsField.FieldSig?.Type.FullName != "System.String[]" ||
            thisField.FieldSig?.Type.FullName != "SteamLogin" ||
            programCounterField.FieldSig?.Type.ElementType != ElementType.I4 ||
            isLoginnedField.FieldSig?.Type.ElementType != ElementType.Boolean)
        {
            throw new InvalidOperationException("Steam login iterator fields no longer have the reviewed types.");
        }

        var wordsStores = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair => pair.instruction.OpCode == OpCodes.Stfld && pair.instruction.Operand == wordsField)
            .ToArray();
        if (wordsStores.Length != 1)
        {
            throw new InvalidOperationException(
                $"Steam login response is stored into <words>__13 {wordsStores.Length} times, expected once.");
        }

        var responseContinuationIndex = wordsStores[0].index + 1;
        if (!expectGuard)
        {
            ValidateOriginalSteamLoginIndexing(instructions, responseContinuationIndex, wordsField);
        }

        var returnFalseMatches = instructions
            .Select((instruction, index) => (instruction, index))
            .Where(pair =>
                pair.index >= 3 &&
                pair.index + 1 < instructions.Count &&
                instructions[pair.index - 3].OpCode == OpCodes.Ldarg_0 &&
                instructions[pair.index - 2].IsLdcI4() &&
                instructions[pair.index - 2].GetLdcI4Value() == -1 &&
                instructions[pair.index - 1].OpCode == OpCodes.Stfld &&
                instructions[pair.index - 1].Operand == programCounterField &&
                pair.instruction.IsLdcI4() &&
                pair.instruction.GetLdcI4Value() == 0 &&
                instructions[pair.index + 1].OpCode == OpCodes.Ret)
            .ToArray();
        if (returnFalseMatches.Length != 1)
        {
            throw new InvalidOperationException(
                $"Steam login iterator has {returnFalseMatches.Length} reviewed false-return exits, expected one.");
        }

        return new SteamLoginShape(
            wordsField,
            thisField,
            isLoginnedField,
            responseContinuationIndex,
            returnFalseMatches[0].instruction);
    }

    static void ValidateOriginalSteamLoginIndexing(
        IList<Instruction> instructions,
        int start,
        IField wordsField)
    {
        if (start + 12 >= instructions.Count ||
            instructions[start].OpCode != OpCodes.Ldarg_0 ||
            instructions[start + 1].OpCode != OpCodes.Ldarg_0 ||
            instructions[start + 2].OpCode != OpCodes.Ldfld ||
            instructions[start + 2].Operand != wordsField ||
            !instructions[start + 3].IsLdcI4() ||
            instructions[start + 3].GetLdcI4Value() != 0 ||
            instructions[start + 4].OpCode != OpCodes.Ldelem_Ref ||
            instructions[start + 5].OpCode != OpCodes.Stfld ||
            instructions[start + 6].OpCode != OpCodes.Ldarg_0 ||
            instructions[start + 7].OpCode != OpCodes.Ldarg_0 ||
            instructions[start + 8].OpCode != OpCodes.Ldfld ||
            instructions[start + 8].Operand != wordsField ||
            !instructions[start + 9].IsLdcI4() ||
            instructions[start + 9].GetLdcI4Value() != 1 ||
            instructions[start + 10].OpCode != OpCodes.Ldelem_Ref ||
            instructions[start + 11].OpCode != OpCodes.Stfld)
        {
            throw new InvalidOperationException(
                "Steam login account/public-id indexing no longer matches the reviewed unguarded response parser.");
        }

        var languageAccesses = instructions
            .Select((instruction, index) => (instruction, index))
            .Count(pair =>
                pair.index >= 2 &&
                pair.instruction.OpCode == OpCodes.Ldelem_Ref &&
                instructions[pair.index - 2].OpCode == OpCodes.Ldfld &&
                instructions[pair.index - 2].Operand == wordsField &&
                instructions[pair.index - 1].IsLdcI4() &&
                instructions[pair.index - 1].GetLdcI4Value() == 4);
        if (languageAccesses != 2)
        {
            throw new InvalidOperationException(
                $"Steam login language field is indexed {languageAccesses} times, expected twice.");
        }
    }

    readonly record struct SteamLoginShape(
        FieldDef WordsField,
        FieldDef ThisField,
        FieldDef IsLoginnedField,
        int ResponseContinuationIndex,
        Instruction ReturnFalse);
}
