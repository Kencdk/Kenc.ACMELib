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
        private readonly string algorithm;
        private readonly Func<byte[], byte[]> sign;
        private string? keyId;

        internal bool HasKeyId => !string.IsNullOrWhiteSpace(keyId);

        public Jws(RSA rsa, string? keyId)
        {
            _ = rsa ?? throw new ArgumentNullException(nameof(rsa));

            RSAParameters publicParameters = rsa.ExportParameters(false);
            jwk = new Jwk
            {
                KeyType = "RSA",
                Exponent = Utilities.Base64UrlEncoded(publicParameters.Exponent!),
                Modulus = Utilities.Base64UrlEncoded(publicParameters.Modulus!)
            };
            algorithm = "RS256";
            sign = data => rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            this.keyId = keyId;
        }

        /// <summary>
        /// Signs with ES256, ES384 or ES512, depending on the curve of the key.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when the key isn't on the P-256, P-384 or P-521 curve.</exception>
        public Jws(ECDsa ecdsa, string? keyId)
        {
            _ = ecdsa ?? throw new ArgumentNullException(nameof(ecdsa));

            ECParameters publicParameters = ecdsa.ExportParameters(false);

            // The key size is ambiguous, secp256k1 has 256 bits as well.
            var curveOid = publicParameters.Curve.IsNamed ? publicParameters.Curve.Oid.Value : null;
            (string curve, string name, HashAlgorithmName hash) = curveOid switch
            {
                "1.2.840.10045.3.1.7" => ("P-256", "ES256", HashAlgorithmName.SHA256),
                "1.3.132.0.34" => ("P-384", "ES384", HashAlgorithmName.SHA384),
                "1.3.132.0.35" => ("P-521", "ES512", HashAlgorithmName.SHA512),
                _ => throw new NotSupportedException("The curve of the ECDSA key is not supported, use P-256, P-384 or P-521."),
            };

            jwk = new Jwk
            {
                KeyType = "EC",
                Curve = curve,
                X = Utilities.Base64UrlEncoded(publicParameters.Q.X!),
                Y = Utilities.Base64UrlEncoded(publicParameters.Q.Y!)
            };
            algorithm = name;

            // SignData returns the concatenated r and s that JWS requires, not the DER encoding.
            sign = data => ecdsa.SignData(data, hash);
            this.keyId = keyId;
        }

        internal static Jws Create(AsymmetricAlgorithm key)
        {
            return key switch
            {
                RSA rsa => new Jws(rsa, null),
                ECDsa ecdsa => new Jws(ecdsa, null),
                null => throw new ArgumentNullException(nameof(key)),
                _ => throw new NotSupportedException($"Account keys must be RSA or ECDSA, not {key.GetType().Name}."),
            };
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

            protectedHeader.Algorithm = algorithm;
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
                sign(Encoding.ASCII.GetBytes(message.Protected + "." + message.Payload)));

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