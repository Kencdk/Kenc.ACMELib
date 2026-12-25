# About #
Kenc.ACMELib is a client for services supporting the [ACME protocol](https://www.rfc-editor.org/rfc/rfc8555) for certificate acquisition, such as Let's Encrypt.

# How to use #
Register the client in your service collection. It is a singleton, and its options are validated when the host starts.

```C#
builder.Services.AddAcmeClient(options =>
{
    options.DirectoryUri = new Uri(ACMEEnvironment.StagingV2);
    options.AccountKey = accountKey; // RSA or ECDSA, store it: it is your account.
});
```

Use `AddKeyedAcmeClient` for several certificate authorities or accounts. Without dependency injection, create the client yourself:

```C#
var client = new ACMEClient(new Uri(ACMEEnvironment.StagingV2), accountKey, httpClient);
```

Then inject `IACMEClient` and order a certificate:

```C#
var timeout = TimeSpan.FromMinutes(5);
await client.RegisterAsync(["mailto:email@domain.test"]);
Order order = await client.OrderAsync([new OrderIdentifier { Type = "dns", Value = "domain.test" }]);

foreach (Uri uri in order.Authorizations)
{
    AuthorizationChallengeResponse authorization = await client.GetAuthorizationChallengeAsync(uri);
    AuthorizationChallenge challenge = authorization.Challenges.Single(x => x.Type == "dns-01");

    // create a TXT record for _acme-challenge.domain.test with challenge.AuthorizationToken here.
    await client.CompleteChallengeAsync(challenge.Url, challenge.Token, challenge.AuthorizationToken);
    await client.WaitForAuthorizationAsync(uri, timeout);
}

using var certificateKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
order = await client.WaitForOrderAsync(order, timeout);
order = await client.RequestCertificateAsync(order, certificateKey);
order = await client.WaitForOrderAsync(order, timeout);
X509Certificate2Collection chain = await client.GetCertificateChainAsync(order);
```

# Renewing #
Ask the server when to renew instead of counting days, certificate lifetimes are getting shorter.

```C#
RenewalInfo renewal = await client.GetRenewalInfoAsync(certificate);
if (renewal.SuggestedWindow.PickRenewalTime() <= DateTimeOffset.UtcNow)
{
    await client.OrderAsync(identifiers, new AcmeOrderOptions { Replaces = AcmeCertificateId.Create(certificate) });
}
```

Set `AcmeOrderOptions.Profile` to choose one of the profiles in `ACMEDirectory.Meta.Profiles`.

# Resilience #
The client replaces rejected nonces itself. Requests are signed for a single use, so exclude POST from any retry handler you add:

```C#
builder.Services.AddAcmeClient(...)
    .AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());
```

When rate limited, `RateLimitedException.RetryAfter` has the delay the server asked for.

# Telemetry #
```C#
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(AcmeTelemetry.ActivitySourceName, "System.Net.Http"))
    .WithMetrics(metrics => metrics.AddMeter(AcmeTelemetry.MeterName, "System.Net.Http"));
```

* Spans named `acme <operation>`, with `acme.operation`, `server.address` and, for failures, `error.type`.
* `acme.client.operation.duration`, a histogram in seconds with the same attributes.
* `acme.client.nonce.rejections`, a counter with `server.address`.

Keys, tokens, nonces, contacts and domains are never recorded.

For complete programs, see the [Examples folder on GitHub](https://github.com/Kencdk/Kenc.ACMELib/tree/main/src/Examples).
