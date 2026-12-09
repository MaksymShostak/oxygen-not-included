#nullable enable

using System;

namespace DeliveryTemperatureLimit
{
    /// <summary>Contains mod failures without invoking player UI from worker callbacks.</summary>
    internal static class RuntimeFailureReporting
    {
        internal static readonly RuntimeFailureState UserInterfaceFailure = new RuntimeFailureState();
        internal static bool IsUserInterfaceEnabled =>
            !UserInterfaceFailure.HasFailed && !DeliveryTemperatureGameSessionHost.RuntimeFailure.HasFailed;

        internal static void DisableUserInterface(string operation, Exception exception)
        {
            if (UserInterfaceFailure.TryRecordFailure())
                DeliveryTemperatureSupportReporter.Record("DTL-UI-DISABLED",
                    SupportDiagnosticSeverity.Error, operation + ": temperature controls disabled until restart.", exception);
        }

        internal static void DisableGameplay(string operation, Exception exception)
        {
            if (DeliveryTemperatureGameSessionHost.TryDisableRuntime())
            {
                DeliveryTemperatureSupportReporter.Record("DTL-GAMEPLAY-DISABLED",
                    SupportDiagnosticSeverity.Error,
                    operation + " disabled temperature enforcement for this launch.", exception);
            }
        }

        internal static (string? Title, string Message)? TakePendingWarning()
        {
            if (DeliveryTemperatureGameSessionHost.RuntimeFailure.TryTakeWarning())
            {
                // Disabling enforcement also disables its controls. One message covers both.
                UserInterfaceFailure.TryTakeWarning();
                return (STRINGS.DELIVERY_TEMPERATURE_LIMIT.GAMEPLAY_FAILURE_TITLE,
                    STRINGS.DELIVERY_TEMPERATURE_LIMIT.GAMEPLAY_FAILURE);
            }

            if (UserInterfaceFailure.TryTakeWarning())
                return (null, STRINGS.DELIVERY_TEMPERATURE_LIMIT.USER_INTERFACE_FAILURE);

            return null;
        }
    }

    /// <summary>Delivers failure warnings at the main menu or in a colony on the Unity thread.</summary>
    internal sealed class RuntimeFailureNotification : UnityEngine.MonoBehaviour
    {
        private bool presentationFailed;

        internal static void EnsureInstalled(Game? loadingGame = null)
        {
            try
            {
                // ONI creates Global before loading mods and keeps it across scene changes.
                var global = Global.Instance;
                var host = global != null ? global.gameObject : loadingGame?.gameObject;
                if (host == null || host.AddOrGet<RuntimeFailureNotification>() == null)
                    throw new InvalidOperationException("The failure warning component could not be attached.");
            }
            catch (Exception exception)
            {
                DeliveryTemperatureSupportReporter.Record("DTL-WARNING-UNAVAILABLE",
                    SupportDiagnosticSeverity.Warning, "Player warnings are unavailable. Failures are recorded in Player.log.", exception);
            }
        }

        private void Update()
        {
            if (presentationFailed ||
                (!DeliveryTemperatureGameSessionHost.RuntimeFailure.HasPendingWarning &&
                 !RuntimeFailureReporting.UserInterfaceFailure.HasPendingWarning)) return;
            try
            {
                var game = Game.Instance;
                if (game == null)
                {
                    var menu = MainMenu.Instance;
                    if (menu == null || !menu.gameObject.activeInHierarchy ||
                        KScreenManager.Instance == null || ScreenPrefabs.Instance == null ||
                        ScreenPrefabs.Instance.ConfirmDialogScreen == null)
                        return;

                    if (RuntimeFailureReporting.TakePendingWarning() is { } warning)
                    {
                        KMod.Manager.Dialog(menu.gameObject,
                            warning.Title ?? STRINGS.DELIVERY_TEMPERATURE_LIMIT.SIDESCREEN.TITLE,
                            warning.Message, confirm_text: STRINGS.DELIVERY_TEMPERATURE_LIMIT.BUTTON_BACK_TO_MAIN_MENU);
                    }
                    return;
                }

                Notifier notifier = game.gameObject.AddOrGet<Notifier>();
                if (notifier == null) return;
                notifier.InitializeComponent();
                if (RuntimeFailureReporting.TakePendingWarning() is { } colonyWarning)
                    Notify(notifier, colonyWarning.Title ?? colonyWarning.Message, colonyWarning.Message);
            }
            catch (Exception exception)
            {
                // Feedback must never become a second failure loop.
                presentationFailed = true;
                DeliveryTemperatureSupportReporter.Record("DTL-WARNING-FAILED",
                    SupportDiagnosticSeverity.Error, "The failure warning could not be displayed.", exception);
            }
        }

        private static void Notify(Notifier notifier, string title, string message)
        {
            notifier.Add(new Notification(title, NotificationType.BadMinor,
                (notifications, data) => message, expires: false));
        }
    }
}
