namespace Kenc.ACMELib.Exceptions
{
    using System;

    /// <summary>
    /// Base class for all exceptions from the ACME protocol.
    /// </summary>
    public class ACMEException : Exception
    {
        public int Status
        {
            get;
            private set;
        }

        /// <summary>
        /// Delay the server asked for before trying again, typically sent when rate limited.
        /// </summary>
        public TimeSpan? RetryAfter
        {
            get;
            internal set;
        }

        public string? Descriptor
        {
            get;
            private set;
        }

        public ACMEException(int status, string? detail, string? descriptor = default) : base(detail)
        {
            Status = status;
            if (string.IsNullOrEmpty(descriptor))
            {
                Type type = GetType();
                var acmeAttributes = type.GetCustomAttributes(typeof(ACMEExceptionAttribute), true);
                if (acmeAttributes != null && acmeAttributes.Length > 0)
                {
                    Descriptor = ((ACMEExceptionAttribute)acmeAttributes[0]).Descriptor;
                }
            }
            else
            {
                Descriptor = descriptor;
            }
        }
    }
}