using System.ComponentModel.DataAnnotations;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OrderProcessingEngine.Api.Common.Extensions;
using OrderProcessingEngine.Api.Common.Filters;
using OrderProcessingEngine.Application.Common.Results;
using OrderProcessingEngine.Application.Orders.Commands.CreateOrder;
using OrderProcessingEngine.Application.Orders.Queries.GetOrderById;
using OrderProcessingEngine.Domain.Orders.Enums;

namespace OrderProcessingEngine.Api.Controllers;

[ApiController]
[Route("api/v1/mvc-orders")]
[Tags("Orders v1 (MVC Controllers)")] // Explicit group title for Scalar/OpenAPI
[Authorize(Policy = AuthenticationExtensions.CustomerOrAdminPolicy)]
[EnableRateLimiting(RateLimitingExtensions.OrdersPolicyName)]
[ServiceFilter(typeof(TrackPerformanceFilter))]
public sealed class OrdersController(
    ISender sender,
    ILogger<OrdersController> logger) : ControllerBase
{
    // GET: api/v1/mvc-orders/{id}
    [HttpGet("{id:guid}")]
    [EndpointSummary("[Deprecated] Gets an order by ID via legacy MVC controller")]
    [EndpointDescription("Legacy v1 endpoint sharing the Application CQRS layer and HybridCache. Migrate to GET /api/v2/orders/{id}.")]
    [ProducesResponseType(typeof(OrderDetailsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<OrderDetailsResponse>> GetById(
        [FromRoute] Guid id,
        CancellationToken cancellationToken)
    {
        AddDeprecationHeaders($"/api/v2/orders/{id}");

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Processing legacy v1 GET request for order: {OrderId}", id);
        }

        var result = await sender.Send(new GetOrderByIdQuery(id), cancellationToken);
        if (result.IsFailure)
        {
            return MapErrorToProblem(result.Error);
        }

        var dto = result.Value;
        var response = new OrderDetailsResponse(
            OrderId: dto.Id,
            CustomerId: dto.CustomerId,
            TotalAmount: dto.TotalAmount,
            Status: dto.Status);

        return Ok(response);
    }

    // POST: api/v1/mvc-orders
    [HttpPost]
    [EndpointSummary("[Deprecated] Creates an order via legacy MVC controller")]
    [EndpointDescription("Legacy v1 endpoint using DataAnnotations validation without Idempotency-Key. Migrate to POST /api/v2/orders.")]
    [ProducesResponseType(typeof(CreateOrderMvcResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<CreateOrderMvcResponse>> Create(
        [FromBody] CreateOrderMvcRequest request,
        CancellationToken cancellationToken)
    {
        AddDeprecationHeaders("/api/v2/orders");

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Processing legacy v1 POST request for customer: {CustomerId}", request.CustomerId);
        }

        var command = new CreateOrderCommand(
            request.CustomerId,
            request.Street,
            request.City,
            request.PostalCode,
            request.Country,
            request.Currency,
            request.Items.Select(i => new CreateOrderItemDto(i.ProductId, i.UnitPrice, i.Quantity)).ToList());

        var result = await sender.Send(command, cancellationToken);
        if (result.IsFailure)
        {
            return MapErrorToProblem(result.Error);
        }

        var createdOrderId = result.Value.Value;
        var response = new CreateOrderMvcResponse(createdOrderId, OrderStatus.PendingPayment.ToString());

        return CreatedAtAction(nameof(GetById), new { id = createdOrderId }, response);
    }

    private void AddDeprecationHeaders(string successorPath)
    {
        // RFC 8594 deprecation signaling for clients migrating from v1 MVC to v2 Minimal API
        Response.Headers.Append("Deprecation", "true");
        Response.Headers.Append("Link", $"<{successorPath}>; rel=\"successor-version\"");
    }

    private ObjectResult MapErrorToProblem(Error error)
    {
        if (error.Type == ErrorType.Validation && error.ValidationErrors is { Count: > 0 })
        {
            var validationDetails = new ValidationProblemDetails(
                error.ValidationErrors.ToDictionary(kvp => kvp.Key, kvp => kvp.Value))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = error.Code,
                Detail = error.Description
            };

            var result = new BadRequestObjectResult(validationDetails);
            result.ContentTypes.Add("application/problem+json");
            return result;
        }

        var statusCode = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status500InternalServerError
        };

        return Problem(
            statusCode: statusCode,
            title: error.Code,
            detail: error.Description);
    }
}

// Legacy v1 Request and Response DTOs (DataAnnotations attached to primary constructor parameters for MVC ModelMetadata)
public sealed record CreateOrderMvcRequest(
    [Required] Guid CustomerId,
    [Required, StringLength(200)] string Street,
    [Required, StringLength(100)] string City,
    [Required, StringLength(20)] string PostalCode,
    [Required, StringLength(100)] string Country,
    [Required, StringLength(3, MinimumLength = 3)] string Currency,
    [Required, MinLength(1)] List<CreateOrderMvcItemRequest> Items);

public sealed record CreateOrderMvcItemRequest(
    [Required] Guid ProductId,
    [Range(1, int.MaxValue)] int Quantity,
    [Range(0.01, 1_000_000)] decimal UnitPrice);

public sealed record CreateOrderMvcResponse(Guid OrderId, string Status);
public sealed record OrderDetailsResponse(Guid OrderId, Guid CustomerId, decimal TotalAmount, string Status);
