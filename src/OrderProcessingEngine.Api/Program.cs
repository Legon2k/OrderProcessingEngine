using FluentValidation;
using Microsoft.OpenApi;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Api.Common.Filters;
using OrderProcessingEngine.Api.Endpoints;
using OrderProcessingEngine.Api.Middleware;
using OrderProcessingEngine.Application;
using OrderProcessingEngine.Domain.Common.Json;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using OrderProcessingEngine.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Load local user secrets in QA environment BEFORE services read configuration
if (builder.Environment.IsEnvironment("QA"))
{
    builder.Configuration.AddUserSecrets<Program>(optional: true);
}

// --- Observability (OpenTelemetry Tracing, Metrics & Structured Logs) ---
builder.AddObservability();

builder.Services.AddScoped<TrackPerformanceFilter>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new StronglyTypedIdJsonConverter<OrderId>());
    options.SerializerOptions.Converters.Add(new StronglyTypedIdJsonConverter<CustomerId>());
});

// --- Core Services, Reverse Proxy Headers & ProblemDetails Configuration ---
builder.Services.AddApiForwardedHeaders(builder.Configuration);

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        // Enforce RFC 7807 compliance metadata
        context.ProblemDetails.Instance = $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// --- Auth & Security ---
builder.Services.AddApiSecurity(builder.Configuration);

// --- Validation & Endpoint Discovery ---
var apiAssembly = typeof(Program).Assembly;
builder.Services.AddValidatorsFromAssembly(apiAssembly);
builder.Services.AddEndpoints(apiAssembly);

// --- Application, Infrastructure & Rate Limiting ---
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApiRateLimiting(builder.Configuration);

// Add classic MVC Controllers support
builder.Services.AddControllers();

// --- OpenAPI & Scalar Documentation ---
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
    options.AddSchemaTransformer<StronglyTypedIdSchemaTransformer>();
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Tags = new HashSet<OpenApiTag>
        {
            new() { Name = "Orders v1 (MVC Controllers)", Description = "Legacy controller endpoints" },
            new() { Name = "Orders v2 (Minimal API)", Description = "Modern high-performance endpoints" }
        };

        return Task.CompletedTask;
    });
});

builder.Services.AddProductionHealthChecks();

var app = builder.Build();

// --- Middleware Pipeline ---
app.UseForwardedHeaders();  // Must run first so RateLimiter, Auth, and OTel see the real client IP & proto
app.UseExceptionHandler();  // Triggers IExceptionHandler registered above
app.UseStatusCodePages();   // Converts empty error status codes (e.g., 404/401) to ProblemDetails responses
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();       // Enforces rate limiting policies before endpoint execution

// Expose API documentation in Development or for local Docker runs
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("EnableSwaggerUI", true))
{
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("Order Processing Engine API");
        options.WithTheme(ScalarTheme.Moon);
        options.WithPreferredScheme("Bearer");
    });
}

// Map classic Controller routes
app.MapControllers();

// --- Map Minimal API Endpoints & Kubernetes Health Probes ---
app.MapEndpoints();
app.MapProductionHealthChecks();

app.Run();

// Required for WebApplicationFactory in integration tests
public partial class Program;
