namespace Kenc.ACMELib
{
    using System;
    using System.Security.Cryptography.X509Certificates;

    internal static class CertificateParser
    {
        private const string Header = "-----BEGIN CERTIFICATE-----";
        private const string Footer = "-----END CERTIFICATE-----";

        /// <summary>
        /// Reads every certificate of an application/pem-certificate-chain body, in the order they are sent.
        /// </summary>
        public static X509Certificate2Collection ParseChain(string pem)
        {
            // netstandard2.1 has no PEM reader.
            var certificates = new X509Certificate2Collection();
            var position = 0;
            while ((position = pem.IndexOf(Header, position, StringComparison.Ordinal)) >= 0)
            {
                position += Header.Length;
                var end = pem.IndexOf(Footer, position, StringComparison.Ordinal);
                if (end < 0)
                {
                    throw new FormatException("The certificate chain is truncated.");
                }

                certificates.Add(Load(Convert.FromBase64String(pem[position..end])));
                position = end + Footer.Length;
            }

            return certificates;
        }

        private static X509Certificate2 Load(byte[] der)
        {
#if NET10_0_OR_GREATER
            return X509CertificateLoader.LoadCertificate(der);
#else
            return new X509Certificate2(der);
#endif
        }
    }
}
