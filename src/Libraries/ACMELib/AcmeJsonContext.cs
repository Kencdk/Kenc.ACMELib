namespace Kenc.ACMELib
{
    using System.Text.Json.Serialization;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.JsonWebSignature;

    [JsonSerializable(typeof(Account))]
    [JsonSerializable(typeof(ACMEDirectory))]
    [JsonSerializable(typeof(AuthorizationChallengeResponse))]
    [JsonSerializable(typeof(AuthorizeChallenge))]
    [JsonSerializable(typeof(CertificateRevocationRequest))]
    [JsonSerializable(typeof(FinalizeRequest))]
    [JsonSerializable(typeof(JwsHeader))]
    [JsonSerializable(typeof(JwsMessage))]
    [JsonSerializable(typeof(Order))]
    [JsonSerializable(typeof(PreAuthorizationRequest))]
    [JsonSerializable(typeof(Problem))]
    internal sealed partial class AcmeJsonContext : JsonSerializerContext
    {
    }
}
