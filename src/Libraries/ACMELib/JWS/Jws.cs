namespace Kenc.ACMELib.JsonWebSignature
{
    using System;
#if NET10_0_OR_GREATER
    using System.Diagnostics.CodeAnalysis;
#endif
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization.Metadata;
    using Kenc.ACMELib.ACMEObjects;

    /// <summary>
    /// Class implementing Json Web Signature, https://tools.ietf.org/html/rfc7515
    /// </summary>
    public class Jws
    {
        private readonly Jwk jwk;
        private readonly RSA rsa;
        private string? keyId;

        internal bool HasKeyId => !string.IsNullOrWhiteSpace(keyId);

        public Jws(RSA rsa, string? keyId)
        {
            this.rsa = rsa ?? throw new ArgumentNullException(nameof(rsa));

            RSAParameters publicParameters = rsa.ExportParameters(false);
            jwk = new Jwk
            {
                KeyType = "RSA",
                Exponent = Utilities.Base64UrlEncoded(publicParameters.Exponent!),
                Modulus = Utilities.Base64UrlEncoded(publicParameters.Modulus!)
            };
            this.keyId = keyId;
        }

#if NET10_0_OR_GREATER
        [RequiresUnreferencedCode("Serializes the payload through reflection. Use the overload accepting JsonTypeInfo when trimming.")]
        [RequiresDynamicCode("Serializes the payload through reflection. Use the overload accepting JsonTypeInfo with native AOT.")]
#endif
        public JwsMessage Encode<TPayload>(TPayload payload, JwsHeader protectedHeader)
        {
            return EncodeJson(JsonSerializer.Serialize(payload), protectedHeader);
        }

        public JwsMessage Encode<TPayload>(TPayload payload, JsonTypeInfo<TPayload> payloadTypeInfo, JwsHeader protectedHeader)
        {
            return EncodeJson(JsonSerializer.Serialize(payload, payloadTypeInfo), protectedHeader);
        }

        /// <summary>
        /// Signs an already serialized payload; an empty string produces the empty payload used by POST-as-GET.
        /// </summary>
        internal JwsMessage EncodeJson(string payloadJson, JwsHeader protectedHeader, bool useJwk = false)
        {
            if (protectedHeader == null)
            {
                throw new ArgumentNullException(nameof(protectedHeader));
            }

            protectedHeader.Algorithm = "RS256";
            if (HasKeyId && !useJwk)
            {
                protectedHeader.KeyId = keyId;
            }
            else
            {
                protectedHeader.Key = jwk;
            }

            var message = new JwsMessage
            {
                Payload = Utilities.Base64UrlEncoded(payloadJson),
                Protected = Utilities.Base64UrlEncoded(JsonSerializer.Serialize(protectedHeader, AcmeJsonContext.Default.JwsHeader))
            };

            message.Signature = Utilities.Base64UrlEncoded(
                rsa.SignData(Encoding.ASCII.GetBytes(message.Protected + "." + message.Payload),
                    HashAlgorithmName.SHA256,
                    RSASignaturePadding.Pkcs1));

            return message;
        }

        public string GetKeyAuthorization(string token)
        {
            return token + "." + jwk.GetSha256Thumbprint();
        }

        public string GetDNSKeyAuthorization(string token)
        {
            var json = $"{token}.{jwk.GetSha256Thumbprint()}";
            using var sha256 = SHA256.Create();
            return Utilities.Base64UrlEncoded(sha256.ComputeHash(Encoding.UTF8.GetBytes(json)));
        }

        internal void SetKeyId(Account account)
        {
            if (account.Location != null)
            {
                keyId = account.Location.ToString();
            }
        }
    }
}