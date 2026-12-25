# Changelog

## 2027.1.1

### Upgrading from 2021.4.10.1
* `Kenc.ACMELib.ACMEEntities` is now `Kenc.ACMELib.ACMEObjects`.
* `ACMERestClient`, `IRestClient`, `IRestClientFactory` and `RestClientFactory` are gone. Pass an `HttpClient` or `IHttpClientFactory`, or use `AddAcmeClient`.
* The endpoint of the constructor is a `Uri` instead of a `string`.
* `InvalidServerResponseException.Response` is gone.
* `System.Text.Json` replaces `Newtonsoft.Json`.

### Changed behavior
* The endpoint is requested as given. `directory` is only added when the path ends in a slash. Before, it replaced the last part of the path, which broke other certificate authorities.
* Orders, authorizations and certificates are requested with POST-as-GET, as RFC 8555 requires. This needs an existing account, which is looked up when it isn't loaded yet.
* Rejected nonces are retried up to three times. `NoNonceException` is thrown when the server provides none, instead of requesting one forever.
* An empty response throws `InvalidServerResponseException` where `null` was returned before.
* Certificate requests list every domain as alternative name, the first was missing. The subject is the first domain which isn't a wildcard, and is left out when it exceeds 64 characters.
* Revoking a certificate looks up the account when it isn't loaded yet, and falls back to signing with the key alone.
* The `HttpClient` passed to the client is no longer modified, the user agent is set per request.
* With `IHttpClientFactory`, a client is created per request, so DNS changes are picked up.
* The library has nullable annotations, which can cause new compiler warnings.

### Added
* .NET 10 and .NET 11 targets, with support for trimming and native AOT.
* `AddAcmeClient` and `AddKeyedAcmeClient`.
* Traces, metrics and logs, see `AcmeTelemetry`.
* ECDSA account and certificate keys.
* `GetCertificateChainAsync`, `WaitForOrderAsync` and `WaitForAuthorizationAsync`.
* `GetRenewalInfoAsync` (RFC 9773), `AcmeCertificateId`, and `AcmeOrderOptions` for profiles and replacements.
* `ACMEException.RetryAfter`.
* The `Deactivated` and `Expired` statuses.
* `InitializeAsync` accepts a cancellation token.

### Fixed
* Looking up the account a second time with the same client was rejected by the server.
* Pre-authorization requests and new orders were malformed for strict servers.
* Error responses without a content type caused a `NullReferenceException`.
* Order locations are kept when the server doesn't repeat them.

### Deprecated
* `AuthorizeChallenge` and `PreAuthorizationRequest`, which the library no longer uses.
* `ACMEEnvironment.StagingV1` and `ProductionV1`, Let's Encrypt has shut ACME v1 down.
