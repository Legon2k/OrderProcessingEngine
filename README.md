# OrderProcessingEngine

[![CI Pipeline](https://github.com/legon2k/OrderProcessingEngine/actions/workflows/ci.yml/badge.svg)](https://github.com/legon2k/OrderProcessingEngine/actions/workflows/ci.yml)
[![CD Pipeline (GHCR)](https://github.com/legon2k/OrderProcessingEngine/actions/workflows/cd.yml/badge.svg)](https://github.com/legon2k/OrderProcessingEngine/actions/workflows/cd.yml)

Production-ready, cloud-native, event-driven distributed order processing engine built with Clean Architecture, Domain-Driven Design (DDD), CQRS (EF Core Write + Dapper Read), OIDC/JWT Security (Keycloak + RBAC), Transactional Outbox/Inbox, HybridCache, OpenTelemetry, Helm/Kubernetes, and .NET 10.

---

## Architecture Overview

The solution enforces strict Clean Architecture boundaries, isolating domain invariants and CQRS use cases from distributed infrastructure, identity providers, and transport details.

```mermaid
graph TD
    Client[Client / k6] -->|JWT Bearer, Rate Limiter & Idempotency-Key| API[OrderProcessingEngine.Api]
    Client -.->|OIDC Token| KC[Keycloak 26]
    API -.->|JWKS Validation| KC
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

* **Authentication & Authorization (Keycloak 26 + JWT Bearer + RBAC):**
  * Auto-imported Keycloak realm (`deploy/keycloak/realm-export.json`) with pre-seeded `Customer` / `Admin` roles, custom protocol mappers (flat `roles` claim & `order-processing-api` audience), and dev users (`alice`, `bob`, `admin`).
  * `Microsoft.AspNetCore.Authentication.JwtBearer` with `MapInboundClaims = false`, strict issuer/audience/signature validation, and RFC 7807 `ProblemDetails` on `401 Unauthorized` and `403 Forbidden`.
  * Clean `ICurrentUser` abstraction (`HttpContextCurrentUser`) enforcing **Resource-Based Ownership** across all order commands & queries: `Customer` can only create, read, pay, and cancel their own orders (automatic `o.customer_id = @CustomerId` isolation in Dapper Read-Side), while `Admin` has full access.
  * Scalar UI Bearer authentication (`BearerSecuritySchemeTransformer`) + clean `string (uuid)` schema mapping for Strongly-Typed IDs (`StronglyTypedIdSchemaTransformer` for `.NET 10` `Microsoft.OpenApi` v2) and a 25-scenario `OrderProcessingEngine.Api.http` collection.
* **Strangler Fig Migration Pattern (`v1` MVC ➔ `v2` Minimal APIs):**
  * Coexistence of legacy ASP.NET Core MVC (`OrdersController` with DataAnnotations, `[ServiceFilter(typeof(TrackPerformanceFilter))]`, `CreatedAtAction`, and RFC 8594 `Deprecation: true` / `Link` successor headers) and modern Minimal APIs (REPR pattern, one endpoint per file).
  * Both `v1` and `v2` share the exact same JWT/RBAC security policies, Rate Limiter, `MediatR` CQRS pipeline, `ICurrentUser` ownership checks, and `HybridCache`.
* **Rich Domain Model (DDD):**
  * `Order` aggregate root with private setters, backing fields, and strict business invariants (`Create`, `AddItem`, `RemoveItem`, `MarkAsPaid`, `Cancel`).
  * Strongly-typed IDs (`OrderId`, `CustomerId`, `OrderItemId`, `ProductId`) via `readonly record struct` with native `IParsable<T>` route binding and `StronglyTypedIdJsonConverter`.
  * Immutable Value Objects (`Money`, `Currency`, `Address`) with built-in validation and banking rounding.
  * Pure Domain Events (`OrderCreatedDomainEvent`, `OrderItemAddedDomainEvent`, `OrderPaidDomainEvent`, `OrderCancelledDomainEvent`).
* **CQRS & Application Pipeline (MediatR):**
  * Explicit command/query separation (`ICommand<T>`, `IQuery<T>`) returning type-safe `Result<T>` / `Error` (zero exceptions for business flow control).
  * **Write-Side (EF Core 10):** Fluent API mappings (`IEntityTypeConfiguration<T>`), `.ValueGeneratedNever()` client-generated keys, `.ComplexProperty(...)` Value Objects, Shadow Property auditing (`created_at_utc`, `updated_at_utc`), and Optimistic Concurrency Control (OCC) via PostgreSQL `xmin` (`.IsRowVersion()`).
  * **Read-Side (Dapper + Npgsql):** `GetOrdersQuery` implements Keyset (Cursor) Pagination over shared `NpgsqlDataSource` (`ISqlConnectionFactory`) using PostgreSQL tuple comparison `(created_at_utc, id) < (@CursorCreatedAtUtc, @CursorId)`, `CTE + LEFT JOIN LATERAL` aggregation, composite B-Tree indexes (including `(customer_id, created_at_utc DESC, id DESC)`), and URL-safe `Base64Url` cursors.
  * **Single-Source-of-Truth Pipeline Behaviors:** `LoggingBehavior` (execution timing & slow-request warnings >500ms) and `ValidationBehavior` (centralized FluentValidation returning structured field-level `ValidationErrors` mapped to RFC 7807 `ValidationProblemDetails`).
* **API Edge Protection (Idempotency, Rate Limiting & Proxy Hardening):**
  * **Idempotency-Key Filter:** `IdempotentEndpointFilter` backed by `RedisIdempotencyStore` uses user-scoped keys (`{sub}:{METHOD}:{path}:{key}`), atomic Redis `SET NX EX` (`InFlight` -> `409 Conflict`, `Completed` -> cached `201 Created` replay with `X-Idempotent-Replayed: true`), and **canonical SHA-256 request payload fingerprinting** (`422 Unprocessable Entity` on payload mismatch), sharing a single `IConnectionMultiplexer` pool with `HybridCache`.
  * **Rate Limiting & Reverse Proxy Support:** Partitioned per-IP `TokenBucketRateLimiter` (`Microsoft.AspNetCore.RateLimiting`) returning RFC 7807 `429 Too Many Requests` with `Retry-After` headers via `IProblemDetailsService`. Configured with `UseForwardedHeaders` (`KnownIPNetworks` restricted to trusted RFC 1918 cluster/Docker CIDRs, `ForwardLimit = 1`) so Kubernetes Ingress traffic partitions accurately by real client IP while blocking spoofed `X-Forwarded-For` headers from untrusted sources.
* **Transactional Outbox, Dead-Letter & Idempotent Inbox (MassTransit + RabbitMQ):**
  * **Outbox Persistence:** `ConvertDomainEventsToOutboxMessagesInterceptor` atomically saves domain events into `outbox_messages` (`jsonb`) within the aggregate transaction, eliminating Dual-Write.
  * **Adaptive Outbox Worker:** `OutboxProcessorBackgroundService` polls batches of 100 using `FOR UPDATE SKIP LOCKED` over a PostgreSQL partial index (`WHERE processed_on_utc IS NULL AND is_dead_lettered = false`), bulk-preloads orders (zero N+1), runs a zero-sleep adaptive drain-loop under load, and applies **Exponential Backoff with cryptographic jitter** (`5s -> 10s -> 20s -> 40s`) plus **Dead-Lettering** after 5 failed attempts or on non-retryable poison pills.
  * **Idempotent Consumer (Inbox):** `OrderCreatedIntegrationEventConsumer` guarantees exactly-once business logic over at-least-once broker delivery by atomically recording `EventId` in `inbox_messages` and gracefully handling concurrent TOCTOU races (`PostgreSQL 23505 UniqueViolation`).
  * **Table Retention Purge:** `MessageRetentionBackgroundService` periodically deletes expired processed `outbox_messages` and `inbox_messages` in bounded batches (`LIMIT 5000`) while strictly preserving dead-lettered records.
* **Two-Tier Caching (HybridCache + Redis 7):**
  * L1 In-Memory (`10s` TTL to bound multi-replica staleness in Kubernetes) + L2 Distributed Redis (`10m` TTL) caching with built-in Cache Stampede protection on `GetOrderByIdQueryHandler`.
  * Centralized `OrderCacheKeys` with tag-based group invalidation (`RemoveByTagAsync`) triggered on `AddItem`, `Pay`, and `Cancel`.
* **Observability (OpenTelemetry + .NET Aspire Dashboard):**
  * Full OTLP export for Distributed Traces, Metrics, and Structured Logs (`AspNetCore`, `HttpClient`, `Runtime`, `Npgsql.OpenTelemetry`, `MassTransit`, custom `DiagnosticsConfig`).
  * End-to-end W3C `traceparent` continuity across async boundaries: `HTTP` -> `PostgreSQL` -> `Outbox.Publish` -> `RabbitMQ` -> `Inbox Consumer`.
  * Custom telemetry: business counters (`orders.created`, `outbox.dead_lettered`) and spans (`Outbox.Publish`, `Maintenance.PurgeExpiredMessages`).
* **Cloud-Native Packaging, Migrations & CI/CD:**
  * **Hardened Runtime Images:** Multi-stage **Ubuntu 24.04 Noble Chiseled** images (`Dockerfile` and `Dockerfile.migrations`) running strictly as non-root (`UID 1654`) with zero shell attack surface.
  * **Zero-Race Production DB Migrations (`efbundle`):** Standalone self-contained EF Core Migration Bundle running via `ApplicationDbContextFactory` (bypasses `Program.cs`, reads `ConnectionStrings__Database` from env, executes in `Globalization Invariant Mode` on `runtime-deps:10.0-noble-chiseled`). Runs as a one-shot container in Compose and a `pre-install,pre-upgrade` Job hook in Kubernetes.
  * **Kubernetes & Helm Chart (`deploy/helm/order-processing-engine/`):** Production chart featuring `startupProbe` / `livenessProbe` / `readinessProbe`, zero-downtime rolling updates (`maxUnavailable: 0`), `ConfigMap` checksum rollouts, `existingSecret` support, `HorizontalPodAutoscaler` (`autoscaling/v2`, 2–10 replicas), `PodDisruptionBudget` (`minAvailable: 1`), and strict `Restricted` Pod Security (`readOnlyRootFilesystem: true` + `/tmp` `emptyDir`, `capabilities.drop: [ALL]`, `automountServiceAccountToken: false`), verified against real **k3d** clusters.
  * **GitHub Actions CI/CD:** Parallel CI (`.github/workflows/ci.yml`) running all tests, `helm lint --strict`, `kubeconform -strict`, and `UID 1654` image checks; automated CD (`.github/workflows/cd.yml`) publishing versioned Chiseled images and the packaged **OCI Helm Chart** (`oci://ghcr.io/legon2k/charts`) to **GitHub Container Registry (`ghcr.io`)** on `main` and `v*` tags.
* **Comprehensive Testing Strategy (63 Automated Tests):**
  * **Unit Tests:** Domain invariants, `Money` arithmetic, `OrderId` parsing, `OrderCursor`, validators, and MediatR `ValidationBehavior` field-level error grouping.
  * **Architecture Tests:** `NetArchTest` enforcing strict Domain and Application layer isolation from infrastructure drivers (`Npgsql`, `StackExchange.Redis`, `MassTransit`, `EF Core`).
  * **Integration Tests:** Self-contained `Testcontainers` suite (`PostgreSQL`, `RabbitMQ`, `Redis`) + local JWT signing (`TestJwtTokenGenerator` exercising the real `JwtBearerHandler`) covering end-to-end order lifecycle, `v1` MVC coexistence & deprecation headers, mutations, RBAC/Ownership (`401`/`403`/Owner/Admin), Keyset Pagination, Idempotency (`400`/`409`/`422`/replay), Rate Limiting (`429` behind trusted K8s Ingress & spoofed `X-Forwarded-For` rejection), Outbox backoff/poison pills, concurrent Inbox duplicates, Retention purge, OpenAPI schema contract, and health probes.

---

## Tech Stack

* **Platform:** .NET 10 (C# latest)
* **Architecture:** Clean Architecture, DDD, CQRS, REPR & Strangler Fig (`v1` MVC ➔ `v2` Minimal APIs), Outbox/Inbox
* **Security & Identity:** Keycloak 26 (OIDC), JWT Bearer Authentication, RBAC & Resource-Based Ownership
* **Messaging:** MediatR, MassTransit, RabbitMQ 3
* **Persistence & Caching:** Entity Framework Core (Npgsql, `efbundle`), Dapper, PostgreSQL 17, HybridCache, Redis 7
* **Observability:** OpenTelemetry SDK (OTLP), .NET Aspire Dashboard
* **API & Edge Protection:** Minimal APIs, ASP.NET Core MVC (`v1` legacy), FluentValidation, DataAnnotations, RateLimiting, ForwardedHeaders, OpenAPI, Scalar UI
* **Cloud-Native & CI/CD:** Docker (Ubuntu Chiseled, non-root `UID 1654`), Kubernetes, Helm 3 (OCI), `k3d`, `kubeconform`, GitHub Actions, GHCR, Grafana k6, Cross-Platform GNU Make
* **Testing:** xUnit, AwesomeAssertions (Apache 2.0), NetArchTest, Testcontainers (PostgreSql, RabbitMq, Redis)

---

## Available Endpoints

| Method | Endpoint | Auth | Description |
| :--- | :--- | :---: | :--- |
| `POST` | `/api/v2/orders` | `Customer`, `Admin` | Creates an order (requires `Idempotency-Key` with SHA-256 check, Rate Limited) |
| `GET` | `/api/v2/orders` | `Customer`, `Admin` | Lists orders via Dapper Keyset Pagination (`?cursor=&pageSize=&status=`, tenant-scoped for `Customer`) |
| `GET` | `/api/v2/orders/{id}` | `Customer`, `Admin` | Retrieves order details via L1/L2 `HybridCache` (owner or `Admin` only) |
| `POST` | `/api/v2/orders/{id}/items` | `Customer`, `Admin` | Adds an item to a `PendingPayment` order & invalidates cache by tag |
| `POST` | `/api/v2/orders/{id}/pay` | `Customer`, `Admin` | Marks an order as `Paid` & invalidates cache by tag |
| `POST` | `/api/v2/orders/{id}/cancel` | `Customer`, `Admin` | Cancels an order with a reason, publishes event & invalidates cache |
| `POST` | `/api/v1/mvc-orders` | `Customer`, `Admin` | *[Deprecated v1 MVC]* Creates an order via DataAnnotations & MediatR (`Deprecation: true`) |
| `GET` | `/api/v1/mvc-orders/{id}` | `Customer`, `Admin` | *[Deprecated v1 MVC]* Retrieves order via `GetOrderByIdQuery` & `HybridCache` (`Deprecation: true`) |
| `GET` | `/health/live` | `Public` | Kubernetes Liveness probe (host process health only) |
| `GET` | `/health/ready` | `Public` | Kubernetes Readiness probe (`postgresql`, `redis`, `masstransit-bus`) |
| `GET` | `/scalar/v1` | `Public` | Interactive Scalar API Reference (with Bearer token support) |

---

## Load Test Benchmarks (k6)

`loadtests/orders-load-test.js` runs an OIDC-authenticated (`setup()` fetches JWT from Keycloak) mixed workload (`25 VUs`, `45s`: order creation + 25% idempotency replays + cold/hot cached reads + payment with tag invalidation + concurrent Dapper cursor pagination).

Measured against the hardened **Ubuntu Chiseled (.NET 10)** container on native Linux (baseline pre-RS256 benchmark):

| Metric | Median | p95 | Target SLO | Result |
| :--- | :---: | :---: | :---: | :---: |
| **Throughput** | **669.1 req/s** (`30,241` total requests) | — | — | Pass |
| **HTTP Error Rate** | **0.00%** (`0` failed / `46,562` checks passed) | — | `< 1%` | Pass |
| **`HybridCache` L1 Hot GET** | `0.88 ms` | **`3.70 ms`** | `< 15 ms` | Pass |
| **Dapper Keyset Pagination** | `2.25 ms` | **`7.07 ms`** | `< 60 ms` | Pass |
| **Redis Idempotency Replay** | `2.43 ms` | **`8.35 ms`** | `< 30 ms` | Pass |
| **`POST /orders` (Write + Outbox + Redis)** | `10.77 ms` | **`28.33 ms`** | `< 250 ms` | Pass |

*(With full Keycloak RS256 JWT validation enabled across all 7 containers, all checks pass at `100.00%` with `0.00%` HTTP error rate.)*

---

## Local Development Setup

### 1. Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Docker & Docker Compose](https://www.docker.com/)
* EF Core CLI tool (`dotnet tool restore` or `dotnet tool install --global dotnet-ef`)
* GNU `make` *(optional, cross-platform support for Linux/macOS and Windows)*

### 2. Environment Configuration
Create a local `.env` file from the provided template and configure your local credentials:
```bash
cp .env.example .env
```

### 3. Start Infrastructure Services (Dev Mode)
Launch PostgreSQL, RabbitMQ, Redis, Keycloak 26 (auto-imports `order-processing` realm), and the Aspire Dashboard:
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
# or run the standalone Chiseled efbundle container:
make migrations-run
```

### 6. Run Tests
Runs all 63 Unit, Architecture, and Testcontainers Integration tests (ephemeral containers provisioned automatically; JWT validation runs against local signing keys):
```bash
make test       # Full suite (Unit + Architecture + Testcontainers Integration)
make test-unit  # Fast Unit & Architecture tests only (no Docker required)
```

### 7. Run the Application

**Option A — Local SDK (Development, port `5044`):**
```bash
make run
```

**Option B — Full Containerized Stack (Chiseled `efbundle` migrations + Ubuntu Chiseled API on port `8080`):**
```bash
make stack-up
# Stop/remove only the API container while keeping infra running:
make api-down
```

---

## Kubernetes Deployment (Helm & `k3d`)

### 1. Validate Helm Chart & Kubernetes Schemas
```bash
make helm-lint
```

### 2. Deploy Using Published GHCR Artifacts
Container images and the OCI Helm chart are automatically published to [GitHub Container Registry (Packages)](https://github.com/Legon2k/OrderProcessingEngine/packages) on `main` pushes and `v*` release tags:

```bash
helm upgrade --install order-engine \
  oci://ghcr.io/legon2k/charts/order-processing-engine \
  --version 1.0.0 \
  --namespace order-processing \
  --create-namespace \
  --set secrets.existingSecret=order-engine-secrets
```

### 3. Deploy Locally to a `k3d` Cluster
With dev infrastructure running (`make infra-up`), create a `k3d` cluster attached to the Compose network, import both Chiseled images, and deploy via Helm:

```bash
# 1. Build and import local Chiseled images
docker build -f Dockerfile -t order-processing-api:local .
docker build -f Dockerfile.migrations -t order-processing-migrations:local .
k3d cluster create order-dev --network orderprocessingengine_default --agents 1 --wait
k3d image import order-processing-api:local order-processing-migrations:local -c order-dev

# 2. Pre-create Kubernetes Secret (for pre-install efbundle Job hook & API pods)
set -a && source .env && set +a
kubectl create namespace order-processing
kubectl create secret generic order-engine-secrets --namespace order-processing \
  --from-literal="ConnectionStrings__Database=Host=postgres;Port=5432;Database=${POSTGRES_DB};Username=${POSTGRES_USER};Password=${POSTGRES_PASSWORD}" \
  --from-literal="RabbitMQ__Username=${RABBITMQ_DEFAULT_USER}" \
  --from-literal="RabbitMQ__Password=${RABBITMQ_DEFAULT_PASS}"

# 3. Install via Helm (runs pre-install efbundle Job before rolling out 2 API replicas)
helm upgrade --install order-engine deploy/helm/order-processing-engine \
  --namespace order-processing \
  -f deploy/helm/order-processing-engine/values-k3d.yaml \
  --wait --timeout 3m

# 4. Forward K8s Service to localhost:8090
kubectl port-forward svc/order-engine-order-processing-engine 8090:80 -n order-processing
```

---

## Diagnostics & Load Testing (`Makefile`)

Run `make` (or `make help`) to view all available targets:
```bash
make load-test-bench  # Rebuild API with elevated rate limits, wait for /health/ready, and run JWT-authenticated k6
make db-stats         # Inspect orders, pending/dead-lettered outbox, and inbox row counts
make docker-verify    # Verify Chiseled image sizes, non-root UID (1654), and zero-shell hardening
make health           # Check Kubernetes /health/live and /health/ready probes
make helm-lint        # Run helm lint --strict and kubeconform -strict via Docker
```

### Local UI & Dashboards
* **Scalar API Reference:** `http://localhost:5044/scalar/v1` (or `:8080/scalar/v1` in Docker, `:8090/scalar/v1` in `k3d`)
* **Keycloak Admin Console:** `http://localhost:8180` *(dev realm: `order-processing`, users: `alice`, `bob`, `admin`)*
* **Aspire Telemetry Dashboard:** `http://localhost:18888`
* **RabbitMQ Management UI:** `http://localhost:15672`

