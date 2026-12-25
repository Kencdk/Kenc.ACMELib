namespace Kenc.ACMELib.ACMEObjects
{
    using System.Text.Json.Serialization;

    public class PreAuthorizationRequest
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = null!;

        [JsonPropertyName("value")]
        public string Value { get; set; } = null!;
    }
}
