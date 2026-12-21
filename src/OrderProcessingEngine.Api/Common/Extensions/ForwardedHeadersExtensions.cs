using Microsoft.AspNetCore.HttpOverrides;

namespace OrderProcessingEngine.Api.Common.Extensions;

public sealed class ForwardedHeadersConfigOptions
{
    public const string SectionName = "ForwardedHeaders";

    // Limit to 1 hop so a direct untrusted client cannot spoof leftmost X-Forwarded-For values
    public int ForwardLimit { get; set; } = 1;

    // Default RFC 1918 private networks covering Kubernetes Pods/Ingress and Docker bridge networks
    public IReadOnlyList<string> KnownNetworks { get; set; } =
    [
        "10.0.0.0/8",
        "172.16.0.0/12",
        "192.168.0.0/16"
    ];
}

public static class ForwardedHeadersExtensions
{
    public static IServiceCollection AddApiForwardedHeaders(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var configOptions = configuration
            .GetSection(ForwardedHeadersConfigOptions.SectionName)
            .Get<ForwardedHeadersConfigOptions>() ?? new ForwardedHeadersConfigOptions();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = Math.Max(1, configOptions.ForwardLimit);

            // .NET 10+ uses KnownIPNetworks with System.Net.IPNetwork (KnownNetworks is obsolete: ASPDEPR005)
            foreach (var cidr in configOptions.KnownNetworks)
            {
                if (System.Net.IPNetwork.TryParse(cidr, out var network))
                {
                    options.KnownIPNetworks.Add(network);
                }
            }
        });

        return services;
    }
}
