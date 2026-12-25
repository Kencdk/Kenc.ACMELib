namespace Kenc.ACMELib.ACMEResponses
{
    using System;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Describes when to renew a certificate, https://www.rfc-editor.org/rfc/rfc9773.
    /// </summary>
    public class RenewalInfo : IRetryAfterResponse
    {
        /// <summary>
        /// Window to renew in. It moves, also into the past when a certificate is going to be revoked.
        /// </summary>
        [JsonPropertyName("suggestedWindow")]
        public RenewalWindow SuggestedWindow { get; set; } = null!;

        /// <summary>
        /// Page explaining why the window is what it is.
        /// </summary>
        [JsonPropertyName("explanationURL")]
        public Uri? ExplanationUrl { get; set; }

        /// <summary>
        /// When to request the renewal information again.
        /// </summary>
        [JsonIgnore]
        public TimeSpan? RetryAfter { get; set; }
    }

    /// <summary>
    /// Describes a period to renew in.
    /// </summary>
    public class RenewalWindow
    {
        [JsonPropertyName("start")]
        public DateTimeOffset Start { get; set; }

        [JsonPropertyName("end")]
        public DateTimeOffset End { get; set; }

        /// <summary>
        /// Picks a random time in the window, which spreads the load on the certificate authority as RFC 9773 requires.
        /// Renew at once when the result is in the past.
        /// </summary>
        public DateTimeOffset PickRenewalTime()
        {
#if NET10_0_OR_GREATER
            var position = Random.Shared.NextDouble();
#else
            var position = new Random().NextDouble();
#endif
            return Start + TimeSpan.FromTicks((long)((End - Start).Ticks * position));
        }
    }
}
