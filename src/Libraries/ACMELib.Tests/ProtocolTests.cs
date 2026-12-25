namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.Exceptions;
    using Kenc.ACMELib.Exceptions.API;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public sealed class ProtocolTests : IDisposable
    {
        private static readonly string[] Contacts = ["mailto:test@example.test"];
        private readonly FakeAcmeServer server = new();
        private readonly RSA accountKey = RSA.Create(2048);

        public void Dispose()
        {
            server.Dispose();
            accountKey.Dispose();
        }

        [TestMethod]
        public async Task RetriesWithAFreshNonceWhenTheServerRejectsOne()
        {
            ACMEClient client = await RegisteredClientAsync();
            server.BadNonceResponses = 2;

            Order order = await client.OrderAsync([OrderFlowTests.Dns("example.test")]);

            order.Status.Should().Be(ACMEStatus.Pending);
            server.Requests.Count(x => x.Path == "/new-order").Should().Be(3);
        }

        [TestMethod]
        public async Task GivesUpWhenNoncesKeepBeingRejected()
        {
            ACMEClient client = await RegisteredClientAsync();
            server.BadNonceResponses = int.MaxValue;

            await Awaiting(() => client.OrderAsync([OrderFlowTests.Dns("example.test")])).Should().ThrowAsync<BadNonceException>();

            server.Requests.Count(x => x.Path == "/new-order").Should().BeLessThan(10);
        }

        [TestMethod]
        [Timeout(10_000, CooperativeCancellation = true)]
        public async Task ThrowsWhenTheServerNeverProvidesANonce()
        {
            server.WithholdNonces = true;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            await Awaiting(() => CreateClient().RegisterAsync(Contacts, timeout.Token)).Should().ThrowAsync<NoNonceException>();
        }

        [TestMethod]
        public async Task ReadsResponsesWithoutAContentLength()
        {
            server.OmitContentLength = true;

            Account account = await CreateClient().RegisterAsync(Contacts);

            account.Should().NotBeNull();
        }

        [TestMethod]
        public async Task ReportsTheHttpStatusWhenAnErrorHasNoContentType()
        {
            server.Intercept = _ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new ByteArrayContent([1]) };

            (await Awaiting(() => CreateClient().GetDirectoryAsync()).Should().ThrowAsync<HttpRequestException>())
                .Which.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        }

        [TestMethod]
        public async Task ThrowsWhenAResponseIsUnexpectedlyEmpty()
        {
            server.Intercept = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };

            await Awaiting(() => CreateClient().GetDirectoryAsync()).Should().ThrowAsync<InvalidServerResponseException>();
        }

        [TestMethod]
        [DataRow("https://ca.test/acme/directory", "/acme/directory")]
        [DataRow("https://ca.test/v2/DV90", "/v2/DV90")]
        [DataRow("https://ca.test", "/directory")]
        [DataRow("https://ca.test/acme/", "/acme/directory")]
        public async Task RequestsTheConfiguredDirectory(string endpoint, string expectedPath)
        {
            string path = null;
            server.Intercept = request =>
            {
                path = request.RequestUri.AbsolutePath;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            };

            await new ACMEClient(new Uri(endpoint), accountKey, new HttpClient(server, false)).GetDirectoryAsync();

            path.Should().Be(expectedPath);
        }

        [TestMethod]
        public async Task ResumesAnOrderWithoutLoadingTheAccountFirst()
        {
            ACMEClient first = await RegisteredClientAsync();
            Order order = await first.OrderAsync([OrderFlowTests.Dns("example.test")]);

            Order resumed = await CreateClient().UpdateOrderAsync(new Order { Location = order.Location });

            resumed.Status.Should().Be(ACMEStatus.Pending);
        }

        [TestMethod]
        public async Task LooksUpTheAccountWithTheJwkEvenWhenItIsAlreadyLoaded()
        {
            ACMEClient client = await RegisteredClientAsync();

            Account account = await client.GetAccountAsync();

            account.Location.Should().Be(new Uri("https://acme.test/acct/1"));
        }

        [TestMethod]
        public async Task PreAuthorizesAnIdentifier()
        {
            ACMEClient client = await RegisteredClientAsync();

            await client.NewAuthorizationAsync("example.test");

            RecordedRequest request = server.Single("new-authz");
            ((string)request.PayloadJson["identifier"]["type"]).Should().Be("dns");
            ((string)request.PayloadJson["identifier"]["value"]).Should().Be("example.test");
        }

        [TestMethod]
        [DataRow("deactivated")]
        [DataRow("expired")]
        [DataRow("revoked")]
        public async Task ReadsEveryAuthorizationStatus(string status)
        {
            ACMEClient client = await RegisteredClientAsync();
            server.AuthorizationStatus = status;

            AuthorizationChallengeResponse authorization = await client.GetAuthorizationChallengeAsync(server.AuthorizationUri);

            authorization.Status.ToString().Should().BeEquivalentTo(status);
        }

        [TestMethod]
        [DataRow("CN=example.test", "example.test", "*.example.test")]
        [DataRow("CN=example.test", "*.example.test", "example.test")]
        [DataRow("CN=*.example.test", "*.example.test")]
        [DataRow("CN=example.test", "example.test")]
        [DataRow("", "a-domain-name-which-is-longer-than-the-sixty-four-characters.example.test")]
        public async Task RequestsEveryIdentifierAsSubjectAlternativeName(string expectedSubject, params string[] domains)
        {
            ACMEClient client = await RegisteredClientAsync();
            Order order = await client.OrderAsync(domains.Select(OrderFlowTests.Dns));
            using var key = new RSACryptoServiceProvider(2048);

            await client.RequestCertificateAsync(order, key);

            server.ReceivedCsr.SubjectName.Name.Should().Be(expectedSubject);
            server.ReceivedCsr.CertificateExtensions
                .Where(x => x.Oid.Value == "2.5.29.17")
                .Select(x => new X509SubjectAlternativeNameExtension(x.RawData))
                .Single().EnumerateDnsNames().Should().BeEquivalentTo(domains);
        }

        [TestMethod]
        public async Task KeepsTheOrderLocationWhenTheServerOmitsIt()
        {
            ACMEClient client = await RegisteredClientAsync();
            Order order = await client.OrderAsync([OrderFlowTests.Dns("example.test")]);
            server.SendOrderLocation = false;

            Order updated = await client.UpdateOrderAsync(order);

            updated.Location.Should().Be(server.OrderUri);
        }

        [TestMethod]
        public async Task RevokesWithTheAccountWhenItIsNotLoaded()
        {
            await RegisteredClientAsync();
            using X509Certificate2 certificate = CreateCertificate(accountKey);

            await CreateClient().RevokeCertificateAsync(certificate, RevocationReason.Superseded);

            ((string)server.Single("revoke-cert").Protected["kid"]).Should().Be("https://acme.test/acct/1");
        }

        [TestMethod]
        public async Task RevokesWithTheCertificateKeyWhenItHasNoAccount()
        {
            using X509Certificate2 certificate = CreateCertificate(accountKey);

            await CreateClient().RevokeCertificateAsync(certificate, RevocationReason.KeyCompromise);

            RecordedRequest request = server.Single("revoke-cert");
            request.Protected["jwk"].Should().NotBeNull();
            request.Protected["kid"].Should().BeNull();
        }

        [TestMethod]
        public async Task KeepsWorkingWhenManyUnusedNoncesAreReceived()
        {
            ACMEClient client = CreateClient();
            for (var i = 0; i < 250; i++)
            {
                await client.GetDirectoryAsync();
            }

            client.StoredNonceCount.Should().BeLessThanOrEqualTo(100);
            await client.RegisterAsync(Contacts);
        }

        [TestMethod]
        public async Task ThrowsWhenTheCertificateIsEmpty()
        {
            ACMEClient client = await RegisteredClientAsync();
            var order = new Order { Status = ACMEStatus.Valid, Certificate = new Uri(server.BaseUri, "cert/1") };
            server.Intercept = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };

            await Awaiting(() => client.GetCertificateChainAsync(order)).Should().ThrowAsync<InvalidServerResponseException>();
        }

        private static X509Certificate2 CreateCertificate(RSA key) =>
            new CertificateRequest("CN=example.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));

        private static Func<Task> Awaiting(Func<Task> action) => action;

        private ACMEClient CreateClient() => OrderFlowTests.CreateClient(server, accountKey);

        private async Task<ACMEClient> RegisteredClientAsync()
        {
            ACMEClient client = CreateClient();
            await client.RegisterAsync(Contacts);
            return client;
        }
    }
}
