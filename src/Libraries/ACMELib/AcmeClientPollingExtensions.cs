namespace Kenc.ACMELib
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;

    /// <summary>
    /// Waits for the server to finish work, honoring the delay it asks for.
    /// </summary>
    public static class AcmeClientPollingExtensions
    {
        private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan MaximumDelay = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Waits until an order is no longer pending or processing.
        /// </summary>
        /// <param name="client">Client to request the order with.</param>
        /// <param name="order">Order to wait for.</param>
        /// <param name="timeout">Maximum time to wait.</param>
        /// <param name="timeProvider">Clock to wait with, defaults to the system clock.</param>
        /// <param name="cancellationToken">Cancellation token for the requests and delays.</param>
        /// <returns>The updated order. Check its status, the order can have become invalid.</returns>
        /// <exception cref="TimeoutException">Thrown when the order doesn't complete in time.</exception>
        public static Task<Order> WaitForOrderAsync(this IACMEClient client, Order order, TimeSpan timeout, TimeProvider? timeProvider = null, CancellationToken cancellationToken = default)
        {
            _ = client ?? throw new ArgumentNullException(nameof(client));
            _ = order ?? throw new ArgumentNullException(nameof(order));

            return PollAsync(
                () => client.UpdateOrderAsync(order, cancellationToken),
                x => x.Status is not (ACMEStatus.Pending or ACMEStatus.Processing),
                x => x.RetryAfter,
                timeout,
                timeProvider ?? TimeProvider.System,
                cancellationToken);
        }

        /// <summary>
        /// Waits until an authorization is no longer pending.
        /// </summary>
        /// <param name="client">Client to request the authorization with.</param>
        /// <param name="authorizationUri">Uri of the authorization, from <see cref="Order.Authorizations"/>.</param>
        /// <param name="timeout">Maximum time to wait.</param>
        /// <param name="timeProvider">Clock to wait with, defaults to the system clock.</param>
        /// <param name="cancellationToken">Cancellation token for the requests and delays.</param>
        /// <returns>The updated authorization. Check its status, validation can have failed.</returns>
        /// <exception cref="TimeoutException">Thrown when the authorization doesn't complete in time.</exception>
        public static Task<AuthorizationChallengeResponse> WaitForAuthorizationAsync(this IACMEClient client, Uri authorizationUri, TimeSpan timeout, TimeProvider? timeProvider = null, CancellationToken cancellationToken = default)
        {
            _ = client ?? throw new ArgumentNullException(nameof(client));
            _ = authorizationUri ?? throw new ArgumentNullException(nameof(authorizationUri));

            return PollAsync(
                () => client.GetAuthorizationChallengeAsync(authorizationUri, cancellationToken),
                x => x.Status is not (ACMEStatus.Pending or ACMEStatus.Processing),
                x => x.RetryAfter,
                timeout,
                timeProvider ?? TimeProvider.System,
                cancellationToken);
        }

        private static async Task<T> PollAsync<T>(Func<Task<T>> request, Func<T, bool> isCompleted, Func<T, TimeSpan?> getRetryAfter, TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
        {
            var started = timeProvider.GetTimestamp();
            TimeSpan delay = InitialDelay;
            while (true)
            {
                T result = await request().ConfigureAwait(false);
                if (isCompleted(result))
                {
                    return result;
                }

                TimeSpan wait = getRetryAfter(result) is TimeSpan retryAfter && retryAfter > TimeSpan.Zero ? retryAfter : delay;
                TimeSpan remaining = timeout - timeProvider.GetElapsedTime(started);
                if (wait > remaining)
                {
                    throw new TimeoutException($"The server didn't complete within {timeout}.");
                }

#if NET10_0_OR_GREATER
                await Task.Delay(wait, timeProvider, cancellationToken).ConfigureAwait(false);
#else
                await timeProvider.Delay(wait, cancellationToken).ConfigureAwait(false);
#endif
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaximumDelay.Ticks));
            }
        }
    }
}
