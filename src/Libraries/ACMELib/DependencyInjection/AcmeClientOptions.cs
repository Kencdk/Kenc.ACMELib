namespace Kenc.ACMELib
{
    using System;
    using System.Security.Cryptography;

    /// <summary>
    /// Settings for clients registered with <c>AddAcmeClient</c>.
    /// </summary>
    public class AcmeClientOptions
    {
        /// <summary>
        /// Directory url of the certificate authority, such as <see cref="ACMEEnvironment.ProductionV2"/>.
        /// </summary>
        public Uri? DirectoryUri { get; set; }

        /// <summary>
        /// RSA key, or ECDSA key on the P-256, P-384 or P-521 curve, identifying the ACME account. The caller owns the key, it must outlive the client.
        /// </summary>
        public AsymmetricAlgorithm? AccountKey { get; set; }
    }
}
