#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OniPlayerTests
{
    /// <summary>Exercise the product's real Options UI and writer with only private reports, synthetic logs and a captured handoff.</summary>
    internal sealed class SupportDialogTrial : IDisposable
    {
        private readonly string attempt;
        private readonly Assembly product;
        private readonly Func<bool> owns;
        private readonly Type bridge, presenter;
        private readonly IEnumerator<int> steps;
        private readonly JArray cases = new JArray();
        private SupportTrialHooks? hooks;
        private object? dialog;
        private KScreen? screen;
        private bool cleanupScheduled;
        internal readonly JObject Facts;
        internal bool Detached { get; private set; }

        internal SupportDialogTrial(string attempt, Assembly product, Func<bool> owns)
        {
            this.attempt = attempt; this.product = product; this.owns = owns;
            bridge = product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureOptionsUiBridge", true);
            presenter = product.GetType("DeliveryTemperatureLimit.SupportReportPlayerPresenter", true);
            Facts = new JObject { ["cases"] = cases, ["startFrame"] = Time.frameCount };
            steps = Run().GetEnumerator();
        }

        internal bool Advance()
        {
            if (!owns()) throw new InvalidOperationException("The private support colony changed.");
            return steps.MoveNext();
        }

        private object? Dialog() => AccessTools.Field(bridge, "openDialog").GetValue(null);
        private object? Field(string key) => AccessTools.Field(dialog!.GetType(), key).GetValue(dialog);
        private static IEnumerable<int> Wait(Func<bool> ready, string condition)
        {
            float until = Time.realtimeSinceStartup + 30;
            while (!ready())
            {
                if (Time.realtimeSinceStartup > until) throw new InvalidOperationException("Timed out waiting for " + condition + ".");
                yield return 0;
            }
        }

        private void RequireOwned(GameObject target)
        {
            if (!owns() || hooks?.Protected != true || dialog == null || !ReferenceEquals(Dialog(), dialog) || screen == null ||
                !screen.IsScreenActive() || !target.activeInHierarchy || !target.transform.IsChildOf(screen.transform))
                throw new InvalidOperationException("The selected report control is no longer in the owned dialog.");
        }

        private void Click(GameObject go)
        {
            RequireOwned(go);
            var stack = (List<KScreen>)AccessTools.Field(typeof(KScreenManager), "screenStack").GetValue(KScreenManager.Instance);
            if (stack.LastOrDefault(s => s != null && s.IsScreenActive() && s.IsModal()) is KScreen top && top != screen && !screen!.transform.IsChildOf(top.transform))
                throw new InvalidOperationException("Another modal screen covers the report dialog.");
            var rect = go.GetComponent<RectTransform>();
            Canvas.ForceUpdateCanvases();
            var scroll = go.GetComponentInParent<ScrollRect>();
            if (scroll != null && scroll.content != null && rect.IsChildOf(scroll.content))
            {
                RectTransform view = scroll.viewport != null ? scroll.viewport : scroll.GetComponent<RectTransform>();
                float hidden = RectTransformUtility.CalculateRelativeRectTransformBounds(view, scroll.content).size.y - view.rect.height;
                if (hidden > 0)
                {
                    float centre = view.InverseTransformPoint(rect.TransformPoint(rect.rect.center)).y;
                    scroll.StopMovement();
                    scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + (centre - view.rect.center.y) / hidden);
                    Canvas.ForceUpdateCanvases();
                }
            }
            var canvas = go.GetComponentInParent<Canvas>().rootCanvas;
            var point = RectTransformUtility.WorldToScreenPoint(canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, rect.TransformPoint(rect.rect.center));
            var system = UnityEngine.EventSystems.EventSystem.current;
            var e = new PointerEventData(system) { button = PointerEventData.InputButton.Left, position = point };
            var hits = new List<RaycastResult>();
            system.RaycastAll(e, hits);
            if (hits.Count == 0 || !hits[0].gameObject.transform.IsChildOf(go.transform))
                throw new InvalidOperationException("The report control cannot receive a pointer at its visible centre.");
            e.pointerCurrentRaycast = hits[0];
            RequireOwned(go); ExecuteEvents.Execute(go, e, ExecuteEvents.pointerDownHandler);
            RequireOwned(go); ExecuteEvents.Execute(go, e, ExecuteEvents.pointerUpHandler);
            // A native button can hide its own panel on release. Do not send a click to a different replacement widget.
            if (go != null && go.activeInHierarchy && ReferenceEquals(Dialog(), dialog)) { RequireOwned(go); ExecuteEvents.Execute(go, e, ExecuteEvents.pointerClickHandler); }
        }

        private GameObject Button(string name) => screen!.GetComponentsInChildren<KButton>(false).Single(b => b.gameObject.name == name).gameObject;
        private bool Include() { var session = Field("reportSession")!; return (bool)AccessTools.Property(session.GetType(), "IncludeGameLog").GetValue(session); }
        private string Last(string key) => (string?)AccessTools.Field(presenter, key).GetValue(null) ?? "";
        private string Localized(string key) => AccessTools.Field(product.GetType("STRINGS.DELIVERY_TEMPERATURE_LIMIT+OPTIONS", true), key).GetValue(null).ToString();

        private IEnumerable<int> Run()
        {
            if (Dialog() != null) throw new InvalidOperationException("Another Options dialog is already open.");
            SupportTrialHooks.Install(attempt, product, owns, out hooks);
            Facts["handoffVerified"] = hooks!.HandoffReady;
            if (!hooks.HandoffReady) Facts["handoffIssue"] = hooks.HandoffIssue ?? "Unavailable final browser boundary.";
            var show = AccessTools.DeclaredMethod(product.GetType("PeterHan.PLib.Options.POptions", true), "ShowDialog", new[] { typeof(Type), typeof(System.Action<object>) });
            show.Invoke(null, new object?[] { product.GetType("DeliveryTemperatureLimit.DeliveryTemperatureLimitOptions", true), null });
            foreach (int i in Wait(() => (dialog = Dialog()) != null && (screen = Field("screen") as KScreen) != null && screen.IsScreenActive(), "the native Options dialog")) yield return i;
            Click((GameObject)Field("reportButton")!); yield return 0;
            Click(Button("AdvancedTroubleshootingHeader")); yield return 0;
            Facts["defaultInclude"] = Include();
            if (Include()) throw new InvalidOperationException("The report dialog included a log by default.");
            foreach (string stage in new[] { "standard", "available", "missing", "shortened", "failed" })
            {
                if (stage == "available") { Click((GameObject)Field("includeLogControl")!); yield return 0; }
                bool include = Include(), link = hooks!.HandoffReady && (stage == "available" || stage == "failed");
                if (include != (stage != "standard")) throw new InvalidOperationException("The actual log consent differs from the selected private case.");
                hooks!.Begin(stage);
                var row = new JObject { ["stage"] = stage, ["include"] = include, ["requestedLink"] = link, ["startFrame"] = Time.frameCount };
                cases.Add(row);
                string prior = Last("lastPath");
                if (stage == "failed") UnityEngine.Debug.Log("[ONI Player Tests] beginning expected support writer failure " + attempt);
                Click(Button(link ? "ContinueToGitHub" : "CreateReport"));
                yield return 0;
                foreach (int i in Wait(() => !(bool)Field("reporting")!, "the real report writer")) yield return i;
                if (stage == "standard") { Click(Button("ReportDetailsHeader")); yield return 0; }
                var status = (GameObject)Field("supportLabel")!; var details = (GameObject)Field("reportDetailsLabel")!;
                string path = Last("lastPath"), summary = Last("lastSummary");
                row["endFrame"] = Time.frameCount; row["logOpens"] = hooks.Opens; row["writerCalls"] = hooks.Writes; row["browserCallbacks"] = hooks.BrowserCalls;
                row["handoffRequests"] = hooks.HandoffRequests;
                row["statusActive"] = status.activeInHierarchy; row["detailsActive"] = details.activeInHierarchy;
                string statusText = status.GetComponentInChildren<TMP_Text>(true).text;
                row["statusMatches"] = statusText == Localized(stage == "failed" ? "STATUS_REPORT_FAILED" : link ? "STATUS_ISSUE_FORM_OPENED" : "STATUS_REPORT_CREATED");
                row["priorReportRetained"] = path == prior; row["captureVerified"] = hooks.Protected;
                if (stage == "failed" && (bool)row["statusMatches"]!) UnityEngine.Debug.Log("[ONI Player Tests] observed expected support writer failure " + attempt);
                if (stage != "failed")
                {
                    string directory = Path.Combine(hooks.Root, stage, "DeliveryTemperatureLimit", "support-reports");
                    if (path.Length == 0 || path == prior || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), directory, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("No fresh report was published in the selected private case directory.");
                    SaveReloadFixture.RequireOrdinaryPath(path);
                    string name = Path.GetFileName(path);
                    string disclosure = details.GetComponentInChildren<TMP_Text>(true).text;
                    string logLabel = Localized(stage == "standard" ? "STATUS_LOG_NOT_INCLUDED" : stage == "missing" ? "STATUS_LOG_UNAVAILABLE" :
                        stage == "shortened" ? "STATUS_LOG_SHORTENED" : "STATUS_LOG_INCLUDED");
                    row["file"] = name; row["fileSha256"] = SaveReloadFixture.Hash(path);
                    row["detailsMatch"] = disclosure.Contains(name) && disclosure.Contains(logLabel);
                    // Raw summary and URL are private. Only their checked identities and comparison facts leave the attempt directory.
                    string receipt = Path.Combine(hooks.Root, stage, "handoff.json"); SaveReloadFixture.RequireOrdinaryPath(receipt);
                    using var file = new FileStream(receipt, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    using var output = new StreamWriter(file, new UTF8Encoding(false));
                    output.Write(new JObject { ["summary"] = summary, ["writerSummary"] = hooks.WriterSummary, ["url"] = hooks.CapturedUrl }.ToString(Newtonsoft.Json.Formatting.None));
                }
            }
            Click(Button("BackToOptions")); yield return 0;
            Click(Button("Cancel")); yield return 0;
            foreach (int i in Wait(() => Dialog() == null, "normal Options closure")) yield return i;
            Facts["complete"] = true;
        }

        public void Dispose()
        {
            if (Detached) return;
            steps.Dispose();
            if (TryRelease() || cleanupScheduled) return;
            // Host loss disables RetailSmoke. Give the already scheduled writer its own cleanup lifetime.
            var owner = new GameObject("ONI Player Tests pending report cleanup");
            UnityEngine.Object.DontDestroyOnLoad(owner);
            owner.AddComponent<SupportDialogCleanup>().TryRelease = TryRelease;
            cleanupScheduled = true;
        }

        private bool TryRelease()
        {
            if (Detached) return true;
            if (dialog != null && ReferenceEquals(Dialog(), dialog) && Field("lifetime") is MonoBehaviour lifetime && lifetime != null)
            {
                if (Field("reporting") is true) return false;
                object? session = Field("session");
                if (session != null && AccessTools.Property(session.GetType(), "IsDirty").GetValue(session) is false)
                {
                    if (Field("reportOpen") is true) AccessTools.DeclaredMethod(dialog.GetType(), "BackToOptions").Invoke(dialog, null);
                    AccessTools.DeclaredMethod(dialog.GetType(), "RequestClose").Invoke(dialog, null);
                    if (ReferenceEquals(Dialog(), dialog)) return false;
                }
            }
            hooks?.Dispose();
            return Detached = hooks == null || hooks.Detached;
        }
    }

    /// <summary>Release the private report guards after the product's pending UI coroutine has finished.</summary>
    internal sealed class SupportDialogCleanup : MonoBehaviour
    {
        internal Func<bool>? TryRelease;
        private void Update()
        {
            if (TryRelease?.Invoke() == true) { TryRelease = null; Destroy(gameObject); }
        }
    }
}
