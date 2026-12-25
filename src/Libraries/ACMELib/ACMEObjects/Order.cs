namespace Kenc.ACMELib.ACMEObjects
{
    using System;
    using System.Text.Json.Serialization;
    using Kenc.ACMELib.ACMEResponses;

    /// <summary>
    /// Describes an order in the ACME protocol.
    /// </summary>
    public class Order : ILocationResponse, IRetryAfterResponse
    {
        [JsonIgnore]
        public Uri? Location { get; set; }

        /// <summary>
        /// Delay the server asked for before requesting this resource again.
        /// </summary>
        [JsonIgnore]
        public TimeSpan? RetryAfter { get; set; }

        [JsonPropertyName("status")]
        [JsonConverter(typeof(JsonStringEnumConverter<ACMEStatus>))]
        public ACMEStatus Status { get; set; }

        [JsonPropertyName("expires")]
        public DateTime? Expires { get; set; }

        [JsonPropertyName("identifiers")]
        public OrderIdentifier[] Identifiers { get; set; } = null!;

        [JsonPropertyName("notBefore")]
        public DateTime? NotBefore { get; set; }

        [JsonPropertyName("notAfter")]
        public DateTime? NotAfter { get; set; }

        [JsonPropertyName("error")]
        public Problem? Error { get; set; }

        [JsonPropertyName("authorizations")]
        public Uri[] Authorizations { get; set; } = null!;

        [JsonPropertyName("profile")]
        public string? Profile { get; set; }

        [JsonPropertyName("replaces")]
        public string? Replaces { get; set; }

        [JsonPropertyName("finalize")]
        public Uri Finalize { get; set; } = null!;

        [JsonPropertyName("certificate")]
        public Uri? Certificate { get; set; }
    }
}
