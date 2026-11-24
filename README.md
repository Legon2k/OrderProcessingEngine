# OrderProcessingEngine

High-performance, event-driven order processing engine built with Clean Architecture, Domain-Driven Design (DDD), CQRS, and .NET 10.

---

## Architecture Overview

The solution adheres strictly to Clean Architecture principles, ensuring total isolation of domain invariants from external infrastructure and presentation concerns.

```mermaid
graph TD
    Client[Client / Frontend] --> API[OrderProcessingEngine.Api]
    API --> App[OrderProcessingEngine.Application]
    App --> Domain[OrderProcessingEngine.Domain]
    API --> Infra[OrderProcessingEngine.Infrastructure]
    Infra -.-> App
    Infra --> DB[(PostgreSQL 17)]

    subgraph Outbox Processing
        Worker[OutboxProcessorBackgroundService] -->|FOR UPDATE SKIP LOCKED| DB
        Worker -->|MediatR IPublisher| App
    end
```

### Key Architectural Highlights

* **Rich Domain Model (DDD):**
  * `Order` aggregate root with private setters, backing fields, and encapsulated business invariants.
  * Strongly-typed IDs (`OrderId`, `CustomerId`, `OrderItemId`, `ProductId`) backed by `readonly record struct` with native `IParsable<T>` route binding support.
  * Immutable Value Objects (`Money`, `Currency`, `Address`) with embedded validation and banking rounding.
  * Pure Domain Events (`OrderCreatedDomainEvent`, `OrderItemAddedDomainEvent`, `OrderPaidDomainEvent`).
* **CQRS & Application Pipeline (MediatR):**
  * Explicit command/query separation via `ICommand<T>` and `IQuery<T>`.
  * Type-safe `Result<T>` and `Error` pattern (complete elimination of exceptions for business flow control).
  * Fast read-model projections (`GetOrderByIdQuery`) using EF Core `.AsNoTracking()`.
  * Open Pipeline Behaviors:
    * `LoggingBehavior`: Execution timing and slow request warnings (>500 ms).
    * `ValidationBehavior`: Automatic FluentValidation execution returning `Result.Failure(Error.Validation(...))` without throwing exceptions.
* **Transactional Outbox Pattern (End-to-End):**
  * **Persistence:** `ConvertDomainEventsToOutboxMessagesInterceptor` atomically persists domain events to `outbox_messages` (`content` stored as native PostgreSQL `jsonb`) within the same database transaction, eliminating the Dual-Write problem.
  * **Background Worker:** `OutboxProcessorBackgroundService` concurrently polls pending batches using `SELECT ... WHERE processed_on_utc IS NULL ORDER BY occurred_on_utc LIMIT 20 FOR UPDATE SKIP LOCKED` inside `CreateExecutionStrategy()`. Provides safe horizontal scaling across multiple replicas without distributed locks.
  * Partial index (`WHERE processed_on_utc IS NULL`) ensuring sub-millisecond batch acquisition.
* **Persistence & Concurrency (EF Core & PostgreSQL 17):**
  * Fluent API mappings via `IEntityTypeConfiguration<T>` in `Infrastructure` (zero domain pollution).
  * Native `.ComplexProperty(...)` mapping for Value Objects.
  * Automated audit trail via Shadow Properties (`created_at_utc`, `updated_at_utc`).
  * Optimistic Concurrency Control (OCC) using PostgreSQL's system column `xmin` (`.IsRowVersion()`).
* **Presentation Layer (REPR Pattern):**
  * Minimal APIs organized via Request-Endpoint-Response (one endpoint per file: `CreateOrderEndpoint`, `PayOrderEndpoint`, `GetOrderByIdEndpoint`).
  * RFC 7807 compliant `ProblemDetails` error responses via centralized `ResultExtensions`.
  * Interactive documentation with Scalar UI (`/scalar/v1`).
* **Testing Strategy:**
  * **Unit Tests:** xUnit & FluentAssertions testing domain invariants, money arithmetic, and pipeline behaviors.
  * **Architecture Tests:** NetArchTest verifying strict dependency direction.
  * **Integration Tests:** `Testcontainers.PostgreSql` spinning up temporary, isolated Docker containers on-demand with automatic EF Core migration execution.

---

## Tech Stack

* **Platform:** .NET 10 (C# latest)
* **Architecture:** Clean Architecture, DDD, CQRS, REPR
* **Mediator & Validation:** MediatR, FluentValidation
* **ORM:** Entity Framework Core (Npgsql)
* **Database:** PostgreSQL 17 (Alpine)
* **API & Documentation:** Minimal APIs, OpenAPI, Scalar API Reference
* **Testing:** xUnit, FluentAssertions, NetArchTest, Testcontainers.PostgreSql

---

## Available Endpoints (v2)

| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `POST` | `/api/v2/orders` | Creates a new order (`PendingPayment`) |
| `POST` | `/api/v2/orders/{id}/pay` | Marks an order as `Paid` |
| `GET` | `/api/v2/orders/{id}` | Retrieves order details by strongly-typed `OrderId` |
| `GET` | `/healthz` | Database connectivity & liveness health check |
| `GET` | `/scalar/v1` | Interactive Scalar API Reference |

---

## Local Development Setup

### 1. Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Docker & Docker Compose](https://www.docker.com/)
* EF Core CLI tool (`dotnet tool restore` or `dotnet tool install --global dotnet-ef`)

### 2. Environment Configuration
Create a local `.env` file from the provided template:
```bash
cp .env.example .env
```

### 3. Start PostgreSQL
Launch the database container:
```bash
docker compose up -d
```

### 4. Configure Local User Secrets
Set your connection string in the local user secret store (matching values in your `.env`):
```bash
dotnet user-secrets set "ConnectionStrings:Database" "Host=localhost;Port=5432;Database=order_processing_db;Username=<USER>;Password=<PASSWORD>" --project src/OrderProcessingEngine.Api
```

### 5. Apply Database Migrations
Run pending migrations against the local database:
```bash
dotnet ef database update --project src/OrderProcessingEngine.Infrastructure --startup-project src/OrderProcessingEngine.Api
```

### 6. Run the Test Suite
Execute all unit, architecture, and Testcontainers integration tests:
```bash
dotnet test
```

### 7. Run the Application
Start the API service:
```bash
dotnet run --project src/OrderProcessingEngine.Api
```

* **Interactive API Reference:** `http://localhost:<port>/scalar/v1`
* **Health Check:** `http://localhost:<port>/healthz`
