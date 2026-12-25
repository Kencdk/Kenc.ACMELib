namespace Kenc.ACMELibCore.Tests.Mocks
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Http.Headers;
    using System.Security.Cryptography;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A request as seen by <see cref="FakeAcmeServer"/>, with the JWS already unpacked.
    /// </summary>
    internal sealed record RecordedRequest(HttpMethod Method, string Path, JsonObject Protected, string Payload, string UserAgent)
    {
        public JsonObject PayloadJson => JsonNode.Parse(Payload).AsObject();
    }

    /// <summary>
    /// In-memory CA which verifies nonces, signatures and request urls, and issues real certificates.
    /// </summary>
    internal sealed class FakeAcmeServer : HttpMessageHandler
    {
        public const string Token = "evaGxfADs6pSRb2LAv9IZf17Dt3juxGJ-PCt92wr-oA";

        private readonly object gate = new();
        private readonly HashSet<string> outstandingNonces = [];
        private readonly X509Certificate2 issuer;
        private readonly Dictionary<string, JsonObject> accountKeys = [];
        private string[] orderedDomains = [];
        private string orderStatus = "pending";
        private string authorizationStatus = "pending";
        private string certificatePem;

        public FakeAcmeServer(string basePath = "/")
        {
            BaseUri = new Uri(new Uri("https://acme.test"), basePath);
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=Fake ACME CA", key, HashAlgorithmName.SHA256);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            issuer = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        }

        public Uri BaseUri { get; }

        public Uri DirectoryUri => new(BaseUri, "directory");

        public List<RecordedRequest> Requests { get; } = [];

        /// <summary>CSR received by the finalize endpoint.</summary>
        public CertificateRequest ReceivedCsr { get; private set; }

        /// <summary>Number of signed requests to reject with badNonce.</summary>
        public int BadNonceResponses { get; set; }

        /// <summary>When false, resource endpoints only accept POST-as-GET, as RFC 8555 section 6.3 requires.</summary>
        public bool AllowPlainGet { get; set; }

        /// <summary>Send bodies without a Content-Length header, as chunked responses do.</summary>
        public bool OmitContentLength { get; set; }

        /// <summary>Stop handing out nonces.</summary>
        public bool WithholdNonces { get; set; }

        /// <summary>Overrides the status reported for the authorization.</summary>
        public string AuthorizationStatus { get => authorizationStatus; set => authorizationStatus = value; }

        /// <summary>Send the order url with order responses.</summary>
        public bool SendOrderLocation { get; set; } = true;

        /// <summary>Number of times the order reports "processing" before it becomes valid.</summary>
        public int ProcessingResponses { get; set; }

        /// <summary>Handles a request before the server does; return null to fall through.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage> Intercept { get; set; }

        public Uri OrderUri => new(BaseUri, "order/1");

        public Uri AuthorizationUri => new(BaseUri, "authz/1");

        public Uri ChallengeUri => new(BaseUri, "chall/1");

        public RecordedRequest Single(string path) => Requests.Single(x => x.Path == new Uri(BaseUri, path).AbsolutePath && x.Method != HttpMethod.Head);

        public static byte[] FromBase64Url(string value)
        {
            var base64 = value.Replace('-', '+').Replace('_', '/');
            return Convert.FromBase64String(base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '='));
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

            lock (gate)
            {
                HttpResponseMessage response = Intercept?.Invoke(request) ?? Handle(request, body);
                response.RequestMessage = request;
                if (!WithholdNonces)
                {
                    var nonce = Guid.NewGuid().ToString("N");
                    outstandingNonces.Add(nonce);
                    response.Headers.Add("Replay-Nonce", nonce);
                }

                return response;
            }
        }

        private HttpResponseMessage Handle(HttpRequestMessage request, string body)
        {
            var path = request.RequestUri.AbsolutePath;
            JsonObject header = null;
            string payload = null;

            if (request.Method == HttpMethod.Post)
            {
                JsonObject jws = JsonNode.Parse(body).AsObject();
                header = JsonNode.Parse(FromBase64Url((string)jws["protected"])).AsObject();
                payload = Encoding.UTF8.GetString(FromBase64Url((string)jws["payload"]));
                Requests.Add(new RecordedRequest(request.Method, path, header, payload, request.Headers.UserAgent.ToString()));

                if (!outstandingNonces.Remove((string)header["nonce"]) || BadNonceResponses > 0)
                {
                    BadNonceResponses = Math.Max(0, BadNonceResponses - 1);
                    return Problem(HttpStatusCode.BadRequest, "badNonce", "Unknown nonce");
                }

                if ((string)header["url"] != request.RequestUri.ToString())
                {
                    return Problem(HttpStatusCode.Unauthorized, "unauthorized", "url mismatch");
                }

                if (!TryVerify(jws, header))
                {
                    return Problem(HttpStatusCode.BadRequest, "malformed", "JWS verification error");
                }
            }
            else
            {
                Requests.Add(new RecordedRequest(request.Method, path, null, null, request.Headers.UserAgent.ToString()));
            }

            var relative = path[BaseUri.AbsolutePath.Length..];
            var isResource = relative is "order/1" or "authz/1" or "cert/1";
            if (isResource && request.Method == HttpMethod.Get && !AllowPlainGet)
            {
                return Problem(HttpStatusCode.MethodNotAllowed, "malformed", "Method not allowed");
            }

            if (isResource && request.Method == HttpMethod.Post && payload.Length != 0)
            {
                return Problem(HttpStatusCode.BadRequest, "malformed", "POST-as-GET requests must have an empty payload");
            }

            if (relative.StartsWith("renewal-info/", StringComparison.Ordinal) && request.Method == HttpMethod.Get)
            {
                HttpResponseMessage response = Body("""{"suggestedWindow":{"start":"2027-01-02T04:00:00Z","end":"2027-01-03T04:00:00Z"},"explanationURL":"https://acme.test/why"}""", "application/json");
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(6));
                return response;
            }

            return relative switch
            {
                "directory" => Json(DirectoryJson()),
                "new-nonce" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) },
                "new-acct" => NewAccount(header, JsonNode.Parse(payload).AsObject()),
                "new-order" => NewOrder(JsonNode.Parse(payload).AsObject()),
                "new-authz" => JsonNode.Parse(payload)["identifier"] == null ? Problem(HttpStatusCode.BadRequest, "malformed", "Missing identifier") : Json(AuthorizationJson(), HttpStatusCode.Created, AuthorizationUri),
                "authz/1" => Json(AuthorizationJson()),
                // an empty payload only reads the challenge, "{}" is what starts validation.
                "chall/1" => payload == "{}" ? CompleteChallenge() : payload == string.Empty ? Json(ChallengeJson()) : Problem(HttpStatusCode.BadRequest, "malformed", "Unexpected challenge payload"),
                "finalize/1" => FinalizeOrder(JsonNode.Parse(payload).AsObject()),
                "order/1" => GetOrder(),
                "cert/1" => Body(certificatePem, "application/pem-certificate-chain"),
                "revoke-cert" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) },
                _ => Problem(HttpStatusCode.NotFound, "malformed", $"No such resource {relative}"),
            };
        }

        private bool TryVerify(JsonObject jws, JsonObject header)
        {
            JsonObject jwk = header["jwk"]?.AsObject();
            if (jwk == null && !accountKeys.TryGetValue((string)header["kid"] ?? string.Empty, out jwk))
            {
                return false;
            }

            var data = Encoding.ASCII.GetBytes($"{jws["protected"]}.{jws["payload"]}");
            var signature = FromBase64Url((string)jws["signature"]);
            if ((string)jwk["kty"] == "RSA")
            {
                using var rsa = RSA.Create(new RSAParameters
                {
                    Modulus = FromBase64Url((string)jwk["n"]),
                    Exponent = FromBase64Url((string)jwk["e"]),
                });
                return (string)header["alg"] == "RS256" && rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }

            (ECCurve curve, HashAlgorithmName hash) = (string)jwk["crv"] switch
            {
                "P-256" => (ECCurve.NamedCurves.nistP256, HashAlgorithmName.SHA256),
                "P-384" => (ECCurve.NamedCurves.nistP384, HashAlgorithmName.SHA384),
                _ => (ECCurve.NamedCurves.nistP521, HashAlgorithmName.SHA512),
            };
            using var ecdsa = ECDsa.Create(new ECParameters
            {
                Curve = curve,
                Q = new ECPoint { X = FromBase64Url((string)jwk["x"]), Y = FromBase64Url((string)jwk["y"]) },
            });
            return ecdsa.VerifyData(data, signature, hash);
        }

        private JsonObject DirectoryJson() => new()
        {
            ["newNonce"] = new Uri(BaseUri, "new-nonce").ToString(),
            ["newAccount"] = new Uri(BaseUri, "new-acct").ToString(),
            ["newOrder"] = new Uri(BaseUri, "new-order").ToString(),
            ["newAuthz"] = new Uri(BaseUri, "new-authz").ToString(),
            ["revokeCert"] = new Uri(BaseUri, "revoke-cert").ToString(),
            ["keyChange"] = new Uri(BaseUri, "key-change").ToString(),
            ["renewalInfo"] = new Uri(BaseUri, "renewal-info").ToString(),
            ["meta"] = new JsonObject
            {
                ["termsOfService"] = "https://acme.test/terms",
                ["profiles"] = new JsonObject { ["shortlived"] = "https://acme.test/profiles#shortlived" },
            },
        };

        private HttpResponseMessage NewAccount(JsonObject header, JsonObject payload)
        {
            if (header["jwk"] is not JsonObject jwk)
            {
                return Problem(HttpStatusCode.BadRequest, "malformed", "newAccount must carry a jwk");
            }

            var publicKey = $"{jwk["n"]}{jwk["x"]}{jwk["y"]}";
            KeyValuePair<string, JsonObject> existing = accountKeys.FirstOrDefault(x => $"{x.Value["n"]}{x.Value["x"]}{x.Value["y"]}" == publicKey);
            if (existing.Key == null && (bool?)payload["onlyReturnExisting"] == true)
            {
                return Problem(HttpStatusCode.BadRequest, "accountDoesNotExist", "No account exists with the provided key");
            }

            var location = existing.Key ?? new Uri(BaseUri, $"acct/{accountKeys.Count + 1}").ToString();
            accountKeys[location] = jwk.DeepClone().AsObject();
            return Json(new JsonObject { ["status"] = "valid" }, existing.Key == null ? HttpStatusCode.Created : HttpStatusCode.OK, new Uri(location));
        }

        private HttpResponseMessage NewOrder(JsonObject payload)
        {
            if (payload.ContainsKey("status") || payload.ContainsKey("expires"))
            {
                return Problem(HttpStatusCode.BadRequest, "malformed", "status and expires are set by the server");
            }

            orderedDomains = payload["identifiers"].AsArray().Select(x => (string)x["value"]).ToArray();
            return Json(OrderJson(), HttpStatusCode.Created, OrderUri);
        }

        private HttpResponseMessage CompleteChallenge()
        {
            authorizationStatus = "valid";
            orderStatus = "ready";
            return Json(ChallengeJson());
        }

        private HttpResponseMessage FinalizeOrder(JsonObject payload)
        {
            ReceivedCsr = CertificateRequest.LoadSigningRequest(
                FromBase64Url((string)payload["csr"]),
                HashAlgorithmName.SHA256,
                CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions,
                RSASignaturePadding.Pkcs1);

            ReceivedCsr.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(issuer, includeKeyIdentifier: true, includeIssuerAndSerial: false));
            using X509Certificate2 leaf = ReceivedCsr.Create(
                issuer.SubjectName,
                X509SignatureGenerator.CreateForECDsa(issuer.GetECDsaPrivateKey()),
                DateTimeOffset.UtcNow.AddHours(-1),
                DateTimeOffset.UtcNow.AddDays(45),
                RandomNumberGenerator.GetBytes(16));
            certificatePem = leaf.ExportCertificatePem() + "\n" + issuer.ExportCertificatePem() + "\n";
            orderStatus = ProcessingResponses > 0 ? "processing" : "valid";
            return Json(OrderJson(), location: SendOrderLocation ? OrderUri : null);
        }

        private HttpResponseMessage GetOrder()
        {
            if (orderStatus == "processing" && ProcessingResponses-- <= 0)
            {
                orderStatus = "valid";
            }

            return Json(OrderJson(), location: SendOrderLocation ? OrderUri : null);
        }

        private JsonObject OrderJson()
        {
            var order = new JsonObject
            {
                ["status"] = orderStatus,
                ["expires"] = "2030-01-01T00:00:00Z",
                ["identifiers"] = new JsonArray([.. orderedDomains.Select(x => new JsonObject { ["type"] = "dns", ["value"] = x })]),
                ["authorizations"] = new JsonArray(AuthorizationUri.ToString()),
                ["finalize"] = new Uri(BaseUri, "finalize/1").ToString(),
            };
            if (orderStatus == "valid")
            {
                order["certificate"] = new Uri(BaseUri, "cert/1").ToString();
            }

            return order;
        }

        private JsonObject AuthorizationJson() => new()
        {
            ["identifier"] = new JsonObject { ["type"] = "dns", ["value"] = orderedDomains.FirstOrDefault() ?? "example.test" },
            ["status"] = authorizationStatus,
            ["challenges"] = new JsonArray(ChallengeJson()),
        };

        private JsonObject ChallengeJson() => new()
        {
            ["type"] = "dns-01",
            ["status"] = authorizationStatus,
            ["url"] = ChallengeUri.ToString(),
            ["token"] = Token,
        };

        private HttpResponseMessage Problem(HttpStatusCode status, string type, string detail) =>
            Body(new JsonObject { ["type"] = $"urn:ietf:params:acme:error:{type}", ["detail"] = detail, ["status"] = (int)status }.ToJsonString(), "application/problem+json", status);

        private HttpResponseMessage Json(JsonObject json, HttpStatusCode status = HttpStatusCode.OK, Uri location = null)
        {
            HttpResponseMessage response = Body(json.ToJsonString(), "application/json", status);
            response.Headers.Location = location;
            return response;
        }

        private HttpResponseMessage Body(string content, string mediaType, HttpStatusCode status = HttpStatusCode.OK)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            HttpContent httpContent = OmitContentLength ? new UnknownLengthContent(bytes) : new ByteArrayContent(bytes);
            httpContent.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            return new HttpResponseMessage(status) { Content = httpContent };
        }

        private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
        {
            protected override Task SerializeToStreamAsync(System.IO.Stream stream, TransportContext context) => stream.WriteAsync(bytes, 0, bytes.Length);

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }
    }
}
