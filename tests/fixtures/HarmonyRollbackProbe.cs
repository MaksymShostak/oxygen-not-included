using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

// Loaded only in a disposable qualification process, with the installed game's Harmony DLL.
public static class HarmonyRollbackProbe
{
    private const string CandidateOwner = "oni.fixture.candidate";
    private const string ForeignOwner = "oni.fixture.foreign";
    private static bool sawPartialBatch;
    private static bool sawThrowingRegistration;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int FirstTarget() => 1;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int SecondTarget() => 2;
    public static void ForeignPrefix() { }
    public static void EarlierPrefix() { }
    public static void CurrentPrefix() { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void VetoTarget() { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Veto() => false;

    public static void ChangeVeto(ref bool __result) => __result = true;

    public static IEnumerable<CodeInstruction> StopSecondPatch(IEnumerable<CodeInstruction> instructions)
    {
        sawPartialBatch = Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix));
        throw new InvalidOperationException("Stop the second fixture registration.");
    }

    public static void RegisterAndThrowOnSecondTarget(Harmony harmony, object prepared)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var target = (MethodBase)prepared.GetType().GetProperty("TargetMethod", members).GetValue(prepared);
        var method = (MethodInfo)prepared.GetType().GetProperty("PatchMethod", members).GetValue(prepared);
        var mutationLock = typeof(PatchProcessor).GetField("locker",
            BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Require(Monitor.IsEntered(mutationLock), "The batch did not take Harmony's own mutation lock.");
        var stateLock = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState")
            .GetField("state", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Require(Monitor.IsEntered(stateLock), "The batch permits a concurrent class unpatch to read attempted registrations.");
        harmony.Patch(target, prefix: new HarmonyMethod(method));
        if (!Equals(target, Fixture(nameof(SecondTarget))))
            return;

        sawThrowingRegistration = Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix));
        throw new InvalidOperationException("The second fixture registration committed before throwing.");
    }

    private static MethodInfo Fixture(string name) => typeof(HarmonyRollbackProbe).GetMethod(name);

    private static bool Has(string target, string owner, string prefix)
    {
        var info = Harmony.GetPatchInfo(Fixture(target));
        return info != null && info.Prefixes.Any(p => p.owner == owner && p.PatchMethod == Fixture(prefix));
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    // Use the actual candidate verifier and installer. Only the two method bodies being patched are fixtures.
    public static void Run(Assembly candidate)
    {
        var foreign = new Harmony(ForeignOwner);
        var own = new Harmony(CandidateOwner);
        var binding = candidate.GetType("DeliveryTemperatureLimit.HarmonyPatchContractBinding", true);
        var kind = candidate.GetType("DeliveryTemperatureLimit.HarmonyPatchContractKind", true);
        var constructor = binding.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var flags = BindingFlags.Static | BindingFlags.NonPublic;
        var verify = candidate.GetType("DeliveryTemperatureLimit.HarmonyPatchContractBindingVerifier", true)
            .GetMethod("VerifyAll", flags);
        var installer = candidate.GetType("DeliveryTemperatureLimit.DeliveryTemperatureRuntimePatchInstaller", true);
        var apply = installer.GetMethod("ApplyPreparedPatchesWithExactRollback", flags);
        var applyBatch = installer.GetMethod("ApplyPatchBatch", flags);

        object Bind(string target, string patch, string category) =>
            constructor.Invoke(new object[] { Fixture(target), Fixture(patch), Enum.Parse(kind, category) });

        object VerifyBindings(params object[] bindings)
        {
            var typed = Array.CreateInstance(binding, bindings.Length);
            Array.Copy(bindings, typed, bindings.Length);
            return verify.Invoke(null, new object[] { typed });
        }

        void InstallWithReadback(Action readback, params object[] bindings) =>
            apply.Invoke(null, new[] { own, VerifyBindings(bindings), readback });
        void Install(params object[] bindings) => InstallWithReadback(null, bindings);
        void ExpectRefusal(string scenario, Action operation)
        {
            try
            {
                operation();
                throw new InvalidOperationException("The fixture batch was accepted in " + scenario + ".");
            }
            catch (TargetInvocationException e) when (e.InnerException?.GetType().FullName ==
                "DeliveryTemperatureLimit.HarmonyPatchContractViolationException") { }
        }

        foreign.Patch(Fixture(nameof(FirstTarget)), prefix: new HarmonyMethod(Fixture(nameof(ForeignPrefix))));
        Install(Bind(nameof(FirstTarget), nameof(EarlierPrefix), "Prefix"));
        Require(Has(nameof(FirstTarget), ForeignOwner, nameof(ForeignPrefix)), "Foreign control was not installed.");
        Require(Has(nameof(FirstTarget), CandidateOwner, nameof(EarlierPrefix)), "Earlier batch was not installed.");
        ExpectRefusal("a throwing transpiler", () => Install(Bind(nameof(FirstTarget), nameof(CurrentPrefix), "Prefix"),
            Bind(nameof(SecondTarget), nameof(StopSecondPatch), "Transpiler")));

        Require(sawPartialBatch, "The second operation did not observe the first registration.");
        var first = Harmony.GetPatchInfo(Fixture(nameof(FirstTarget)));
        Require(first.Prefixes.Count == 2 && Has(nameof(FirstTarget), ForeignOwner, nameof(ForeignPrefix))
            && Has(nameof(FirstTarget), CandidateOwner, nameof(EarlierPrefix)), "The original ownership set changed.");
        Require(!Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)), "Current registration survived rollback.");
        var second = Harmony.GetPatchInfo(Fixture(nameof(SecondTarget)));
        Require(second == null || second.Transpilers.Count == 0, "The failed transpiler remained registered.");
        Require(FirstTarget() == 1 && SecondTarget() == 2, "Fixture behavior changed.");

        object firstAddition = Bind(nameof(FirstTarget), nameof(CurrentPrefix), "Prefix");
        object secondAddition = Bind(nameof(SecondTarget), nameof(CurrentPrefix), "Prefix");
        var register = Delegate.CreateDelegate(applyBatch.GetParameters()[2].ParameterType,
            Fixture(nameof(RegisterAndThrowOnSecondTarget)));
        ExpectRefusal("a throw after registration", () =>
            applyBatch.Invoke(null, new[] { own, VerifyBindings(firstAddition, secondAddition), register, null }));
        Require(sawThrowingRegistration, "The throwing call did not leave a registration.");
        Require(!Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)),
            "A registration survived when Harmony threw after committing it.");

        bool readbackObserved = false;
        ExpectRefusal("readback", () => InstallWithReadback(() =>
        {
            readbackObserved = Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)) &&
                Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix));
            throw new InvalidOperationException("Refuse verification after both registrations.");
        }, firstAddition, secondAddition));
        Require(readbackObserved && !Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)),
            "A failed final readback must compensate both registered additions.");

        foreign.Patch(Fixture(nameof(SecondTarget)), prefix: new HarmonyMethod(Fixture(nameof(CurrentPrefix))));
        ExpectRefusal("a pre-existing registration", () => Install(firstAddition, secondAddition));
        Require(Has(nameof(SecondTarget), ForeignOwner, nameof(CurrentPrefix)) &&
            !Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            Has(nameof(FirstTarget), ForeignOwner, nameof(ForeignPrefix)) &&
            Has(nameof(FirstTarget), CandidateOwner, nameof(EarlierPrefix)),
            "A pre-existing exact method registration and the earlier batch must survive refusal.");

        var productHarmony = new Harmony("MaksymShostak.DeliveryTemperatureLimit");
        var readback = candidate.GetType("DeliveryTemperatureLimit.MoonoFetchByCellCompatibility", true)
            .GetMethod("VerifyInstalledBindings", flags);
        var capture = installer.GetMethod("CaptureHarmonyRegistry", flags);
        object oneBinding = VerifyBindings(Bind(nameof(SecondTarget), nameof(EarlierPrefix), "Prefix"));
        void CheckReadback() => readback.Invoke(null, new[] { oneBinding, capture.Invoke(null, new object[] { true, false }) });
        var earlier = new HarmonyMethod(Fixture(nameof(EarlierPrefix)));
        productHarmony.Patch(Fixture(nameof(SecondTarget)), prefix: earlier);
        CheckReadback();
        foreign.Patch(Fixture(nameof(SecondTarget)), prefix: earlier);
        ExpectRefusal("a second owner of the prepared binding", CheckReadback);

        VerifyPatchedVetoSnapshot(candidate, foreign);
    }

    private static void VerifyPatchedVetoSnapshot(Assembly candidate, Harmony foreign)
    {
        var target = Fixture(nameof(VetoTarget));
        var veto = Fixture(nameof(Veto));
        var change = Fixture(nameof(ChangeVeto));
        const BindingFlags hidden = BindingFlags.NonPublic;
        var collect = candidate.GetType("DeliveryTemperatureLimit.DeliveryTemperatureRuntimePatchInstaller", true)
            .GetMethod("CaptureHarmonyRegistry", BindingFlags.Static | hidden);

        bool IsVetoPatched()
        {
            var registry = collect.Invoke(null, new object[] { false, false });
            var snapshot = (System.Collections.IEnumerable)registry.GetType()
                .GetProperty("ActivePrefixes", BindingFlags.Instance | hidden).GetValue(registry);
            var registration = snapshot.Cast<object>().Single(descriptor =>
                Equals(descriptor.GetType().GetProperty("TargetMethod", BindingFlags.Instance | hidden)
                    .GetValue(descriptor), target) &&
                Equals(descriptor.GetType().GetProperty("PrefixMethod", BindingFlags.Instance | hidden)
                    .GetValue(descriptor), veto));
            return (bool)registration.GetType().GetProperty("IsPrefixMethodPatched", BindingFlags.Instance | hidden)
                .GetValue(registration);
        }

        foreign.Patch(target, prefix: new HarmonyMethod(veto));
        try
        {
            Require(!IsVetoPatched(), "An unmodified veto was reported as patched.");
            foreign.Patch(veto, postfix: new HarmonyMethod(change));
            Require(IsVetoPatched(), "The snapshot missed a patch on the veto itself.");
            foreign.Unpatch(veto, change);
            Require(!IsVetoPatched(), "The snapshot reports a patch after removal.");
        }
        finally
        {
            foreign.Unpatch(veto, change);
            foreign.Unpatch(target, veto);
        }
    }
}
