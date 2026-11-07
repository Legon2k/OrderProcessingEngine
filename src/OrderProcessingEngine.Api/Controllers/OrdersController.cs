using Microsoft.AspNetCore.Mvc;
using OrderProcessingEngine.Api.Common.Filters;

namespace OrderProcessingEngine.Api.Controllers;

[ApiController] // Automatically enables model validation and HTTP 400 responses on binding failure
[Route("api/v1/mvc-orders")] // Base route for this controller
[ServiceFilter(typeof(TrackPerformanceFilter))] // Attaches our custom MVC Action Filter
public sealed class OrdersController(ILogger<OrdersController> logger) : ControllerBase
{
    // GET: api/v1/mvc-orders/{id}
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(OrderDetailsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult GetById([FromRoute] Guid id)
    {
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Processing GET request for order: {OrderId}", id);
        }

        // Simulation: pretend we fetched this from a database
        var order = new OrderDetailsResponse(
            OrderId: id,
            CustomerId: Guid.NewGuid(),
            TotalAmount: 250.00m,
            Status: "Completed");

        return Ok(order);
    }

    // POST: api/v1/mvc-orders
    [HttpPost]
    [ProducesResponseType(typeof(CreateOrderMvcResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public IActionResult Create([FromBody] CreateOrderMvcRequest request)
    {
        logger.LogInformation("Processing POST request for customer: {CustomerId}", request.CustomerId);

        // Built-in DataAnnotations/ModelState validation check
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var createdOrderId = Guid.NewGuid();
        var response = new CreateOrderMvcResponse(createdOrderId, "Created");

        // Returns HTTP 201 Created with Location header pointing to GetById
        return CreatedAtAction(nameof(GetById), new { id = createdOrderId }, response);
    }
}

// Request and Response DTOs
public sealed record CreateOrderMvcRequest(Guid CustomerId, decimal Amount);
public sealed record CreateOrderMvcResponse(Guid OrderId, string Status);
public sealed record OrderDetailsResponse(Guid OrderId, Guid CustomerId, decimal TotalAmount, string Status);
