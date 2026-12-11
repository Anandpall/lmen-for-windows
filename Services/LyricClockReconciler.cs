using System;

namespace LmenV2.Services
{
    /// <summary>
    /// Reconciles the frame-driven lyric clock with slower, jittery media
    /// session playback reports.
    ///
    /// Design (BitChord-style monotonic clock, minus the old runaway bug):
    ///  - While playing, the displayed time advances locally every frame and
    ///    is only ever *nudged* toward the reported position: small corrections
    ///    pull it back gradually (rate-limited), so transport lag never causes
    ///    visible rewinds, but a persistent offset can never accumulate.
    ///  - Large disagreements (user seeks, track changes) snap instantly.
    ///  - While paused, the reported position is adopted verbatim.
    ///
    /// The previous implementation returned max(displayed, reported), which
    /// could only ever run ahead of the audio: every jittery report left the
    /// lyrics permanently early and drifting further with each correction.
    /// </summary>
    public class LyricClockReconciler
    {
        /// <summary>Disagreement beyond which we treat it as a seek and snap.</summary>
        private const double SeekDiscontinuitySeconds = 1.25;

        /// <summary>Within this error, leave the local clock untouched.</summary>
        private const double DeadbandSeconds = 0.045;

        /// <summary>Maximum correction rate while playing (seconds of drift fixed per real second).</summary>
        private const double MaxCorrectionRate = 0.35;

        private TimeSpan _lastReported = TimeSpan.Zero;
        private DateTime _lastObservedUtc = DateTime.UtcNow;
        private bool _wasPlaying = false;

        public void Reset(TimeSpan initialPosition, bool isPlaying)
        {
            _lastReported = initialPosition;
            _lastObservedUtc = DateTime.UtcNow;
            _wasPlaying = isPlaying;
        }

        public TimeSpan Reconcile(TimeSpan displayedTime, TimeSpan reportedTime, bool isPlaying)
        {
            var now = DateTime.UtcNow;
            var elapsed = now - _lastObservedUtc;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

            var expected = _lastReported + (_wasPlaying ? elapsed : TimeSpan.Zero);
            double drift = (reportedTime - expected).TotalSeconds;

            _lastReported = reportedTime;
            _lastObservedUtc = now;
            _wasPlaying = isPlaying;

            if (!isPlaying)
            {
                // Paused: trust the transport exactly so words freeze correctly.
                return reportedTime;
            }

            if (Math.Abs(drift) > SeekDiscontinuitySeconds)
            {
                // Real seek / track change: snap.
                return reportedTime;
            }

            double error = (reportedTime - displayedTime).TotalSeconds;
            if (Math.Abs(error) <= DeadbandSeconds)
            {
                return displayedTime;
            }

            // Rate-limited pull toward the reported position. The caller also
            // advances displayedTime locally each frame, so corrections blend
            // in smoothly instead of teleporting words.
            double maxStep = MaxCorrectionRate * Math.Max(0.05, elapsed.TotalSeconds);
            double step = Math.Clamp(error, -maxStep, maxStep);
            return displayedTime + TimeSpan.FromSeconds(step);
        }
    }
}
