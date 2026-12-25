namespace Kenc.ACMELib.ACMEObjects
{
    using System.Text.Json.Serialization;

    // Requests carry fewer fields than the resources they create, sending the resource types would include server owned fields.
    internal sealed class NewAccountRequest
    {
        [JsonPropertyName("termsOfServiceAgreed")]
        public bool? TermsOfServiceAgreed { get; set; }

        [JsonPropertyName("contact")]
        public string[]? Contacts { get; set; }

        [JsonPropertyName("onlyReturnExisting")]
        public bool? OnlyReturnExisting { get; set; }
    }

    internal sealed class NewOrderRequest
    {
        [JsonPropertyName("identifiers")]
        public OrderIdentifier[] Identifiers { get; set; } = null!;

        [JsonPropertyName("profile")]
        public string? Profile { get; set; }

        [JsonPropertyName("replaces")]
        public string? Replaces { get; set; }
    }

    internal sealed class NewAuthorizationRequest
    {
        [JsonPropertyName("identifier")]
        public OrderIdentifier Identifier { get; set; } = null!;
    }
}
