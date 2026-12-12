using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using OrderProcessingEngine.Api.Common.Security;
using OrderProcessingEngine.Application.Common.Interfaces;
using OrderProcessingEngine.Application.Common.Security;

namespace OrderProcessingEngine.Api.Common.Extensions;

public sealed class JwtAuthOptions
{
    public const string SectionName = "Authentication";

    public string Authority { get; set; } = "http://localhost:8180/realms/order-processing";
    public string? MetadataAddress { get; set; }
    public string Audience { get; set; } = "order-processing-api";
    public bool RequireHttpsMetadata { get; set; }
    public IReadOnlyList<string> AdditionalValidIssuers { get; set; } = [];
}

public static class AuthenticationExtensions
{
    public const string CustomerOrAdminPolicy = "CustomerOrAdmin";
    public const string AdminOnlyPolicy = "AdminOnly";

    public static IServiceCollection AddApiSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var jwtOptions = configuration
            .GetSection(JwtAuthOptions.SectionName)
            .Get<JwtAuthOptions>() ?? new JwtAuthOptions();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

        var validIssuers = new List<string> { jwtOptions.Authority };
        validIssuers.AddRange(jwtOptions.AdditionalValidIssuers);

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // Preserve standard OIDC claim names ("sub", "roles", "preferred_username")
                options.MapInboundClaims = false;
                options.Authority = jwtOptions.Authority;
                options.Audience = jwtOptions.Audience;
                options.RequireHttpsMetadata = jwtOptions.RequireHttpsMetadata;

                if (!string.IsNullOrWhiteSpace(jwtOptions.MetadataAddress))
                {
                    options.MetadataAddress = jwtOptions.MetadataAddress;
                }

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuers = validIssuers,
                    ValidateAudience = true,
                    ValidAudience = jwtOptions.Audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    NameClaimType = "sub",
                    RoleClaimType = "roles"
                };

                // Return RFC 7807 ProblemDetails on 401 Unauthorized and 403 Forbidden
                options.Events = new JwtBearerEvents
                {
                    OnChallenge = async context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;

                        var problemDetailsService = context.HttpContext.RequestServices
                            .GetRequiredService<IProblemDetailsService>();

                        await problemDetailsService.WriteAsync(new ProblemDetailsContext
                        {
                            HttpContext = context.HttpContext,
                            ProblemDetails = new ProblemDetails
                            {
                                Status = StatusCodes.Status401Unauthorized,
                                Title = "Authentication.Unauthorized",
                                Detail = string.IsNullOrWhiteSpace(context.ErrorDescription)
                                    ? "Authentication is required. Provide a valid Bearer JWT token."
                                    : context.ErrorDescription,
                                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.2"
                            }
                        });
                    },
                    OnForbidden = async context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;

                        var problemDetailsService = context.HttpContext.RequestServices
                            .GetRequiredService<IProblemDetailsService>();

                        await problemDetailsService.WriteAsync(new ProblemDetailsContext
                        {
                            HttpContext = context.HttpContext,
                            ProblemDetails = new ProblemDetails
                            {
                                Status = StatusCodes.Status403Forbidden,
                                Title = "Authorization.Forbidden",
                                Detail = "You do not have sufficient permissions to access this resource.",
                                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.4"
                            }
                        });
                    }
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(CustomerOrAdminPolicy, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(AppRoles.Customer, AppRoles.Admin))
            .AddPolicy(AdminOnlyPolicy, policy =>
                policy.RequireAuthenticatedUser()
                      .RequireRole(AppRoles.Admin));

        return services;
    }
}
