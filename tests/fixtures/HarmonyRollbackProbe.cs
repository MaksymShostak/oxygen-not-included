using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

// A facade over the loaded PatchProcessor is still the same registry implementation.
[assembly: TypeForwardedTo(typeof(PatchProcessor))]

// Loaded only in a disposable qualification process, with the installed game's Harmony DLL.
public static class HarmonyRollbackProbe
{
    private const string CandidateOwner = "oni.fixture.candidate";
    private const string ForeignOwner = "oni.fixture.foreign";
    private static bool sawPartialBatch;
    private static bool sawThrowingRegistration;
    private static Action markThirdTargetTranspilation;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int FirstTarget() => 1;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int SecondTarget() => 2;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ThirdTarget() => 3;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int InterruptedTarget() => 4;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int CompletedTarget() => 6;
    public static void ForeignPrefix() { }
    public static void EarlierPrefix() { }
    public static void CurrentPrefix() { }

    [HarmonyPatch(typeof(HarmonyRollbackProbe), nameof(ThirdTarget))]
    private static class RemovableThirdPatch
    {
        [HarmonyPrefix]
        public static void Prefix() { }
    }

    public static bool ReplaceThirdResult(ref int __result)
    {
        __result = 30;
        return false;
    }

    public static IEnumerable<CodeInstruction> MarkThirdTargetTranspilation(IEnumerable<CodeInstruction> instructions)
    {
        markThirdTargetTranspilation?.Invoke();
        return instructions;
    }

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

    public static MethodInfo RegisterAndThrowOnSecondTarget(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        var mutationLock = typeof(PatchProcessor).GetField("locker",
            BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Require(Monitor.IsEntered(mutationLock), "The batch did not take Harmony's own mutation lock.");
        var stateLock = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState")
            .GetField("state", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Require(Monitor.IsEntered(stateLock), "The batch permits a concurrent class unpatch to read attempted registrations.");
        if (!Equals(target, Fixture(nameof(SecondTarget))))
            return harmony.Patch(target, prefix: new HarmonyMethod(method));

        // A nested registration is the only publication before the call fails.
        var nestedActor = new Harmony(harmony.Id);
        nestedActor.Patch(target, prefix: new HarmonyMethod(method));
        sawThrowingRegistration = Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix));
        throw new InvalidOperationException("The second fixture call threw after the nested registration.");
    }

    public static MethodInfo ReplacePrefixWithPostfix(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        var patch = new HarmonyMethod(method);
        harmony.Patch(target, prefix: patch);
        harmony.Unpatch(target, method);
        harmony.Patch(target, postfix: patch);
        throw new InvalidOperationException("A reentrant fixture changed the patch kind.");
    }

    public static MethodInfo RemovePrefixBeforeReturning(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        MethodInfo replacement = harmony.Patch(target, prefix: new HarmonyMethod(method));
        harmony.Unpatch(target, method);
        return replacement;
    }

    public static MethodInfo SkipSecondBindingWithoutMutation(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        return method.Name == nameof(EarlierPrefix) ? null : harmony.Patch(target, prefix: new HarmonyMethod(method));
    }

    public static MethodInfo ReplaceAnEarlierWrapperBeforeReturning(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        if (Equals(target, Fixture(nameof(SecondTarget))))
        {
            MethodInfo earlier = Fixture(nameof(FirstTarget));
            var state = (Dictionary<MethodBase, byte[]>)typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState", true)
                .GetField("state", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            byte[] stale = state[earlier];
            harmony.Unpatch(earlier, Fixture(nameof(CurrentPrefix)));
            state[earlier] = stale;
        }
        return harmony.Patch(target, prefix: new HarmonyMethod(method));
    }

    public static MethodInfo InstallPrefixWithDifferentPriority(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        harmony.Patch(target, prefix: new HarmonyMethod(method));
        harmony.Unpatch(target, method);
        harmony.Patch(target, prefix: new HarmonyMethod(method) { priority = Priority.First });
        throw new InvalidOperationException("A reentrant fixture changed the patch priority.");
    }

    public static MethodInfo DetourAndThrowBeforePublication(Harmony harmony, object prepared)
    {
        var (target, method) = ReadBinding(prepared);
        var pending = new PatchInfo();
        typeof(PatchInfo).GetMethod("AddPrefixes", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(pending, new object[] { harmony.Id, new[] { new HarmonyMethod(method) } });
        UpdateWrapper(target, pending);
        throw new InvalidOperationException("The fixture detoured the method before publishing patch metadata.");
    }

    private static (MethodBase, MethodInfo) ReadBinding(object prepared)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var target = (MethodBase)prepared.GetType().GetProperty("TargetMethod", members).GetValue(prepared);
        var method = (MethodInfo)prepared.GetType().GetProperty("PatchMethod", members).GetValue(prepared);
        return (target, method);
    }

    private static void UpdateWrapper(MethodBase target, PatchInfo pending) =>
        typeof(Harmony).Assembly.GetType("HarmonyLib.PatchFunctions", true)
            .GetMethod("UpdateWrapper", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Invoke(null, new object[] { target, pending });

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

    // Use the actual candidate verifier, installer and Harmony. Only the patched targets are fixtures.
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
            apply.Invoke(null, new[] { own, VerifyBindings(bindings), readback == null ? null : (Action<object>)(_ => readback()), null, false });
        void Install(params object[] bindings) => InstallWithReadback(null, bindings);
        Exception ExpectRefusal(string scenario, Action operation)
        {
            try
            {
                operation();
                throw new InvalidOperationException("The fixture batch was accepted in " + scenario + ".");
            }
            catch (TargetInvocationException e) when (e.InnerException?.GetType().FullName ==
                "DeliveryTemperatureLimit.HarmonyPatchContractViolationException") { return e.InnerException; }
        }

        Exception InterruptRegistration(string scenario, string hook, object prepared)
        {
            var registerHook = Delegate.CreateDelegate(applyBatch.GetParameters()[2].ParameterType, Fixture(hook));
            return ExpectRefusal(scenario, () =>
                applyBatch.Invoke(null, new[] { own, VerifyBindings(prepared), registerHook, null, null, false }));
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
        Exception throwing = ExpectRefusal("a throw after a nested registration", () =>
            applyBatch.Invoke(null, new[] { own, VerifyBindings(firstAddition, secondAddition), register, null, null, false }));
        Require(sawThrowingRegistration, "The throwing call did not leave a registration.");
        Require(!Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)) && throwing.Message.Contains("require a fresh process"),
            "Rollback must remove the proven prior registration and retain the ambiguous nested one.");
        own.Unpatch(Fixture(nameof(SecondTarget)), Fixture(nameof(CurrentPrefix)));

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

        var secondTarget = Fixture(nameof(SecondTarget));
        var current = Fixture(nameof(CurrentPrefix));
        object twoBindingsOnSecondTarget = Bind(nameof(SecondTarget), nameof(EarlierPrefix), "Prefix");
        Exception sameTargetReadback = ExpectRefusal("two additions to one target", () => InstallWithReadback(() =>
        {
            Require(Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)) &&
                Has(nameof(SecondTarget), CandidateOwner, nameof(EarlierPrefix)), "The shared target lacked both additions.");
            throw new InvalidOperationException("Refuse readback on the shared target.");
        }, secondAddition, twoBindingsOnSecondTarget));
        Require(sameTargetReadback.Message.Contains("Attempt-owned registrations were removed") &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(EarlierPrefix)),
            "Compensating one addition must carry ownership forward for the other addition on that target.");

        var skipSecondBinding = Delegate.CreateDelegate(applyBatch.GetParameters()[2].ParameterType,
            Fixture(nameof(SkipSecondBindingWithoutMutation)));
        Exception skipped = ExpectRefusal("a skipped second binding on the same target", () =>
            applyBatch.Invoke(null, new[] { own, VerifyBindings(secondAddition, twoBindingsOnSecondTarget), skipSecondBinding, null, null, false }));
        Require(skipped.ToString().Contains("Could not confirm the required registration") &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)),
            "A skipped registration erased ownership of the earlier binding on its target.");

        Exception identical = ExpectRefusal("an identical replacement", () => InstallWithReadback(() =>
        {
            Patch original = Harmony.GetPatchInfo(secondTarget).Prefixes.Single();
            var replacementHarmony = new Harmony(CandidateOwner);
            replacementHarmony.Unpatch(secondTarget, current);
            replacementHarmony.Patch(secondTarget, prefix: new HarmonyMethod(current));
            Patch replacement = Harmony.GetPatchInfo(secondTarget).Prefixes.Single();
            Require(original.PatchMethod == replacement.PatchMethod && original.owner == replacement.owner &&
                original.index == replacement.index && original.priority == replacement.priority &&
                Enumerable.SequenceEqual(original.before, replacement.before) && Enumerable.SequenceEqual(original.after, replacement.after),
                "The fixture did not reproduce identical registration metadata.");
            throw new InvalidOperationException("Refuse readback after an indistinguishable replacement.");
        }, firstAddition, secondAddition));
        bool replacementRetained = Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix));
        bool independentRemoved = !Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix));
        Require(identical.Message.Contains("require a fresh process") && replacementRetained && independentRemoved,
            "Rollback must keep the replacement and remove an independently owned addition. " +
            $"Replacement retained={replacementRetained}, independent addition removed={independentRemoved}. " + identical);
        own.Unpatch(secondTarget, current);

        Exception missing = InterruptRegistration("a removed required prefix", nameof(RemovePrefixBeforeReturning), secondAddition);
        Require(missing.ToString().Contains("Could not confirm the required registration") &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)),
            "The batch accepted a required binding that had been removed before registration returned.");

        var replaceEarlier = Delegate.CreateDelegate(applyBatch.GetParameters()[2].ParameterType,
            Fixture(nameof(ReplaceAnEarlierWrapperBeforeReturning)));
        Exception staleEarlier = ExpectRefusal("a later registration replacing an earlier wrapper", () =>
            applyBatch.Invoke(null, new[] { own, VerifyBindings(firstAddition, secondAddition), replaceEarlier, null, null, false }));
        Require(staleEarlier.ToString().Contains("Could not confirm the required registration") &&
            staleEarlier.Message.Contains("require a fresh process") && Has(nameof(FirstTarget), CandidateOwner, nameof(CurrentPrefix)) &&
            !Has(nameof(SecondTarget), CandidateOwner, nameof(CurrentPrefix)),
            "The batch trusted stale metadata for an earlier callback or rolled back a wrapper it could not attribute.");
        own.Unpatch(Fixture(nameof(FirstTarget)), Fixture(nameof(CurrentPrefix)));

        Exception changedKind = InterruptRegistration("a changed registration kind", nameof(ReplacePrefixWithPostfix), secondAddition);
        Require(changedKind.Message.Contains("require a fresh process") && Harmony.GetPatchInfo(secondTarget)
            .Postfixes.Any(patch => patch.owner == CandidateOwner && Equals(patch.PatchMethod, current)),
            "Exact rollback removed a reentrant same-owner registration of a different kind.");
        own.Unpatch(secondTarget, current);

        Exception reprioritized = InterruptRegistration("a changed registration priority", nameof(InstallPrefixWithDifferentPriority), secondAddition);
        Require(reprioritized.Message.Contains("require a fresh process") && Harmony.GetPatchInfo(secondTarget)
            .Prefixes.Any(patch => patch.owner == CandidateOwner && Equals(patch.PatchMethod, current) && patch.priority == Priority.First),
            "Exact rollback removed a reentrant same-owner prefix with different ordering metadata.");
        own.Unpatch(secondTarget, current);

        var interrupted = Fixture(nameof(InterruptedTarget));
        var replaceResult = Fixture(nameof(ReplaceThirdResult));
        Exception unfinished = InterruptRegistration("an unpublished detour", nameof(DetourAndThrowBeforePublication),
            Bind(nameof(InterruptedTarget), nameof(ReplaceThirdResult), "Prefix"));
        Require(InterruptedTarget() == 30 && Harmony.GetPatchInfo(interrupted) == null &&
            unfinished.Message.Contains("require a fresh process"),
            "A failed call with a live detour and absent metadata was reported as clean rollback.");
        Exception pendingPublication = ExpectRefusal("registration on an unpublished target", () =>
            Install(Bind(nameof(InterruptedTarget), nameof(CurrentPrefix), "Prefix")));
        Require(pendingPublication.Message.Contains("incomplete before registration") &&
            InterruptedTarget() == 30 && Harmony.GetPatchInfo(interrupted) == null,
            "Installation rebuilt an unpublished target from the stale registry.");
        own.Unpatch(interrupted, replaceResult);

        var completedTarget = Fixture(nameof(CompletedTarget));
        const BindingFlags sharedAccess = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var shared = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState", true);
        Exception lostMetadata = ExpectRefusal("metadata lost after a completed registration", () => InstallWithReadback(() =>
        {
            Require(CompletedTarget() == 30 && Has(nameof(CompletedTarget), own.Id, nameof(ReplaceThirdResult)),
                "The fixture registration had not completed before readback.");
            var detours = (IDictionary)typeof(Harmony).Assembly.GetType("HarmonyLib.PatchTools", true)
                .GetField("detours", sharedAccess).GetValue(null);
            var active = detours.GetType().GetGenericArguments()[1].GetProperty("Target").GetValue(detours[completedTarget]);
            shared.GetMethod("UpdatePatchInfo", sharedAccess).Invoke(null, new[] { completedTarget, active, new PatchInfo() });
            throw new InvalidOperationException("The metadata is empty while the completed patch still runs.");
        }, Bind(nameof(CompletedTarget), nameof(ReplaceThirdResult), "Prefix")));
        Require(CompletedTarget() == 30 && !Has(nameof(CompletedTarget), own.Id, nameof(ReplaceThirdResult)) &&
            lostMetadata.Message.Contains("require a fresh process"),
            "Rollback treated vanished metadata as proof that a completed detour was restored.");
        own.Unpatch(completedTarget, replaceResult);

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
        void CheckReadback() => readback.Invoke(null, new[] { oneBinding, capture.Invoke(null, new object[] { true, false, false, null, null, null }) });
        var earlier = new HarmonyMethod(Fixture(nameof(EarlierPrefix)));
        productHarmony.Patch(Fixture(nameof(SecondTarget)), prefix: earlier);
        CheckReadback();
        foreign.Patch(Fixture(nameof(SecondTarget)), prefix: earlier);
        ExpectRefusal("a second owner of the prepared binding", CheckReadback);

        VerifyInFlightClassUnpatch(foreign, check => InstallWithReadback(check,
            Bind(nameof(ThirdTarget), nameof(ReplaceThirdResult), "Prefix")));
        VerifyPatchedVetoSnapshot(candidate, foreign);

        // A second processor invalidates the mutation monitors before an ordinary batch starts.
        var duplicate = Assembly.Load(System.IO.File.ReadAllBytes(typeof(Harmony).Assembly.Location));
        Require(duplicate.GetType(typeof(PatchProcessor).FullName, true) != typeof(PatchProcessor),
            "Could not load a separate Harmony processor for the refusal control.");
        Exception rollbackUnavailable = ExpectRefusal("rollback monitors unavailable", () => Install(firstAddition));
        Require(rollbackUnavailable.Message.Contains("safe Harmony rollback before patching") &&
            !Has(nameof(FirstTarget), own.Id, nameof(CurrentPrefix)),
            "The ordinary batch began mutating Harmony before rollback ownership could be established.");
    }

    private static void VerifyInFlightClassUnpatch(Harmony foreign, Action<Action> install)
    {
        var third = Fixture(nameof(ThirdTarget));
        foreign.Patch(third, transpiler: new HarmonyMethod(Fixture(nameof(MarkThirdTargetTranspilation))));
        var classHarmony = new Harmony("oni.fixture.class-unpatch");
        var classProcessor = classHarmony.CreateClassProcessor(typeof(RemovableThirdPatch));
        classProcessor.Patch();
        Require(Harmony.GetPatchInfo(third).Prefixes.Any(patch => patch.owner == classHarmony.Id),
            "The class prefix to be removed was not installed.");

        var detours = typeof(Harmony).Assembly.GetType("HarmonyLib.PatchTools", true)
            .GetField("detours", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        var timeout = TimeSpan.FromSeconds(10);
        using var unpatchReadState = new ManualResetEventSlim();
        using var releaseUnpatch = new ManualResetEventSlim();
        using var unpatchTriedDetours = new ManualResetEventSlim();
        Exception unpatchFailure = null;
        bool acquiredDetours = false;
        var actor = new Thread(() =>
        {
            try
            {
                classProcessor.Unpatch();
            }
            catch (Exception exception)
            {
                unpatchFailure = exception;
            }
        }) { IsBackground = true };
        markThirdTargetTranspilation = () =>
        {
            if (Thread.CurrentThread != actor)
                return;

            // Harmony invokes this retained transpiler after reading PatchInfo
            // and before replacing the native detour for the resulting wrapper.
            unpatchReadState.Set();
            Require(releaseUnpatch.Wait(timeout), "Installation never released the paused class unpatch.");
            acquiredDetours = Monitor.TryEnter(detours);
            if (acquiredDetours)
                Monitor.Exit(detours);
            unpatchTriedDetours.Set();
        };

        actor.Start();
        try
        {
            Require(unpatchReadState.Wait(timeout), "The class unpatch never read the original registry state.");
            install(() =>
            {
                releaseUnpatch.Set();
                Require(unpatchTriedDetours.Wait(timeout), "The stale class unpatch did not reach the detour monitor.");
                Require(!acquiredDetours, "A stale class unpatch could replace the wrapper during installer readback.");
                Require(ThirdTarget() == 30, "The newly installed prefix was not executing during readback.");
            });
        }
        finally
        {
            releaseUnpatch.Set();
            bool stopped = actor.Join(timeout);
            markThirdTargetTranspilation = null;
            Require(stopped, "The class unpatch did not finish after installer readback.");
        }

        Require(unpatchFailure == null, "Class unpatch failed: " + unpatchFailure);
        Require(!Harmony.GetPatchInfo(third).Prefixes.Any(patch => patch.owner == classHarmony.Id),
            "The class unpatch did not remove its fixture prefix.");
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
            var registry = collect.Invoke(null, new object[] { false, false, false, null, null, null });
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
