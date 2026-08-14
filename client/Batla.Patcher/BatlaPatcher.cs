using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

internal static partial class BatlaPatcher
{

    const string SupportedSha256 = "4661A11AF0922FA86CB3593EF73DA2ED933EB4416B8AA2650716C779549E121C";
    const string DefaultInput = @"C:\Program Files (x86)\Steam\steamapps\common\Batla\Batla_Data\Managed\Assembly-CSharp.dll";
    const string DefaultServerHost = "127.0.0.1";
    const float DefaultFragmentationRadius = 6f;
    const float DefaultGrenadeLauncherRadius = 7f;
    const float ScoutAcidRadius = 5f;
    const float TankClusterChildRadius = 6f;

    public static int Run(string[] args)
    {

        var arguments = ParseArguments(args);
        var inputWasExplicit = arguments.ContainsKey("input");
        var inputPath = Path.GetFullPath(arguments.GetValueOrDefault("input", DefaultInput));
        var outputPath = Path.GetFullPath(arguments.GetValueOrDefault(
            "output",
            Path.Combine(Environment.CurrentDirectory, "artifacts", "client", "Assembly-CSharp.dll")));
        var serverHostText = arguments.GetValueOrDefault("server-host", DefaultServerHost);
        if (!IPAddress.TryParse(serverHostText, out var serverAddress) ||
            serverAddress.AddressFamily != AddressFamily.InterNetwork ||
            !serverAddress.ToString().Equals(serverHostText, StringComparison.Ordinal))
        {
            return Fail(
                $"Invalid --server-host '{serverHostText}'. " +
                "The legacy client requires a canonical literal IPv4 address such as 203.0.113.10.");
        }

        var serverHost = serverAddress.ToString();
        var httpServerHost = $"http://{serverHost}";
        var loginBootstrapHosts = $"|{serverHost}|{serverHost}|";
        var fragmentationRadiusText = arguments.GetValueOrDefault(
            "frag-radius",
            DefaultFragmentationRadius.ToString(CultureInfo.InvariantCulture));
        if (!float.TryParse(
                fragmentationRadiusText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var fragmentationRadius) ||
            !float.IsFinite(fragmentationRadius) ||
            fragmentationRadius <= 0f ||
            fragmentationRadius > 100f)
        {
            return Fail($"Invalid --frag-radius '{fragmentationRadiusText}'. Expected a finite value in (0, 100].");
        }

        var grenadeLauncherRadiusText = arguments.GetValueOrDefault(
            "grenade-launcher-radius",
            DefaultGrenadeLauncherRadius.ToString(CultureInfo.InvariantCulture));
        if (!float.TryParse(
                grenadeLauncherRadiusText,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var grenadeLauncherRadius) ||
            !float.IsFinite(grenadeLauncherRadius) ||
            grenadeLauncherRadius <= 0f ||
            grenadeLauncherRadius > 100f)
        {
            return Fail(
                $"Invalid --grenade-launcher-radius '{grenadeLauncherRadiusText}'. " +
                "Expected a finite value in (0, 100].");
        }

        if (!File.Exists(inputPath))
        {
            return Fail($"Input assembly not found: {inputPath}");
        }

        var inputHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(inputPath)));
        var originalBackupPath = inputPath + ".batla-original.bak";
        if (!inputWasExplicit &&
            !inputHash.Equals(SupportedSha256, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(originalBackupPath))
        {
            var backupHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(originalBackupPath)));
            if (backupHash.Equals(SupportedSha256, StringComparison.OrdinalIgnoreCase))
            {
                inputPath = originalBackupPath;
                inputHash = backupHash;
            }
        }

        if (!inputHash.Equals(SupportedSha256, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(
                $"Unsupported Assembly-CSharp.dll (SHA-256 {inputHash}). " +
                "Refusing to patch anything except the reviewed original backup build.");
        }

        using var module = ModuleDefMD.Load(inputPath);
        var patches = new List<string>();

        foreach (var type in module.GetTypes())
        {
            foreach (var method in type.Methods.Where(m => m.HasBody))
            {
                var instructions = method.Body.Instructions;
                for (var index = 0; index < instructions.Count; index++)
                {
                    var instruction = instructions[index];
                    if (instruction.OpCode != OpCodes.Ldstr || instruction.Operand is not string value)
                    {
                        continue;
                    }

                    if (method.MDToken.Raw == 0x06001723 && value == "batla-steam.geim.pro")
                    {
                        var nextField = index + 1 < instructions.Count
                            ? (instructions[index + 1].Operand as IField)?.Name.String
                            : null;

                        instruction.Operand = nextField switch
                        {
                            "OwKhUHHNVKbkfEXCccTSl" => httpServerHost,
                            "xrdAkcgVFvlz9Z4" => serverHost,
                            _ => value
                        };

                        if (!ReferenceEquals(instruction.Operand, value) && (string)instruction.Operand != value)
                        {
                            patches.Add($"0x{method.MDToken.Raw:X8} IL_{instruction.Offset:X4}: {value} -> {instruction.Operand}");
                        }
                    }
                    else if (method.MDToken.Raw == 0x060015AF &&
                             value == "|batla-steam.geim.pro|batla-steam.geim.pro|")
                    {
                        instruction.Operand = loginBootstrapHosts;
                        patches.Add(
                            $"0x{method.MDToken.Raw:X8} IL_{instruction.Offset:X4}: " +
                            $"login bootstrap hosts -> {serverHost}");
                    }
                }
            }
        }

        if (patches.Count != 3)
        {
            return Fail($"Expected exactly 3 host rewrites, found {patches.Count}. No output was written.");
        }

        patches.Add(InjectSteamLoginResponseGuard(module));
        patches.Add(RepairSoldierMineArmingConfiguration(module));
        patches.Add(AppendHiddenLevelCatalogue(module));
        patches.Add(InjectCocktailRemoteReplication(module));
        patches.Add(InjectFragmentationReport(module, fragmentationRadius, grenadeLauncherRadius));
        patches.Add(InjectPhysicalWeaponProfilePropagation(module));
        patches.Add(InjectTeamChangedActorReset(module));
        patches.Add(InjectHeadshotTargetPayload(module));
        patches.Add(InjectDelayedHeadshotPayload(module));
        patches.Add(InjectExactDelayedImpactPayload(module));
        patches.Add(InjectUserSnapshotPositionPayload(module));
        patches.Add(InjectExactMinePlacementPayload(module));
        patches.Add(RepairPassiveProjectileSpeedReturn(module));
        patches.Add(RepairEnglishDeathHeader(module));

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        module.Write(outputPath);

        using (var verificationModule = ModuleDefMD.Load(outputPath))
        {
            var remainingRuntimeHosts = verificationModule.GetTypes()
                .SelectMany(t => t.Methods)
                .Where(m => m.HasBody && (m.MDToken.Raw == 0x06001723 || m.MDToken.Raw == 0x060015AF))
                .SelectMany(m => m.Body.Instructions)
                .Where(i => i.OpCode == OpCodes.Ldstr)
                .Select(i => i.Operand as string)
                .Where(s => s is not null && s.Contains("batla-steam.geim.pro", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (remainingRuntimeHosts.Length != 0)
            {
                File.Delete(outputPath);
                return Fail("Post-write verification found an unpatched runtime host. Output was removed.");
            }

            var endpointVerificationError = VerifyRuntimeHosts(
                verificationModule,
                serverHost,
                httpServerHost,
                loginBootstrapHosts);
            if (endpointVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Runtime-host post-write verification failed: {endpointVerificationError} " +
                    "Output was removed.");
            }

            var steamLoginGuardVerificationError = VerifySteamLoginResponseGuard(verificationModule);
            if (steamLoginGuardVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Steam-login response guard post-write verification failed: " +
                    $"{steamLoginGuardVerificationError} Output was removed.");
            }

            var hiddenLevelParser = verificationModule.ResolveToken(0x060018D7) as MethodDef;
            var hiddenLevelNames = hiddenLevelParser?.Body?.Instructions
                .Where(instruction => instruction.OpCode == OpCodes.Ldstr)
                .Select(instruction => instruction.Operand as string)
                .Where(value => value is "level_015" or "level_026" or "level_034")
                .Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray() ?? [];
            if (!hiddenLevelNames.SequenceEqual(new[] { "level_015", "level_026", "level_034" }))
            {
                File.Delete(outputPath);
                return Fail("Post-write verification did not find all three hidden level records. Output was removed.");
            }

            var fragmentationVerificationError = VerifyFragmentationReport(
                verificationModule,
                fragmentationRadius,
                grenadeLauncherRadius);
            if (fragmentationVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail($"Fragmentation hook post-write verification failed: {fragmentationVerificationError} Output was removed.");
            }

            var physicalProfileVerificationError =
                VerifyPhysicalWeaponProfilePropagation(verificationModule);
            if (physicalProfileVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Physical-projectile profile propagation post-write verification failed: " +
                    $"{physicalProfileVerificationError} Output was removed.");
            }

            var cocktailReplicationVerificationError = VerifyCocktailRemoteReplication(verificationModule);
            if (cocktailReplicationVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Cocktail remote-replication post-write verification failed: " +
                    $"{cocktailReplicationVerificationError} Output was removed.");
            }

            var teamChangedVerificationError = VerifyTeamChangedActorReset(verificationModule);
            if (teamChangedVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail($"TeamChanged hook post-write verification failed: {teamChangedVerificationError} Output was removed.");
            }

            var headshotVerificationError = VerifyHeadshotTargetPayload(verificationModule);
            if (headshotVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail($"Headshot payload post-write verification failed: {headshotVerificationError} Output was removed.");
            }

            var delayedHeadshotVerificationError = VerifyDelayedHeadshotPayload(verificationModule);
            if (delayedHeadshotVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Delayed-headshot payload post-write verification failed: {delayedHeadshotVerificationError} " +
                    "Output was removed.");
            }

            var exactImpactVerificationError =
                VerifyExactDelayedImpactPayload(verificationModule);
            if (exactImpactVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Exact delayed-impact payload post-write verification failed: " +
                    $"{exactImpactVerificationError} Output was removed.");
            }

            var userSnapshotVerificationError = VerifyUserSnapshotPositionPayload(verificationModule);
            if (userSnapshotVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"User-snapshot position payload post-write verification failed: {userSnapshotVerificationError} " +
                    "Output was removed.");
            }

            var exactMinePlacementVerificationError = VerifyExactMinePlacementPayload(verificationModule);
            if (exactMinePlacementVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Exact-mine-placement payload post-write verification failed: " +
                    $"{exactMinePlacementVerificationError} Output was removed.");
            }

            var soldierMineConfigurationVerificationError =
                VerifySoldierMineArmingConfiguration(verificationModule);
            if (soldierMineConfigurationVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Soldier-mine arming configuration post-write verification failed: " +
                    $"{soldierMineConfigurationVerificationError} Output was removed.");
            }

            var projectileSpeedVerificationError =
                VerifyPassiveProjectileSpeedReturn(verificationModule);
            if (projectileSpeedVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"Passive projectile-speed post-write verification failed: " +
                    $"{projectileSpeedVerificationError} Output was removed.");
            }

            var deathHeaderVerificationError =
                VerifyEnglishDeathHeader(verificationModule);
            if (deathHeaderVerificationError is not null)
            {
                File.Delete(outputPath);
                return Fail(
                    $"English death-header post-write verification failed: " +
                    $"{deathHeaderVerificationError} Output was removed.");
            }
        }

        var outputHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(outputPath)));
        Console.WriteLine($"Patched copy written: {outputPath}");
        Console.WriteLine($"Server host:       {serverHost}");
        Console.WriteLine($"Input SHA-256:  {inputHash}");
        Console.WriteLine($"Output SHA-256: {outputHash}");
        foreach (var patch in patches)
        {
            Console.WriteLine($"  {patch}");
        }

        return 0;
    }

    static string? VerifyRuntimeHosts(
        ModuleDefMD module,
        string serverHost,
        string httpServerHost,
        string loginBootstrapHosts)
    {
        var endpointInitializer = module.ResolveToken(0x06001723) as MethodDef;
        if (endpointInitializer?.Body is null)
        {
            return "endpoint initializer 0x06001723 is missing.";
        }

        var endpointInstructions = endpointInitializer.Body.Instructions;
        var httpHostCount = 0;
        var udpHostCount = 0;
        for (var index = 0; index < endpointInstructions.Count; index++)
        {
            var instruction = endpointInstructions[index];
            if (instruction.OpCode != OpCodes.Ldstr || instruction.Operand is not string value)
            {
                continue;
            }

            var nextField = index + 1 < endpointInstructions.Count
                ? (endpointInstructions[index + 1].Operand as IField)?.Name.String
                : null;
            if (nextField == "OwKhUHHNVKbkfEXCccTSl" && value == httpServerHost)
            {
                httpHostCount++;
            }
            else if (nextField == "xrdAkcgVFvlz9Z4" && value == serverHost)
            {
                udpHostCount++;
            }
        }

        if (httpHostCount != 1 || udpHostCount != 1)
        {
            return
                $"expected one HTTP host '{httpServerHost}' and one UDP host '{serverHost}', " +
                $"found {httpHostCount} and {udpHostCount}.";
        }

        var loginBootstrap = module.ResolveToken(0x060015AF) as MethodDef;
        var loginBootstrapCount = loginBootstrap?.Body?.Instructions.Count(
            instruction =>
                instruction.OpCode == OpCodes.Ldstr &&
                instruction.Operand is string value &&
                value == loginBootstrapHosts) ?? 0;
        if (loginBootstrapCount != 1)
        {
            return
                $"expected one login bootstrap string '{loginBootstrapHosts}', " +
                $"found {loginBootstrapCount}.";
        }

        return null;
    }

    static int Fail(string message)
    {
        Console.Error.WriteLine($"ERROR: {message}");
        return 1;
    }

}
