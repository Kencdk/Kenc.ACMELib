namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Linq;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.Exceptions.API;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public class OrderFlowTests
    {
        private static readonly string[] Contacts = ["mailto:test@example.test"];

        [TestMethod]
        public async Task OrdersValidatesAndDownloadsACertificate()
        {
            using var server = new FakeAcmeServer();
            using var accountKey = RSA.Create(2048);
            using var certificateKey = new RSACryptoServiceProvider(2048);
            ACMEClient client = CreateClient(server, accountKey);

            await client.InitializeAsync();
            Account account = await client.RegisterAsync(Contacts);
            account.Location.Should().Be(new Uri(server.BaseUri, "acct/1"));

            Order order = await client.OrderAsync([Dns("example.test"), Dns("www.example.test")]);
            order.Location.Should().Be(server.OrderUri);
            order.Status.Should().Be(ACMEStatus.Pending);

            AuthorizationChallengeResponse authorization = await client.GetAuthorizationChallengeAsync(order.Authorizations.Single());
            AuthorizationChallenge challenge = authorization.Challenges.Single();
            challenge.AuthorizationToken.Should().Be(ExpectedDnsValue(accountKey));
            await client.CompleteChallengeAsync(challenge.Url, challenge.Token, challenge.AuthorizationToken);

            order = await client.UpdateOrderAsync(order);
            order.Status.Should().Be(ACMEStatus.Ready);

            order = await client.RequestCertificateAsync(order, certificateKey);
            order.Status.Should().Be(ACMEStatus.Valid);

            using X509Certificate2 certificate = await client.GetCertificateAsync(order);
            certificate.Subject.Should().Be("CN=example.test");
            certificate.GetRSAPublicKey().ExportSubjectPublicKeyInfo().Should().Equal(certificateKey.ExportSubjectPublicKeyInfo());

            await client.RevokeCertificateAsync(certificate, RevocationReason.Superseded);
            RecordedRequest revocation = server.Single("revoke-cert");
            ((int)revocation.PayloadJson["reason"]).Should().Be(4);
            FakeAcmeServer.FromBase64Url((string)revocation.PayloadJson["certificate"]).Should().Equal(certificate.RawData);
        }

        [TestMethod]
        public async Task SignsNewAccountWithTheJwkAndLaterRequestsWithTheKeyId()
        {
            using var server = new FakeAcmeServer();
            using var accountKey = RSA.Create(2048);
            ACMEClient client = CreateClient(server, accountKey);

            await client.RegisterAsync(Contacts);
            await client.OrderAsync([Dns("example.test")]);

            RecordedRequest registration = server.Single("new-acct");
            registration.Protected["jwk"].Should().NotBeNull();
            ((string)registration.Protected["alg"]).Should().Be("RS256");
            ((bool)registration.PayloadJson["termsOfServiceAgreed"]).Should().BeTrue();
            ((string)registration.PayloadJson["contact"][0]).Should().Be(Contacts[0]);

            RecordedRequest order = server.Single("new-order");
            order.Protected["jwk"].Should().BeNull();
            ((string)order.Protected["kid"]).Should().Be("https://acme.test/acct/1");
            ((string)order.PayloadJson["identifiers"][0]["type"]).Should().Be("dns");
            ((string)order.PayloadJson["identifiers"][0]["value"]).Should().Be("example.test");
        }

        [TestMethod]
        public async Task ReturnsTheExistingAccountForAKnownKey()
        {
            using var server = new FakeAcmeServer();
            using var accountKey = RSA.Create(2048);
            await CreateClient(server, accountKey).RegisterAsync(Contacts);

            Account account = await CreateClient(server, accountKey).GetAccountAsync();

            account.Location.Should().Be(new Uri(server.BaseUri, "acct/1"));
        }

        [TestMethod]
        public async Task ThrowsWhenTheAccountDoesNotExist()
        {
            using var server = new FakeAcmeServer();
            using var accountKey = RSA.Create(2048);
            Func<Task> action = () => CreateClient(server, accountKey).GetAccountAsync();

            await action.Should().ThrowAsync<AccountDoesNotExistException>();
        }

        [TestMethod]
        public async Task NeverReusesANonceAcrossConcurrentRequests()
        {
            using var server = new FakeAcmeServer();
            using var accountKey = RSA.Create(2048);
            ACMEClient client = CreateClient(server, accountKey);
            await client.RegisterAsync(Contacts);

            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => client.OrderAsync([Dns("example.test")])));

            server.Requests.Where(x => x.Protected != null).Select(x => (string)x.Protected["nonce"]).Should().OnlyHaveUniqueItems();
        }

        internal static OrderIdentifier Dns(string value) => new() { Type = "dns", Value = value };

        internal static ACMEClient CreateClient(FakeAcmeServer server, RSA key) => new(server.DirectoryUri, key, new HttpClient(server, disposeHandler: false));

        private static string ExpectedDnsValue(RSA key)
        {
            RSAParameters parameters = key.ExportParameters(false);
            var thumbprint = SHA256.HashData(Encoding.UTF8.GetBytes($$"""{"e":"{{Encode(parameters.Exponent)}}","kty":"RSA","n":"{{Encode(parameters.Modulus)}}"}"""));
            return Encode(SHA256.HashData(Encoding.UTF8.GetBytes($"{FakeAcmeServer.Token}.{Encode(thumbprint)}")));
        }

        private static string Encode(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
