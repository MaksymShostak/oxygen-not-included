namespace OniPlayerTests
{
    /// <summary>Only resume an ordinary pause after the fixture has started. Never drain nested pause owners.</summary>
    internal sealed class SmokeSamplingStart
    {
        internal enum Action { WaitForColony, WaitForModal, Resume, WaitForPlay, Observe }
        private bool requestedResume;

        internal Action Evaluate(bool colonyStarted, bool paused, bool hasModal)
        {
            if (!colonyStarted) return Action.WaitForColony;
            if (!paused) return Action.Observe;
            if (hasModal) return Action.WaitForModal;
            if (requestedResume) return Action.WaitForPlay;
            requestedResume = true;
            return Action.Resume;
        }
    }
}
