namespace Kenc.ACMELib
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Diagnostics.Metrics;

    internal sealed class AcmeMetrics
    {
        private static readonly Lazy<AcmeMetrics> LazyShared = new(() => new AcmeMetrics(new Meter(AcmeTelemetry.MeterName, AcmeTelemetry.Version)));

        private readonly Histogram<double> operationDuration;
        private readonly Counter<long> nonceRejections;

        public AcmeMetrics(IMeterFactory meterFactory) : this(meterFactory.Create(AcmeTelemetry.MeterName, AcmeTelemetry.Version))
        {
        }

        private AcmeMetrics(Meter meter)
        {
            operationDuration = meter.CreateHistogram(
                "acme.client.operation.duration",
                unit: "s",
                description: "Duration of ACME operations, including nonce retries.",
                tags: null,
                advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60] });
            nonceRejections = meter.CreateCounter<long>(
                "acme.client.nonce.rejections",
                unit: "{rejection}",
                description: "Requests rejected by the server because of an expired or unknown nonce.");
        }

        /// <summary>
        /// Instruments for clients created without dependency injection.
        /// </summary>
        public static AcmeMetrics Shared => LazyShared.Value;

        public void RecordOperation(string operation, string serverAddress, double seconds, string? errorType)
        {
            if (!operationDuration.Enabled)
            {
                return;
            }

            var tags = new TagList
            {
                { AcmeTelemetry.OperationTag, operation },
                { AcmeTelemetry.ServerAddressTag, serverAddress },
            };
            if (errorType != null)
            {
                tags.Add(AcmeTelemetry.ErrorTypeTag, errorType);
            }

            operationDuration.Record(seconds, tags);
        }

        public void RecordNonceRejection(string serverAddress)
        {
            nonceRejections.Add(1, new KeyValuePair<string, object?>(AcmeTelemetry.ServerAddressTag, serverAddress));
        }
    }
}
