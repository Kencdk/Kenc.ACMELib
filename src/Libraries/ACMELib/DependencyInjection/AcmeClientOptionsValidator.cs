namespace Kenc.ACMELib
{
    using System.Collections.Generic;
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

            if (options.AccountKey == null)
            {
                failures.Add($"{nameof(AcmeClientOptions)}.{nameof(AcmeClientOptions.AccountKey)} is required.");
            }

            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
