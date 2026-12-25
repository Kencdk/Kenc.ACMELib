namespace Kenc.ACMELibCore.Tests.Mocks
{
    using System;
    using System.Threading;
    using Microsoft.Extensions.Time.Testing;

    /// <summary>
    /// Completes every delay at once, while time still appears to pass.
    /// </summary>
    internal sealed class AdvancingTimeProvider(FakeTimeProvider inner) : TimeProvider
    {
        public override long TimestampFrequency => inner.TimestampFrequency;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override ITimer CreateTimer(TimerCallback callback, object state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = inner.CreateTimer(callback, state, dueTime, period);
            if (dueTime > TimeSpan.Zero)
            {
                // on another thread, as the delay has not finished setting up the timer yet.
                ThreadPool.QueueUserWorkItem(_ => inner.Advance(dueTime));
            }

            return timer;
        }
    }

    internal static class FakeTimeProviderExtensions
    {
        public static TimeProvider AdvancingOnDelay(this FakeTimeProvider timeProvider) => new AdvancingTimeProvider(timeProvider);
    }
}
