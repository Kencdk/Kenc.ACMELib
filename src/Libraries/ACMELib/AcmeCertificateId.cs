namespace Kenc.ACMELib
{
    using System;
    using System.Linq;
    using System.Security.Cryptography.X509Certificates;

    /// <summary>
    /// Certificate identifiers of RFC 9773, used to look up renewal information and to mark certificates as replaced.
    /// </summary>
    public static class AcmeCertificateId
    {
        private const string AuthorityKeyIdentifierOid = "2.5.29.35";

        /// <summary>
        /// Creates the identifier from the authority key identifier and serial number.
        /// </summary>
        /// <param name="certificate">Certificate issued by an ACME server.</param>
        /// <returns>An identifier for <see cref="ACMEObjects.AcmeOrderOptions.Replaces"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when the certificate has no authority key identifier.</exception>
        public static string Create(X509Certificate2 certificate)
        {
            if (certificate == null)
            {
                throw new ArgumentNullException(nameof(certificate));
            }

            X509Extension? extension = certificate.Extensions.Cast<X509Extension>().FirstOrDefault(x => x.Oid?.Value == AuthorityKeyIdentifierOid);
            var keyIdentifier = (extension == null ? null : ReadKeyIdentifier(extension.RawData))
                ?? throw new ArgumentException("The certificate has no authority key identifier.", nameof(certificate));

            // .NET returns the serial number in little endian order.
            var serialNumber = certificate.GetSerialNumber();
            Array.Reverse(serialNumber);
            return $"{Utilities.Base64UrlEncoded(keyIdentifier)}.{Utilities.Base64UrlEncoded(serialNumber)}";
        }

        /// <summary>
        /// Reads AuthorityKeyIdentifier ::= SEQUENCE { keyIdentifier [0] OPTIONAL, ... }, returns null if it is absent or malformed.
        /// </summary>
        private static byte[]? ReadKeyIdentifier(byte[] extension)
        {
            // netstandard2.1 has no ASN.1 reader. Issuer names after the key identifier can force a long form sequence length.
            ReadOnlySpan<byte> data = extension;
            if (data.Length < 2 || data[0] != 0x30)
            {
                return null;
            }

            data = data[(data[1] < 0x80 ? 2 : Math.Min(data.Length, 2 + (data[1] & 0x7F)))..];
            return data.Length >= 2 && data[0] == 0x80 && data[1] < 0x80 && data.Length >= 2 + data[1]
                ? data.Slice(2, data[1]).ToArray()
                : null;
        }
    }
}
