namespace Kenc.ACMELib.ACMEObjects
{
    using System;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Describes an authorize challenge in the ACME protocol.
    /// </summary>
    [Obsolete("Challenges are completed with an empty object, this type is no longer used.")]
    public class AuthorizeChallenge
    {
        [JsonPropertyName("keyAuthorization")]
        public string? KeyAuthorization { get; set; }
    }
}
