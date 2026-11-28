# OrderProcessingEngine

High-performance, event-driven distributed order processing engine built with Clean Architecture, Domain-Driven Design (DDD), CQRS, Transactional Outbox/Inbox, HybridCache, OpenTelemetry, and .NET 10.

---

## Architecture Overview

The solution follows Clean Architecture principles with strict separation of domain invariants, application use cases, and distributed infrastructure.

```mermaid
graph TD
    Client[Client / Frontend] --> API[OrderProcessingEngine.Api]
    API --> App[OrderProcessingEngine.Application]
    App --> Domain[OrderProcessingEngine.Domain]
    API --> Infra[OrderProcessingEngine.Infrastructure]
    Infra -.-> App

    Infra --> DB[(PostgreSQL 17)]
    App <-->|HybridCache L1 + L2| Redis[(Redis 7)]

    subgraph Event-Driven Messaging
        Worker[OutboxProcessorBackgroundService] -->|FOR UPDATE SKIP LOCKED| DB
        Worker -->|MassTransit Publish| RMQ[[RabbitMQ 3]]
        RMQ -->|Consume| Consumer[OrderCreatedIntegrationEventConsumer]
        Consumer -->|Idempotent Inbox Tx| DB
    end

    API -.->|OTLP Traces, Metrics, Logs| Aspire[Aspire Dashboard]
    Infra -.->|OTLP| Aspire
```

### Key Architectural Highlights

* **Rich Domain Model (DDD):**
  * `Order` aggregate root with private setters, backing fields, and encapsulated business invariants.
  * Strongly-typed IDs (`OrderId`, `CustomerId`, `OrderItemId`, `ProductId`) via `readonly record struct` with native `IParsable<T>` route binding.
  * Immutable Value Objects (`Money`, `Currency`, `Address`) with built-in validation and banking rounding.
  * Pure Domain Events (`OrderCreatedDomainEvent`, `OrderItemAddedDomainEvent`, `OrderPaidDomainEvent`).
* **CQRS & Application Pipeline (MediatR):**
  * Explicit command/query separation (`ICommand<T>`, `IQuery<T>`) returning type-safe `Result<T>` / `Error` (zero exceptions for business flow control).
  * Open Pipeline Behaviors: `LoggingBehavior` (execution timing & slow-query warnings >500ms) and `ValidationBehavior` (automatic FluentValidation returning `Result.Failure`).
* **Transactional Outbox & Idempotent Inbox (MassTransit + RabbitMQ):**
  * **Outbox Persistence:** `ConvertDomainEventsToOutboxMessagesInterceptor` persists domain events to `outbox_messages` (`jsonb`) atomically within the aggregate transaction, eliminating Dual-Write.
  * **Outbox Worker:** `OutboxProcessorBackgroundService` polls batches via `FOR UPDATE SKIP LOCKED` inside `CreateExecutionStrategy()` backed by a PostgreSQL partial index (`WHERE processed_on_utc IS NULL`), enabling lock-free horizontal scaling.
  * **Idempotent Consumer (Inbox):** `OrderCreatedIntegrationEventConsumer` guarantees exactly-once processing logic over at-least-once broker delivery by atomically recording processed `EventId` entries in `inbox_messages` and gracefully handling concurrent races (`PostgreSQL 23505 UniqueViolation`).
* **Two-Tier Caching (HybridCache + Redis):**
  * L1 In-Memory + L2 Distributed Redis caching with built-in Cache Stampede protection on `GetOrderByIdQueryHandler`.
  * Centralized `OrderCacheKeys` with tag-based group invalidation (`RemoveByTagAsync`) triggered on state mutations (`PayOrderCommand`).
* **Observability (OpenTelemetry + .NET Aspire Dashboard):**
  * Full OTLP export for Distributed Traces, Metrics, and Structured Logs.
  * End-to-end W3C `traceparent` propagation across async boundaries: `HTTP POST` -> `PostgreSQL` -> `Outbox.Publish` -> `RabbitMQ` -> `Inbox Consumer`.
  * Custom business metrics (`orders.created` counter tagged by currency) via `DiagnosticsConfig`.
* **Persistence & Concurrency (EF Core & PostgreSQL 17):**
  * Pure Fluent API mappings (`IEntityTypeConfiguration<T>`) in `Infrastructure` with native `.ComplexProperty(...)` Value Objects.
  * Automated audit Shadow Properties (`created_at_utc`, `updated_at_utc`) and Optimistic Concurrency Control (OCC) via PostgreSQL `xmin` (`.IsRowVersion()`).
* **Presentation Layer (REPR Pattern):**
  * One-file-per-endpoint Minimal APIs (`CreateOrderEndpoint`, `PayOrderEndpoint`, `GetOrderByIdEndpoint`) with RFC 7807 `ProblemDetails` mapping and Scalar UI (`/scalar/v1`).
* **Autonomous Testing Strategy:**
  * Unit tests (xUnit, FluentAssertions), Architecture boundary tests (NetArchTest), and fully self-contained Integration Tests spinning up ephemeral `PostgreSQL`, `RabbitMQ`, and `Redis` containers via **Testcontainers**.

---

## Tech Stack

* **Platform:** .NET 10 (C# latest)
* **Architecture:** Clean Architecture, DDD, CQRS, REPR, Outbox/Inbox
* **Messaging:** MediatR, MassTransit, RabbitMQ 3
* **Persistence & Caching:** Entity Framework Core (Npgsql), PostgreSQL 17, HybridCache, Redis 7
* **Observability:** OpenTelemetry SDK (OTLP), .NET Aspire Dashboard
* **API & Validation:** Minimal APIs, FluentValidation, OpenAPI, Scalar API Reference
* **Testing:** xUnit, FluentAssertions, NetArchTest, Testcontainers (PostgreSql, RabbitMq, Redis)

---

## Available Endpoints (v2)

| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `POST` | `/api/v2/orders` | Creates a new order (`PendingPayment`) |
| `POST` | `/api/v2/orders/{id}/pay` | Marks an order as `Paid` & invalidates cache |
| `GET` | `/api/v2/orders/{id}` | Retrieves order details (L1/L2 `HybridCache`) |
| `GET` | `/healthz` | Service & database health check |
| `GET` | `/scalar/v1` | Interactive Scalar API Reference |

---

## Local Development Setup

### 1. Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Docker & Docker Compose](https://www.docker.com/)
* EF Core CLI tool (`dotnet tool restore` or `dotnet tool install --global dotnet-ef`)

### 2. Environment Configuration
Create a local `.env` file from the template and configure your local credentials:
```bash
cp .env.example .env
```

### 3. Start Infrastructure Services
Launch PostgreSQL, RabbitMQ, Redis, and the Aspire Dashboard:
```bash
docker compose up -d
```

### 4. Configure Local User Secrets
Store local connection credentials outside of Git (matching your `.env` values):
```bash
dotnet user-secrets set "ConnectionStrings:Database" "Host=localhost;Port=5432;Database=order_processing_db;Username=<USER>;Password=<PASSWORD>" --project src/OrderProcessingEngine.Api
dotnet user-secrets set "RabbitMQ:Host" "localhost" --project src/OrderProcessingEngine.Api
dotnet user-secrets set "RabbitMQ:Port" "5672" --project src/OrderProcessingEngine.Api
dotnet user-secrets set "RabbitMQ:Username" "<USER>" --project src/OrderProcessingEngine.Api
dotnet user-secrets set "RabbitMQ:Password" "<PASSWORD>" --project src/OrderProcessingEngine.Api
```

### 5. Apply Database Migrations
```bash
dotnet ef database update --project src/OrderProcessingEngine.Infrastructure --startup-project src/OrderProcessingEngine.Api
```

### 6. Run the Test Suite
Runs all Unit, Architecture, and Testcontainers Integration tests (provisions ephemeral Docker containers automatically):
```bash
dotnet test
```

### 7. Run the Application
```bash
dotnet run --project src/OrderProcessingEngine.Api
```

### Local UI & Dashboards
* **Scalar API Reference:** `http://localhost:5044/scalar/v1`
* **Aspire Telemetry Dashboard:** `http://localhost:18888`
* **RabbitMQ Management UI:** `http://localhost:15672`
