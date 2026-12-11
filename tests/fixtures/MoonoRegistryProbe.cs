using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;

internal static class MoonoRegistryProbe
{
    private const BindingFlags HiddenStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags HiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string MoonoOwner = "OniMoono.Host.GameTweaks.fetch-by-cell";
    private const string ProductOwner = "MaksymShostak.DeliveryTemperatureLimit";

    private static void Main(string[] args)
    {
        // Stock ONI Harmony uses this serializer for its own in-process patch metadata.
        AppContext.SetSwitch("System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization", true);
        string managedDirectory = args[0];
        string releaseEngineDirectory = args.Length >= 4 ? args[3] : null;
        AppContext.SetData("MonoMod.DMDType", releaseEngineDirectory == null ? "cecil" : "dynamicmethod");
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            if (releaseEngineDirectory != null)
            {
                string releasePath = Path.Combine(releaseEngineDirectory, name.Name + ".dll");
                if (File.Exists(releasePath))
                    return context.LoadFromAssemblyPath(releasePath);
            }
            string path = Path.Combine(managedDirectory, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        if (releaseEngineDirectory != null)
        {
            Type unityObject = Type.GetType("UnityEngine.Object, UnityEngine.CoreModule", throwOnError: true);
            Require(unityObject.Assembly.GetName().Name == "OniMoono.UnityEngine",
                "The release UnityEngine.Object forwarder did not bind to Moono's engine.");
            RequireLoadedFrom(unityObject.Assembly, Path.Combine(releaseEngineDirectory, "OniMoono.UnityEngine.dll"));
            string hostPath = Path.Combine(releaseEngineDirectory, "OniMoono.dll");
            Assembly host = AssemblyLoadContext.Default.LoadFromAssemblyPath(hostPath);
            RequireLoadedFrom(host, hostPath);
            foreach (string hook in new[]
            {
                "GenericMemberScopes", "TranspiledCalls", "TranspiledTryEntries",
                "MonoInstanceFieldInjection", "PatchFrames", "PatchDependents"
            })
                host.GetType("OniMoono.Host." + hook, throwOnError: true).GetMethod("Install").Invoke(null, null);
        }
        Assembly product = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[1]);
        Assembly moono = AssemblyLoadContext.Default.LoadFromAssemblyPath(args[2]);
        Assembly gameAssembly = Assembly.Load("Assembly-CSharp");
        RequireLoadedFrom(product, args[1]);
        RequireLoadedFrom(moono, args[2]);
        RequireLoadedFrom(gameAssembly, Path.Combine(managedDirectory, "Assembly-CSharp.dll"));
        bool ordinaryStart = args.Length == 5 && args[4] == "without-pile-hook";
        Run(product, moono, gameAssembly, Path.Combine(managedDirectory, "0Harmony.dll"),
            releaseEngineDirectory != null, ordinaryStart);
        Console.WriteLine("ONI fixture " + (ordinaryStart ? "ordinary" : releaseEngineDirectory == null ? "stock" : "release") +
            " runtime " + Environment.Version);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(Assembly product, Assembly moono, Assembly gameAssembly, string harmonyPath,
        bool useReleaseEngine, bool ordinaryStart)
    {
        RequireLoadedFrom(typeof(Harmony).Assembly, harmonyPath);
        Type fetchManager = gameAssembly.GetType("FetchManager", throwOnError: true);
        Type navigator = gameAssembly.GetType("Navigator", throwOnError: true);
        MethodInfo inner = fetchManager.GetNestedType("FetchablesByPrefabId", BindingFlags.Public)
            .GetMethod("UpdatePickups", new[] { navigator, typeof(int) });
        MethodInfo groupPre = moono.GetType("OniMoono.GameTweaks.FetchByCell", throwOnError: true)
            .GetMethod("GroupPre", HiddenStatic);
        Require(inner != null && groupPre?.ReturnType == typeof(bool), "Expected the released skipping pickup prefix.");

        // Loading GameTweaks alone must leave the ordinary five-binding Klei plan available.
        Type installer = ProductType(product, "DeliveryTemperatureRuntimePatchInstaller");
        object Prefixes() => InvokeStatic(installer, "CollectActiveHarmonyPrefixDescriptors");
        object ordinaryPrefixes = Prefixes();
        object plan = CreatePlan(product, installer, ordinaryPrefixes);
        InvokeInstance(plan, "VerifySelectedAuthority", ordinaryPrefixes);
        VerifyKleiPickupBindings(product, plan, inner);
        if (ordinaryStart)
        {
            // Startup failure is process-wide. The control must run in its own fresh process.
            RunLoadedModCallback(product);
            object installed = installer.GetField("installedPatchPlan", HiddenStatic).GetValue(null);
            if (installed == null)
                throw new InvalidOperationException("The released runtime could not install the ordinary Klei plan without the pile hook. " +
                    ReadProperty(GameplayFailure(product), "ExceptionMessage"));
            VerifyKleiPickupBindings(product, installed, inner, verifyRegistrations: true);
            Require(!(bool)ProductType(product, "RuntimeFailureReporting").GetProperty("HasPendingWarning", HiddenStatic)
                .GetValue(null), "The ordinary startup left a failure warning.");
            return;
        }

        // Only vary the registration at issue. Never invoke a pickup or change Moono's private state.
        var harmony = new Harmony(MoonoOwner);
        harmony.Patch(inner, prefix: new HarmonyMethod(groupPre) { priority = Priority.Last });
        bool HasGroupPre() => Harmony.GetPatchInfo(inner).Prefixes.Count(patch =>
            patch.owner == MoonoOwner && patch.PatchMethod == groupPre && patch.priority == Priority.Last) == 1;
        Require(HasGroupPre(), "Harmony did not register the exact released GroupPre.");
        Exception conflict;
        try
        {
            InvokeInstance(plan, "VerifySelectedAuthority", Prefixes());
            throw new InvalidOperationException("The selected Klei plan accepted Moono's skipping prefix.");
        }
        catch (TargetInvocationException exception) when (exception.InnerException?.GetType() ==
            ProductType(product, "HarmonyPatchContractViolationException"))
        {
            conflict = exception.InnerException;
            Require(conflict.Message.Contains(inner.DeclaringType.FullName + "." + inner.Name, StringComparison.Ordinal) &&
                conflict.Message.Contains(groupPre.DeclaringType.FullName + "." + groupPre.Name, StringComparison.Ordinal) &&
                conflict.Message.Contains(MoonoOwner, StringComparison.Ordinal), "Unexpected refusal: " + conflict.Message);
        }

        // Stock Unity's native calls are unavailable here. Use the release engine for the mod entry point.
        if (useReleaseEngine)
            VerifyStartupContainment(product, installer, conflict);
        Require(HasGroupPre(), "Refusal removed or replaced Moono's prefix.");
        Require(!Harmony.GetAllPatchedMethods().Any(target => Harmony.GetPatchInfo(target).Owners.Contains(ProductOwner)),
            "A refused startup left partial Supercooled registrations.");
    }

    private static object CreatePlan(Assembly product, Type installer, object prefixes)
    {
        Array Empty(string name) => Array.CreateInstance(ProductType(product, name), 0);
        var context = Activator.CreateInstance(ProductType(product, "LoadedModInspectionContext"), HiddenInstance,
            null, new object[] { Empty("LoadedModCandidate"), prefixes }, null);
        object definitions = InvokeStatic(installer, "CreateRuntimeCapabilityDefinitions", context);
        object selection = InvokeStatic(ProductType(product, "RuntimePatchCapabilitySelector"), "Select", definitions,
            Empty("PreparedRuntimeAuthorityContribution"), Empty("ExternalModIntegrationOutcome"));
        return InvokeStatic(ProductType(product, "DeliveryTemperatureRuntimePatchPlan"), "Create", false, selection);
    }

    private static void VerifyKleiPickupBindings(Assembly product, object plan, MethodInfo inner, bool verifyRegistrations = false)
    {
        Type pickup = ProductType(product, "KleiPickupTemperatureGroupingPatches");
        var comparer = (MethodInfo)InvokeStatic(pickup, "ResolvePickupComparerIncludingPriorityCompareTarget");
        var bindings = (IEnumerable)ReadProperty(plan, "OrderedPatchBindings");
        var selected = bindings.Cast<object>()
            .Where(binding => ((MethodInfo)ReadProperty(binding, "PatchMethod")).DeclaringType == pickup)
            .Select(binding => (Target: (MethodInfo)ReadProperty(binding, "TargetMethod"), Kind: ReadProperty(binding, "PatchKind").ToString(),
                Method: (MethodInfo)ReadProperty(binding, "PatchMethod"))).ToArray();
        Require(selected.Select(binding => (binding.Target, binding.Kind, binding.Method.Name))
            .SequenceEqual(new[]
            {
                (inner, "Prefix", "UpdatePickupsPrefix"),
                (inner, "Transpiler", "UpdatePickupsTranspiler"),
                (inner, "Postfix", "UpdatePickupsPostfix"),
                (inner, "Finalizer", "UpdatePickupsFinalizer"),
                (comparer, "Transpiler", "PickupComparerTranspiler")
            }), "The ordinary plan did not select the five Klei pickup bindings.");
        if (!verifyRegistrations)
            return;
        foreach (var binding in selected)
        {
            Patches installed = Harmony.GetPatchInfo(binding.Target);
            var patches = binding.Kind switch
            {
                "Prefix" => installed.Prefixes,
                "Transpiler" => installed.Transpilers,
                "Postfix" => installed.Postfixes,
                "Finalizer" => installed.Finalizers,
                _ => throw new InvalidOperationException("Unexpected pickup binding kind.")
            };
            Require(patches.Count(patch => patch.owner == ProductOwner && patch.PatchMethod == binding.Method) == 1,
                "The installed plan is missing " + binding.Method.Name);
        }
    }

    private static void RunLoadedModCallback(Assembly product)
    {
        Type mod = ProductType(product, "DeliveryTemperatureLimitMod");
        MethodInfo startup = mod.GetMethod("OnAllModsLoaded");
        Array loadedMods = Array.CreateInstance(startup.GetParameters()[1].ParameterType.GetGenericArguments().Single(), 0);
        startup.Invoke(Activator.CreateInstance(mod), new object[] { new Harmony(ProductOwner), loadedMods });
    }

    private static object GameplayFailure(Assembly product)
    {
        Type support = ProductType(product, "DeliveryTemperatureSupportReporter");
        object buffer = support.GetField("DiagnosticBuffer", HiddenStatic).GetValue(null);
        var diagnostics = (IEnumerable)InvokeInstance(buffer, "CaptureSnapshot");
        return diagnostics.Cast<object>()
            .Single(entry => (string)ReadProperty(entry, "Code") == "DTL-GAMEPLAY-DISABLED");
    }

    private static void VerifyStartupContainment(Assembly product, Type installer, Exception conflict)
    {
        RunLoadedModCallback(product);

        // An unrelated startup exception must not satisfy the refusal case.
        object failure = GameplayFailure(product);
        Require((string)ReadProperty(failure, "ExceptionType") == conflict.GetType().FullName &&
            (string)ReadProperty(failure, "ExceptionMessage") == conflict.Message,
            "The mod disabled gameplay for an unexpected reason: " + ReadProperty(failure, "ExceptionMessage"));
        Require(installer.GetField("runtimeInstallerState", HiddenStatic).GetValue(null).ToString() == "Failed" &&
            installer.GetField("installedPatchPlan", HiddenStatic).GetValue(null) == null,
            "The failed installation published a runtime plan.");

        Type host = ProductType(product, "DeliveryTemperatureGameSessionHost");
        object runtime = host.GetField("RuntimeFailure", HiddenStatic).GetValue(null);
        Require((bool)ReadProperty(runtime, "HasFailed") &&
            !(bool)InvokeStatic(host, "TryCaptureCurrent", new object[] { null }), "Gameplay stayed active after refusal.");
        Type reporter = ProductType(product, "RuntimeFailureReporting");
        bool Pending() => (bool)reporter.GetProperty("HasPendingWarning", HiddenStatic).GetValue(null);
        int presentations = 0;
        Func<string, string, bool> present = (title, body) =>
        {
            Require(title == "Delivery temperature limits are off" &&
                body.Contains("Make a copy of your colony save", StringComparison.Ordinal) &&
                body.Contains("Saving over the original could erase the temperature limits", StringComparison.Ordinal),
                "The warning must explain inactive limits and how to protect the original save.");
            return ++presentations > 1;
        };
        Require(Pending() && (bool)ReadProperty(runtime, "HasPendingWarning"), "The mod did not queue a startup warning.");
        InvokeStatic(reporter, "PresentPendingWarning", null, present);
        Require(presentations == 1 && Pending(), "A refused presentation lost the pending warning.");
        InvokeStatic(reporter, "PresentPendingWarning", null, present);
        InvokeStatic(reporter, "PresentPendingWarning", null, present);
        Require(presentations == 2 && !Pending() && (bool)ReadProperty(runtime, "HasFailed"),
            "The warning must clear once accepted and leave gameplay disabled.");
    }

    private static Type ProductType(Assembly product, string name) =>
        product.GetType("DeliveryTemperatureLimit." + name, throwOnError: true);

    private static object InvokeStatic(Type type, string method, params object[] arguments) =>
        type.GetMethod(method, HiddenStatic).Invoke(null, arguments);

    private static object InvokeInstance(object instance, string method, params object[] arguments) =>
        instance.GetType().GetMethod(method, HiddenInstance).Invoke(instance, arguments);

    private static object ReadProperty(object instance, string property) =>
        instance.GetType().GetProperty(property, HiddenInstance | BindingFlags.Public).GetValue(instance);

    private static void RequireLoadedFrom(Assembly assembly, string expectedPath)
    {
        Require(assembly.Location.Length != 0 && string.Equals(Path.GetFullPath(assembly.Location),
            Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase),
            "The probe loaded " + assembly.GetName().Name + " from outside its pinned input path.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
