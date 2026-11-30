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
        internal enum Origin { Other, Load, ModalOpened, ModalClosed }
        private readonly System.Collections.Generic.List<object> modalOwners = new System.Collections.Generic.List<object>();
        private bool owns;
        internal void Record(int before, int after, Origin source, object? owner)
        {
            if (before == after) return;
            if (source == Origin.Load && before == 0 && after == 1) { Reset(); owns = true; return; }
            if (owns && owner != null && before == modalOwners.Count + 1)
            {
                int existing = modalOwners.FindIndex(item => ReferenceEquals(item, owner));
                if (source == Origin.ModalOpened && existing < 0 && after == before + 1)
                { modalOwners.Add(owner); return; }
                if (source == Origin.ModalClosed && existing >= 0 && after == before - 1)
                { modalOwners.RemoveAt(existing); return; }
            }
            Reset();
        }
        internal void Reset() { owns = false; modalOwners.Clear(); }
        internal bool Owns(int count) => owns && modalOwners.Count == 0 && count == 1;
    }
}
