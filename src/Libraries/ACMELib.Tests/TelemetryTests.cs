namespace Kenc.ACMELibCore.Tests
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Diagnostics.Metrics;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Threading.Tasks;
    using FluentAssertions;
    using Kenc.ACMELib;
    using Kenc.ACMELib.Exceptions.API;
    using Kenc.ACMELibCore.Tests.Mocks;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    [TestClass]
    public sealed class TelemetryTests : IDisposable
    {
        private readonly FakeAcmeServer server = new();
        private readonly RSA accountKey = RSA.Create(2048);
        private readonly ServiceProvider provider;
        private readonly ConcurrentQueue<Activity> activities = [];
        private readonly ConcurrentQueue<(string Name, double Value, Dictionary<string, object> Tags)> measurements = [];
        private readonly ActivityListener activityListener;
        private readonly MeterListener meterListener = new();
        private readonly Activity root = new("test");

        public TelemetryTests()
        {
            var services = new ServiceCollection();
            services.AddAcmeClient(x => (x.DirectoryUri, x.AccountKey) = (server.DirectoryUri, accountKey)).ConfigurePrimaryHttpMessageHandler(() => server);
            provider = services.BuildServiceProvider();

            // tests run in parallel: only collect activities of this test's trace and instruments of its meter factory.
            root.Start();
            activityListener = new ActivityListener
            {
                ShouldListenTo = source => source.Name == AcmeTelemetry.ActivitySourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = activity =>
                {
                    if (activity.TraceId == root.TraceId)
                    {
                        activities.Enqueue(activity);
                    }
                },
            };
            ActivitySource.AddActivityListener(activityListener);

            IMeterFactory meterFactory = provider.GetRequiredService<IMeterFactory>();
            meterListener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == AcmeTelemetry.MeterName && instrument.Meter.Scope == meterFactory)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => measurements.Enqueue((instrument.Name, value, new(tags.ToArray()))));
            meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => measurements.Enqueue((instrument.Name, value, new(tags.ToArray()))));
            meterListener.Start();
        }

        private IACMEClient Client => provider.GetRequiredService<IACMEClient>();

        public void Dispose()
        {
            root.Dispose();
            activityListener.Dispose();
            meterListener.Dispose();
            provider.Dispose();
            server.Dispose();
            accountKey.Dispose();
        }

        [TestMethod]
        public async Task RecordsASpanAndDurationPerOperation()
        {
            await Client.RegisterAsync(["mailto:test@example.test"]);

            Activity register = activities.Single(x => x.OperationName == "acme create_account");
            register.Kind.Should().Be(ActivityKind.Internal);
            register.Status.Should().Be(ActivityStatusCode.Unset);
            register.GetTagItem("server.address").Should().Be("acme.test");
            activities.Single(x => x.OperationName == "acme get_directory").ParentSpanId.Should().Be(register.SpanId);

            (string _, var seconds, Dictionary<string, object> tags) = measurements.Single(x => x.Name == "acme.client.operation.duration" && (string)x.Tags["acme.operation"] == "create_account");
            seconds.Should().BeInRange(0, 30);
            tags.Keys.Should().BeEquivalentTo("acme.operation", "server.address");
        }

        [TestMethod]
        public async Task RecordsFailuresWithTheAcmeErrorType()
        {
            await Client.Invoking(x => x.GetAccountAsync()).Should().ThrowAsync<AccountDoesNotExistException>();

            Activity activity = activities.Single(x => x.OperationName == "acme get_account");
            activity.Status.Should().Be(ActivityStatusCode.Error);
            activity.StatusDescription.Should().BeNull();
            activity.GetTagItem("error.type").Should().Be("accountdoesnotexist");
            measurements.Should().Contain(x => x.Tags.ContainsKey("error.type") && (string)x.Tags["error.type"] == "accountdoesnotexist");
        }

        [TestMethod]
        public async Task CountsNonceRejections()
        {
            server.BadNonceResponses = 2;

            await Client.RegisterAsync(["mailto:test@example.test"]);

            measurements.Where(x => x.Name == "acme.client.nonce.rejections").Sum(x => x.Value).Should().Be(2);
        }

        [TestMethod]
        public async Task DoesNotRecordContactsOrDomains()
        {
            await Client.RegisterAsync(["mailto:secret@example.test"]);
            await Client.OrderAsync([OrderFlowTests.Dns("private.example.test")]);

            IEnumerable<string> recorded = activities.SelectMany(x => x.TagObjects.Select(tag => $"{tag.Value}").Append(x.DisplayName))
                .Concat(measurements.SelectMany(x => x.Tags.Values.Select(value => $"{value}")));
            recorded.Should().NotContainMatch("*example.test*");
        }
    }
}
