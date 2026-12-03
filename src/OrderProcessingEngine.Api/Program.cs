using OrderProcessingEngine.Api.Common.Extensions;
using FluentValidation;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using OrderProcessingEngine.Api.Common.Filters;
using OrderProcessingEngine.Api.Endpoints;
using OrderProcessingEngine.Api.Middleware;
using OrderProcessingEngine.Application;
using OrderProcessingEngine.Domain.Common.Json;
using OrderProcessingEngine.Domain.Orders.ValueObjects;
using OrderProcessingEngine.Infrastructure;
using OrderProcessingEngine.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Enable OpenTelemetry Tracing, Metrics, and Structured Logs
builder.AddObservability();

builder.Services.AddScoped<TrackPerformanceFilter>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new StronglyTypedIdJsonConverter<OrderId>());
    options.SerializerOptions.Converters.Add(new StronglyTypedIdJsonConverter<CustomerId>());
});

// --- Core Services & ProblemDetails Configuration ---
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        // Enforce RFC 7807 compliance metadata
        context.ProblemDetails.Instance = $"{context.HttpContext.Request.Method} {context.HttpContext.Request.Path}";
    };
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// --- OpenAPI & Documentation ---
builder.Services.AddOpenApi();

// --- Validation & Endpoint Discovery ---
var apiAssembly = typeof(Program).Assembly;
builder.Services.AddValidatorsFromAssembly(apiAssembly);
builder.Services.AddEndpoints(apiAssembly);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddApiRateLimiting(builder.Configuration);

// Add classic MVC Controllers support
builder.Services.AddControllers();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        // Explicitly create a HashSet instance for ISet<OpenApiTag>
        document.Tags = new HashSet<OpenApiTag>
        {
            new() { Name = "Orders v1 (MVC Controllers)", Description = "Legacy controller endpoints" },
            new() { Name = "Orders v2 (Minimal API)", Description = "Modern high-performance endpoints" }
        };

        return Task.CompletedTask;
    });
});

builder.Services.AddHealthChecks();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApplicationDbContext>("database");

var app = builder.Build();

// --- Middleware Pipeline ---
app.UseExceptionHandler(); // Triggers IExceptionHandler registered above
app.UseStatusCodePages();   // Converts empty error status codes (e.g., 404/401) to ProblemDetails responses

// Expose API documentation in Development or for local Docker runs
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("EnableSwaggerUI", true))
{
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.WithTitle("Order Processing Engine API");
        options.WithTheme(ScalarTheme.Moon);
    });
}

// Will keep db connection in secrets
if (builder.Environment.IsEnvironment("QA"))
{
    builder.Configuration.AddUserSecrets<Program>(optional: true);
}

app.UseRateLimiter(); // Enforces rate limiting policies before endpoint execution

// Map classic Controller routes
app.MapControllers();

// --- Map Minimal API Endpoints ---
app.MapEndpoints();

app.MapHealthChecks("/healthz");

app.Run();

// Required for WebApplicationFactory in integration tests
public partial class Program;
