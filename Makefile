.DEFAULT_GOAL := help

# Configurable variables (can be overridden via CLI, e.g. `make health API_URL=http://localhost:5044`)
SLN           ?= OrderProcessingEngine.slnx
API_PROJ      ?= src/OrderProcessingEngine.Api
INFRA_PROJ    ?= src/OrderProcessingEngine.Infrastructure
API_URL       ?= http://localhost:8080
DOCKER_NET    ?= orderprocessingengine_default
POSTGRES_USER ?= postgres
POSTGRES_DB   ?= order_processing_db

.PHONY: help \
	infra-up infra-down infra-reset stack-up stack-down api-up api-down \
	ps logs-api build run test test-unit test-int \
	db-migrate db-add-migration db-stats redis-keys rmq-queues \
	health docker-verify load-test load-test-local load-test-bench

help: ## Show available commands
	@awk 'BEGIN {FS = ":.*##"; printf "\nUsage:\n  make \033[36m<target>\033[0m\n"} \
		/^[a-zA-Z0-9_-]+:.*?##/ { printf "  \033[36m%-20s\033[0m %s\n", $$1, $$2 } \
		/^##@/ { printf "\n\033[1m%s\033[0m\n", substr($$0, 5) }' $(MAKEFILE_LIST)

##@ Infrastructure & Docker

infra-up: ## Start dev infrastructure only (PostgreSQL, RabbitMQ, Redis, Aspire)
	docker compose up -d

infra-down: ## Stop dev infrastructure containers
	docker compose down

infra-reset: ## Wipe all Docker volumes and restart clean infrastructure
	docker compose --profile full down -v
	docker compose up -d

stack-up: ## Build Ubuntu Chiseled image and start full stack (API on :8080)
	docker compose --profile full up -d --build

stack-down: ## Stop full stack including API container
	docker compose --profile full down

api-up: ## Build and start only the Chiseled API container (assumes infra is already running)
	docker compose --profile full up -d --build --no-deps api

api-down: ## Stop and remove only the Chiseled API container (keeps infra running)
	docker compose rm -sf api

ps: ## Show status of all Docker Compose services
	docker compose --profile full ps

logs-api: ## Follow logs of the containerized API
	docker logs -f --tail 100 order-processing-api

##@ Build, Run & Testing

build: ## Build the entire solution
	dotnet build $(SLN)

run: ## Run the API locally via .NET SDK (port 5044)
	dotnet run --project $(API_PROJ)

test: ## Run all tests (Unit, Architecture, and Testcontainers Integration)
	dotnet test $(SLN)

test-unit: ## Run fast Unit & Architecture tests only (no Docker required)
	dotnet test tests/OrderProcessingEngine.Domain.UnitTests
	dotnet test tests/OrderProcessingEngine.Application.UnitTests
	dotnet test tests/OrderProcessingEngine.ArchitectureTests

test-int: ## Run Testcontainers Integration tests (PostgreSQL + RabbitMQ + Redis)
	dotnet test tests/OrderProcessingEngine.IntegrationTests

##@ Database, Cache & Broker Inspection

db-migrate: ## Apply pending EF Core migrations to PostgreSQL
	dotnet ef database update --project $(INFRA_PROJ) --startup-project $(API_PROJ)

db-add-migration: ## Create a new EF Core migration (usage: make db-add-migration NAME=MyMigration)
	@test -n "$(NAME)" || (echo "Error: NAME is required. Usage: make db-add-migration NAME=MyMigration" && exit 1)
	dotnet ef migrations add $(NAME) \
		--project $(INFRA_PROJ) \
		--startup-project $(API_PROJ) \
		--output-dir Persistence/Migrations

db-stats: ## Inspect PostgreSQL counts for orders, outbox (pending/errors), and inbox
	docker exec -i order-processing-postgres psql -U $(POSTGRES_USER) -d $(POSTGRES_DB) -c "\
		SELECT \
			(SELECT count(*) FROM orders) AS orders_cnt, \
			(SELECT count(*) FROM outbox_messages WHERE processed_on_utc IS NULL) AS outbox_pending, \
			(SELECT count(*) FROM outbox_messages WHERE error IS NOT NULL) AS outbox_errors, \
			(SELECT count(*) FROM outbox_messages WHERE is_dead_lettered = TRUE) AS outbox_dead_lettered, \
			(SELECT count(*) FROM inbox_messages) AS inbox_processed;"

redis-keys: ## List all keys currently stored in Redis
	docker exec -i order-processing-redis redis-cli keys "*"

rmq-queues: ## List RabbitMQ queues and message counts
	docker exec -i order-processing-rabbitmq rabbitmqctl list_queues name messages consumers

##@ Verification & Load Testing (k6)

health: ## Check Kubernetes Liveness and Readiness probes (override with API_URL=...)
	@echo "--- Liveness ($(API_URL)/health/live) ---"
	@curl -s $(API_URL)/health/live && echo ""
	@echo "--- Readiness ($(API_URL)/health/ready) ---"
	@curl -s $(API_URL)/health/ready && echo ""

docker-verify: ## Verify Chiseled image size, non-root UID (1654), and zero-shell hardening
	@echo "--- Image Size ---"
	@docker images | grep -i orderprocessingengine || true
	@echo "--- Runtime User UID (expected: 1654) ---"
	@docker inspect --format='User UID: {{.Config.User}}' order-processing-api
	@echo "--- Shell Hardening Check (expected to fail) ---"
	@docker exec order-processing-api /bin/sh -c "echo BREACH" 2>&1 || echo "OK: No shell present in Chiseled container"

load-test: ## Run k6 load test against containerized API via Compose network (no host NAT overhead)
	docker run --rm -i \
		--network $(DOCKER_NET) \
		-v "$(CURDIR)/loadtests:/scripts" \
		grafana/k6 run -e BASE_URL=http://api:8080 /scripts/orders-load-test.js

load-test-local: ## Run k6 load test against local dotnet run (port 5044, Linux host network)
	docker run --rm -i \
		--network host \
		-v "$(CURDIR)/loadtests:/scripts" \
		grafana/k6 run -e BASE_URL=http://localhost:5044 /scripts/orders-load-test.js

load-test-bench: ## Rebuild API with elevated rate limits, wait for /health/ready, and run k6
	RATE_LIMIT_TOKEN_LIMIT=50000 RATE_LIMIT_TOKENS_PER_PERIOD=50000 docker compose --profile full up -d --build api
	@echo "Waiting for API readiness at http://localhost:8080/health/ready ..."
	@until curl -sf http://localhost:8080/health/ready > /dev/null; do sleep 1; done
	@echo "API is ready! Launching k6 benchmark..."
	$(MAKE) load-test
