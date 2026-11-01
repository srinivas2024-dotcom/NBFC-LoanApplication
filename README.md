# NBFC Loan Origination System

.NET 10 microservices for Personal, Business and Gold loans: application → KYC → credit check → underwriting →
sanction (with Key Fact Statement) → acceptance → disbursement → EMI schedule. Six services, a YARP gateway,
PostgreSQL per service, RabbitMQ with an in-house outbox/inbox/saga, Polly, Serilog → Grafana Loki, OpenTelemetry → Jaeger.

Design docs: [architecture](docs/01-architecture.md) · [solution structure](docs/02-solution-structure.md) · [database schema](docs/03-database-schema.md)

## Run everything (Docker)

Prerequisites: Docker Desktop with the WSL 2 backend (`wsl --install` in an admin terminal, then reboot).

```powershell
# 1. Generate the EF Core migrations that don't exist yet (runs dotnet ef inside a Linux SDK container)
./deploy/scripts/add-migration.ps1 -Name InitialCreate

# 2. Build and start infrastructure + services (databases are migrated and seeded on startup)
docker compose -f deploy/docker-compose.yml up -d --build

# 3. Exercise the whole workflow through the gateway
./deploy/scripts/smoke-test.ps1                      # happy path → disbursed + EMI schedule
./deploy/scripts/smoke-test.ps1 -Scenario KycReject   # PAN ending in Z → rejected at KYC
./deploy/scripts/smoke-test.ps1 -Scenario DisbursementFail  # account ending in 999 → saga compensates
```

| URL | What |
|---|---|
| http://localhost:5000 | API gateway (`/api/v1/...`) |
| http://localhost:5101/swagger … :5106/swagger | Swagger per service (Identity, Customers, Loans, Credit, Disbursements, Notifications) |
| http://localhost:15672 | RabbitMQ management (nbfc / nbfc) |
| http://localhost:3000 | Grafana — Explore → Loki for logs, Jaeger for traces |
| http://localhost:16686 | Jaeger UI |
| http://localhost:8025 | Mailpit (emails sent by the Notification service) |
| localhost:5433 | PostgreSQL (postgres / postgres; services use nbfc / nbfc) |

### Seeded accounts (Development only)

| Role | Email | Password |
|---|---|---|
| Admin | admin@nbfc.local | Admin@12345 |
| Loan Officer | officer@nbfc.local | Officer@12345 |
| Credit Manager | manager@nbfc.local | Manager@12345 |
| Customer | register via `POST /api/v1/auth/register` | — |

### Test hooks in the mock providers

| Input | Result |
|---|---|
| PAN ending in `Z` | PAN not found → KYC rejected |
| PAN ending in `Y` | Partial name match → manual KYC review (Loan Officer decides) |
| Bank account ending in `000` | Penny drop fails |
| Bank account ending in `999` | Bank rejects the payout → saga compensation |
| `Bureau__ForceScore` env var on `credit` | Fixed bureau score (`0` = no credit history) |
| `Payout__TransientFailureRate` on `disbursements` | Simulated bank timeouts (retried, not compensated) |
| `Saga__SanctionValidityDays` on `loans` | Sanction acceptance window (timeout → compensation) |

## API overview (via gateway, all under `/api/v1`)

| Area | Endpoints | Who |
|---|---|---|
| Auth | `POST auth/register`, `auth/login`, `auth/refresh`, `auth/logout`, `GET auth/me` | anyone / signed in |
| Users | `GET/POST users`, `PUT users/{id}/roles`, `POST users/{id}/activate\|deactivate` | Admin |
| Customer self-service | `GET customers/me`, `PUT customers/me/profile`, `POST customers/me/kyc`, `POST customers/me/kyc/verify`, `GET/POST customers/me/bank-accounts` | Customer |
| Customers (staff) | `GET customers?search=`, `GET customers/{id}` | Staff |
| Manual KYC | `GET kyc/cases?status=ManualReview`, `POST kyc/cases/{id}/decision` | Staff / Loan Officer |
| Products | `GET loans/products`, `GET loans/emi-quote`, `POST/PUT loans/products` | anyone / Admin |
| Applications | `POST loans/applications`, `POST …/{id}/submit`, `…/{id}/withdraw`, `GET …/mine`, `GET …/{id}` | Customer |
| Applications (staff) | `GET loans/applications?status=`, `POST …/{id}/gold-valuation`, `GET loans/dashboard` | Staff / Loan Officer / Admin, Credit Manager |
| Sanction | `POST loans/applications/{id}/sanction/accept`, `…/decline` | Customer |
| Underwriting | `GET credit/review-tasks`, `POST …/{id}/claim`, `…/{id}/recommend`, `…/{id}/decision` | Loan Officer / Credit Manager |
| Credit | `GET credit/assessments/{applicationId}`, `GET credit/exposure/{customerId}`, `GET/PUT credit/authority-limits` | Staff / Admin |
| Loan accounts | `GET disbursements/loan-accounts/mine`, `…/{id}`, `…/{id}/schedule`, `…/by-application/{id}` | owner / Staff |
| Notifications | `GET notifications`, `GET notifications/unread-count`, `POST notifications/{id}/read`, `POST notifications/read-all`, `GET notifications/deliveries` | signed in / Admin |

## Local development without Docker

`dotnet build NBFC.slnx` and `dotnet test` work on Windows. Running the services directly needs PostgreSQL
(`appsettings.json` points at localhost:5432, user `nbfc`) and RabbitMQ on localhost:5672 (user `nbfc`).
On machines with **Smart App Control** enabled, Windows may block the freshly built unsigned assemblies
(`An Application Control policy has blocked this file`); use the Docker setup instead.
