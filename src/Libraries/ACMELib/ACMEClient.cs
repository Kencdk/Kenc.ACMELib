namespace Kenc.ACMELib
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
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
    using Kenc.ACMELib.JsonWebSignature;

    /// <summary>
    /// Implementation of an ACME client.
    /// Following https://tools.ietf.org/html/draft-ietf-acme-acme-16
    /// </summary>
    /// <inheritdoc/>
    public class ACMEClient : IACMEClient
    {
        private const string ApplicationJoseAndJson = "application/jose+json";
        private const string ApplicationProblemJsonMime = "application/problem+json";

        private readonly HttpClient client;
        private readonly Uri endpoint;
        private readonly Jws jws;
        private readonly ConcurrentQueue<string> nonces = new();

        public ACMEDirectory? Directory { get; private set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="ACMEClient"/> class.
        /// </summary>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="rsaKey">Encryption key for account.</param>
        /// <param name="httpClient">An instance of a <see cref="HttpClient"/> for API requests.</param>
        public ACMEClient(Uri endpoint, RSA rsaKey, HttpClient httpClient)
        {
            client = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            this.endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
            _ = rsaKey ?? throw new ArgumentNullException(nameof(rsaKey));
            jws = new Jws(rsaKey, string.Empty);

            if (client.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                // add the user agent header, if one isn't added already.
                Type acmeClientType = typeof(ACMEClient);
                AssemblyFileVersionAttribute? runtimeVersion = acmeClientType.Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>();

                var userAgent = $"{acmeClientType.FullName}/{runtimeVersion?.Version} ({RuntimeInformation.OSDescription} {RuntimeInformation.ProcessArchitecture})";
                client.DefaultRequestHeaders.UserAgent.TryParseAdd(userAgent);
            }
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ACMEClient"/> class.
        /// </summary>
        /// <param name="endpoint">The selected endpoint of the ACME server.</param>
        /// <param name="rsaKey">Encryption key for account.</param>
        /// <param name="httpClientFactory">Intance of <see cref="IHttpClientFactory"/> to create an instance of <see cref="HttpClient"/></param>
        public ACMEClient(Uri endpoint, RSA rsaKey, IHttpClientFactory httpClientFactory) : this(endpoint, rsaKey, httpClientFactory.CreateClient("ACME"))
        {
        }

        public async Task<AuthorizationChallengeResponse> CompleteChallengeAsync(Uri uri, string token, string authorization, CancellationToken cancellationToken = default)
        {
            var message = new AuthorizeChallenge
            {
                KeyAuthorization = authorization
            };

            return await PostAsync(uri, message, AcmeJsonContext.Default.AuthorizeChallenge, AcmeJsonContext.Default.AuthorizationChallengeResponse, cancellationToken);
        }

        public async Task<Account> GetAccountAsync(CancellationToken cancellationToken = default)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken);
            var message = new Account
            {
                OnlyReturnExisting = true
            };

            return await PostAsync(directory.NewAccount, message, AcmeJsonContext.Default.Account, AcmeJsonContext.Default.Account, cancellationToken);
        }

        public async Task<AuthorizationChallengeResponse> GetAuthorizationChallengeAsync(Uri uri, CancellationToken cancellationToken = default)
        {
            AuthorizationChallengeResponse result = await GetAsync(uri, AcmeJsonContext.Default.AuthorizationChallengeResponse, cancellationToken)
                ?? throw new InvalidServerResponseException("GetAuthorizationChallenge", uri);

            if (result.Challenges != null)
            {
                foreach (AuthorizationChallenge challenge in result.Challenges)
                {
                    challenge.AuthorizationToken = challenge.Type == "dns-01" ? jws.GetDNSKeyAuthorization(challenge.Token) : jws.GetKeyAuthorization(challenge.Token);
                }
            }

            return result;
        }

        public async Task<X509Certificate2> GetCertificateAsync(Order order, CancellationToken cancellationToken = default)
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
            using HttpResponseMessage response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, certificateUri), cancellationToken);
            var result = await response.Content.ReadAsStringAsync();
            var certificateBytes = Encoding.UTF8.GetBytes(result);
#if NET10_0_OR_GREATER
            return X509CertificateLoader.LoadCertificate(certificateBytes);
#else
            return new X509Certificate2(certificateBytes);
#endif
        }

        public async Task<ACMEDirectory> GetDirectoryAsync(CancellationToken token = default)
        {
            ACMEDirectory directory = await RequestDirectoryAsync(token);
            Directory = directory;
            return directory;
        }

        public async Task<ACMEDirectory> InitializeAsync()
        {
            ACMEDirectory directory = await GetDirectoryAsync();
            await NewNonceAsync();
            return directory;
        }

        public async Task<AuthorizationChallengeResponse> NewAuthorizationAsync(string domain, CancellationToken cancellationToken = default)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken);
            if (directory.NewAuthz == null)
            {
                throw new InvalidOperationException("Target CA doesn't support PreAuthorization requests.");
            }

            var request = new PreAuthorizationRequest
            {
                Type = "dns",
                Value = domain
            };

            return await PostAsync(directory.NewAuthz, request, AcmeJsonContext.Default.PreAuthorizationRequest, AcmeJsonContext.Default.AuthorizationChallengeResponse, cancellationToken);
        }

        public async Task<Order> OrderAsync(IEnumerable<OrderIdentifier> identifiers, CancellationToken cancellationToken = default)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken);
            var message = new Order
            {
                Expires = DateTime.UtcNow.AddDays(2),
                Identifiers = identifiers.ToArray()
            };

            return await PostAsync(directory.NewOrder, message, AcmeJsonContext.Default.Order, AcmeJsonContext.Default.Order, cancellationToken);
        }

        public async Task<Account> RegisterAsync(string[] contacts, CancellationToken cancellationToken = default)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken);
            var message = new Account
            {
                TermsOfServiceAgreed = true,
                Contacts = contacts,
            };

            return await PostAsync(directory.NewAccount, message, AcmeJsonContext.Default.Account, AcmeJsonContext.Default.Account, cancellationToken);
        }

        public async Task<Order> RequestCertificateAsync(Order order, RSACryptoServiceProvider key, CancellationToken cancellationToken = default)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            var identifiers = order.Identifiers.Select(item => item.Value).ToList();
            if (identifiers.Any(x => x[0] == '*'))
            {
                // ensure wildcards are at the end.
                identifiers.Reverse();
            }

            var csr = new CertificateRequest("CN=" + identifiers.First(), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

            var san = new SubjectAlternativeNameBuilder();
            foreach (var identifier in identifiers.Skip(1))
            {
                san.AddDnsName(identifier);
            }
            csr.CertificateExtensions.Add(san.Build());

            var message = new FinalizeRequest
            {
                CSR = Utilities.Base64UrlEncoded(csr.CreateSigningRequest())
            };

            return await PostAsync(order.Finalize, message, AcmeJsonContext.Default.FinalizeRequest, AcmeJsonContext.Default.Order, cancellationToken);
        }

        public async Task RevokeCertificateAsync(X509Certificate certificate, RevocationReason revocationReason, CancellationToken cancellationToken = default)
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

            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken);
            using HttpResponseMessage response = await PostAsync(
                directory.RevokeCertificate,
                JsonSerializer.Serialize(revocationRequest, AcmeJsonContext.Default.CertificateRevocationRequest),
                cancellationToken);
        }

        public async Task<AuthorizationChallengeResponse> UpdateChallengeAsync(Uri uri, string token, CancellationToken cancellationToken = default)
        {
            var message = new AuthorizeChallenge
            {
                KeyAuthorization = jws.GetKeyAuthorization(token)
            };

            return await PostAsync(uri, message, AcmeJsonContext.Default.AuthorizeChallenge, AcmeJsonContext.Default.AuthorizationChallengeResponse, cancellationToken);
        }

        public async Task<Order> UpdateOrderAsync(Order order, CancellationToken cancellationToken = default)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            // check order.location
            return order.Location == null || !order.Location.IsAbsoluteUri
                ? throw new InvalidOperationException($"order location {order.Location} is either null or not an absolute uri")
                : await GetAsync(order.Location, AcmeJsonContext.Default.Order, cancellationToken);
        }

        private async Task<ACMEDirectory> EnsureDirectoryAsync(CancellationToken cancellationToken)
        {
            return Directory ?? await GetDirectoryAsync(cancellationToken);
        }

        private async Task<TResult> GetAsync<TResult>(Uri uri, JsonTypeInfo<TResult> resultType, CancellationToken cancellationToken) where TResult : class
        {
            using HttpResponseMessage response = await SendAsync(new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
            return await ReadAsync(response, resultType, cancellationToken);
        }

        private async Task NewNonceAsync(CancellationToken cancellationToken = default)
        {
            ACMEDirectory directory = await EnsureDirectoryAsync(cancellationToken);
            using HttpResponseMessage response = await SendAsync(new HttpRequestMessage(HttpMethod.Head, directory.NewNonce), cancellationToken);
        }

        private async Task<TResult> PostAsync<TPayload, TResult>(Uri uri, TPayload payload, JsonTypeInfo<TPayload> payloadType, JsonTypeInfo<TResult> resultType, CancellationToken cancellationToken) where TResult : class
        {
            using HttpResponseMessage response = await PostAsync(uri, JsonSerializer.Serialize(payload, payloadType), cancellationToken);
            return await ReadAsync(response, resultType, cancellationToken);
        }

        private async Task<HttpResponseMessage> PostAsync(Uri uri, string payloadJson, CancellationToken cancellationToken)
        {
            string? nonce;
            while (!nonces.TryDequeue(out nonce))
            {
                await NewNonceAsync(cancellationToken);
            }

            JwsMessage encodedMessage = jws.EncodeJson(payloadJson, new JwsHeader(nonce, uri));
            var content = new StringContent(JsonSerializer.Serialize(encodedMessage, AcmeJsonContext.Default.JwsMessage), Encoding.UTF8, ApplicationJoseAndJson);

            // workaround the fact that ACME can't handle having a charset in the content-type.
            content.Headers.ContentType!.CharSet = null;
            return await SendAsync(new HttpRequestMessage(HttpMethod.Post, uri) { Content = content }, cancellationToken);
        }

        private async Task<ACMEDirectory> RequestDirectoryAsync(CancellationToken cancellationToken = default)
        {
            var uri = new Uri(endpoint, "directory");
            return await GetAsync(uri, AcmeJsonContext.Default.ACMEDirectory, cancellationToken);
        }

        /// <summary>
        /// Sends the request, collects the nonce and turns problem documents into exceptions.
        /// </summary>
        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await client.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Replay-Nonce", out IEnumerable<string>? replayValues))
            {
                foreach (var nonce in replayValues)
                {
                    if (!string.IsNullOrWhiteSpace(nonce))
                    {
                        nonces.Enqueue(nonce);
                    }
                }
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if (ApplicationProblemJsonMime.Equals(response.Content.Headers.ContentType?.MediaType, StringComparison.OrdinalIgnoreCase))
                {
                    var rawStr = await response.Content.ReadAsStringAsync();
                    Problem? problem = JsonSerializer.Deserialize(rawStr, AcmeJsonContext.Default.Problem);
                    if (problem != null)
                    {
                        problem.RawJson = rawStr;
                        throw ExceptionHelper.CreateException(problem);
                    }
                }

                response.EnsureSuccessStatusCode();
                throw new InvalidOperationException("Unreachable, the status code was not successful.");
            }
        }

        private async Task<TResult> ReadAsync<TResult>(HttpResponseMessage response, JsonTypeInfo<TResult> resultType, CancellationToken cancellationToken) where TResult : class
        {
            if (!(response.Content?.Headers.ContentLength > 0))
            {
                return null!;
            }

            using Stream stream = await response.Content.ReadAsStreamAsync();
            TResult? result = await JsonSerializer.DeserializeAsync(stream, resultType, cancellationToken);

            if (result is ILocationResponse locationResponse && response.Headers.Location != null)
            {
                locationResponse.Location = response.Headers.Location;
            }

            if (result is Account account)
            {
                jws.SetKeyId(account);
            }

            return result!;
        }
    }
}
