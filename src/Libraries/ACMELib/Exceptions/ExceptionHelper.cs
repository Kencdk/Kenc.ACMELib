namespace Kenc.ACMELib.Exceptions
{
    using System;
    using System.Collections.Generic;
    using Kenc.ACMELib.ACMEResponses;
    using Kenc.ACMELib.Exceptions.API;

    /// <summary>
    /// Helps find the right exception for acme problems.
    /// </summary>
    public static class ExceptionHelper
    {
        // Activator.CreateInstance would lose these constructors when trimming.
        private static readonly Dictionary<string, Func<int, string?, ACMEException>> KnownExceptions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["urn:ietf:params:acme:error:accountdoesnotexist"] = static (status, detail) => new AccountDoesNotExistException(status, detail),
            ["urn:ietf:params:acme:error:badcsr"] = static (status, detail) => new BadCSRException(status, detail),
            ["urn:ietf:params:acme:error:badnonce"] = static (status, detail) => new BadNonceException(status, detail),
            ["urn:ietf:params:acme:error:badpublickey"] = static (status, detail) => new BadPublicKeyException(status, detail),
            ["urn:ietf:params:acme:error:badrevocationreason"] = static (status, detail) => new BadRevocationReasonException(status, detail),
            ["urn:ietf:params:acme:error:badsignaturealgorithm"] = static (status, detail) => new BadSignatureAlgorithmException(status, detail),
            ["urn:ietf:params:acme:error:caa"] = static (status, detail) => new CAAException(status, detail),
            ["urn:ietf:params:acme:error:connection"] = static (status, detail) => new ConnectionException(status, detail),
            ["urn:ietf:params:acme:error:dns"] = static (status, detail) => new DNSException(status, detail),
            ["urn:ietf:params:acme:error:externalaccountrequired"] = static (status, detail) => new ExternalAccountRequiredException(status, detail),
            ["urn:ietf:params:acme:error:incorrectresponse"] = static (status, detail) => new IncorrectResponseException(status, detail),
            ["urn:ietf:params:acme:error:invalidcontact"] = static (status, detail) => new InvalidContactException(status, detail),
            ["urn:ietf:params:acme:error:malformed"] = static (status, detail) => new MalformedException(status, detail),
            ["urn:ietf:params:acme:error:ordernotready"] = static (status, detail) => new OrderNotReadyException(status, detail),
            ["urn:ietf:params:acme:error:ratelimited"] = static (status, detail) => new RateLimitedException(status, detail),
            ["urn:ietf:params:acme:error:rejectedidentifier"] = static (status, detail) => new RejectedIdentifierException(status, detail),
            ["urn:ietf:params:acme:error:serverinternal"] = static (status, detail) => new ServerInternalException(status, detail),
            ["urn:ietf:params:acme:error:tls"] = static (status, detail) => new TLSException(status, detail),
            ["urn:ietf:params:acme:error:unauthorized"] = static (status, detail) => new UnauthorizedException(status, detail),
            ["urn:ietf:params:acme:error:unsupportedcontact"] = static (status, detail) => new UnsupportedContactException(status, detail),
            ["urn:ietf:params:acme:error:unsupportedidentifier"] = static (status, detail) => new UnsupportedIdentifierException(status, detail),
            ["urn:ietf:params:acme:error:useractionrequired"] = static (status, detail) => new UserActionRequiredException(status, detail),
        };

        /// <summary>
        /// Throw an exception based on the <paramref name="problem"/>
        /// </summary>
        /// <param name="problem">Problem from the ACME protocol.</param>
        public static void ThrowException(Problem problem)
        {
            throw CreateException(problem);
        }

        internal static ACMEException CreateException(Problem problem)
        {
            if (problem == null)
            {
                throw new ArgumentNullException(nameof(problem));
            }

            return problem.Type != null && KnownExceptions.TryGetValue(problem.Type, out Func<int, string?, ACMEException>? create)
                ? create(problem.Status, problem.Detail)
                : new ACMEException(problem.Status, problem.Detail, problem.Type);
        }
    }
}
