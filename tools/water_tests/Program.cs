using System.Reflection;
using System.Reflection.Emit;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: ShipsWaterIntegrationTests <TankStations.dll> <game-root>");
    return 2;
}

string pluginPath = Path.GetFullPath(args[0]);
string gameRoot = Path.GetFullPath(args[1]);
string managed = Path.Combine(gameRoot, "Ostranauts_Data", "Managed");
string bepInEx = Path.Combine(gameRoot, "BepInEx", "core");

AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
{
    string name = new AssemblyName(eventArgs.Name).Name ?? string.Empty;
    foreach (string directory in new[] { managed, bepInEx })
    {
        string candidate = Path.Combine(directory, name + ".dll");
        if (File.Exists(candidate))
        {
            return Assembly.LoadFrom(candidate);
        }
    }
    return null;
};

Assembly game = Assembly.LoadFrom(Path.Combine(managed, "Assembly-CSharp.dll"));
Type condOwner = game.GetType("CondOwner", throwOnError: true)!;
Assembly plugin = Assembly.LoadFrom(pluginPath);
Type integration = plugin.GetType("TankStations.ShipsWaterIntegration", throwOnError: true)!;
const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
MethodInfo discover = integration.GetMethods(StaticPrivate).Single(method =>
    method.Name == "Discover" && method.GetParameters().Length == 1);
MethodInfo tankCapacity = integration.GetMethod("TankCapacity", StaticPrivate)!;

int checks = 0;
int failures = 0;

void Check(string name, bool condition)
{
    checks++;
    if (condition)
    {
        Console.WriteLine("PASS " + name);
        return;
    }
    failures++;
    Console.Error.WriteLine("FAIL " + name);
}

object? GetField(string name) => integration.GetField(name, StaticPrivate)!.GetValue(null);
object? GetProperty(string name) => integration.GetProperty(name, StaticPrivate)!.GetValue(null);
long InvocationCount() => (long)GetProperty("InvocationCount")!;

void Reset()
{
    integration.GetField("_discoveryComplete", StaticPrivate)!.SetValue(null, false);
    integration.GetField("_retryDiscoveryAt", StaticPrivate)!.SetValue(null, DateTime.MinValue);
    integration.GetField("_capacity", StaticPrivate)!.SetValue(null, null);
    integration.GetField("_loggedFailure", StaticPrivate)!.SetValue(null, true); // keep fault tests quiet
    integration.GetProperty("DiscoveryMilliseconds", StaticPrivate)!.SetValue(null, 0.0);
    integration.GetProperty("InvocationCount", StaticPrivate)!.SetValue(null, 0L);
    integration.GetProperty("TotalInvocationMilliseconds", StaticPrivate)!.SetValue(null, 0.0);
}

void Discover(params Assembly[] assemblies) => discover.Invoke(null, new object[] { assemblies });
double Capacity() => (double)tankCapacity.Invoke(null, new object?[] { null })!;

Assembly MakeAssembly(Action<TypeBuilder>? defineBalance)
{
    AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ShipsWater"), AssemblyBuilderAccess.Run);
    if (defineBalance == null)
    {
        return assembly;
    }
    TypeBuilder balance = assembly.DefineDynamicModule("ShipsWater").DefineType(
        "ShipsWater.Balance",
        TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Abstract | TypeAttributes.Sealed);
    defineBalance(balance);
    balance.CreateType();
    return assembly;
}

void DefineFloatMethod(TypeBuilder balance, string name, Type[] parameters, float value, bool isStatic = true)
{
    MethodAttributes attributes = MethodAttributes.Public | (isStatic ? MethodAttributes.Static : 0);
    MethodBuilder method = balance.DefineMethod(name, attributes, typeof(float), parameters);
    ILGenerator il = method.GetILGenerator();
    il.Emit(OpCodes.Ldc_R4, value);
    il.Emit(OpCodes.Ret);
}

Assembly ValidAssembly(float value = 600.0f) => MakeAssembly(balance =>
    DefineFloatMethod(balance, "TankCapacity", new[] { condOwner }, value));

Reset();
Discover();
Check("no water assembly falls back to zero", Capacity() == 0.0);
Check("absent assembly remains retryable", (bool)GetField("_discoveryComplete")! == false);
Check("absent assembly performs no invocation", InvocationCount() == 0);

Reset();
Assembly late = ValidAssembly(75.0f);
Discover();
Check("late-load first absence falls back", Capacity() == 0.0);
Discover(late);
Check("late-loaded valid assembly is discovered", Math.Abs(Capacity() - 75.0) < 1e-6);
Check("valid discovery timing is recorded", (double)GetProperty("DiscoveryMilliseconds")! >= 0.0);
Check("valid invocation timing/count are recorded", InvocationCount() == 1 && (double)GetProperty("TotalInvocationMilliseconds")! >= 0.0);

Reset();
Discover(ValidAssembly(), ValidAssembly());
Check("duplicate assemblies disable integration", Capacity() == 0.0 && (bool)GetField("_discoveryComplete")!);
Check("duplicate assemblies are never invoked", InvocationCount() == 0);

Reset();
Discover(MakeAssembly(null));
Check("missing Balance falls back cleanly", Capacity() == 0.0 && (bool)GetField("_discoveryComplete")!);

Reset();
Discover(MakeAssembly(_ => { }));
Check("missing TankCapacity falls back cleanly", Capacity() == 0.0 && InvocationCount() == 0);

Reset();
Discover(MakeAssembly(balance => DefineFloatMethod(balance, "TankCapacity", Type.EmptyTypes, 600.0f)));
Check("wrong parameter list falls back cleanly", Capacity() == 0.0 && InvocationCount() == 0);

Reset();
Discover(MakeAssembly(balance => DefineFloatMethod(balance, "TankCapacity", new[] { condOwner }, 600.0f, isStatic: false)));
Check("instance method is not accepted as static API", Capacity() == 0.0 && InvocationCount() == 0);

Reset();
Discover(MakeAssembly(balance =>
{
    DefineFloatMethod(balance, "TankCapacity", new[] { condOwner }, 600.0f);
    DefineFloatMethod(balance, "TankCapacity", new[] { condOwner, typeof(int) }, 600.0f);
}));
Check("ambiguous overloads disable integration", Capacity() == 0.0 && InvocationCount() == 0);

Reset();
Discover(MakeAssembly(balance =>
{
    MethodBuilder method = balance.DefineMethod(
        "TankCapacity",
        MethodAttributes.Public | MethodAttributes.Static,
        typeof(float),
        new[] { condOwner });
    ILGenerator il = method.GetILGenerator();
    il.Emit(OpCodes.Ldstr, "fault injection");
    il.Emit(OpCodes.Newobj, typeof(Exception).GetConstructor(new[] { typeof(string) })!);
    il.Emit(OpCodes.Throw);
}));
Check("throwing implementation falls back cleanly", Capacity() == 0.0);
long afterThrow = InvocationCount();
Check("throwing implementation is disabled, not retried", Capacity() == 0.0 && InvocationCount() == afterThrow && afterThrow == 1);

Reset();
Discover(ValidAssembly(float.NaN));
Check("NaN capacity falls back cleanly", Capacity() == 0.0);
long afterNaN = InvocationCount();
Check("NaN implementation is disabled, not retried", Capacity() == 0.0 && InvocationCount() == afterNaN && afterNaN == 1);

Reset();
Discover(ValidAssembly(float.PositiveInfinity));
Check("infinite capacity is rejected and disabled", Capacity() == 0.0 && (bool)GetField("_discoveryComplete")!);

Reset();
Discover(ValidAssembly(0.0f));
Check("zero capacity is rejected and disabled", Capacity() == 0.0 && (bool)GetField("_discoveryComplete")!);

Reset();
Discover(ValidAssembly(-1.0f));
Check("negative capacity is rejected and disabled", Capacity() == 0.0 && (bool)GetField("_discoveryComplete")!);

Console.WriteLine($"ShipsWaterIntegration: {checks - failures}/{checks} checks passed.");
return failures == 0 ? 0 : 1;
