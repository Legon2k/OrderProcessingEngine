using FluentValidation;
using OrderProcessingEngine.Api.Common.Filters;
using OrderProcessingEngine.Api.Endpoints;
using OrderProcessingEngine.Api.Middleware;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScoped<TrackPerformanceFilter>();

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

// TODO: Register Application & Infrastructure layer modules here later
// builder.Services.AddApplication();
// builder.Services.AddInfrastructure(builder.Configuration);

// Add classic MVC Controllers support
builder.Services.AddControllers();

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

// Map classic Controller routes
app.MapControllers();

// --- Map Minimal API Endpoints ---
app.MapEndpoints();

app.Run();

// Required for WebApplicationFactory in integration tests
public partial class Program;
