namespace Kenc.ACMELib
{
    using System;
    using System.Diagnostics;
    using System.Net.Http;
    using Kenc.ACMELib.Exceptions;

    /// <summary>
    /// Names to subscribe to for traces and metrics, for example with OpenTelemetry's <c>AddSource</c> and <c>AddMeter</c>.
    /// </summary>
    /// <remarks>
    /// Requests are not traced here, <see cref="HttpClient"/> does that through its own <c>System.Net.Http</c> source and meter.
    /// Keys, tokens, nonces, contacts and server supplied error details are never recorded.
    /// </remarks>
    public static class AcmeTelemetry
    {
        /// <summary>Name of the <see cref="ActivitySource"/> with a span per ACME operation.</summary>
        public const string ActivitySourceName = "Kenc.ACMELib";

        /// <summary>Name of the meter with operation durations and nonce rejections.</summary>
        public const string MeterName = "Kenc.ACMELib";

        internal const string OperationTag = "acme.operation";
        internal const string ServerAddressTag = "server.address";
        internal const string ErrorTypeTag = "error.type";

        internal static readonly string? Version = typeof(AcmeTelemetry).Assembly.GetName().Version?.ToString();

        internal static readonly ActivitySource Source = new(ActivitySourceName, Version);

        /// <summary>
        /// Maps an exception to a value with a bounded number of variations, as metrics require.
        /// </summary>
        internal static string GetErrorType(Exception exception)
        {
            return exception switch
            {
                ACMEException acme when acme.GetType() == typeof(ACMEException) => "_OTHER",
                ACMEException { Descriptor: string descriptor } => descriptor[(descriptor.LastIndexOf(':') + 1)..],
                _ => exception.GetType().FullName!,
            };
        }
    }
}
