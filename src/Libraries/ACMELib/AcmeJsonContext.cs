namespace Kenc.ACMELib
{
    using System.Text.Json.Serialization;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.JsonWebSignature;

    [JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(Account))]
    [JsonSerializable(typeof(ACMEDirectory))]
    [JsonSerializable(typeof(AuthorizationChallengeResponse))]
    [JsonSerializable(typeof(CertificateRevocationRequest))]
    [JsonSerializable(typeof(FinalizeRequest))]
    [JsonSerializable(typeof(JwsHeader))]
    [JsonSerializable(typeof(JwsMessage))]
    [JsonSerializable(typeof(NewAccountRequest))]
    [JsonSerializable(typeof(NewAuthorizationRequest))]
    [JsonSerializable(typeof(NewOrderRequest))]
    [JsonSerializable(typeof(Order))]
    [JsonSerializable(typeof(Problem))]
    [JsonSerializable(typeof(RenewalInfo))]
    internal sealed partial class AcmeJsonContext : JsonSerializerContext
    {
    }
}
