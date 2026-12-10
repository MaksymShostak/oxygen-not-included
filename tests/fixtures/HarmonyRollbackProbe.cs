using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

// Loaded only in a disposable qualification process, with the installed game's Harmony DLL.
public static class HarmonyRollbackProbe
{
    private const string CandidateOwner = "oni.fixture.candidate";
    private const string ForeignOwner = "oni.fixture.foreign";
    private static bool sawPartialBatch;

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
        var apply = candidate.GetType("DeliveryTemperatureLimit.DeliveryTemperatureRuntimePatchInstaller", true)
            .GetMethod("ApplyPreparedPatchesWithExactRollback", flags);

        object Bind(string target, string patch, string category) =>
            constructor.Invoke(new object[] { Fixture(target), Fixture(patch), Enum.Parse(kind, category) });

        void Install(params object[] bindings)
        {
            var typed = Array.CreateInstance(binding, bindings.Length);
            Array.Copy(bindings, typed, bindings.Length);
            var verified = verify.Invoke(null, new object[] { typed });
            apply.Invoke(null, new object[] { own, verified });
        }

        foreign.Patch(Fixture(nameof(FirstTarget)), prefix: new HarmonyMethod(Fixture(nameof(ForeignPrefix))));
        Install(Bind(nameof(FirstTarget), nameof(EarlierPrefix), "Prefix"));
        Require(Has(nameof(FirstTarget), ForeignOwner, nameof(ForeignPrefix)), "Foreign control was not installed.");
        Require(Has(nameof(FirstTarget), CandidateOwner, nameof(EarlierPrefix)), "Earlier batch was not installed.");
        try
        {
            Install(Bind(nameof(FirstTarget), nameof(CurrentPrefix), "Prefix"),
                    Bind(nameof(SecondTarget), nameof(StopSecondPatch), "Transpiler"));
            throw new InvalidOperationException("The failing fixture batch was accepted.");
        }
        catch (TargetInvocationException e) when (e.InnerException?.GetType().FullName ==
            "DeliveryTemperatureLimit.HarmonyPatchContractViolationException") { }

        Require(sawPartialBatch, "The second operation did not observe the first registration.");
        var first = Harmony.GetPatchInfo(Fixture(nameof(FirstTarget)));
        Require(first.Prefixes.Count == 2 && Has(nameof(FirstTarget), ForeignOwner, nameof(ForeignPrefix))
            && Has(nameof(FirstTarget), CandidateOwner, nameof(EarlierPrefix)), "The original ownership set changed.");
        Require(!Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)), "Current registration survived rollback.");
        var second = Harmony.GetPatchInfo(Fixture(nameof(SecondTarget)));
        Require(second == null || second.Transpilers.Count == 0, "The failed transpiler remained registered.");
        Require(FirstTarget() == 1 && SecondTarget() == 2, "Fixture behavior changed.");

        VerifyPatchedVetoSnapshot(candidate, foreign);
    }

    private static void VerifyPatchedVetoSnapshot(Assembly candidate, Harmony foreign)
    {
        var target = Fixture(nameof(VetoTarget));
        var veto = Fixture(nameof(Veto));
        var change = Fixture(nameof(ChangeVeto));
        const BindingFlags hidden = BindingFlags.NonPublic;
        var collect = candidate.GetType("DeliveryTemperatureLimit.DeliveryTemperatureRuntimePatchInstaller", true)
            .GetMethod("CollectActiveHarmonyPrefixDescriptors", BindingFlags.Static | hidden);

        bool IsVetoPatched()
        {
            var snapshot = (System.Collections.IEnumerable)collect.Invoke(null, null);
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
