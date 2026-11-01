# 02 — Solution & Folder Structure (Clean Architecture per service)

The skeleton described here exists in the repo and builds (`dotnet build NBFC.slnx`, 46 projects, 0 warnings).
Folders inside each project (e.g. `Applications/Commands/...`) are created as code is added in later deliverables.

---

## 1. Repository layout

```
NBFC-LoanApplication/
├─ NBFC.slnx                      # .NET 10 XML solution file
├─ global.json                    # pins SDK 10.0.x
├─ Directory.Build.props          # net10.0, nullable, warnings-as-errors, analyzers
├─ Directory.Packages.props       # Central Package Management – ALL NuGet versions live here
├─ .editorconfig  .gitignore
│
├─ docs/                          # 01-architecture.md, 02-solution-structure.md, …
│
├─ src/
│  ├─ BuildingBlocks/             # shared libraries, no business logic
│  │  ├─ Nbfc.BuildingBlocks.Domain
│  │  ├─ Nbfc.BuildingBlocks.Application
│  │  ├─ Nbfc.BuildingBlocks.Infrastructure
│  │  ├─ Nbfc.BuildingBlocks.Messaging            # abstractions only (no RabbitMQ dependency)
│  │  ├─ Nbfc.BuildingBlocks.Messaging.RabbitMq   # RabbitMQ.Client, outbox, inbox, retries, saga store
│  │  ├─ Nbfc.BuildingBlocks.Web                  # "service defaults" for every API host
│  │  └─ Nbfc.Contracts                           # integration events & commands (plain records)
│  │
│  ├─ Gateway/
│  │  └─ Nbfc.Gateway                             # YARP
│  │
│  ├─ Services/
│  │  ├─ Identity/        Nbfc.Identity.{Api,Application,Domain,Infrastructure}
│  │  ├─ Customers/       Nbfc.Customers.{…}       # Customer & KYC
│  │  ├─ Loans/           Nbfc.Loans.{…}           # Loan Application + saga
│  │  ├─ Credit/          Nbfc.Credit.{…}          # Credit Assessment + underwriting
│  │  ├─ Disbursements/   Nbfc.Disbursements.{…}   # payout + EMI schedule
│  │  └─ Notifications/   Nbfc.Notifications.{…}
│  │
│  └─ Web/
│     └─ nbfc-portal/                             # Angular app (deliverable 7)
│
├─ tests/
│  ├─ Directory.Build.props       # xUnit + Shouldly + coverlet for every test project
│  ├─ BuildingBlocks/Nbfc.BuildingBlocks.Messaging.Tests
│  ├─ Services/{Service}/Nbfc.{Service}.UnitTests
│  ├─ Services/{Service}/Nbfc.{Service}.IntegrationTests
│  └─ Nbfc.ArchitectureTests      # enforces the layer rules below
│
└─ deploy/                        # docker-compose, Grafana/Loki config (deliverable 8)
```

**Naming:** services use plural or short names (`Customers`, `Loans`, `Disbursements`) so a namespace never collides with the aggregate it contains (`Nbfc.Loans.Domain.Applications.LoanApplication`, not `Nbfc.LoanApplication.Domain.LoanApplication`).

---

## 2. Layer dependency rules

```mermaid
flowchart TB
    Api["Nbfc.X.Api<br/>(composition root, controllers)"]
    Infra["Nbfc.X.Infrastructure<br/>(EF Core, RabbitMQ, HTTP clients)"]
    App["Nbfc.X.Application<br/>(use cases, handlers, saga logic)"]
    Dom["Nbfc.X.Domain<br/>(entities, value objects, rules)"]

    BBWeb["BuildingBlocks.Web"]
    BBInfra["BuildingBlocks.Infrastructure"]
    BBRmq["BuildingBlocks.Messaging.RabbitMq"]
    BBApp["BuildingBlocks.Application"]
    BBMsg["BuildingBlocks.Messaging"]
    Con["Nbfc.Contracts"]
    BBDom["BuildingBlocks.Domain"]

    Api --> App & Infra & BBWeb
    Infra --> App & BBInfra & BBRmq
    App --> Dom & BBApp & BBMsg & Con
    Dom --> BBDom
    BBRmq --> BBMsg
    BBInfra --> BBApp
    BBWeb --> BBApp
    BBApp --> BBDom
```

| Layer | May reference | Must NOT reference |
|---|---|---|
| **Domain** | BuildingBlocks.Domain | EF Core, ASP.NET, messaging, Contracts, other layers |
| **Application** | Domain, BuildingBlocks.Application, BuildingBlocks.Messaging (abstractions), Contracts, `Microsoft.EntityFrameworkCore` (DbSet/LINQ only, via an `IXxxDbContext` interface) | Infrastructure, Npgsql, RabbitMQ.Client, ASP.NET Core |
| **Infrastructure** | Application, BuildingBlocks.Infrastructure, BuildingBlocks.Messaging.RabbitMq | Api |
| **Api** | Application, Infrastructure (only for DI wiring), BuildingBlocks.Web | Domain types in request/response contracts (use DTOs) |
| **Any service** | — | **Any other service's projects.** Services share only `Nbfc.Contracts` and BuildingBlocks |

The project references already make most violations impossible to compile. `Nbfc.ArchitectureTests` is in place to add reflection-based checks for the remaining rules (not written yet).

---

## 3. Building blocks — what goes where

| Project | Contents |
|---|---|
| **BuildingBlocks.Domain** | `Entity` (UUIDv7 id), `AuditableEntity`/`IAuditable`, `DomainException`, `Result`/`Result<T>`/`Error`, `Finance/LoanMath` (EMI, amortisation schedule, APR) shared by Loans and Disbursements |
| **BuildingBlocks.Application** | `ICurrentUser`, `Roles`, `IBusinessNumberGenerator`, `PagedResult<T>` + `ToPagedAsync`, `IPiiProtector`, `Mask` helpers |
| **BuildingBlocks.Infrastructure** | `ServiceDbContext` (conventions: decimal(18,2), enums as text), `UseXminConcurrency()`, `AuditingInterceptor`, AES-GCM `IPiiProtector`, sequence-backed number generator, `AddServiceDbContext`, Polly: `AddInternalServiceClient` (service token + standard resilience) and `AddProviderResilience` |
| **BuildingBlocks.Messaging** | `IIntegrationEvent` / `IIntegrationCommand` markers, `IMessagePublisher`, `IMessageHandler<T>`, `MessageContext`, exchange/routing-key rules — **no RabbitMQ or EF dependency** |
| **BuildingBlocks.Messaging.RabbitMq** | Connection, topology, `OutboxPublisher`, `OutboxDispatcher` (publisher confirms, `SKIP LOCKED`), `MessageConsumerHost` (inbox, delayed retry, DLQ), `outbox_messages` / `inbox_messages` model, RabbitMQ health check |
| **BuildingBlocks.Web** | `AddServiceDefaults()` / `UseServiceDefaults()`: Serilog → Loki, OpenTelemetry → Jaeger, JWT bearer, policies, API versioning, Swagger, ProblemDetails + exception handler, correlation id, health endpoints, `MigrateDatabaseAsync`, `ApiControllerBase` (Result → HTTP) |
| **Nbfc.Contracts** | Records grouped by producer namespace (`Identity`, `Customers`, `Loans`, `Credit`, `Disbursements`). The type name is the routing key. Additive changes only; breaking changes → new type (`…V2`) |

---

## 4. Inside a service (example: `Loans`)

```
src/Services/Loans/
├─ Nbfc.Loans.Domain/
│  ├─ Applications.cs               # LoanApplication aggregate (Submit, Withdraw, MoveTo…), ApplicantDetails, status history
│  ├─ Products.cs                   # LoanProduct + eligibility rules (amount/tenure/repayment, RBI 75% LTV for gold)
│  ├─ Collateral.cs                 # GoldPledge, GoldItem (weight × rate × purity valuation)
│  ├─ Sanctions.cs                  # Sanction with Key Fact Statement figures (fees, GST, APR, cooling-off)
│  └─ Saga.cs                       # LoanSagaState, SagaTimeout
│
├─ Nbfc.Loans.Application/
│  ├─ Abstractions.cs               # ILoansDbContext, ICustomerDirectory (port for the sync Customers call)
│  ├─ Dtos.cs                       # response DTOs + mapping
│  ├─ Applications/ApplicationService.cs   # create, submit, withdraw, gold valuation, accept/decline sanction, queries, dashboard
│  ├─ Products/ProductService.cs    # product admin, EMI quote, default products
│  ├─ Saga/LoanSaga.cs              # orchestrator: IMessageHandler<KycVerified>, <UnderwritingApproved>, … + compensation
│  └─ DependencyInjection.cs
│
├─ Nbfc.Loans.Infrastructure/
│  ├─ Persistence/LoansDbContext.cs # model configuration + design-time factory
│  ├─ Persistence/Migrations/
│  ├─ Workers.cs                    # CustomerDirectoryClient (HttpClient + Polly), SagaTimeoutScheduler, seeder
│  └─ DependencyInjection.cs        # DbContext, messaging handlers, HTTP client, hosted services
│
└─ Nbfc.Loans.Api/
   ├─ Controllers/V1/ApplicationsController.cs   # request DTOs with DataAnnotations
   ├─ Controllers/V1/ProductsController.cs       # products, EMI quote, dashboard
   ├─ Program.cs                    # AddServiceDefaults → AddLoansApplication → AddLoansInfrastructure
   └─ appsettings*.json
```

### Conventions

| Topic | Convention |
|---|---|
| Use cases | One application service per area (e.g. `ApplicationService`, `UnderwritingService`) with a method per use case; message handlers implement `IMessageHandler<T>` |
| Validation | Shape/format: DataAnnotations on request DTOs (automatic 400). Business rules: domain methods throw `DomainException` (→ 400) or services return `Result` errors |
| Errors | Application services return `Result<T>`; `ApiControllerBase` maps `Error` types to ProblemDetails (400/404/409/403/401). Exceptions are for bugs and infrastructure failures |
| Persistence | Application code works against an `IXxxDbContext` interface (DbSets + SaveChanges); writes load aggregates and call their methods, reads use `AsNoTracking` projections |
| Integration events | Published via `IMessagePublisher`, which stages them in the outbox of the **same** `SaveChanges` |
| Controllers | Thin: bind → call service → map result. Versioned by folder (`V1/`) and `[ApiVersion(1)]` |
| DI | Each layer exposes one extension method (`AddLoansApplication`, `AddLoansInfrastructure`); `Program.cs` stays ~20 lines |
| Migrations | `Infrastructure/(Persistence/)Migrations`; applied on startup when `Database:MigrateOnStartup` (default in Development). Create new ones with `deploy/scripts/add-migration.ps1` |
| Config | Options classes bound from configuration; secrets only in `appsettings.Development.json` (dev) or environment variables |

### Service-specific contents

| Service | Domain | Infrastructure adapters |
|---|---|---|
| Identity | `User`/`Role` (ASP.NET Core Identity), `RefreshToken` (families, rotation), `SigningKey`, `ServiceClient`, `LoginAudit` | `JwtTokenIssuer`, `SigningKeyStore` (RSA rotation, JWKS), seeder |
| Customers | `Customer`, `Address`, `BankAccount`, `Consent`, `KycCase`/`KycCheck` | Mock PAN/Aadhaar/CKYC provider, Aadhaar vault, penny drop (all via Polly) |
| Credit | `BureauReport`, `CreditAssessment`, `Scorecard` (policy rules), `ReviewTask`, `UnderwritingDecision`, `AuthorityLimit`, `CustomerExposure` | Mock bureau (Polly), authority-limit seeder |
| Disbursements | `LoanAccount` (activation creates the schedule), `RepaymentSchedule`, `Disbursement`, `PayoutAttempt` | Mock bank payout (Polly), Customers beneficiary client |
| Notifications | `Recipient`, `NotificationTemplate` (DLT ids), `Notification`, `UserNotification` | Logging SMS sender, SMTP sender (Mailpit), template seeder |

---

## 5. Gateway

```
src/Gateway/Nbfc.Gateway/
├─ Program.cs                # JWT validation, policies, rate limiter (per-user, auth, submit), CORS, YARP
└─ appsettings.json          # ReverseProxy: Routes (policy + rate limit per route) + Clusters
```

---

## 6. Angular app (created in deliverable 7)

```
src/Web/nbfc-portal/src/app/
├─ core/
│  ├─ auth/          # AuthService (signals), token store (memory), auth.interceptor, refresh logic
│  ├─ guards/        # authGuard, roleGuard(['LoanOfficer', …])
│  ├─ http/          # correlation-id + error interceptors, API base URL
│  └─ layout/        # shell, nav per role
├─ shared/           # UI components, pipes (INR currency), validators (PAN, mobile)
└─ features/
   ├─ auth/          # login, register
   ├─ customer/      # apply (multi-step form), my applications, status tracking, sanction acceptance, EMI schedule
   ├─ officer/       # review queue, application detail, manual KYC, gold valuation
   ├─ credit/        # approvals queue
   └─ admin/         # dashboard, users & roles, products
```
Standalone components, lazy-loaded feature routes, one guard per role group.

---

## 7. Local ports

| Component | Port |
|---|---|
| Gateway | 5000 |
| Identity | 5101 |
| Customers | 5102 |
| Loans | 5103 |
| Credit | 5104 |
| Disbursements | 5105 |
| Notifications | 5106 |
| Angular dev server | 4200 |

Set in each API's `Properties/launchSettings.json`; Docker Compose will use the same numbers.

---

## 8. Tests

| Project | What it covers | Status |
|---|---|---|
| `Nbfc.Loans.UnitTests` | EMI / schedule / APR maths, KFS figures, product rules, gold valuation gate | 12 tests |
| `Nbfc.Credit.UnitTests` | Scorecard outcomes (eligible / refer / ineligible, LTV cap), exposure limit | 7 tests |
| `Nbfc.Customers.UnitTests` | KYC case decisions, penny-drop name matching | 7 tests |
| Other `UnitTests` / `IntegrationTests` / `Messaging.Tests` / `ArchitectureTests` | API + PostgreSQL + RabbitMQ via `WebApplicationFactory` and Testcontainers; layer rules | Projects in place, tests to be written |
| `deploy/scripts/smoke-test.ps1` | End-to-end through the gateway: happy path, KYC rejection, disbursement failure + compensation | Script |
