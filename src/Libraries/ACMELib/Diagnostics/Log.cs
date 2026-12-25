namespace Kenc.ACMELib
{
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Event ids are part of the public contract, never reuse or renumber them.
    /// </summary>
    internal static partial class Log
    {
        [LoggerMessage(EventId = 1, EventName = "OperationCompleted", Level = LogLevel.Debug, Message = "ACME operation {Operation} against {ServerAddress} completed in {ElapsedSeconds:0.000}s")]
        public static partial void OperationCompleted(ILogger logger, string operation, string serverAddress, double elapsedSeconds);

        // Debug, as the caller receives the exception and decides how severe it is.
        [LoggerMessage(EventId = 2, EventName = "OperationFailed", Level = LogLevel.Debug, Message = "ACME operation {Operation} against {ServerAddress} failed with {ErrorType}")]
        public static partial void OperationFailed(ILogger logger, string operation, string serverAddress, string errorType);

        [LoggerMessage(EventId = 3, EventName = "NonceRejected", Level = LogLevel.Information, Message = "{ServerAddress} rejected the nonce, signing the request again (retry {Retry} of {MaxRetries})")]
        public static partial void NonceRejected(ILogger logger, string serverAddress, int retry, int maxRetries);
    }
}
