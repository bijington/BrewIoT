using System;

namespace BrewIoT.Device.Core
{
    public enum StageProgress { Reaching, Holding, Complete, TimedOut }

    // Only intervals bounded by two in-band observations qualify for a from-target hold.
    public sealed class StageTimer
    {
        readonly TimeSpan duration, stabilisation;
        readonly TimeSpan? timeout;
        readonly bool fromTarget;
        TimeSpan? previous;
        TimeSpan stable;
        bool inBand, reached, reacquiring;

        public TimeSpan Held { get; private set; }
        public TimeSpan Seeking { get; private set; }

        public StageTimer(TimeSpan duration, TimeSpan stabilisation, TimeSpan? timeout, bool fromTarget,
            TimeSpan held = default, TimeSpan seeking = default)
        {
            if (duration <= TimeSpan.Zero || stabilisation < TimeSpan.Zero || timeout <= TimeSpan.Zero ||
                held < TimeSpan.Zero || held > duration || seeking < TimeSpan.Zero || seeking > timeout)
                throw new ArgumentException("Invalid stage timing.");
            this.duration = duration;
            this.stabilisation = stabilisation;
            this.timeout = timeout;
            this.fromTarget = fromTarget;
            Held = held;
            Seeking = seeking;
        }

        public void Suspend()
        {
            previous = null;
            stable = TimeSpan.Zero;
            reached = inBand = false;
            reacquiring = true;
        }

        public StageProgress Observe(TimeSpan now, bool withinBand)
        {
            if (now < TimeSpan.Zero || now < previous) throw new ArgumentException("Clock moved backwards.");
            var elapsed = now - (previous ?? now);
            previous = now;
            var credit = elapsed;
            if (fromTarget && !withinBand && reached)
            {
                reached = false;
                Seeking = TimeSpan.Zero;
            }
            if (!reached)
            {
                var continuous = withinBand && inBand;
                if (!continuous) stable = TimeSpan.Zero;
                var needed = stabilisation - stable;
                var acquired = withinBand && (needed == TimeSpan.Zero || continuous && elapsed >= needed);
                var used = acquired && continuous ? needed : elapsed;
                if (timeout is TimeSpan limit && (used > limit - Seeking || !acquired && used == limit - Seeking))
                {
                    Seeking = limit;
                    return StageProgress.TimedOut;
                }
                if (acquired)
                {
                    reached = true;
                    Seeking = TimeSpan.Zero;
                }
                else
                {
                    if (timeout.HasValue) Seeking += elapsed;
                    if (continuous) stable += elapsed;
                }
                if (fromTarget || reacquiring) credit = acquired ? elapsed - used : TimeSpan.Zero;
                if (acquired) reacquiring = false;
            }
            inBand = withinBand;
            Held += credit < duration - Held ? credit : duration - Held;
            if (Held == duration) return StageProgress.Complete;
            return (fromTarget || reacquiring) && !reached ? StageProgress.Reaching : StageProgress.Holding;
        }
    }
}
