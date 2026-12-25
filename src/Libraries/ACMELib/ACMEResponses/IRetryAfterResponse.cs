namespace Kenc.ACMELib.ACMEResponses
{
    using System;

    /// <summary>
    /// Describes responses the server can ask to delay polling of.
    /// </summary>
    internal interface IRetryAfterResponse
    {
        TimeSpan? RetryAfter { get; set; }
    }
}
