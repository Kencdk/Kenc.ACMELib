namespace Kenc.ACMELib
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization.Metadata;
    using System.Threading;
    using System.Threading.Tasks;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.Exceptions;
    using Kenc.ACMELib.Exceptions.API;
    using Kenc.ACMELib.JsonWebSignature;
    using Microsoft.Extensions.Logging;
    using Microsoft.Extensions.Logging.Abstractions;

    /// <summary>
    /// Implementation of an ACME client.
    /// Following https://www.rfc-editor.org/rfc/rfc8555
    /// </summary>
    public class ACMEClient : IACMEClient
    {
        internal const string HttpClientName = "ACME";

        private const string ApplicationJoseAndJson = "application/jose+json";
        private const string ApplicationProblemJsonMime = "application/problem+json";

        private const string EmptyJsonObject = "{}";
        private const string PostAsGet = "";
        private const int MaxBadNonceRetries = 3;
        private const int MaxStoredNonces = 100;

        // X.520 upper bound for a common name.
        private const int MaxCommonNameLength = 64;

        private static readonly string UserAgent = CreateUserAgent();

        private readonly Func<HttpClient> createHttpClient;
        private readonly Uri endpoint;
        private readonly Jws jws;
        private readonly ILogger logger;
        private readonly AcmeMetrics metrics;
        private readonly ConcurrentStack<string> nonces = new();

        public ACMEDirectory? Directory { get; private set; }

        internal int StoredNonceCount => nonces.Count;

        /// <summary>
        /// Initializes a new instance of the <see cref="ACMEClient"/> class.
        /// </summary>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="rsaKey">Encryption key for account.</param>
        /// <param name="httpClient">An instance of a <see cref="HttpClient"/> for API requests.</param>
        public ACMEClient(Uri endpoint, RSA rsaKey, HttpClient httpClient) : this(endpoint, rsaKey, httpClient, NullLogger<ACMEClient>.Instance)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ACMEClient"/> class.
        /// </summary>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="rsaKey">Encryption key for account.</param>
        /// <param name="httpClient">An instance of a <see cref="HttpClient"/> for API requests.</param>
        /// <param name="logger">Receives diagnostic messages.</param>
        public ACMEClient(Uri endpoint, RSA rsaKey, HttpClient httpClient, ILogger<ACMEClient> logger) : this(endpoint, rsaKey, () => httpClient, logger, AcmeMetrics.Shared)
        {
            _ = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ACMEClient"/> class.
        /// </summary>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="rsaKey">Encryption key for account.</param>
        /// <param name="httpClientFactory">Intance of <see cref="IHttpClientFactory"/> to create an instance of <see cref="HttpClient"/></param>
        public ACMEClient(Uri endpoint, RSA rsaKey, IHttpClientFactory httpClientFactory) : this(endpoint, rsaKey, () => httpClientFactory.CreateClient(HttpClientName), NullLogger<ACMEClient>.Instance, AcmeMetrics.Shared)
        {
            _ = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ACMEClient"/> class.
        /// </summary>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="ecdsaKey">Account key on the P-256, P-384 or P-521 curve.</param>
        /// <param name="httpClient">An instance of a <see cref="HttpClient"/> for API requests.</param>
        /// <param name="logger">Receives diagnostic messages.</param>
        public ACMEClient(Uri endpoint, ECDsa ecdsaKey, HttpClient httpClient, ILogger<ACMEClient>? logger = null) : this(endpoint, ecdsaKey, () => httpClient, logger ?? NullLogger<ACMEClient>.Instance, AcmeMetrics.Shared)
        {
            _ = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        }

        /// <remarks>
        /// <paramref name="createHttpClient"/> is called for every request, so factories can rotate handlers during the lifetime of this instance.
        /// </remarks>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="accountKey">RSA or ECDSA key for the account.</param>
        /// <param name="createHttpClient">Provides the client to send a request with.</param>
        /// <param name="logger">Receives diagnostic messages.</param>
        /// <param name="metrics">Instruments to record to.</param>
        internal ACMEClient(Uri endpoint, AsymmetricAlgorithm accountKey, Func<HttpClient> createHttpClient, ILogger<ACMEClient> logger, AcmeMetrics metrics)
        {
            this.endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
            this.createHttpClient = createHttpClient;
            this.metrics = metrics;
            jws = Jws.Create(accountKey);
        }

        /// <inheritdoc/>
        public Task<AuthorizationChallengeResponse> CompleteChallengeAsync(Uri uri, string token, string authorization, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("complete_challenge", () => RespondToChallengeAsync(uri, cancellationToken));
        }

        /// <inheritdoc/>
        public Task<Account> GetAccountAsync(CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("get_account", () => GetAccountCoreAsync(cancellationToken));
        }

        private async Task<Account> GetAccountCoreAsync(CancellationToken cancellationToken)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);
            var message = new NewAccountRequest { OnlyReturnExisting = true };

            return await PostAccountAsync(directory.NewAccount, message, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task<AuthorizationChallengeResponse> GetAuthorizationChallengeAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("get_authorization", () => GetAuthorizationChallengeCoreAsync(uri, cancellationToken));
        }

        private async Task<AuthorizationChallengeResponse> GetAuthorizationChallengeCoreAsync(Uri uri, CancellationToken cancellationToken)
        {
            AuthorizationChallengeResponse result = await PostAsGetAsync(uri, AcmeJsonContext.Default.AuthorizationChallengeResponse, cancellationToken).ConfigureAwait(false);

            if (result.Challenges != null)
            {
                // Not every challenge type has a token.
                foreach (AuthorizationChallenge challenge in result.Challenges.Where(x => x.Token != null))
                {
                    challenge.AuthorizationToken = challenge.Type == "dns-01" ? jws.GetDNSKeyAuthorization(challenge.Token) : jws.GetKeyAuthorization(challenge.Token);
                }
            }

            return result;
        }

        /// <inheritdoc/>
        public Task<X509Certificate2> GetCertificateAsync(Order order, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("get_certificate", () => GetCertificateCoreAsync(order, cancellationToken));
        }

        private async Task<X509Certificate2> GetCertificateCoreAsync(Order order, CancellationToken cancellationToken)
        {
            X509Certificate2Collection chain = await DownloadCertificateChainAsync(order, cancellationToken).ConfigureAwait(false);
            for (var i = 1; i < chain.Count; i++)
            {
                chain[i].Dispose();
            }

            return chain[0];
        }

        private async Task<X509Certificate2Collection> DownloadCertificateChainAsync(Order order, CancellationToken cancellationToken)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            if (order.Status != ACMEStatus.Valid)
            {
                throw new ArgumentOutOfRangeException($"{nameof(order)}.{nameof(order.Status)}", "Order status is not in valid range.");
            }

            Uri certificateUri = order.Certificate ?? throw new ArgumentException("Order has no certificate url.", nameof(order));
            using HttpResponseMessage response = await PostSignedAsync(certificateUri, PostAsGet, cancellationToken).ConfigureAwait(false);
            X509Certificate2Collection chain = CertificateParser.ParseChain(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            return chain.Count == 0 ? throw new InvalidServerResponseException("GetCertificate", certificateUri) : chain;
        }

        /// <inheritdoc/>
        public Task<X509Certificate2Collection> GetCertificateChainAsync(Order order, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("get_certificate", () => DownloadCertificateChainAsync(order, cancellationToken));
        }

        /// <inheritdoc/>
        public Task<ACMEDirectory> GetDirectoryAsync(CancellationToken token = default)
        {
            return ExecuteAsync("get_directory", () => GetDirectoryCoreAsync(token));
        }

        private async Task<ACMEDirectory> GetDirectoryCoreAsync(CancellationToken token)
        {
            ACMEDirectory directory = await RequestDirectoryAsync(token).ConfigureAwait(false);
            Directory = directory;
            return directory;
        }

        public Task<ACMEDirectory> InitializeAsync()
        {
            return InitializeAsync(CancellationToken.None);
        }

        /// <summary>
        /// Loads the directory and a first nonce.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token for the async requests.</param>
        /// <returns><see cref="ACMEDirectory"/></returns>
        public async Task<ACMEDirectory> InitializeAsync(CancellationToken cancellationToken)
        {
            ACMEDirectory directory = await GetDirectoryAsync(cancellationToken).ConfigureAwait(false);
            nonces.Push(await NewNonceAsync(cancellationToken).ConfigureAwait(false));
            return directory;
        }

        /// <inheritdoc/>
        public Task<AuthorizationChallengeResponse> NewAuthorizationAsync(string domain, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("create_authorization", () => NewAuthorizationCoreAsync(domain, cancellationToken));
        }

        private async Task<AuthorizationChallengeResponse> NewAuthorizationCoreAsync(string domain, CancellationToken cancellationToken)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);
            if (directory.NewAuthz == null)
            {
                throw new InvalidOperationException("Target CA doesn't support PreAuthorization requests.");
            }

            var request = new NewAuthorizationRequest { Identifier = new OrderIdentifier { Type = "dns", Value = domain } };

            return await PostAsync(directory.NewAuthz, request, AcmeJsonContext.Default.NewAuthorizationRequest, AcmeJsonContext.Default.AuthorizationChallengeResponse, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task<Order> OrderAsync(IEnumerable<OrderIdentifier> identifiers, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("create_order", () => OrderCoreAsync(identifiers, new AcmeOrderOptions(), cancellationToken));
        }

        /// <inheritdoc/>
        public Task<Order> OrderAsync(IEnumerable<OrderIdentifier> identifiers, AcmeOrderOptions options, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("create_order", () => OrderCoreAsync(identifiers, options, cancellationToken));
        }

        private async Task<Order> OrderCoreAsync(IEnumerable<OrderIdentifier> identifiers, AcmeOrderOptions options, CancellationToken cancellationToken)
        {
            _ = options ?? throw new ArgumentNullException(nameof(options));

            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);
            if (options.Profile != null && directory.Meta?.Profiles?.ContainsKey(options.Profile) != true)
            {
                throw new ArgumentException($"Target CA doesn't offer the profile {options.Profile}.", nameof(options));
            }

            var message = new NewOrderRequest
            {
                Identifiers = identifiers.ToArray(),
                Profile = options.Profile,

                // Servers without renewal information can reject the unknown field.
                Replaces = directory.RenewalInfo == null ? null : options.Replaces,
            };

            return await PostAsync(directory.NewOrder, message, AcmeJsonContext.Default.NewOrderRequest, AcmeJsonContext.Default.Order, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task<RenewalInfo> GetRenewalInfoAsync(X509Certificate2 certificate, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("get_renewal_info", () => GetRenewalInfoCoreAsync(certificate, cancellationToken));
        }

        private async Task<RenewalInfo> GetRenewalInfoCoreAsync(X509Certificate2 certificate, CancellationToken cancellationToken)
        {
            var certificateId = AcmeCertificateId.Create(certificate);
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);
            if (directory.RenewalInfo == null)
            {
                throw new InvalidOperationException("Target CA doesn't support renewal information.");
            }

            // RFC 9773 requires this request to be unauthenticated.
            var uri = new Uri($"{directory.RenewalInfo.AbsoluteUri.TrimEnd('/')}/{certificateId}");
            using HttpResponseMessage response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken).ConfigureAwait(false);
            RenewalInfo result = await ReadAsync(response, uri, AcmeJsonContext.Default.RenewalInfo).ConfigureAwait(false);
            return result.SuggestedWindow == null ? throw new InvalidServerResponseException("GetRenewalInfo", uri) : result;
        }

        /// <inheritdoc/>
        public Task<Account> RegisterAsync(string[] contacts, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("create_account", () => RegisterCoreAsync(contacts, cancellationToken));
        }

        private async Task<Account> RegisterCoreAsync(string[] contacts, CancellationToken cancellationToken)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);
            var message = new NewAccountRequest
            {
                TermsOfServiceAgreed = true,
                Contacts = contacts,
            };

            return await PostAccountAsync(directory.NewAccount, message, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task<Order> RequestCertificateAsync(Order order, RSACryptoServiceProvider key, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("finalize_order", () => RequestCertificateCoreAsync(order, key, cancellationToken));
        }

        /// <inheritdoc/>
        public Task<Order> RequestCertificateAsync(Order order, AsymmetricAlgorithm key, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("finalize_order", () => RequestCertificateCoreAsync(order, key, cancellationToken));
        }

        private async Task<Order> RequestCertificateCoreAsync(Order order, AsymmetricAlgorithm key, CancellationToken cancellationToken)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            CertificateRequest csr = CreateCertificateRequest(order.Identifiers, key);

            var message = new FinalizeRequest
            {
                CSR = Utilities.Base64UrlEncoded(csr.CreateSigningRequest())
            };

            Order result = await PostAsync(order.Finalize, message, AcmeJsonContext.Default.FinalizeRequest, AcmeJsonContext.Default.Order, cancellationToken).ConfigureAwait(false);
            result.Location ??= order.Location;
            return result;
        }

        /// <inheritdoc/>
        public Task RevokeCertificateAsync(X509Certificate certificate, RevocationReason revocationReason, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("revoke_certificate", () => RevokeCertificateCoreAsync(certificate, revocationReason, cancellationToken));
        }

        private async Task RevokeCertificateCoreAsync(X509Certificate certificate, RevocationReason revocationReason, CancellationToken cancellationToken)
        {
            if (certificate == null)
            {
                throw new ArgumentNullException(nameof(certificate));
            }

            var revocationRequest = new CertificateRevocationRequest
            {
                Reason = revocationReason,
                Certificate = Utilities.Base64UrlEncoded(certificate.GetRawCertData())
            };

            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);

            if (!jws.HasKeyId)
            {
                try
                {
                    await GetAccountAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (AccountDoesNotExistException)
                {
                    // RFC 8555 section 7.6 also accepts the certificate's own key, which has no account.
                }
            }

            using HttpResponseMessage response = await PostSignedAsync(
                directory.RevokeCertificate,
                JsonSerializer.Serialize(revocationRequest, AcmeJsonContext.Default.CertificateRevocationRequest),
                cancellationToken,
                requireAccount: false).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public Task<AuthorizationChallengeResponse> UpdateChallengeAsync(Uri uri, string token, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("complete_challenge", () => RespondToChallengeAsync(uri, cancellationToken));
        }

        /// <inheritdoc/>
        public Task<Order> UpdateOrderAsync(Order order, CancellationToken cancellationToken = default)
        {
            return ExecuteAsync("get_order", () => UpdateOrderCoreAsync(order, cancellationToken));
        }

        private async Task<Order> UpdateOrderCoreAsync(Order order, CancellationToken cancellationToken)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            if (order.Location == null || !order.Location.IsAbsoluteUri)
            {
                throw new InvalidOperationException($"order location {order.Location} is either null or not an absolute uri");
            }

            Order result = await PostAsGetAsync(order.Location, AcmeJsonContext.Default.Order, cancellationToken).ConfigureAwait(false);

            // Servers don't have to repeat the location.
            result.Location ??= order.Location;
            return result;
        }

        private static string CreateUserAgent()
        {
            Type acmeClientType = typeof(ACMEClient);
            AssemblyFileVersionAttribute? runtimeVersion = acmeClientType.Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>();
            return $"{acmeClientType.FullName}/{runtimeVersion?.Version} ({RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture})";
        }

        private static bool IsIpAddress(OrderIdentifier identifier)
        {
            return string.Equals(identifier.Type, "ip", StringComparison.OrdinalIgnoreCase);
        }

        private static CertificateRequest CreateCertificateRequest(OrderIdentifier[] identifiers, AsymmetricAlgorithm key)
        {
            var subjectAlternativeNames = new SubjectAlternativeNameBuilder();
            foreach (OrderIdentifier identifier in identifiers)
            {
                if (IsIpAddress(identifier))
                {
                    subjectAlternativeNames.AddIpAddress(IPAddress.Parse(identifier.Value));
                }
                else
                {
                    subjectAlternativeNames.AddDnsName(identifier.Value);
                }
            }

            var commonName = identifiers
                .Where(x => !IsIpAddress(x) && x.Value.Length <= MaxCommonNameLength)
                .Select(x => x.Value)
                .OrderBy(x => x.StartsWith("*", StringComparison.Ordinal))
                .FirstOrDefault();

            var subject = new X500DistinguishedName(commonName == null ? string.Empty : "CN=" + commonName);
            CertificateRequest request = key switch
            {
                RSA rsa => new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
                ECDsa ecdsa => new CertificateRequest(subject, ecdsa, ecdsa.KeySize > 256 ? HashAlgorithmName.SHA384 : HashAlgorithmName.SHA256),
                _ => throw new NotSupportedException($"Certificate keys must be RSA or ECDSA, not {key.GetType().Name}."),
            };
            request.CertificateExtensions.Add(subjectAlternativeNames.Build(critical: commonName == null));
            return request;
        }

        /// <summary>
        /// Asks the server to validate a challenge.
        /// </summary>
        /// <remarks>RFC 8555 section 7.5.1 defines the payload as an empty object.</remarks>
        private async Task<AuthorizationChallengeResponse> RespondToChallengeAsync(Uri uri, CancellationToken cancellationToken)
        {
            using HttpResponseMessage response = await PostSignedAsync(uri, EmptyJsonObject, cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, uri, AcmeJsonContext.Default.AuthorizationChallengeResponse).ConfigureAwait(false);
        }

        private async Task<Account> PostAccountAsync(Uri uri, NewAccountRequest request, CancellationToken cancellationToken)
        {
            // Servers reject newAccount requests signed with the account url.
            using HttpResponseMessage response = await PostSignedAsync(
                uri,
                JsonSerializer.Serialize(request, AcmeJsonContext.Default.NewAccountRequest),
                cancellationToken,
                requireAccount: false,
                useJwk: true).ConfigureAwait(false);
            Account account = await ReadAsync(response, uri, AcmeJsonContext.Default.Account).ConfigureAwait(false);
            jws.SetKeyId(account);
            return account;
        }

        private Task ExecuteAsync(string operation, Func<Task> action)
        {
            return ExecuteAsync(operation, async () =>
            {
                await action().ConfigureAwait(false);
                return true;
            });
        }

        /// <summary>
        /// Runs an operation within a span, and records its duration and outcome.
        /// </summary>
        private async Task<TResult> ExecuteAsync<TResult>(string operation, Func<Task<TResult>> action)
        {
            using Activity? activity = AcmeTelemetry.Source.StartActivity($"acme {operation}");
            activity?.SetTag(AcmeTelemetry.OperationTag, operation);
            activity?.SetTag(AcmeTelemetry.ServerAddressTag, endpoint.Host);

            var started = Stopwatch.GetTimestamp();
            string? errorType = null;
            try
            {
                return await action().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                errorType = AcmeTelemetry.GetErrorType(exception);
                activity?.SetTag(AcmeTelemetry.ErrorTypeTag, errorType);

                // No description: servers repeat contacts and domains in the message.
                activity?.SetStatus(ActivityStatusCode.Error);
                throw;
            }
            finally
            {
                var elapsed = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
                metrics.RecordOperation(operation, endpoint.Host, elapsed, errorType);
                if (errorType == null)
                {
                    Log.OperationCompleted(logger, operation, endpoint.Host, elapsed);
                }
                else
                {
                    Log.OperationFailed(logger, operation, endpoint.Host, errorType);
                }
            }
        }

        private async Task<ACMEDirectory> EnsureDirectoryAsync(CancellationToken cancellationToken)
        {
            return Directory ?? await GetDirectoryAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Fetches a nonce for the caller; it is not shared, so concurrent requests can't take it.
        /// </summary>
        private async Task<string> NewNonceAsync(CancellationToken cancellationToken)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken).ConfigureAwait(false);
            using HttpResponseMessage response = await SendAsync(new HttpRequestMessage(HttpMethod.Head, directory.NewNonce), cancellationToken).ConfigureAwait(false);
            return ReadNonce(response) ?? throw new NoNonceException();
        }

        private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
        {
            RetryConditionHeaderValue? header = response.Headers.RetryAfter;
            if (header?.Date is DateTimeOffset date)
            {
                TimeSpan delay = date - DateTimeOffset.UtcNow;
                return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
            }

            return header?.Delta;
        }

        private static string? ReadNonce(HttpResponseMessage response)
        {
            return response.Headers.TryGetValues("Replay-Nonce", out IEnumerable<string>? values)
                ? values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))
                : null;
        }

        private async Task<TResult> PostAsGetAsync<TResult>(Uri uri, JsonTypeInfo<TResult> resultType, CancellationToken cancellationToken) where TResult : class
        {
            using HttpResponseMessage response = await PostSignedAsync(uri, PostAsGet, cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, uri, resultType).ConfigureAwait(false);
        }

        private async Task<TResult> PostAsync<TPayload, TResult>(Uri uri, TPayload payload, JsonTypeInfo<TPayload> payloadType, JsonTypeInfo<TResult> resultType, CancellationToken cancellationToken) where TResult : class
        {
            using HttpResponseMessage response = await PostSignedAsync(uri, JsonSerializer.Serialize(payload, payloadType), cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, uri, resultType).ConfigureAwait(false);
        }

        private async Task<HttpResponseMessage> PostSignedAsync(Uri uri, string payloadJson, CancellationToken cancellationToken, bool requireAccount = true, bool useJwk = false)
        {
            if (requireAccount && !jws.HasKeyId)
            {
                await GetAccountAsync(cancellationToken).ConfigureAwait(false);
            }

            for (var attempt = 0; ; attempt++)
            {
                if (!nonces.TryPop(out var nonce))
                {
                    nonce = await NewNonceAsync(cancellationToken).ConfigureAwait(false);
                }

                JwsMessage encodedMessage = jws.EncodeJson(payloadJson, new JwsHeader(nonce, uri), useJwk);
                var content = new StringContent(JsonSerializer.Serialize(encodedMessage, AcmeJsonContext.Default.JwsMessage), Encoding.UTF8, ApplicationJoseAndJson);

                // workaround the fact that ACME can't handle having a charset in the content-type.
                content.Headers.ContentType!.CharSet = null;

                try
                {
                    return await SendAsync(new HttpRequestMessage(HttpMethod.Post, uri) { Content = content }, cancellationToken).ConfigureAwait(false);
                }
                catch (BadNonceException) when (attempt < MaxBadNonceRetries)
                {
                    metrics.RecordNonceRejection(endpoint.Host);
                    Log.NonceRejected(logger, endpoint.Host, attempt + 1, MaxBadNonceRetries);

                    // The rejection carried a fresh nonce, which is on top of the stack.
                }
            }
        }

        private async Task<ACMEDirectory> RequestDirectoryAsync(CancellationToken cancellationToken)
        {
            // Directory urls are CA specific, only a trailing slash marks a base address.
            Uri uri = endpoint.AbsolutePath.EndsWith("/", StringComparison.Ordinal) ? new Uri(endpoint, "directory") : endpoint;
            using HttpResponseMessage response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, uri, AcmeJsonContext.Default.ACMEDirectory).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends the request, collects the nonce and turns problem documents into exceptions.
        /// </summary>
        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpClient client = createHttpClient();
            if (client.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                request.Headers.UserAgent.TryParseAdd(UserAgent);
            }

            HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

            // HEAD is only used to fetch a nonce, which the caller takes itself.
            if (request.Method != HttpMethod.Head && ReadNonce(response) is string nonce)
            {
                if (nonces.Count >= MaxStoredNonces)
                {
                    // Servers can send nonces with GET responses, which never use one. The oldest have likely expired.
                    nonces.Clear();
                }

                nonces.Push(nonce);
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if (ApplicationProblemJsonMime.Equals(response.Content.Headers.ContentType?.MediaType, StringComparison.OrdinalIgnoreCase))
                {
                    var rawStr = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Problem? problem = JsonSerializer.Deserialize(rawStr, AcmeJsonContext.Default.Problem);
                    if (problem != null)
                    {
                        problem.RawJson = rawStr;
                        ACMEException exception = ExceptionHelper.CreateException(problem);
                        exception.RetryAfter = ReadRetryAfter(response);
                        throw exception;
                    }
                }

                response.EnsureSuccessStatusCode();
                throw new InvalidOperationException("Unreachable, the status code was not successful.");
            }
        }

        private static async Task<TResult> ReadAsync<TResult>(HttpResponseMessage response, Uri uri, JsonTypeInfo<TResult> resultType) where TResult : class
        {
            var json = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            TResult result = (json.Length == 0 ? null : JsonSerializer.Deserialize(json, resultType))
                ?? throw new InvalidServerResponseException(typeof(TResult).Name, uri);

            if (result is ILocationResponse locationResponse && response.Headers.Location != null)
            {
                locationResponse.Location = response.Headers.Location;
            }

            if (result is IRetryAfterResponse retryAfterResponse)
            {
                retryAfterResponse.RetryAfter = ReadRetryAfter(response);
            }

            return result;
        }
    }
}
