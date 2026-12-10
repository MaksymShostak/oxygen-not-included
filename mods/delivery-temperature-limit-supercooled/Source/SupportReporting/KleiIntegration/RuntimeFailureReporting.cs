#nullable enable

using System;

namespace DeliveryTemperatureLimit
{
    /// <summary>Contains mod failures without invoking player UI from worker callbacks.</summary>
    internal static class RuntimeFailureReporting
    {
        // The game-load boundary and warning presenter both run on the Unity thread.
        private static WeakReference<Game>? gameWithPendingLoadWarning;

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

        internal static void QueueGameLoadWarning(Game game) =>
            gameWithPendingLoadWarning = new WeakReference<Game>(game);

        internal static bool HasPendingWarning =>
            DeliveryTemperatureGameSessionHost.RuntimeFailure.HasPendingWarning ||
            UserInterfaceFailure.HasPendingWarning ||
            gameWithPendingLoadWarning?.TryGetTarget(out _) == true;

        internal static void PresentPendingWarning(Game? game, Func<string?, string, bool> present)
        {
            RuntimeFailureState gameplayFailure = DeliveryTemperatureGameSessionHost.RuntimeFailure;
            bool runtimeWarningPending = gameplayFailure.HasPendingWarning;
            WeakReference<Game>? loadWarning = gameWithPendingLoadWarning;
            bool rejectedGameWarningPending = game is { } &&
                loadWarning?.TryGetTarget(out var rejectedGame) == true &&
                ReferenceEquals(game, rejectedGame);
            if (runtimeWarningPending || rejectedGameWarningPending)
            {
                if (!present(STRINGS.DELIVERY_TEMPERATURE_LIMIT.GAMEPLAY_FAILURE_TITLE,
                    STRINGS.DELIVERY_TEMPERATURE_LIMIT.GAMEPLAY_FAILURE)) return;
                if (runtimeWarningPending)
                {
                    // Disabling enforcement also disables its controls. One message covers both.
                    gameplayFailure.TryTakeWarning();
                    UserInterfaceFailure.TryTakeWarning();
                }
                if (rejectedGameWarningPending && ReferenceEquals(gameWithPendingLoadWarning, loadWarning))
                    gameWithPendingLoadWarning = null;
                return;
            }

            if (UserInterfaceFailure.HasPendingWarning &&
                present(null, STRINGS.DELIVERY_TEMPERATURE_LIMIT.USER_INTERFACE_FAILURE))
            {
                UserInterfaceFailure.TryTakeWarning();
            }
        }
    }

    /// <summary>Delivers failure warnings at the main menu or in a colony on the Unity thread.</summary>
    internal sealed class RuntimeFailureNotification : UnityEngine.MonoBehaviour
    {
        private WeakReference<MainMenu>? menuWithFailedPresentation;
        private WeakReference<Game>? colonyWithFailedPresentation;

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
            if (RuntimeFailureReporting.HasPendingWarning)
                PresentWarning();
        }

        private void PresentWarning()
        {
            Game? game = null;
            MainMenu? menu = null;
            try
            {
                game = Game.Instance;
                if (game == null)
                {
                    game = null;
                    menu = MainMenu.Instance;
                    if (menu == null ||
                        (menuWithFailedPresentation?.TryGetTarget(out var failedMenu) == true &&
                            ReferenceEquals(failedMenu, menu)) ||
                        !menu.gameObject.activeInHierarchy ||
                        KScreenManager.Instance == null || ScreenPrefabs.Instance == null ||
                        ScreenPrefabs.Instance.ConfirmDialogScreen == null)
                        return;

                    RuntimeFailureReporting.PresentPendingWarning(null, (title, message) =>
                        ShowMenuWarning(menu, title, message));
                    return;
                }

                if ((colonyWithFailedPresentation?.TryGetTarget(out var failedColony) == true &&
                        ReferenceEquals(failedColony, game)) || !game.GameStarted() ||
                    KScreenManager.Instance == null || NotificationManager.Instance == null ||
                    KTime.Instance == null || DebugHandler.NotificationsDisabled) return;

                RuntimeFailureReporting.PresentPendingWarning(game, (title, message) =>
                    Notify(game, title ?? message, message));
            }
            catch (Exception exception)
            {
                // Leave the warning queued for another surface if this one failed.
                string code;
                if (game is null)
                {
                    if (menu is { })
                        menuWithFailedPresentation = new WeakReference<MainMenu>(menu);
                    code = "DTL-MENU-WARNING-FAILED";
                }
                else
                {
                    colonyWithFailedPresentation = new WeakReference<Game>(game);
                    code = "DTL-WARNING-FAILED";
                }
                DeliveryTemperatureSupportReporter.Record(code,
                    SupportDiagnosticSeverity.Error, "The failure warning could not be displayed.", exception);
            }
        }

        private static bool ShowMenuWarning(MainMenu menu, string? title, string message)
        {
            KMod.Manager.Dialog(menu.gameObject,
                title ?? STRINGS.DELIVERY_TEMPERATURE_LIMIT.SIDESCREEN.TITLE,
                message, confirm_text: STRINGS.DELIVERY_TEMPERATURE_LIMIT.BUTTON_BACK_TO_MAIN_MENU);
            return true;
        }

        private static bool Notify(Game game, string title, string message)
        {
            Notifier notifier = game.gameObject.AddOrGet<Notifier>();
            if (notifier == null)
                throw new InvalidOperationException("The colony notifier could not be attached.");
            notifier.InitializeComponent();
            if (notifier.DisableNotifications) return false;
            var warning = new Notification(title, NotificationType.BadMinor,
                (notifications, data) => message, expires: false);
            notifier.Add(warning);
            return ReferenceEquals(warning.Notifier, notifier);
        }
    }
}
