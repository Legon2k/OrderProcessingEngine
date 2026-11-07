using System.Diagnostics;
using Microsoft.AspNetCore.Mvc.Filters;

namespace OrderProcessingEngine.Api.Common.Filters;

/// <summary>
/// Classic MVC Action Filter demonstrating execution interception in the Controller pipeline.
/// </summary>
public sealed class TrackPerformanceFilter(ILogger<TrackPerformanceFilter> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Code executed BEFORE the controller action
        var actionName = context.ActionDescriptor.DisplayName;
        var stopwatch = Stopwatch.StartNew();

        // Execute the targeted action
        var executedContext = await next();

        // Code executed AFTER the controller action
        stopwatch.Stop();

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "Action '{ActionName}' executed in {ElapsedMilliseconds} ms",
                actionName,
                stopwatch.ElapsedMilliseconds);
        }
    }
}
