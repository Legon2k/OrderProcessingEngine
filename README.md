# OrderProcessingEngine

High-performance order processing engine built with Clean Architecture, Domain-Driven Design (DDD), and .NET 10.

---

## Architecture Overview

The solution adheres to Clean Architecture principles, ensuring total isolation of domain invariants from external infrastructure and presentation concerns.

```mermaid
graph TD
    Client[Client / Frontend] --> API[OrderProcessingEngine.Api]
    API --> App[OrderProcessingEngine.Application]
    App --> Domain[OrderProcessingEngine.Domain]
    API --> Infra[OrderProcessingEngine.Infrastructure]
    Infra -.-> App
    Infra --> DB[(PostgreSQL 17)]
```

### Key Architectural Highlights

* **Rich Domain Model (DDD):**
  * `Order` aggregate root with private setters, backing fields, and strict invariant validation.
  * Strongly-typed IDs (`OrderId`, `CustomerId`, `OrderItemId`, `ProductId`) backed by `readonly record struct` (zero heap allocations).
  * Immutable Value Objects (`Money`, `Currency`, `Address`) with encapsulated validation rules.
  * In-process Domain Events (`OrderCreatedDomainEvent`, `OrderItemAddedDomainEvent`, etc.) emitted on state mutations.
* **Persistence & EF Core:**
  * PostgreSQL 17 via `Npgsql.EntityFrameworkCore.PostgreSQL`.
  * Pure Fluent API mappings via `IEntityTypeConfiguration<T>` in `Infrastructure` (no domain attributes/pollution).
  * Native `.ComplexProperty(...)` mapping for Value Objects (`Address`, `Money`).
  * Automated audit trail via Shadow Properties (`created_at_utc`, `updated_at_utc`) and `UpdateAuditableEntitiesInterceptor`.
* **Transactional Outbox Pattern (Persistence):**
  * `ConvertDomainEventsToOutboxMessagesInterceptor` intercepts aggregate domain events, serializes them to JSON, and persists them into the `outbox_messages` table (`content` stored as native PostgreSQL `jsonb`) atomically within the database transaction, eliminating the Dual-Write problem.
* **Secret Management:** Sensitive credentials are isolated via `.NET Secret Manager` (`dotnet user-secrets`) and never committed to source control.

---

## Tech Stack

* **Platform:** .NET 10 (C# latest)
* **ORM:** Entity Framework Core (Npgsql)
* **Database:** PostgreSQL 17 (Alpine)
* **API & Documentation:** Minimal APIs, OpenAPI, Scalar API Reference
* **Testing:** xUnit, FluentAssertions

---

## Local Development Setup

### 1. Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Docker & Docker Compose](https://www.docker.com/)
* EF Core CLI tool (`dotnet tool restore` or `dotnet tool install --global dotnet-ef`)

### 2. Start PostgreSQL
Run the database container in detached mode:
```bash
docker compose up -d
```

### 3. Configure Local User Secrets
Store your database credentials in the .NET User Secrets store (must match values configured in .env):
```bash
dotnet user-secrets set "ConnectionStrings:Database" "Host=localhost;Port=5432;Database=order_processing_db;Username=<USER>;Password=<PASSWORD>" --project src/OrderProcessingEngine.Api
```

### 4. Apply Database Migrations
Apply pending migrations to the local PostgreSQL instance:
```bash
dotnet ef database update --project src/OrderProcessingEngine.Infrastructure --startup-project src/OrderProcessingEngine.Api
```

### 5. Run Unit Tests
Execute the domain test suite:
```bash
dotnet test
```

### 6. Run the Application
Start the API project:
```bash
dotnet run --project src/OrderProcessingEngine.Api
```

* **Interactive API Reference (Scalar):** `https://localhost:<port>/scalar/v1`
* **Health Check:** `https://localhost:<port>/healthz`
```
