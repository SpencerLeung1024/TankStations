using System.Globalization;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace TankStations.Compat;

internal static class Program
{
    private const int CompatibleExit = 0;
    private const int IncompatibleExit = 1;
    private const int UsageOrToolErrorExit = 2;

    public static int Main(string[] args)
    {
        if (args.Length == 1 && (args[0] == "--help" || args[0] == "-h"))
        {
            PrintHelp();
            return CompatibleExit;
        }

        if (args.Length > 2 || args.Any(arg => arg.StartsWith("-", StringComparison.Ordinal)))
        {
            Console.Error.WriteLine("error: expected [plugin-dll] [game-root], or --help");
            Console.Error.WriteLine("Try 'TankStations.CompatChecker --help'.");
            return UsageOrToolErrorExit;
        }

        try
        {
            string repoRoot = FindRepoRoot() ?? Directory.GetCurrentDirectory();
            string pluginPath = args.Length >= 1
                ? args[0]
                : Environment.GetEnvironmentVariable("TANK_STATIONS_DLL")
                    ?? Path.Combine(repoRoot, "src", "bin", "Release", "netstandard2.1", "TankStations.dll");
            string gameRoot = args.Length >= 2
                ? args[1]
                : Environment.GetEnvironmentVariable("OSTRANAUTS_DIR")
                    ?? "/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts";

            pluginPath = Path.GetFullPath(pluginPath);
            gameRoot = Path.GetFullPath(gameRoot);
            ValidateInputs(pluginPath, gameRoot);

            using var checker = new CompatibilityChecker(pluginPath, gameRoot);
            return checker.Run() ? CompatibleExit : IncompatibleExit;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return UsageOrToolErrorExit;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: unexpected {ex.GetType().Name}: {ex.Message}");
            return UsageOrToolErrorExit;
        }
    }

    private static void ValidateInputs(string pluginPath, string gameRoot)
    {
        if (!File.Exists(pluginPath))
        {
            throw new FileNotFoundException("plugin DLL not found: " + pluginPath, pluginPath);
        }

        string managedAssembly = Path.Combine(gameRoot, "Ostranauts_Data", "Managed", "Assembly-CSharp.dll");
        if (!File.Exists(managedAssembly))
        {
            throw new FileNotFoundException(
                "current game assembly not found; set OSTRANAUTS_DIR or pass game-root: " + managedAssembly,
                managedAssembly);
        }

        string cecil = Path.Combine(gameRoot, "BepInEx", "core", "Mono.Cecil.dll");
        if (!File.Exists(cecil))
        {
            throw new FileNotFoundException("BepInEx Mono.Cecil.dll not found: " + cecil, cecil);
        }
    }

    private static string? FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "TankStations.csproj")) &&
                File.Exists(Path.Combine(directory.FullName, "tools", "compat", "CompatChecker.csproj")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        return null;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Tank Stations local Mono.Cecil compatibility checker");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet TankStations.CompatChecker.dll [plugin-dll] [game-root]");
        Console.WriteLine("  tools/check_compat.sh [plugin-dll] [game-root]");
        Console.WriteLine();
        Console.WriteLine("Defaults:");
        Console.WriteLine("  plugin-dll  $TANK_STATIONS_DLL, else repo src/bin/Release/netstandard2.1/TankStations.dll");
        Console.WriteLine("  game-root   $OSTRANAUTS_DIR, else /mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts");
        Console.WriteLine();
        Console.WriteLine("Exit codes: 0 compatible; 1 incompatibility; 2 usage, input, build, or tool error.");
        Console.WriteLine("The wrapper builds this dependency-free checker against the installed BepInEx Mono.Cecil.dll.");
    }
}

internal sealed class CompatibilityChecker : IDisposable
{
    private readonly string pluginPath;
    private readonly string gameRoot;
    private readonly InstalledAssemblyResolver resolver;
    private readonly ModuleDefinition plugin;
    private readonly Report report = new();
    private readonly Dictionary<string, AssemblyDefinition> resolvedAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> unresolvedAssemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ExternalBucket> unresolvedExternals = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<TypeReference> types = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MemberReference> members = new(ReferenceEqualityComparer.Instance);
    private int resolvedTypeCount;
    private int resolvedFieldCount;
    private int resolvedMethodCount;
    private int skippedMemberCount;
    private int harmonyCount;

    public CompatibilityChecker(string pluginPath, string gameRoot)
    {
        this.pluginPath = pluginPath;
        this.gameRoot = gameRoot;
        var searchDirectories = DiscoverSearchDirectories(pluginPath, gameRoot);

        Console.WriteLine("Tank Stations compatibility check");
        Console.WriteLine("  Plugin: " + pluginPath);
        Console.WriteLine("  Game:   " + gameRoot);
        Console.WriteLine("  Cecil:  " + Path.Combine(gameRoot, "BepInEx", "core", "Mono.Cecil.dll") +
            " (version " + typeof(ModuleDefinition).Assembly.GetName().Version + ")");
        Console.WriteLine("  Search directories (in resolution order):");
        foreach (string directory in searchDirectories)
        {
            Console.WriteLine("    " + directory);
        }

        resolver = new InstalledAssemblyResolver(searchDirectories);
        plugin = ModuleDefinition.ReadModule(pluginPath, new ReaderParameters
        {
            AssemblyResolver = resolver,
            InMemory = true,
            ReadSymbols = false,
        });
    }

    public bool Run()
    {
        Console.WriteLine();
        Console.WriteLine("== Assembly resolution ==");
        CheckAssemblyReferences();

        Console.WriteLine();
        Console.WriteLine("== IL type/member resolution ==");
        DiscoverReferences();
        CheckTypeReferences();
        CheckMemberReferences();
        int fieldCount = members.OfType<FieldReference>().Count();
        int methodCount = members.OfType<MethodReference>().Count();
        Console.WriteLine($"Resolved {resolvedTypeCount}/{types.Count} type references; " +
            $"{resolvedFieldCount}/{fieldCount} field signatures and {resolvedMethodCount}/{methodCount} method signatures.");
        if (skippedMemberCount > 0)
        {
            Console.WriteLine($"Skipped {skippedMemberCount} member checks whose declaring type/assembly was already unresolved.");
        }

        Console.WriteLine();
        Console.WriteLine("== Harmony attribute targets ==");
        CheckHarmonyTargets();
        if (harmonyCount == 0)
        {
            Console.WriteLine("[INFO] No statically identifiable HarmonyPatch targets found.");
        }

        Console.WriteLine();
        Console.WriteLine("== Reflection compatibility ==");
        CheckShipsWaterReflection();
        Console.WriteLine("[INFO] Reflection checks are pattern-based, not general IL/data-flow proof. Dynamic reflection " +
            "(including JsonAtmosphere field names), AccessTools, and runtime-selected Harmony targets are not fully validated.");

        AddUnresolvedExternalDiagnostics();
        report.Print();
        Console.WriteLine();
        Console.WriteLine($"SUMMARY: {report.Errors.Count} incompatibilities, {report.Warnings.Count} warnings, " +
            $"{harmonyCount} Harmony targets checked, {unresolvedExternals.Values.Sum(bucket => bucket.References.Count)} unresolved external references.");
        Console.WriteLine(report.Errors.Count == 0
            ? "RESULT: COMPATIBLE with the statically checked installed assemblies."
            : "RESULT: INCOMPATIBLE; rebuild/update the plugin or restore the named installed dependencies.");
        return report.Errors.Count == 0;
    }

    private void CheckAssemblyReferences()
    {
        foreach (AssemblyNameReference reference in plugin.AssemblyReferences.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            string name = reference.Name;
            try
            {
                AssemblyDefinition assembly = resolver.Resolve(reference);
                resolvedAssemblies[name] = assembly;
                string alias = name == "System.Private.CoreLib" ? " (checked through Unity mscorlib)" : string.Empty;
                Console.WriteLine($"[OK] {name} -> {assembly.MainModule.FileName}{alias}");
            }
            catch (Exception ex) when (IsResolutionException(ex))
            {
                unresolvedAssemblies[name] = ex.Message;
                ExternalFor(name).References.Add("assembly " + reference.FullName);
                if (IsFrameworkAssembly(name))
                {
                    // Reported in a dedicated framework/external section after reference walking.
                }
                else
                {
                    report.Error($"[assembly] Required assembly '{name}' was not found in the current game/BepInEx search paths. " +
                        "Install the dependency or rebuild without that reference. Resolver: " + ex.Message);
                }
            }
        }
    }

    private void DiscoverReferences()
    {
        foreach (TypeReference type in plugin.GetTypeReferences())
        {
            AddType(type);
        }
        foreach (MemberReference member in plugin.GetMemberReferences())
        {
            AddMember(member);
        }

        foreach (TypeDefinition type in plugin.GetTypes())
        {
            AddType(type.BaseType);
            foreach (var implemented in type.Interfaces)
            {
                AddType(implemented.InterfaceType);
            }
            foreach (GenericParameter parameter in type.GenericParameters)
            {
                AddGenericConstraints(parameter);
            }
            foreach (FieldDefinition field in type.Fields)
            {
                AddType(field.FieldType);
            }
            foreach (MethodDefinition method in type.Methods)
            {
                AddType(method.ReturnType);
                foreach (ParameterDefinition parameter in method.Parameters)
                {
                    AddType(parameter.ParameterType);
                }
                foreach (GenericParameter parameter in method.GenericParameters)
                {
                    AddGenericConstraints(parameter);
                }
                if (!method.HasBody)
                {
                    continue;
                }
                foreach (VariableDefinition variable in method.Body.Variables)
                {
                    AddType(variable.VariableType);
                }
                foreach (ExceptionHandler handler in method.Body.ExceptionHandlers)
                {
                    AddType(handler.CatchType);
                }
                foreach (Instruction instruction in method.Body.Instructions)
                {
                    switch (instruction.Operand)
                    {
                        case TypeReference typeOperand:
                            AddType(typeOperand);
                            break;
                        case MethodReference methodOperand:
                            AddMember(methodOperand);
                            break;
                        case FieldReference fieldOperand:
                            AddMember(fieldOperand);
                            break;
                        case CallSite callSite:
                            AddType(callSite.ReturnType);
                            foreach (ParameterDefinition parameter in callSite.Parameters)
                            {
                                AddType(parameter.ParameterType);
                            }
                            break;
                    }
                }
            }
        }
    }

    private void AddGenericConstraints(GenericParameter parameter)
    {
        foreach (TypeReference constraint in parameter.Constraints)
        {
            AddType(constraint);
        }
    }

    private void AddType(TypeReference? type)
    {
        if (type == null || type is TypeDefinition || type is GenericParameter || IsBareGenericSpecification(type) || !types.Add(type))
        {
            return;
        }

        if (type is GenericInstanceType genericInstance)
        {
            AddType(genericInstance.ElementType);
            foreach (TypeReference argument in genericInstance.GenericArguments)
            {
                AddType(argument);
            }
        }
        else if (type is TypeSpecification specification)
        {
            AddType(specification.ElementType);
        }
        if (type.DeclaringType != null)
        {
            AddType(type.DeclaringType);
        }
    }

    private static bool IsBareGenericSpecification(TypeReference type)
    {
        // A generic parameter is owned by its generic type/method, not exported by netstandard.
        // Arrays, byrefs, pointers, etc. containing only that parameter therefore have no external
        // TypeDefinition to resolve. GenericInstanceType is different: List<!0> must still resolve List<T>.
        TypeReference current = type;
        while (current is TypeSpecification specification && current is not GenericInstanceType)
        {
            current = specification.ElementType;
        }
        return current is GenericParameter;
    }

    private void AddMember(MemberReference? member)
    {
        if (member == null || member is MethodDefinition or FieldDefinition)
        {
            return;
        }

        if (member is MethodSpecification methodSpecification)
        {
            AddMember(methodSpecification.GetElementMethod());
            if (methodSpecification is GenericInstanceMethod genericInstance)
            {
                foreach (TypeReference argument in genericInstance.GenericArguments)
                {
                    AddType(argument);
                }
            }
            return;
        }

        if (member is not MethodReference && member is not FieldReference)
        {
            return;
        }
        if (!members.Add(member))
        {
            return;
        }

        AddType(member.DeclaringType);
        if (member is MethodReference method)
        {
            AddType(method.ReturnType);
            foreach (ParameterDefinition parameter in method.Parameters)
            {
                AddType(parameter.ParameterType);
            }
        }
        else if (member is FieldReference field)
        {
            AddType(field.FieldType);
        }
    }

    private void CheckTypeReferences()
    {
        foreach (TypeReference type in types.OrderBy(item => item.FullName, StringComparer.Ordinal))
        {
            string assemblyName = ScopeAssemblyName(type);
            if (unresolvedAssemblies.ContainsKey(assemblyName))
            {
                ExternalFor(assemblyName).References.Add("type " + type.FullName);
                continue;
            }

            try
            {
                if (type.Resolve() == null)
                {
                    ReferenceFailure(assemblyName, $"[type] '{type.FullName}' was not found (scope: {ScopeName(type)}). " +
                        "The installed assembly no longer exports this type; update the plugin or restore the dependency.");
                }
                else
                {
                    resolvedTypeCount++;
                }
            }
            catch (Exception ex) when (IsResolutionException(ex))
            {
                ReferenceFailure(assemblyName, $"[type] Could not resolve '{type.FullName}' (scope: {ScopeName(type)}): {ex.Message}");
            }
        }
    }

    private void CheckMemberReferences()
    {
        foreach (MemberReference member in members.OrderBy(item => item.FullName, StringComparer.Ordinal))
        {
            string assemblyName = ScopeAssemblyName(member.DeclaringType);
            if (unresolvedAssemblies.ContainsKey(assemblyName))
            {
                ExternalFor(assemblyName).References.Add(MemberKind(member) + " " + member.FullName);
                skippedMemberCount++;
                continue;
            }

            try
            {
                // Resolve() is deliberately used instead of a name-only lookup. Cecil matches the
                // declaring type and metadata signature (field type; method return, parameters and arity).
                if (member.DeclaringType.Resolve() == null)
                {
                    // The declaring TypeReference diagnostic is more actionable and avoids an error cascade.
                    skippedMemberCount++;
                    continue;
                }

                bool resolved = member switch
                {
                    FieldReference field => field.Resolve() != null,
                    MethodReference method => method.Resolve() != null,
                    _ => true,
                };
                if (!resolved)
                {
                    string signatureKind = member is FieldReference ? "field type" : "name/return/parameters/generic arity";
                    ReferenceFailure(assemblyName, $"[{MemberKind(member)}] No installed member matches '{member.FullName}' " +
                        $"(scope: {ScopeName(member.DeclaringType)}). Cecil checked the declaring type and {signatureKind}; " +
                        "the game/dependency API may have changed. Rebuild against current DLLs and update this call site.");
                }
                else if (member is FieldReference)
                {
                    resolvedFieldCount++;
                }
                else
                {
                    resolvedMethodCount++;
                }
            }
            catch (Exception ex) when (IsResolutionException(ex))
            {
                skippedMemberCount++;
                ReferenceFailure(assemblyName, $"[{MemberKind(member)}] Could not resolve '{member.FullName}' " +
                    $"(scope: {ScopeName(member.DeclaringType)}): {ex.Message}");
            }
        }
    }

    private void ReferenceFailure(string assemblyName, string message)
    {
        if (IsFrameworkAssembly(assemblyName) && !resolvedAssemblies.ContainsKey(assemblyName))
        {
            ExternalFor(assemblyName).References.Add(message);
        }
        else
        {
            report.Error(message);
        }
    }

    private void AddUnresolvedExternalDiagnostics()
    {
        foreach (ExternalBucket bucket in unresolvedExternals.Values.OrderBy(item => item.AssemblyName, StringComparer.OrdinalIgnoreCase))
        {
            string reason = unresolvedAssemblies.TryGetValue(bucket.AssemblyName, out string? unresolvedReason)
                ? " " + unresolvedReason
                : string.Empty;
            string examples = string.Join(" | ", bucket.References.Take(4));
            string classification = IsFrameworkAssembly(bucket.AssemblyName) ? "framework/external" : "required external";
            string text = $"[unresolved {classification}] {bucket.AssemblyName}: {bucket.References.Count} reference(s) were not checked.{reason}" +
                (examples.Length > 0 ? " Examples: " + examples : string.Empty);
            if (IsFrameworkAssembly(bucket.AssemblyName))
            {
                report.Warn(text + " Install/provide the matching Unity framework facade to turn these into hard checks; " +
                    "these unresolved framework references are not counted as incompatibilities.");
            }
            else if (!unresolvedAssemblies.ContainsKey(bucket.AssemblyName))
            {
                report.Warn(text);
            }
        }
    }

    private ExternalBucket ExternalFor(string assemblyName)
    {
        if (!unresolvedExternals.TryGetValue(assemblyName, out ExternalBucket? bucket))
        {
            bucket = new ExternalBucket(assemblyName);
            unresolvedExternals.Add(assemblyName, bucket);
        }
        return bucket;
    }

    private void CheckHarmonyTargets()
    {
        foreach (TypeDefinition patchType in plugin.GetTypes())
        {
            var classDeclarations = patchType.CustomAttributes
                .Where(IsHarmonyPatch)
                .Select(attribute => HarmonyDeclaration.Parse(attribute, patchType.FullName))
                .ToList();
            foreach (HarmonyDeclaration declaration in classDeclarations.Where(item => item.HasTargetSelection))
            {
                CheckHarmonyDeclaration(declaration, patchType);
            }

            bool mergedClassDeclaration = false;
            foreach (MethodDefinition patchMethod in patchType.Methods)
            {
                foreach (CustomAttribute attribute in patchMethod.CustomAttributes.Where(IsHarmonyPatch))
                {
                    var methodDeclaration = HarmonyDeclaration.Parse(attribute, patchType.FullName + "::" + patchMethod.Name);
                    if (methodDeclaration.HasTargetSelection && methodDeclaration.HasDeclaringType)
                    {
                        CheckHarmonyDeclaration(methodDeclaration, patchType);
                        continue;
                    }

                    var parents = classDeclarations.Count > 0 ? classDeclarations : new List<HarmonyDeclaration> { new() };
                    foreach (HarmonyDeclaration parent in parents)
                    {
                        CheckHarmonyDeclaration(HarmonyDeclaration.Merge(parent, methodDeclaration), patchType);
                        mergedClassDeclaration = true;
                    }
                }
            }

            foreach (HarmonyDeclaration incomplete in classDeclarations.Where(item => !item.HasTargetSelection))
            {
                if (mergedClassDeclaration)
                {
                    continue;
                }
                bool dynamicSelector = patchType.Methods.Any(method =>
                    method.Name is "TargetMethod" or "TargetMethods" ||
                    method.CustomAttributes.Any(attribute => attribute.AttributeType.FullName == "HarmonyLib.HarmonyTargetMethod"));
                report.Warn($"[Harmony] {patchType.FullName} does not expose a complete static method target in its HarmonyPatch attribute. " +
                    (dynamicSelector
                        ? "A TargetMethod/TargetMethods selector appears to select it at runtime; validate it in a current decompilation."
                        : "The target could be supplied dynamically or by another attribute; it was not statically checked."));
            }
        }
    }

    private static bool IsHarmonyPatch(CustomAttribute attribute) =>
        attribute.AttributeType.FullName == "HarmonyLib.HarmonyPatch";

    private void CheckHarmonyDeclaration(HarmonyDeclaration declaration, TypeDefinition patchType)
    {
        if (!declaration.HasDeclaringType || !declaration.HasTargetSelection)
        {
            report.Warn($"[Harmony] {declaration.Owner} has an incomplete HarmonyPatch declaration; static target validation was skipped.");
            return;
        }

        TypeDefinition? targetType = declaration.DeclaringType != null
            ? SafeResolve(declaration.DeclaringType)
            : ResolveTypeByName(declaration.DeclaringTypeName!);
        string targetName = declaration.DeclaringType?.FullName ?? declaration.DeclaringTypeName!;
        if (targetType == null)
        {
            report.Error($"[Harmony] {declaration.Owner}: target type '{targetName}' is absent or unresolved in current assemblies. " +
                "Update the patch declaring type and rebuild against the installed game.");
            return;
        }

        string methodName = declaration.MethodName ?? string.Empty;
        switch (declaration.MethodType)
        {
            case 1 when !string.IsNullOrEmpty(methodName):
                methodName = "get_" + methodName;
                break;
            case 2 when !string.IsNullOrEmpty(methodName):
                methodName = "set_" + methodName;
                break;
            case 3:
                methodName = ".ctor";
                break;
            case 4:
                methodName = ".cctor";
                break;
            case >= 1 when string.IsNullOrEmpty(methodName):
                report.Warn($"[Harmony] {declaration.Owner}: property getter/setter target has no statically known property name.");
                return;
        }

        if (string.IsNullOrEmpty(methodName))
        {
            report.Warn($"[Harmony] {declaration.Owner}: no method name was declared; dynamic target selection was not checked.");
            return;
        }

        List<MethodDefinition> candidates = FindMethodsIncludingBase(targetType, methodName).ToList();
        if (candidates.Count == 0)
        {
            report.Error($"[Harmony] {declaration.Owner}: '{targetType.FullName}::{methodName}' does not exist. " +
                "Harmony cannot bind this patch target; check a current decompilation (including private methods).");
            return;
        }

        if (declaration.ArgumentTypes == null)
        {
            harmonyCount++;
            Console.WriteLine($"[OK] {declaration.Owner} -> {targetType.FullName}::{methodName} " +
                $"({candidates.Count} matching overload(s), no argument-type selector)");
            if (candidates.Count > 1)
            {
                report.Warn($"[Harmony] {declaration.Owner}: '{targetType.FullName}::{methodName}' has {candidates.Count} overloads " +
                    "but no argument-type selector. Confirm Harmony binds the intended overload rather than reporting ambiguity.");
            }
            return;
        }

        TypeReference[] expected = declaration.ArgumentTypes;
        bool variationsSupported = declaration.ArgumentVariations == null ||
            declaration.ArgumentVariations.All(value => value is >= 0 and <= 3);
        if (!variationsSupported)
        {
            harmonyCount++;
            report.Warn($"[Harmony] {declaration.Owner}: unsupported argument variation; only method-name existence was checked.");
            Console.WriteLine($"[WARN] {declaration.Owner} -> {targetType.FullName}::{methodName} (selector not fully checked)");
            return;
        }

        var matches = candidates.Where(method => ParametersMatch(method, expected, declaration.ArgumentVariations)).ToList();
        if (matches.Count == 0)
        {
            string selector = string.Join(", ", expected.Select((type, index) =>
                FormatSelectedParameter(type, declaration.ArgumentVariations, index)));
            string available = string.Join(" | ", candidates.Take(8).Select(method => method.FullName));
            report.Error($"[Harmony] {declaration.Owner}: no '{targetType.FullName}::{methodName}' overload matches " +
                $"argument-type selector ({selector}). Available: {available}. Update the selector to the current exact game signature.");
            return;
        }

        harmonyCount++;
        foreach (MethodDefinition match in matches)
        {
            Console.WriteLine($"[OK] {declaration.Owner} -> {match.FullName}");
        }
    }

    private TypeDefinition? SafeResolve(TypeReference type)
    {
        try
        {
            return type.Resolve();
        }
        catch (Exception ex) when (IsResolutionException(ex))
        {
            return null;
        }
    }

    private TypeDefinition? ResolveTypeByName(string typeName)
    {
        string assemblyName = string.Empty;
        int comma = typeName.IndexOf(',');
        if (comma >= 0)
        {
            assemblyName = typeName[(comma + 1)..].Trim().Split(',')[0];
            typeName = typeName[..comma].Trim();
        }
        typeName = typeName.Replace('+', '/');

        var assemblies = new List<AssemblyDefinition>();
        if (!string.IsNullOrEmpty(assemblyName))
        {
            try
            {
                assemblies.Add(resolver.Resolve(new AssemblyNameReference(assemblyName, null)));
            }
            catch (Exception ex) when (IsResolutionException(ex))
            {
                return null;
            }
        }
        else
        {
            assemblies.AddRange(resolvedAssemblies.Values);
            try
            {
                assemblies.Add(resolver.Resolve(new AssemblyNameReference("Assembly-CSharp", null)));
            }
            catch (Exception ex) when (IsResolutionException(ex))
            {
                // Already reported by ordinary reference checking when required.
            }
        }

        return assemblies.Distinct<AssemblyDefinition>(ReferenceEqualityComparer.Instance)
            .SelectMany(assembly => assembly.Modules)
            .SelectMany(module => module.GetTypes())
            .FirstOrDefault(type => type.FullName == typeName);
    }

    private static IEnumerable<MethodDefinition> FindMethodsIncludingBase(TypeDefinition targetType, string methodName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        TypeDefinition? current = targetType;
        while (current != null && visited.Add(current.FullName))
        {
            foreach (MethodDefinition method in current.Methods.Where(method => method.Name == methodName))
            {
                yield return method;
            }
            try
            {
                current = current.BaseType?.Resolve();
            }
            catch (Exception ex) when (IsResolutionException(ex))
            {
                yield break;
            }
        }
    }

    private static bool ParametersMatch(MethodDefinition method, TypeReference[] expected, int[]? variations)
    {
        if (method.Parameters.Count != expected.Length)
        {
            return false;
        }
        for (int index = 0; index < expected.Length; index++)
        {
            TypeReference expectedType = expected[index];
            int variation = variations != null && index < variations.Length ? variations[index] : 0;
            TypeReference actualType = method.Parameters[index].ParameterType;
            bool match = variation switch
            {
                1 or 2 => actualType is ByReferenceType byReference && SameType(byReference.ElementType, expectedType),
                3 => actualType is PointerType pointer && SameType(pointer.ElementType, expectedType),
                _ => SameType(actualType, expectedType),
            };
            if (!match)
            {
                return false;
            }
        }
        return true;
    }

    private static bool SameType(TypeReference left, TypeReference right)
    {
        if (left.FullName == right.FullName)
        {
            return true;
        }
        if (left is ByReferenceType or PointerType or ArrayType || right is ByReferenceType or PointerType or ArrayType)
        {
            return false;
        }
        try
        {
            TypeDefinition? leftDefinition = left.Resolve();
            TypeDefinition? rightDefinition = right.Resolve();
            return leftDefinition != null && rightDefinition != null && leftDefinition.FullName == rightDefinition.FullName;
        }
        catch (Exception ex) when (IsResolutionException(ex))
        {
            return false;
        }
    }

    private static string FormatSelectedParameter(TypeReference type, int[]? variations, int index)
    {
        int variation = variations != null && index < variations.Length ? variations[index] : 0;
        return variation switch
        {
            1 => "ref " + type.FullName,
            2 => "out " + type.FullName,
            3 => type.FullName + "*",
            _ => type.FullName,
        };
    }

    private void CheckShipsWaterReflection()
    {
        var allMethods = plugin.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody).ToList();
        var balanceMethods = allMethods.Where(method => ContainsString(method, "ShipsWater.Balance")).ToList();
        if (balanceMethods.Count == 0 || !allMethods.Any(method => ContainsString(method, "TankCapacity")))
        {
            Console.WriteLine("[SKIP] No ShipsWater.Balance + TankCapacity reflection string pair found in this DLL.");
            return;
        }

        // The strings may be in different methods and nested compiler-generated types: C# moves
        // lambda bodies (for example a GetMethods(...).Where(name => name == "TankCapacity")
        // predicate) out of the method that contains the ShipsWater.Balance lookup.
        Console.WriteLine("[INFO] Recognized Ship's Water reflection markers in: " +
            string.Join(", ", balanceMethods.Select(method => method.DeclaringType.FullName).Distinct()));
        AssemblyDefinition water;
        try
        {
            water = resolver.Resolve(new AssemblyNameReference("ShipsWater", null));
        }
        catch (Exception ex) when (IsResolutionException(ex))
        {
            Console.WriteLine("[SKIP] Optional ShipsWater.dll is not installed in the scanned BepInEx/Workshop paths; " +
                "the plugin's StatVolume fallback remains active.");
            return;
        }

        Console.WriteLine("[INFO] Ship's Water: " + water.MainModule.FileName);
        TypeDefinition? balance = water.Modules.SelectMany(module => module.GetTypes())
            .FirstOrDefault(type => type.FullName == "ShipsWater.Balance");
        if (balance == null)
        {
            report.Error("[reflection:ShipsWater] ShipsWater.dll is installed but type 'ShipsWater.Balance' is missing. " +
                "TankCapacity reflection will return null and configured water capacities will fall back to StatVolume.");
            return;
        }

        var methods = balance.Methods.Where(method => method.Name == "TankCapacity" && method.IsStatic).ToList();
        if (methods.Count != 1)
        {
            report.Error($"[reflection:ShipsWater] ShipsWater.Balance has {methods.Count} static TankCapacity methods; " +
                "Type.GetMethod(name, Static|Public|NonPublic) requires exactly one or returns null/throws AmbiguousMatchException. " +
                "Update ShipsWaterIntegration for the installed API.");
            return;
        }

        MethodDefinition capacity = methods[0];
        if (capacity.Parameters.Count != 1)
        {
            report.Error($"[reflection:ShipsWater] Found {capacity.FullName}, but reflection Invoke supplies exactly one CondOwner argument. " +
                "Update ShipsWaterIntegration.TankCapacity for this signature.");
            return;
        }

        TypeDefinition? condOwner = ResolveGameType("CondOwner");
        TypeReference parameterType = capacity.Parameters[0].ParameterType;
        if (parameterType is ByReferenceType || condOwner == null || parameterType.FullName != condOwner.FullName)
        {
            report.Error($"[reflection:ShipsWater] {capacity.FullName} does not have the exact TankCapacity(CondOwner) parameter required by ShipsWaterIntegration.");
            return;
        }

        if (capacity.ReturnType.FullName != "System.Single" && capacity.ReturnType.FullName != "System.Double")
        {
            report.Error($"[reflection:ShipsWater] {capacity.FullName} returns '{capacity.ReturnType.FullName}', " +
                "but ShipsWaterIntegration accepts only System.Single or System.Double.");
            return;
        }

        Console.WriteLine($"[OK] ShipsWater.Balance.TankCapacity reflection target and one-argument Invoke shape -> {capacity.FullName}");
    }

    private TypeDefinition? ResolveGameType(string fullName)
    {
        try
        {
            AssemblyDefinition game = resolver.Resolve(new AssemblyNameReference("Assembly-CSharp", null));
            return game.Modules.SelectMany(module => module.GetTypes()).FirstOrDefault(type => type.FullName == fullName);
        }
        catch (Exception ex) when (IsResolutionException(ex))
        {
            return null;
        }
    }

    private static bool ContainsString(MethodDefinition method, string value) =>
        method.Body.Instructions.Any(instruction => instruction.OpCode == OpCodes.Ldstr && (string)instruction.Operand == value);

    private static List<string> DiscoverSearchDirectories(string pluginPath, string gameRoot)
    {
        var directories = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return;
            }
            string fullPath = Path.GetFullPath(path);
            if (seen.Add(fullPath))
            {
                directories.Add(fullPath);
            }
        }
        void AddTree(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }
            void AddIfItContainsAssemblies(string directory)
            {
                try
                {
                    if (Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly).Any())
                    {
                        Add(directory);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Accessible directories already added remain useful; resolution reports anything missing.
                }
            }
            AddIfItContainsAssemblies(path);
            try
            {
                foreach (string directory in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories))
                {
                    AddIfItContainsAssemblies(directory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Accessible directories already added remain useful; resolution reports anything missing.
            }
        }

        Add(Path.Combine(gameRoot, "Ostranauts_Data", "Managed"));
        Add(Path.Combine(gameRoot, "BepInEx", "core"));
        Add(Path.GetDirectoryName(pluginPath));
        AddTree(Path.Combine(gameRoot, "BepInEx", "patchers"));
        AddTree(Path.Combine(gameRoot, "BepInEx", "plugins"));
        AddTree(Path.Combine(gameRoot, "BepInEx", "interop"));

        // Installed Workshop mods can be mirrored into live BepInEx only when enabled. Live paths above
        // always win; payload paths make optional installed integrations such as Ship's Water checkable.
        string workshop = Path.GetFullPath(Path.Combine(gameRoot, "..", "..", "workshop", "content", "1022980"));
        AddTree(workshop);
        return directories;
    }

    private string ScopeAssemblyName(TypeReference type)
    {
        if (type.DeclaringType != null)
        {
            return ScopeAssemblyName(type.DeclaringType);
        }
        return type.Scope switch
        {
            AssemblyNameReference assembly => assembly.Name,
            ModuleDefinition => plugin.Assembly.Name.Name,
            ModuleReference => plugin.Assembly.Name.Name,
            _ => string.Empty,
        };
    }

    private static string ScopeName(TypeReference type) => type.Scope switch
    {
        AssemblyNameReference assembly => assembly.FullName,
        ModuleDefinition module => module.Assembly?.FullName ?? module.Name,
        ModuleReference module => module.Name,
        null => "<no scope>",
        _ => type.Scope.ToString() ?? "<unknown scope>",
    };

    private static string MemberKind(MemberReference member) => member is FieldReference ? "field" : "method";

    private static bool IsFrameworkAssembly(string name) =>
        name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("netstandard", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("System", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Microsoft.CSharp", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Microsoft.VisualBasic", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase);

    private static bool IsResolutionException(Exception ex) =>
        ex is AssemblyResolutionException or FileNotFoundException or FileLoadException or BadImageFormatException
            or IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException;

    public void Dispose()
    {
        plugin.Dispose();
        resolver.Dispose();
    }
}

internal sealed class InstalledAssemblyResolver : DefaultAssemblyResolver
{
    private readonly Dictionary<string, AssemblyDefinition> cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> candidateFiles = new(StringComparer.OrdinalIgnoreCase);

    public InstalledAssemblyResolver(IEnumerable<string> directories)
    {
        foreach (string directory in directories)
        {
            AddSearchDirectory(directory);
            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*.dll", SearchOption.TopDirectoryOnly))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (!candidateFiles.ContainsKey(name))
                    {
                        candidateFiles.Add(name, file);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // DefaultAssemblyResolver will still try its own accessible search paths.
            }
        }
    }

    public override AssemblyDefinition Resolve(AssemblyNameReference name)
    {
        return ResolveCore(name, null);
    }

    public override AssemblyDefinition Resolve(AssemblyNameReference name, ReaderParameters parameters)
    {
        return ResolveCore(name, parameters);
    }

    private AssemblyDefinition ResolveCore(AssemblyNameReference name, ReaderParameters? parameters)
    {
        if (cache.TryGetValue(name.Name, out AssemblyDefinition? cached))
        {
            return cached;
        }

        // A netstandard plugin never normally emits System.Private.CoreLib, but tools and mutated/test
        // plugins can. Unity's mscorlib is the relevant runtime core library; do not resolve the host .NET one.
        string effectiveName = name.Name == "System.Private.CoreLib" ? "mscorlib" : name.Name;
        var effectiveReference = new AssemblyNameReference(effectiveName, name.Version)
        {
            Culture = name.Culture,
            PublicKeyToken = name.PublicKeyToken,
        };
        try
        {
            AssemblyDefinition assembly = parameters == null
                ? base.Resolve(effectiveReference)
                : base.Resolve(effectiveReference, parameters);
            cache[name.Name] = assembly;
            return assembly;
        }
        catch (AssemblyResolutionException)
        {
            if (!candidateFiles.TryGetValue(effectiveName, out string? path))
            {
                throw;
            }

            AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path, new ReaderParameters
            {
                AssemblyResolver = this,
                InMemory = true,
                ReadSymbols = false,
            });
            cache[name.Name] = assembly;
            return assembly;
        }
    }
}

internal sealed class HarmonyDeclaration
{
    public string Owner { get; set; } = string.Empty;
    public TypeReference? DeclaringType { get; set; }
    public string? DeclaringTypeName { get; set; }
    public string? MethodName { get; set; }
    public int? MethodType { get; set; }
    public TypeReference[]? ArgumentTypes { get; set; }
    public int[]? ArgumentVariations { get; set; }
    public bool HasDeclaringType => DeclaringType != null || !string.IsNullOrWhiteSpace(DeclaringTypeName);
    public bool HasTargetSelection => !string.IsNullOrWhiteSpace(MethodName) || MethodType is >= 1;

    public static HarmonyDeclaration Parse(CustomAttribute attribute, string owner)
    {
        var result = new HarmonyDeclaration { Owner = owner };
        for (int index = 0; index < attribute.ConstructorArguments.Count; index++)
        {
            CustomAttributeArgument argument = attribute.ConstructorArguments[index];
            string parameterName = index < attribute.Constructor.Parameters.Count
                ? attribute.Constructor.Parameters[index].Name
                : string.Empty;
            result.ReadValue(parameterName, argument, index);
        }
        foreach (CustomAttributeNamedArgument argument in attribute.Fields.Concat(attribute.Properties))
        {
            result.ReadValue(argument.Name, argument.Argument, -1);
        }
        return result;
    }

    public static HarmonyDeclaration Merge(HarmonyDeclaration parent, HarmonyDeclaration child)
    {
        return new HarmonyDeclaration
        {
            Owner = child.Owner,
            DeclaringType = child.DeclaringType ?? parent.DeclaringType,
            DeclaringTypeName = child.DeclaringTypeName ?? parent.DeclaringTypeName,
            MethodName = child.MethodName ?? parent.MethodName,
            MethodType = child.MethodType ?? parent.MethodType,
            ArgumentTypes = child.ArgumentTypes ?? parent.ArgumentTypes,
            ArgumentVariations = child.ArgumentVariations ?? parent.ArgumentVariations,
        };
    }

    private void ReadValue(string name, CustomAttributeArgument argument, int position)
    {
        string normalizedName = name.Replace("_", string.Empty).ToLowerInvariant();
        object? value = argument.Value;
        if (value is CustomAttributeArgument[] array)
        {
            if (normalizedName.Contains("variation"))
            {
                ArgumentVariations = array.Select(item => Convert.ToInt32(item.Value, CultureInfo.InvariantCulture)).ToArray();
            }
            else if (normalizedName.Contains("argument") || normalizedName.Contains("parameter") || argument.Type is ArrayType)
            {
                var types = array.Select(item => item.Value).OfType<TypeReference>().ToArray();
                if (types.Length == array.Length)
                {
                    ArgumentTypes = types;
                }
            }
            return;
        }

        if (value is TypeReference typeReference)
        {
            DeclaringType ??= typeReference;
            return;
        }
        if (value is string text)
        {
            if (normalizedName.Contains("declaring") || normalizedName.Contains("typename") ||
                (normalizedName.Length == 0 && position == 0))
            {
                DeclaringTypeName ??= text;
            }
            else
            {
                MethodName ??= text;
            }
            return;
        }
        if (value != null && (normalizedName.Contains("methodtype") || argument.Type.FullName == "HarmonyLib.MethodType"))
        {
            MethodType = Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
    }
}

internal sealed class ExternalBucket
{
    public ExternalBucket(string assemblyName)
    {
        AssemblyName = assemblyName;
    }

    public string AssemblyName { get; }
    public HashSet<string> References { get; } = new(StringComparer.Ordinal);
}

internal sealed class Report
{
    private const int MaximumErrorsToPrint = 100;
    private const int MaximumWarningsToPrint = 50;
    private readonly HashSet<string> errorKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> warningKeys = new(StringComparer.Ordinal);

    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public void Error(string message)
    {
        if (errorKeys.Add(message))
        {
            Errors.Add(message);
        }
    }

    public void Warn(string message)
    {
        if (warningKeys.Add(message))
        {
            Warnings.Add(message);
        }
    }

    public void Print()
    {
        if (Errors.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("== Incompatibilities ==");
            foreach (string error in Errors.Take(MaximumErrorsToPrint))
            {
                Console.WriteLine("[ERROR] " + error);
            }
            if (Errors.Count > MaximumErrorsToPrint)
            {
                Console.WriteLine($"[ERROR] ... {Errors.Count - MaximumErrorsToPrint} further unique error(s) suppressed.");
            }
        }
        if (Warnings.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine("== Warnings / unresolved externals ==");
            foreach (string warning in Warnings.Take(MaximumWarningsToPrint))
            {
                Console.WriteLine("[WARN] " + warning);
            }
            if (Warnings.Count > MaximumWarningsToPrint)
            {
                Console.WriteLine($"[WARN] ... {Warnings.Count - MaximumWarningsToPrint} further unique warning(s) suppressed.");
            }
        }
    }
}
