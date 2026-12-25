namespace Kenc.ACMELib.ACMEResponses
{
    using System;
    using System.Text.Json.Serialization;
    using Kenc.ACMELib.ACMEObjects;

    /// <summary>
    /// Describes an authorization challenge response in the ACME protocol.
    /// </summary>
    public class AuthorizationChallengeResponse : ILocationResponse, IRetryAfterResponse
    {
        /// <summary>
        /// Delay the server asked for before requesting this resource again.
        /// </summary>
        [JsonIgnore]
        public TimeSpan? RetryAfter { get; set; }

        [JsonPropertyName("identifier")]
        public OrderIdentifier Identifier { get; set; } = null!;

        [JsonPropertyName("status")]
        [JsonConverter(typeof(JsonStringEnumConverter<ACMEStatus>))]
        public ACMEStatus Status { get; set; }

        [JsonPropertyName("expires")]
        public DateTime? Expires { get; set; }

        [JsonPropertyName("wildcard")]
        public bool Wildcard { get; set; }

        [JsonPropertyName("challenges")]
        public AuthorizationChallenge[] Challenges { get; set; } = null!;

        [JsonIgnore]
        public Uri? Location { get; set; }
    }
}