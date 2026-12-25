namespace Microsoft.Extensions.DependencyInjection
{
    using System;
    using System.Net.Http;
    using Kenc.ACMELib;
    using Microsoft.Extensions.DependencyInjection.Extensions;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Options;

    /// <summary>
    /// Registers <see cref="IACMEClient"/> in a service collection.
    /// </summary>
    public static class AcmeServiceCollectionExtensions
    {
        /// <summary>
        /// Registers a singleton <see cref="IACMEClient"/>. Options are validated when the host starts.
        /// </summary>
        /// <param name="services">Target service collection.</param>
        /// <param name="configure">Configures the certificate authority and account key.</param>
        /// <returns>
        /// A builder for the underlying <see cref="HttpClient"/>. Handlers must not retry POST requests:
        /// they are signed for a single use, and the client replaces rejected nonces itself.
        /// </returns>
        public static IHttpClientBuilder AddAcmeClient(this IServiceCollection services, Action<AcmeClientOptions> configure)
        {
            IHttpClientBuilder builder = AddCore(services, Options.DefaultName, ACMEClient.HttpClientName, configure);
            services.TryAddSingleton<IACMEClient>(provider => Create(provider, Options.DefaultName, ACMEClient.HttpClientName));
            return builder;
        }

        /// <summary>
        /// Registers a keyed singleton <see cref="IACMEClient"/>, for applications using several certificate authorities or accounts.
        /// </summary>
        /// <param name="services">Target service collection.</param>
        /// <param name="serviceKey">Key to resolve the client with.</param>
        /// <param name="configure">Configures the certificate authority and account key.</param>
        /// <returns><inheritdoc cref="AddAcmeClient" path="/returns"/></returns>
        public static IHttpClientBuilder AddKeyedAcmeClient(this IServiceCollection services, string serviceKey, Action<AcmeClientOptions> configure)
        {
            if (string.IsNullOrEmpty(serviceKey))
            {
                throw new ArgumentException("A service key is required.", nameof(serviceKey));
            }

            var httpClientName = $"{ACMEClient.HttpClientName}:{serviceKey}";
            IHttpClientBuilder builder = AddCore(services, serviceKey, httpClientName, configure);
            services.TryAddKeyedSingleton<IACMEClient>(serviceKey, (provider, _) => Create(provider, serviceKey, httpClientName));
            return builder;
        }

        private static IHttpClientBuilder AddCore(IServiceCollection services, string optionsName, string httpClientName, Action<AcmeClientOptions> configure)
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (configure == null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AcmeClientOptions>, AcmeClientOptionsValidator>());
            services.AddOptions<AcmeClientOptions>(optionsName).Configure(configure).ValidateOnStart();
            services.AddLogging();
            services.AddMetrics();
            services.TryAddSingleton<AcmeMetrics>();
            return services.AddHttpClient(httpClientName);
        }

        private static ACMEClient Create(IServiceProvider provider, string optionsName, string httpClientName)
        {
            AcmeClientOptions options = provider.GetRequiredService<IOptionsMonitor<AcmeClientOptions>>().Get(optionsName);
            IHttpClientFactory httpClientFactory = provider.GetRequiredService<IHttpClientFactory>();
            return new ACMEClient(
                options.DirectoryUri!,
                options.AccountKey!,
                () => httpClientFactory.CreateClient(httpClientName),
                provider.GetRequiredService<ILogger<ACMEClient>>(),
                provider.GetRequiredService<AcmeMetrics>());
        }
    }
}
