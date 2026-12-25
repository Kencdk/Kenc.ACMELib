namespace Kenc.ACMELib.ACMEObjects
{
    /// <summary>
    /// Optional settings for new orders.
    /// </summary>
    public class AcmeOrderOptions
    {
        /// <summary>
        /// Certificate profile to request, one of the names in <see cref="ACMEResponses.DirectoryMeta.Profiles"/>.
        /// Leave empty for the default of the certificate authority.
        /// </summary>
        public string? Profile { get; set; }

        /// <summary>
        /// Identifier of the certificate being renewed, see <see cref="AcmeCertificateId.Create"/>.
        /// Certificate authorities can exempt renewals from rate limits.
        /// </summary>
        public string? Replaces { get; set; }
    }
}
