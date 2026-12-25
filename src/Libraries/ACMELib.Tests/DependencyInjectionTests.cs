namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Hosting;
    using Microsoft.Extensions.Options;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using Moq;

    [TestClass]
    public class DependencyInjectionTests
    {
        private static readonly string[] Contacts = ["mailto:test@example.test"];

        [TestMethod]
        public async Task ResolvesAWorkingSingleton()
        {
            using var server = new FakeAcmeServer();
            using var key = RSA.Create(2048);
            await using ServiceProvider provider = Build(services => services
                .AddAcmeClient(options => (options.DirectoryUri, options.AccountKey) = (server.DirectoryUri, key))
                .ConfigurePrimaryHttpMessageHandler(() => server));

            IACMEClient client = provider.GetRequiredService<IACMEClient>();
            await client.RegisterAsync(Contacts);

            provider.GetRequiredService<IACMEClient>().Should().BeSameAs(client);
            server.Single("new-acct").UserAgent.Should().StartWith("Kenc.ACMELib.ACMEClient/");
        }

        [TestMethod]
        public async Task KeyedClientsUseTheirOwnServer()
        {
            using var first = new FakeAcmeServer("/first/");
            using var second = new FakeAcmeServer("/second/");
            using var key = RSA.Create(2048);
            await using ServiceProvider provider = Build(services =>
            {
                services.AddKeyedAcmeClient("first", x => (x.DirectoryUri, x.AccountKey) = (first.DirectoryUri, key)).ConfigurePrimaryHttpMessageHandler(() => first);
                services.AddKeyedAcmeClient("second", x => (x.DirectoryUri, x.AccountKey) = (second.DirectoryUri, key)).ConfigurePrimaryHttpMessageHandler(() => second);
            });

            await provider.GetRequiredKeyedService<IACMEClient>("second").RegisterAsync(Contacts);

            first.Requests.Should().BeEmpty();
            second.Requests.Should().NotBeEmpty();
        }

        [TestMethod]
        public async Task RejectsIncompleteOptionsAtStartup()
        {
            HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
            builder.Services.AddAcmeClient(_ => { });
            using IHost host = builder.Build();

            Func<Task> start = () => host.StartAsync();

            (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Failures.Should().HaveCount(2);
        }

        [TestMethod]
        public async Task CreatesAnHttpClientPerRequest()
        {
            using var server = new FakeAcmeServer();
            using var key = RSA.Create(2048);
            var factory = new Mock<IHttpClientFactory>();
            factory.Setup(x => x.CreateClient("ACME")).Returns(() => new HttpClient(server, disposeHandler: false));

            await new ACMEClient(server.DirectoryUri, key, factory.Object).RegisterAsync(Contacts);

            factory.Verify(x => x.CreateClient("ACME"), Times.Exactly(server.Requests.Count));
        }

        [TestMethod]
        public async Task LeavesTheCallersHttpClientUntouched()
        {
            using var server = new FakeAcmeServer();
            using var key = RSA.Create(2048);
            using var httpClient = new HttpClient(server, disposeHandler: false);

            await new ACMEClient(server.DirectoryUri, key, httpClient).RegisterAsync(Contacts);

            httpClient.DefaultRequestHeaders.UserAgent.Should().BeEmpty();
        }

        private static ServiceProvider Build(Action<IServiceCollection> configure)
        {
            var services = new ServiceCollection();
            configure(services);
            return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        }
    }
}
