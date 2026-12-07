# OrderProcessingEngine

Production-ready, event-driven distributed order processing engine built with Clean Architecture, Domain-Driven Design (DDD), CQRS (EF Core Write + Dapper Read), Transactional Outbox/Inbox, HybridCache, OpenTelemetry, and .NET 10.

---

## Architecture Overview

The solution enforces strict Clean Architecture boundaries, isolating domain invariants and CQRS use cases from distributed infrastructure and transport details.

```mermaid
graph TD
    Client[Client / k6] -->|Rate Limiter & Idempotency-Key| API[OrderProcessingEngine.Api]
    API --> App[OrderProcessingEngine.Application]
    App --> Domain[OrderProcessingEngine.Domain]
    API --> Infra[OrderProcessingEngine.Infrastructure]
    Infra -.-> App

    Infra -->|EF Core Write / Dapper Read| DB[(PostgreSQL 17)]
    App <-->|HybridCache L1 + L2| Redis[(Redis 7)]
    API <-->|Atomic SET NX + SHA-256| Redis

    subgraph Event-Driven Messaging & Maintenance
        Worker[OutboxProcessorBackgroundService] -->|FOR UPDATE SKIP LOCKED| DB
        Worker -->|MassTransit Publish| RMQ[[RabbitMQ 3]]
        RMQ -->|Consume| Consumer[OrderCreatedIntegrationEventConsumer]
        Consumer -->|Idempotent Inbox Tx| DB
        Retention[MessageRetentionBackgroundService] -->|Batched Purge| DB
    end

    API -.->|OTLP Traces, Metrics, Logs| Aspire[Aspire Dashboard]
    Infra -.->|OTLP| Aspire
```

### Key Architectural Highlights

* **Rich Domain Model (DDD):**
  * `Order` aggregate root with private setters, backing fields, and strict business invariants (`Create`, `AddItem`, `RemoveItem`, `MarkAsPaid`, `Cancel`).
  * Strongly-typed IDs (`OrderId`, `CustomerId`, `OrderItemId`, `ProductId`) via `readonly record struct` with native `IParsable<T>` route binding.
  * Immutable Value Objects (`Money`, `Currency`, `Address`) with built-in validation and banking rounding.
  * Pure Domain Events (`OrderCreatedDomainEvent`, `OrderItemAddedDomainEvent`, `OrderPaidDomainEvent`, `OrderCancelledDomainEvent`).
* **CQRS & Application Pipeline (MediatR):**
  * Explicit command/query separation (`ICommand<T>`, `IQuery<T>`) returning type-safe `Result<T>` / `Error` (zero exceptions for business flow control).
  * **Write-Side (EF Core 10):** Fluent API mappings (`IEntityTypeConfiguration<T>`), `.ValueGeneratedNever()` client-generated keys, `.ComplexProperty(...)` Value Objects, Shadow Property auditing (`created_at_utc`, `updated_at_utc`), and Optimistic Concurrency Control (OCC) via PostgreSQL `xmin` (`.IsRowVersion()`).
  * **Read-Side (Dapper + Npgsql):** `GetOrdersQuery` implements Keyset (Cursor) Pagination over shared `NpgsqlDataSource` (`ISqlConnectionFactory`) using PostgreSQL tuple comparison `(created_at_utc, id) < (@CursorCreatedAtUtc, @CursorId)`, `CTE + LEFT JOIN LATERAL` aggregation, composite B-Tree indexes, and URL-safe `Base64Url` cursors.
  * Open Pipeline Behaviors: `LoggingBehavior` (execution timing & slow-request warnings >500ms) and `ValidationBehavior` (automatic FluentValidation returning `Result.Failure`).
* **API Edge Protection (Idempotency & Rate Limiting):**
  * **Idempotency-Key Filter:** `IdempotentEndpointFilter` backed by `RedisIdempotencyStore` uses atomic Redis `SET NX EX` (`InFlight` -> `409 Conflict`, `Completed` -> cached `201 Created` replay with `X-Idempotent-Replayed: true`) and **canonical SHA-256 request payload fingerprinting** (`422 Unprocessable Entity` if a key is reused with a different payload), sharing a single `IConnectionMultiplexer` pool with `HybridCache`.
  * **Rate Limiting:** Partitioned per-IP `TokenBucketRateLimiter` (`Microsoft.AspNetCore.RateLimiting`) returning RFC 7807 `429 Too Many Requests` with `Retry-After` headers via `IProblemDetailsService`.
* **Transactional Outbox, Dead-Letter & Idempotent Inbox (MassTransit + RabbitMQ):**
  * **Outbox Persistence:** `ConvertDomainEventsToOutboxMessagesInterceptor` atomically saves domain events into `outbox_messages` (`jsonb`) within the aggregate transaction, eliminating Dual-Write.
  * **Adaptive Outbox Worker:** `OutboxProcessorBackgroundService` polls batches of 100 using `FOR UPDATE SKIP LOCKED` over a PostgreSQL partial index (`WHERE processed_on_utc IS NULL AND is_dead_lettered = false`), bulk-preloads orders (zero N+1), runs a zero-sleep adaptive drain-loop under load, and applies **Exponential Backoff with cryptographic jitter** (`5s -> 10s -> 20s -> 40s`) plus **Dead-Lettering** after 5 failed attempts or on non-retryable poison pills.
  * **Idempotent Consumer (Inbox):** `OrderCreatedIntegrationEventConsumer` guarantees exactly-once business logic over at-least-once broker delivery by atomically recording `EventId` in `inbox_messages` and gracefully handling concurrent TOCTOU races (`PostgreSQL 23505 UniqueViolation`).
  * **Table Retention Purge:** `MessageRetentionBackgroundService` periodically deletes expired processed `outbox_messages` and `inbox_messages` in bounded batches (`LIMIT 5000`) while strictly preserving dead-lettered records for incident investigation.
* **Two-Tier Caching (HybridCache + Redis 7):**
  * L1 In-Memory + L2 Distributed Redis caching with built-in Cache Stampede protection on `GetOrderByIdQueryHandler`.
  * Centralized `OrderCacheKeys` with tag-based group invalidation (`RemoveByTagAsync`) triggered on `AddItem`, `Pay`, and `Cancel`.
* **Observability (OpenTelemetry + .NET Aspire Dashboard):**
  * Full OTLP export for Distributed Traces, Metrics, and Structured Logs (`AspNetCore`, `HttpClient`, `Runtime`, `Npgsql.OpenTelemetry`, `MassTransit`, custom `DiagnosticsConfig`).
  * End-to-end W3C `traceparent` continuity across async boundaries: `HTTP` -> `PostgreSQL` -> `Outbox.Publish` -> `RabbitMQ` -> `Inbox Consumer`.
  * Custom telemetry: business counters (`orders.created`, `outbox.dead_lettered`) and spans (`Outbox.Publish`, `Maintenance.PurgeExpiredMessages`).
* **Production Readiness, CI & Hardening:**
  * REPR Minimal APIs (one endpoint per file) with RFC 7807 `ProblemDetails`, Scalar UI, and a 21-scenario `OrderProcessingEngine.Api.http` collection.
  * Kubernetes Health Probes separating Liveness (`/health/live`) from Readiness (`/health/ready` checking PostgreSQL, Redis, and MassTransit bus).
  * Multi-stage **Ubuntu 24.04 Noble Chiseled** Docker image running as non-root (`UID 1654`) with zero shell attack surface, verified automatically in GitHub Actions CI.
* **Comprehensive Testing Strategy:**
  * **Unit Tests:** Domain invariants, `Money` arithmetic, `OrderId` parsing, `OrderCursor`, validators, and MediatR `ValidationBehavior`.
  * **Architecture Tests:** `NetArchTest` enforcing strict Domain and Application layer isolation from infrastructure drivers (`Npgsql`, `StackExchange.Redis`, `MassTransit`, `EF Core`).
  * **Integration Tests:** Fully self-contained `Testcontainers` suite (`PostgreSQL`, `RabbitMQ`, `Redis`) verifying end-to-end order lifecycle, mutations, Keyset Pagination, Idempotency (`400`/`409`/`422`/replay), Rate Limiting (`429`), Outbox backoff/poison pills, concurrent Inbox duplicates, Retention purge, and Kubernetes health probes.

---

## Tech Stack

* **Platform:** .NET 10 (C# latest)
* **Architecture:** Clean Architecture, DDD, CQRS, REPR, Outbox/Inbox
* **Messaging:** MediatR, MassTransit, RabbitMQ 3
* **Persistence & Caching:** Entity Framework Core (Npgsql), Dapper, PostgreSQL 17, HybridCache, Redis 7
* **Observability:** OpenTelemetry SDK (OTLP), .NET Aspire Dashboard
* **API & Edge Protection:** Minimal APIs, FluentValidation, RateLimiting, OpenAPI, Scalar UI
* **Containerization & Load Testing:** Docker (Ubuntu Chiseled, non-root), Grafana k6, GNU Make
* **Testing:** xUnit, FluentAssertions, NetArchTest, Testcontainers (PostgreSql, RabbitMq, Redis)

---

## Available Endpoints (v2)

| Method | Endpoint | Description |
| :--- | :--- | :--- |
| `POST` | `/api/v2/orders` | Creates an order (requires `Idempotency-Key` with SHA-256 check, Rate Limited) |
| `GET` | `/api/v2/orders` | Lists orders via Dapper Keyset Pagination (`?cursor=&pageSize=&status=`) |
| `GET` | `/api/v2/orders/{id}` | Retrieves order details via L1/L2 `HybridCache` |
| `POST` | `/api/v2/orders/{id}/items` | Adds an item to a `PendingPayment` order & invalidates cache by tag |
| `POST` | `/api/v2/orders/{id}/pay` | Marks an order as `Paid` & invalidates cache by tag |
| `POST` | `/api/v2/orders/{id}/cancel` | Cancels an order with a reason, publishes event & invalidates cache |
| `GET` | `/health/live` | Kubernetes Liveness probe (host process health only) |
| `GET` | `/health/ready` | Kubernetes Readiness probe (`postgresql`, `redis`, `masstransit-bus`) |
| `GET` | `/scalar/v1` | Interactive Scalar API Reference |

---

## Load Test Benchmarks (k6)

Measured against the hardened **Ubuntu Chiseled (.NET 10)** container on native Linux (`25 VUs`, `45s` mixed workload: order creation + 25% idempotency replays + cold/hot cached reads + payment with tag invalidation + concurrent Dapper cursor pagination):

| Metric | Median | p95 | Target SLO | Result |
| :--- | :---: | :---: | :---: | :---: |
| **Throughput** | **669.1 req/s** (`30,241` total requests) | — | — | Pass |
| **HTTP Error Rate** | **0.00%** (`0` failed / `46,562` checks passed) | — | `< 1%` | Pass |
| **`HybridCache` L1 Hot GET** | `0.88 ms` | **`3.70 ms`** | `< 15 ms` | Pass |
| **Dapper Keyset Pagination** | `2.25 ms` | **`7.07 ms`** | `< 60 ms` | Pass |
| **Redis Idempotency Replay** | `2.43 ms` | **`8.35 ms`** | `< 30 ms` | Pass |
| **`POST /orders` (Write + Outbox + Redis)** | `10.77 ms` | **`28.33 ms`** | `< 250 ms` | Pass |

---

## Local Development Setup

### 1. Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Docker & Docker Compose](https://www.docker.com/)
* EF Core CLI tool (`dotnet tool restore` or `dotnet tool install --global dotnet-ef`)
* GNU `make` *(optional, for one-command workflows)*

### 2. Environment Configuration
Create a local `.env` file from the provided template and configure your local credentials:
```bash
cp .env.example .env
```

### 3. Start Infrastructure Services (Dev Mode)
Launch PostgreSQL, RabbitMQ, Redis, and the Aspire Dashboard:
```bash
make infra-up
# or: docker compose up -d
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
make db-migrate
# or: dotnet ef database update --project src/OrderProcessingEngine.Infrastructure --startup-project src/OrderProcessingEngine.Api
```

### 6. Run Tests
Runs all Unit, Architecture, and Testcontainers Integration tests (ephemeral containers provisioned automatically):
```bash
make test       # Full suite (Unit + Architecture + Testcontainers Integration)
make test-unit  # Fast Unit & Architecture tests only (no Docker required)
```

### 7. Run the Application

**Option A — Local SDK (Development, port `5044`):**
```bash
make run
# or: dotnet run --project src/OrderProcessingEngine.Api
```

**Option B — Full Containerized Stack (Ubuntu Chiseled API on port `8080`):**
```bash
make stack-up
# Stop/remove only the API container while keeping infra running:
make api-down
```

### 8. Load Testing & Diagnostics (via `Makefile`)
Run `make` (or `make help`) to view all available targets:
```bash
make load-test-bench  # Rebuild API with elevated rate limits, wait for /health/ready, and run k6
make db-stats         # Inspect orders, pending/dead-lettered outbox, and inbox row counts
make docker-verify    # Verify Chiseled image size, non-root UID (1654), and zero-shell hardening
make health           # Check Kubernetes /health/live and /health/ready probes
```

### Local UI & Dashboards
* **Scalar API Reference:** `http://localhost:5044/scalar/v1` (or `:8080/scalar/v1` in Docker)
* **Aspire Telemetry Dashboard:** `http://localhost:18888`
* **RabbitMQ Management UI:** `http://localhost:15672`
