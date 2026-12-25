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

        public static RSA LoadOrCreate(string path)
        {
            using var provider = new RSACryptoServiceProvider(2048);
            if (string.IsNullOrEmpty(path))
            {
                Program.LogLine("Generating new key for ACME.");
                if (File.Exists(DefaultPath))
                {
                    var result = ConsoleInput.Prompt($"WARNING - {DefaultPath} already exists - do you wish to overwrite?", ConsoleInput.CombinedPromptAnswers);
                    if (!ConsoleInput.PositivePromptAnswers.Contains(result, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new OperationCanceledException("User aborted");
                    }
                }

                File.WriteAllText(DefaultPath, Convert.ToBase64String(provider.ExportCspBlob(true)));
            }
            else
            {
                provider.ImportCspBlob(Convert.FromBase64String(File.ReadAllText(path)));
            }

            return RSA.Create(provider.ExportParameters(true));
        }
    }
}
