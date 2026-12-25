namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.Exceptions.API;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.Extensions.Time.Testing;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;

    [TestClass]
    public class PollingTests
    {
        private static readonly Uri AuthorizationUri = new("https://acme.test/authz/1");

        [TestMethod]
        public async Task DownloadsTheFullChainOnceTheOrderIsProcessed()
        {
            using var server = new FakeAcmeServer { ProcessingResponses = 2 };
            using var accountKey = RSA.Create(2048);
            using var certificateKey = RSA.Create(2048);
            ACMEClient client = OrderFlowTests.CreateClient(server, accountKey);
            await client.RegisterAsync(["mailto:test@example.test"]);
            Order order = await client.OrderAsync([OrderFlowTests.Dns("example.test")]);
            order = await client.RequestCertificateAsync(order, certificateKey);
            order.Status.Should().Be(ACMEStatus.Processing);

            order = await client.WaitForOrderAsync(order, TimeSpan.FromHours(1), new FakeTimeProvider().AdvancingOnDelay());
            X509Certificate2Collection chain = await client.GetCertificateChainAsync(order);

            chain.Should().HaveCount(2);
            chain[0].Subject.Should().Be("CN=example.test");
            chain[1].Subject.Should().Be("CN=Fake ACME CA");
        }

        [TestMethod]
        public async Task WaitsForTheDelayRequestedByTheServer()
        {
            var time = new FakeTimeProvider();
            var client = new Mock<IACMEClient>();
            client.SetupSequence(x => x.GetAuthorizationChallengeAsync(AuthorizationUri, default))
                .ReturnsAsync(new AuthorizationChallengeResponse { Status = ACMEStatus.Pending, RetryAfter = TimeSpan.FromSeconds(30) })
                .ReturnsAsync(new AuthorizationChallengeResponse { Status = ACMEStatus.Valid });

            Task<AuthorizationChallengeResponse> waiting = client.Object.WaitForAuthorizationAsync(AuthorizationUri, TimeSpan.FromMinutes(1), time);
            time.Advance(TimeSpan.FromSeconds(29));
            waiting.IsCompleted.Should().BeFalse();
            time.Advance(TimeSpan.FromSeconds(1));

            (await waiting).Status.Should().Be(ACMEStatus.Valid);
        }

        [TestMethod]
        public async Task TimesOutWhenTheServerNeverFinishes()
        {
            var client = new Mock<IACMEClient>();
            client.Setup(x => x.GetAuthorizationChallengeAsync(AuthorizationUri, default))
                .ReturnsAsync(new AuthorizationChallengeResponse { Status = ACMEStatus.Pending });

            Func<Task> action = () => client.Object.WaitForAuthorizationAsync(AuthorizationUri, TimeSpan.FromMinutes(1), new FakeTimeProvider().AdvancingOnDelay());

            await action.Should().ThrowAsync<TimeoutException>();
            client.Verify(x => x.GetAuthorizationChallengeAsync(AuthorizationUri, default), Times.AtLeast(5));
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task ExposesRetryAfterWhenRateLimited(bool asDate)
        {
            using var server = new FakeAcmeServer();
            using var accountKey = RSA.Create(2048);
            server.Intercept = _ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("""{"type":"urn:ietf:params:acme:error:rateLimited","detail":"slow down","status":429}""", new MediaTypeHeaderValue("application/problem+json")),
                };
                response.Headers.RetryAfter = asDate ? new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(10)) : new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
                return response;
            };

            Func<Task> action = () => OrderFlowTests.CreateClient(server, accountKey).GetDirectoryAsync();

            (await action.Should().ThrowAsync<RateLimitedException>()).Which.RetryAfter.Should().BeCloseTo(TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30));
        }
    }
}
