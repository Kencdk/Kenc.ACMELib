namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Linq;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public sealed class RenewalTests : IDisposable
    {
        private readonly FakeAcmeServer server = new();
        private readonly RSA accountKey = RSA.Create(2048);

        public void Dispose()
        {
            server.Dispose();
            accountKey.Dispose();
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void CreatesTheIdentifierOfTheRfc9773Example(bool includeIssuer)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var issuer = new X500DistinguishedName("CN=" + new string('a', 60) + ",O=" + new string('b', 60));
            var request = new CertificateRequest("CN=example.test", key, HashAlgorithmName.SHA256);
            var keyIdentifier = Convert.FromHexString("69885B6B87464041E1B37B847BA0AE2CDE01C8D4");
            request.CertificateExtensions.Add(includeIssuer
                ? X509AuthorityKeyIdentifierExtension.Create(keyIdentifier, issuer, new byte[] { 1 })
                : X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier(keyIdentifier));
            using X509Certificate2 certificate = request.Create(
                issuer, X509SignatureGenerator.CreateForECDsa(key), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1), Convert.FromHexString("0087654321"));

            AcmeCertificateId.Create(certificate).Should().Be("aYhba4dGQEHhs3uEe6CuLN4ByNQ.AIdlQyE");
        }

        [TestMethod]
        public void RejectsCertificatesWithoutAnAuthorityKeyIdentifier()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using X509Certificate2 certificate = new CertificateRequest("CN=example.test", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));

            Action action = () => AcmeCertificateId.Create(certificate);

            action.Should().Throw<ArgumentException>();
        }

        [TestMethod]
        public async Task RenewsACertificateAtTheSuggestedTime()
        {
            ACMEClient client = OrderFlowTests.CreateClient(server, accountKey);
            await client.RegisterAsync(["mailto:test@example.test"]);
            Order order = await client.OrderAsync([OrderFlowTests.Dns("example.test")]);
            order = await client.RequestCertificateAsync(order, accountKey);
            using X509Certificate2 certificate = await client.GetCertificateAsync(order);

            RenewalInfo renewalInfo = await client.GetRenewalInfoAsync(certificate);
            await client.OrderAsync([OrderFlowTests.Dns("example.test")], new AcmeOrderOptions { Profile = "shortlived", Replaces = AcmeCertificateId.Create(certificate) });

            renewalInfo.RetryAfter.Should().Be(TimeSpan.FromHours(6));
            renewalInfo.ExplanationUrl.Should().Be(new Uri("https://acme.test/why"));
            renewalInfo.SuggestedWindow.PickRenewalTime().Should().BeOnOrAfter(renewalInfo.SuggestedWindow.Start).And.BeOnOrBefore(renewalInfo.SuggestedWindow.End);
            server.Requests.Should().ContainSingle(x => x.Method == HttpMethod.Get && x.Path == "/renewal-info/" + AcmeCertificateId.Create(certificate));

            RecordedRequest renewal = server.Requests.Last(x => x.Path == "/new-order");
            ((string)renewal.PayloadJson["profile"]).Should().Be("shortlived");
            ((string)renewal.PayloadJson["replaces"]).Should().Be(AcmeCertificateId.Create(certificate));
        }

        [TestMethod]
        public async Task RejectsProfilesTheServerDoesNotOffer()
        {
            ACMEClient client = OrderFlowTests.CreateClient(server, accountKey);

            Func<Task> action = () => client.OrderAsync([OrderFlowTests.Dns("example.test")], new AcmeOrderOptions { Profile = "unknown" });

            await action.Should().ThrowAsync<ArgumentException>();
        }

        [TestMethod]
        public async Task PlainOrdersLeaveOutTheExtensions()
        {
            ACMEClient client = OrderFlowTests.CreateClient(server, accountKey);
            await client.RegisterAsync(["mailto:test@example.test"]);

            await client.OrderAsync([OrderFlowTests.Dns("example.test")], default);

            server.Single("new-order").PayloadJson.Select(x => x.Key).Should().Equal("identifiers");
        }
    }
}
