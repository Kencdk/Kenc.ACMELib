namespace Kenc.ACMELib.ACMEObjects
{
    using System;
    using System.Text.Json.Serialization;

    [Obsolete("Use IACMEClient.NewAuthorizationAsync, this type is no longer used.")]
    public class PreAuthorizationRequest
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = null!;

        [JsonPropertyName("value")]
        public string Value { get; set; } = null!;
    }
}
