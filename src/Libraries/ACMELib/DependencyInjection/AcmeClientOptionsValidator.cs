namespace Kenc.ACMELib
{
    using System.Collections.Generic;
    using System.Security.Cryptography;
    using Microsoft.Extensions.Options;

    internal sealed class AcmeClientOptionsValidator : IValidateOptions<AcmeClientOptions>
    {
        public ValidateOptionsResult Validate(string? name, AcmeClientOptions options)
        {
            var failures = new List<string>();
            if (options.DirectoryUri == null || !options.DirectoryUri.IsAbsoluteUri)
            {
                failures.Add($"{nameof(AcmeClientOptions)}.{nameof(AcmeClientOptions.DirectoryUri)} must be an absolute url.");
            }

            if (options.AccountKey is not (RSA or ECDsa))
            {
                failures.Add($"{nameof(AcmeClientOptions)}.{nameof(AcmeClientOptions.AccountKey)} must be an RSA or ECDSA key.");
            }

            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
