namespace OniPlayerTests
{
    /// <summary>Only resume an ordinary pause after the fixture has started. Never drain nested pause owners.</summary>
    internal sealed class SmokeSamplingStart
    {
        internal enum Action { WaitForColony, WaitForModal, WaitForPauseOwner, Resume, WaitForPlay, Observe }
        private bool requestedResume;

        internal Action Evaluate(bool colonyStarted, bool paused, bool hasModal, bool loadOwnsPause)
        {
            if (!colonyStarted) return Action.WaitForColony;
            if (!paused) return Action.Observe;
            if (hasModal) return Action.WaitForModal;
            if (!loadOwnsPause) return Action.WaitForPauseOwner;
            if (requestedResume) return Action.WaitForPlay;
            requestedResume = true;
            return Action.Resume;
        }
    }

    /// <summary>Prove which single pause the smoke can release from observed native transitions.</summary>
    internal sealed class LoadPauseOwnership
    {
        internal enum Origin { Other, Load, NoticeOpened, NoticeClosed }
        private bool owns, notice;
        internal void Record(int before, int after, Origin source)
        {
            if (before == after) return;
            if (source == Origin.Load && before == 0 && after == 1) { owns = true; notice = false; return; }
            if (owns && !notice && source == Origin.NoticeOpened && before == 1 && after == 2) { notice = true; return; }
            if (owns && notice && source == Origin.NoticeClosed && before == 2 && after == 1) { notice = false; return; }
            Reset();
        }
        internal void Reset() { owns = false; notice = false; }
        internal bool Owns(int count) => owns && !notice && count == 1;
    }
}
