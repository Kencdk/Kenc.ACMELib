namespace Kenc.ACMELib.ACMEResponses
{
    using System;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Describes an authorization challenge in the ACME protocol.
    /// </summary>
    public class AuthorizationChallenge
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = null!;

        [JsonPropertyName("status")]
        [JsonConverter(typeof(JsonStringEnumConverter<ACMEStatus>))]
        public ACMEStatus Status { get; set; }

        [JsonPropertyName("url")]
        public Uri Url { get; set; } = null!;

        [JsonPropertyName("token")]
        public string Token { get; set; } = null!;

        [JsonIgnore]
        public string? AuthorizationToken { get; set; }
    }
}