namespace CloudflareIntegration
{
    using System;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using Kenc.ACMELib.Examples.Shared;

    /// <summary>
    /// Loads the ACME account key, or generates and stores a new one.
    /// </summary>
    internal static class AccountKey
    {
        private const string DefaultPath = "acmekey.key";

        public static AsymmetricAlgorithm LoadOrCreate(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                Program.LogLine("Generating new P-256 key for ACME.");
                if (File.Exists(DefaultPath))
                {
                    var result = ConsoleInput.Prompt($"WARNING - {DefaultPath} already exists - do you wish to overwrite?", ConsoleInput.CombinedPromptAnswers);
                    if (!ConsoleInput.PositivePromptAnswers.Contains(result, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new OperationCanceledException("User aborted");
                    }
                }

                var newKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                File.WriteAllText(DefaultPath, newKey.ExportPkcs8PrivateKeyPem());
                return newKey;
            }

            var storedKey = File.ReadAllText(path);
            return storedKey.StartsWith("-----BEGIN", StringComparison.Ordinal) ? LoadPem(storedKey) : LoadRsaBlob(storedKey);
        }

        private static ECDsa LoadPem(string pem)
        {
            var key = ECDsa.Create();
            key.ImportFromPem(pem);
            return key;
        }

        /// <summary>
        /// Reads the format of earlier versions of this example, so their accounts stay usable.
        /// </summary>
        private static RSA LoadRsaBlob(string base64)
        {
            using var provider = new RSACryptoServiceProvider();
            provider.ImportCspBlob(Convert.FromBase64String(base64));
            return RSA.Create(provider.ExportParameters(true));
        }
    }
}
