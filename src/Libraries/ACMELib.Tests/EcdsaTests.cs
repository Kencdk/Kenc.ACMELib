namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.JsonWebSignature;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public class EcdsaTests
    {
        [TestMethod]
        [DataRow("nistP256", "ES256")]
        [DataRow("nistP384", "ES384")]
        [DataRow("nistP521", "ES512")]
        public async Task OrdersACertificateWithEcdsaKeys(string curve, string algorithm)
        {
            using var server = new FakeAcmeServer();
            using var accountKey = ECDsa.Create(ECCurve.CreateFromFriendlyName(curve));
            using var certificateKey = ECDsa.Create(ECCurve.CreateFromFriendlyName(curve));
            var client = new ACMEClient(server.DirectoryUri, accountKey, new HttpClient(server, disposeHandler: false));

            await client.RegisterAsync(["mailto:test@example.test"]);
            Order order = await client.OrderAsync([OrderFlowTests.Dns("example.test")]);
            order = await client.RequestCertificateAsync(order, certificateKey);
            using X509Certificate2 certificate = await client.GetCertificateAsync(order);

            ((string)server.Single("new-acct").Protected["alg"]).Should().Be(algorithm);
            certificate.GetECDsaPublicKey().ExportSubjectPublicKeyInfo().Should().Equal(certificateKey.ExportSubjectPublicKeyInfo());
        }

        [TestMethod]
        [DataRow("secp256k1")]
        [DataRow("brainpoolP256r1")]
        public void RejectsOtherCurvesOfTheSameSize(string curve)
        {
            using var key = ECDsa.Create(ECCurve.CreateFromFriendlyName(curve));

            Action action = () => _ = new Jws(key, null);

            action.Should().Throw<NotSupportedException>();
        }

        [TestMethod]
        public void ThumbprintUsesTheRequiredEcMembers()
        {
            // Public key of RFC 7517 appendix A.1.
            var jwk = new Jwk { KeyType = "EC", Curve = "P-256", X = "MKBCTNIcKUSDii11ySs3526iDZ8AiTo7Tu6KPAqv7D4", Y = "4Etl6SRW2YiLUrN5vfvVHuhp7x8PxltmWWlbbM4IFyM", KeyId = "1" };
            var expected = SHA256.HashData("""{"crv":"P-256","kty":"EC","x":"MKBCTNIcKUSDii11ySs3526iDZ8AiTo7Tu6KPAqv7D4","y":"4Etl6SRW2YiLUrN5vfvVHuhp7x8PxltmWWlbbM4IFyM"}"""u8);

            FakeAcmeServer.FromBase64Url(jwk.GetSha256Thumbprint()).Should().Equal(expected);
        }
    }
}
