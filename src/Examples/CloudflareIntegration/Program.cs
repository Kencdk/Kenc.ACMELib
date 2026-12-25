namespace CloudflareIntegration
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Threading.Tasks;
    using CommandLine;
    using Kenc.ACMELib;
    using Kenc.ACMELib.ACMEObjects;
    using Kenc.Cloudflare.Core;
    using Kenc.Cloudflare.Core.Clients;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Hosting;
    using OpenTelemetry;
    using OpenTelemetry.Metrics;
    using OpenTelemetry.Resources;
    using OpenTelemetry.Trace;

    internal class Program
    {
        private static Options options;

        private static async Task Main(string[] args)
        {
            Console.WriteLine("Kenc.ACMEClient example");
            Console.WriteLine("USE AT OWN RISK");
            Console.WriteLine("This program uses the LetsEncrypt STAGING environment by default");
            Console.WriteLine("WARNING: Encryption key is stored UNPROTECTED in bin folder");
            Console.WriteLine("============================================================\n\n");

            (await Parser.Default.ParseArguments<Options>(args)
              .WithParsedAsync(RunOptions))
              .WithNotParsed(HandleParseError);
        }

        private static async Task RunOptions(Options options)
        {
            if (!string.IsNullOrEmpty(options.Key) && !File.Exists(options.Key))
            {
                throw new FileNotFoundException($"{options.Key} couldn't be found.");
            }

            Program.options = options;

            HostApplicationBuilder builder = Host.CreateApplicationBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Cloudflare:Username"] = options.Username,
                ["Cloudflare:ApiKey"] = options.ApiKey,
                ["Cloudflare:Endpoint"] = CloudflareAPIEndpoint.V4Endpoint.ToString(),
            });

            using AsymmetricAlgorithm accountKey = AccountKey.LoadOrCreate(options.Key);
            builder.Services.AddCloudflareClient(builder.Configuration.GetSection("Cloudflare"));
            builder.Services.AddAcmeClient(acme =>
            {
                acme.DirectoryUri = new Uri(options.Environment == AcmeEnvironment.ProductionV2 ? ACMEEnvironment.ProductionV2 : ACMEEnvironment.StagingV2);
                acme.AccountKey = accountKey;
            });
            builder.Services.AddSingleton(options);

            // System.Net.Http is the built-in instrumentation of HttpClient, its spans are nested in the ACME operations.
            OpenTelemetryBuilder telemetry = builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService("kenc-acme-cloudflare-example"))
                .WithTracing(tracing => tracing.AddSource(AcmeTelemetry.ActivitySourceName, "System.Net.Http"))
                .WithMetrics(metrics => metrics.AddMeter(AcmeTelemetry.MeterName, "System.Net.Http"));
            if (!string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            {
                telemetry.UseOtlpExporter();
            }

            builder.Services.AddSingleton<OrderDomains>();

            using IHost host = builder.Build();
            await host.StartAsync();

            OrderDomains orderDomains = host.Services.GetRequiredService<OrderDomains>();
            await orderDomains.ValidateCloudflareConnection();
            await orderDomains.ValidateACMEConnection();

            Order order = await orderDomains.ValidateDomains();
            order = await orderDomains.ValidateOrder(order);
            await orderDomains.RetrieveCertificates(order);
            await host.StopAsync();
        }

        private static void HandleParseError(IEnumerable<Error> errs)
        {
            //handle errors
        }

        public static void Log(string message, bool verbose = false)
        {
            if (verbose && !options.Verbose)
            {
                return;
            }

            Console.Write(message);
        }

        public static void LogLine(string message, bool verbose = false)
        {
            if (verbose && !options.Verbose)
            {
                return;
            }

            Console.WriteLine(message);
        }
    }
}
