#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    /// <summary>Private report inputs, writer and browser capture for the owned live trial.</summary>
    internal sealed class SupportTrialHooks : IDisposable
    {
        private static SupportTrialHooks? active;
        private static readonly MethodInfo OpenUrl = AccessTools.DeclaredMethod(typeof(Application), nameof(Application.OpenURL), new[] { typeof(string) });
        private readonly Harmony harmony;
        private readonly Func<bool> owns;
        private readonly MethodInfo log, writer, openForm, dlcCapture;
        private readonly PropertyInfo publishedSummary;
        private readonly MethodInfo? closure;
        private readonly List<MethodInfo> installed = new List<MethodInfo>();
        internal readonly string Root, Attempt;
        internal string Stage { get; private set; } = "";
        internal int Opens, Writes, HandoffRequests, BrowserCalls;
        internal string? CapturedUrl, WriterSummary;
        internal bool Detached { get; private set; }

        private bool effectiveHandoff;
        internal string? HandoffIssue { get; private set; }

        private SupportTrialHooks(string attempt, Assembly product, Func<bool> owns)
        {
            Attempt = attempt; this.owns = owns; harmony = new Harmony("MaksymShostak.OniPlayerTests.support." + attempt);
            Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaksymShostak", "OniPlayerTests", "attempts", attempt, "support-qa");
            SaveReloadFixture.RequireOrdinaryPath(Root);
            if (Directory.Exists(Root) || File.Exists(Root)) throw new InvalidOperationException("The private support output is not fresh.");
            log = AccessTools.DeclaredMethod(product.GetType("DeliveryTemperatureLimit.KleiSupportReportSnapshotReader", true), "OpenCurrentPlayerLog", Type.EmptyTypes);
            writer = AccessTools.DeclaredMethod(product.GetType("DeliveryTemperatureLimit.SupportReportJsonFileWriter", true), "Write");
            var published = product.GetType("DeliveryTemperatureLimit.PublishedSupportReport", true);
            publishedSummary = AccessTools.Property(published, "Summary");
            dlcCapture = AccessTools.DeclaredMethod(product.GetType("DeliveryTemperatureLimit.SupportActiveDlcCapture", true), "Capture",
                new[] { typeof(Func<IEnumerable<string>>), typeof(ICollection<string>) });
            var presenter = product.GetType("DeliveryTemperatureLimit.SupportReportPlayerPresenter", true);
            openForm = AccessTools.DeclaredMethod(presenter, "OpenIssueForm", new[] { typeof(string) });
            var candidates = presenter.GetNestedTypes(BindingFlags.NonPublic).SelectMany(t => t.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                .Where(m => m.Name.StartsWith("<OpenIssueForm>", StringComparison.Ordinal) && m.ReturnType == typeof(void) && m.GetParameters().Length == 0).ToArray();
            closure = candidates.Length == 1 ? candidates[0] : null;
            if (dlcCapture == null || publishedSummary?.PropertyType != typeof(string) || log.ReturnType != typeof(Stream) ||
                writer.ReturnType != published || writer.GetParameters().Length != 4 || writer.GetParameters()[3].ParameterType != typeof(bool) ||
                writer.GetParameters()[2].Name != "persistentDataPath" || writer.GetParameters()[2].ParameterType != typeof(string))
                throw new InvalidOperationException("The shipped report boundaries differ from the verified signature.");
        }

        internal static void Install(string attempt, Assembly product, Func<bool> owns, out SupportTrialHooks? result)
        {
            result = null;
            if (active != null || !owns() || !Guid.TryParseExact(attempt, "N", out _)) throw new InvalidOperationException("No exclusive private support trial.");
            var probe = new SupportTrialHooks(attempt, product, owns); result = active = probe;
            try
            {
                foreach (var m in new[] { probe.log, probe.writer, probe.openForm, probe.dlcCapture })
                    if (Harmony.GetPatchInfo(m)?.Owners.Any() == true) throw new InvalidOperationException("A modified report boundary cannot be safely intercepted.");
                probe.Prefix(probe.log, nameof(SyntheticLog));
                probe.Prefix(probe.dlcCapture, nameof(SupplyLongDlcList));
                probe.installed.Add(probe.writer);
                probe.harmony.Patch(probe.writer, prefix: new HarmonyMethod(typeof(SupportTrialHooks), nameof(PrivateWriter)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(SupportTrialHooks), nameof(ObserveCompletedWriter)));
                probe.Prefix(probe.openForm, nameof(CheckHandoff));
                try { probe.CheckAndCaptureBrowser(); }
                catch (Exception ex) { probe.HandoffIssue = ex.GetType().Name; }
                if (!probe.Protected) throw new InvalidOperationException("The report boundaries were not verified before opening the dialog.");
                Directory.CreateDirectory(probe.Root);
            }
            catch { probe.Dispose(); throw; }
        }

        private void Prefix(MethodInfo method, string name)
        {
            installed.Add(method);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(SupportTrialHooks), name) { priority = Priority.First });
        }

        private void CheckAndCaptureBrowser()
        {
            if (closure == null || Harmony.GetPatchInfo(closure)?.Owners.Any() == true) throw new InvalidOperationException("Unavailable browser closure.");
            // Harmony's retail signatures name Mono's ILGenerator. Resolve the non-byref, fully specified overloads.
            List<CodeInstruction> Code(bool current, MethodInfo source)
            {
                string name = current ? "GetCurrentInstructions" : "GetOriginalInstructions";
                var method = typeof(PatchProcessor).GetMethods(BindingFlags.Public | BindingFlags.Static).Single(m => m.Name == name &&
                    m.GetParameters().Length == (current ? 3 : 2) && m.GetParameters().Last().ParameterType.FullName == "System.Reflection.Emit.ILGenerator");
                return (List<CodeInstruction>)method.Invoke(null, current ? new object?[] { source, int.MaxValue, null } : new object?[] { source, null })!;
            }
            var parent = Code(false, openForm);
            if (parent.Count(i => i.opcode == OpCodes.Ldftn && Equals(i.operand, closure)) != 1 || parent.Any(i => Equals(i.operand, OpenUrl)))
                throw new InvalidOperationException("Unexpected outer browser handoff.");
            installed.Add(closure); harmony.Patch(closure, transpiler: new HarmonyMethod(typeof(SupportTrialHooks), nameof(CaptureInsteadOfOpening)));
            var effective = Code(true, closure);
            effectiveHandoff = !effective.Any(i => Equals(i.operand, OpenUrl)) &&
                effective.Count(i => Equals(i.operand, AccessTools.DeclaredMethod(typeof(SupportTrialHooks), nameof(CaptureUrl)))) == 1;
            if (!effectiveHandoff) throw new InvalidOperationException("The effective browser closure was not verified.");
        }

        internal bool Protected => active == this && new[] { log, writer, openForm, dlcCapture }.All(m => Harmony.GetPatchInfo(m)?.Owners.SequenceEqual(new[] { harmony.Id }) == true);
        internal bool HandoffReady => Protected && effectiveHandoff && closure != null && Harmony.GetPatchInfo(closure)?.Owners.SequenceEqual(new[] { harmony.Id }) == true;

        internal void Begin(string stage)
        {
            if (!Protected || !owns() || !new[] { "standard", "available", "missing", "shortened", "capped", "failed" }.Contains(stage))
                throw new InvalidOperationException("The private report boundaries are unavailable.");
            Stage = stage; Opens = Writes = HandoffRequests = BrowserCalls = 0; CapturedUrl = WriterSummary = null;
            string dest = Path.Combine(Root, stage);
            SaveReloadFixture.RequireOrdinaryPath(dest);
            if (File.Exists(dest) || Directory.Exists(dest)) throw new InvalidOperationException("Report case output exists.");
            // A run-owned regular file makes directory creation fail through the real writer.
            if (stage == "failed") using (new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        }

        private static SupportTrialHooks Current() => active != null && active.Stage.Length != 0 && active.owns() && active.Protected
            ? active : throw new InvalidOperationException("No armed private report action.");

        private static bool SyntheticLog(ref Stream? __result)
        {
            var p = Current(); p.Opens++;
            if (p.Stage == "missing") { __result = null; return false; }
            string marker = "oni-qa-" + p.Attempt + "-" + p.Stage;
            byte[] tail = Encoding.UTF8.GetBytes("\n" + marker + " " + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\qa-redaction-marker\n");
            if (p.Stage == "shortened")
            {
                var data = new byte[6 * 1024 * 1024 + 128 * 1024];
                for (int i = 0; i < data.Length; i++) data[i] = (byte)'x';
                Buffer.BlockCopy(tail, 0, data, data.Length - tail.Length, tail.Length); __result = new MemoryStream(data, false);
            }
            else __result = new MemoryStream(tail, false);
            return false;
        }

        private static void PrivateWriter(ref string persistentDataPath, string reportFileName)
        {
            var p = Current();
            if (reportFileName != Path.GetFileName(reportFileName) || string.IsNullOrEmpty(reportFileName))
                throw new InvalidDataException("A private report requires a single local filename.");
            string target = Path.Combine(p.Root, p.Stage);
            SaveReloadFixture.RequireOrdinaryPath(Path.Combine(target, "DeliveryTemperatureLimit", "support-reports", reportFileName));
            persistentDataPath = target; p.Writes++;
        }

        private static void SupplyLongDlcList(ref Func<IEnumerable<string>> readActiveDlcIds)
        {
            if (Current().Stage == "capped")
                readActiveDlcIds = () => Enumerable.Range(0, 48).Select(i =>
                    "QA_DLC_\u96ea\u51b0_" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static void ObserveCompletedWriter(object __result)
        {
            var probe = Current();
            probe.WriterSummary = (string)probe.publishedSummary.GetValue(__result);
        }

        private static bool CheckHandoff()
        {
            var p = Current();
            p.HandoffRequests++;
            // Unexpected handoffs must reach the verified capture too so the negative controls can detect them.
            return p.HandoffReady;
        }

        private static IEnumerable<CodeInstruction> CaptureInsteadOfOpening(IEnumerable<CodeInstruction> source)
        {
            var code = source.ToList();
            var calls = code.Where(c => c.opcode == OpCodes.Call && Equals(c.operand, OpenUrl)).ToArray();
            if (calls.Length != 1) throw new InvalidOperationException("Expected one exact native URL call in the confirmed presenter callback.");
            calls[0].operand = AccessTools.DeclaredMethod(typeof(SupportTrialHooks), nameof(CaptureUrl));

            return code;
        }

        private static void CaptureUrl(string value)
        {
            var p = Current(); p.BrowserCalls++; p.CapturedUrl = value;
        }

        public void Dispose()
        {
            if (Detached) return;
            Detached = true;
            // Keep the terminal browser interception in place until the other report methods are detached.
            foreach (var m in installed.Where(m => m != closure).Concat(installed.Where(m => m == closure)))
            {
                if (m == closure && !Detached) break;
                try { harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id); if (Harmony.GetPatchInfo(m)?.Owners.Contains(harmony.Id) == true) Detached = false; }
                catch (Exception) { Detached = false; }
            }
            if (Detached && active == this) active = null;
        }
    }
}
