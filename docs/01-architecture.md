# 01 — High-Level Architecture & Service Responsibilities

NBFC Loan Origination System (LOS): a microservices system on .NET 10, PostgreSQL, RabbitMQ and Angular.
Every dependency is free/open source — no commercially licensed libraries.

---

## 1. Scope

| Item | Decision |
|---|---|
| Products | Personal Loan (unsecured), Business Loan (unsecured MSME), Gold Loan (secured) |
| Lifecycle | Application → KYC → Credit check → Underwriting → Sanction → Customer acceptance → Disbursement → EMI schedule |
| Roles | `Customer`, `LoanOfficer`, `CreditManager`, `Admin` |
| External systems | Credit bureau (CIBIL/Experian/CRIF), PAN/Aadhaar/CKYC verification, bank payout (IMPS/NEFT), SMS (DLT-registered) and email. **All behind adapter interfaces with mock implementations locally.** |

### Illustrative product rules (stored as configuration, not code)

| | Personal | Business | Gold |
|---|---|---|---|
| Amount | ₹50k – ₹25L | ₹1L – ₹50L | ₹10k – ₹25L |
| Tenure | 12–60 months | 12–60 months | 3–12 months |
| Repayment | EMI (reducing balance) | EMI (reducing balance) | EMI or bullet |
| Key checks | Bureau score, FOIR ≤ 50% | Bureau, business vintage ≥ 2 yrs, GST/ITR | Gold valuation, **LTV ≤ 75%** (RBI cap) |

---

## 2. Architecture diagram

```mermaid
flowchart LR
    subgraph Client["Client"]
        SPA["Angular 17+ SPA<br/>AuthService · interceptors · role guards"]
    end

    subgraph Edge["Edge"]
        GW["API Gateway (YARP)<br/>JWT validation · rate limiting<br/>routing · correlation IDs"]
    end

    subgraph Services["Microservices (.NET 10)"]
        IDS["Identity Service<br/>ASP.NET Core Identity<br/>+ own JWT issuer (RS256)"]
        CUS["Customer & KYC Service"]
        LAS["Loan Application Service<br/>+ Loan Saga Orchestrator"]
        CAS["Credit Assessment Service"]
        DIS["Disbursement Service"]
        NOT["Notification Service"]
    end

    subgraph Data["PostgreSQL (database per service)"]
        DB1[("identity_db")]
        DB2[("customer_db")]
        DB3[("loan_db<br/>+ saga state")]
        DB4[("credit_db")]
        DB5[("disbursement_db")]
        DB6[("notification_db")]
    end

    MQ{{"RabbitMQ<br/>(RabbitMQ.Client + in-house<br/>outbox / inbox / saga)"}}

    subgraph External["External providers (mocked locally)"]
        KYCP["PAN / Aadhaar / CKYC"]
        BUR["Credit bureau"]
        BANK["Bank payout<br/>IMPS / NEFT"]
        MSG["SMS gateway / SMTP"]
    end

    subgraph Obs["Observability"]
        LOKI["Grafana Loki (logs)"]
        JAE["Jaeger (traces)"]
        GRAF["Grafana UI"]
    end

    SPA -- "HTTPS /api/v1/*<br/>Bearer JWT + refresh cookie" --> GW
    GW --> IDS & CUS & LAS & CAS & DIS & NOT

    IDS --- DB1
    CUS --- DB2
    LAS --- DB3
    CAS --- DB4
    DIS --- DB5
    NOT --- DB6

    IDS <--> MQ
    CUS <--> MQ
    LAS <--> MQ
    CAS <--> MQ
    DIS <--> MQ
    NOT <-- "consumes events" --> MQ

    LAS -. "sync (Polly)<br/>customer lookup" .-> CUS
    DIS -. "sync (Polly)<br/>beneficiary lookup" .-> CUS
    CUS -. Polly .-> KYCP
    CAS -. Polly .-> BUR
    DIS -. Polly .-> BANK
    NOT -. Polly .-> MSG

    Services -. "Serilog" .-> LOKI
    Services -. "OTLP" .-> JAE
    LOKI --> GRAF
    JAE --> GRAF
```

**Reading the diagram**

- Solid arrows = synchronous HTTP. The browser talks **only to the Gateway**, including login (`/api/v1/auth/*` is routed to the Identity Service).
- `<-->` MQ = asynchronous messaging. **All state transitions across services are driven by messages**, never by chained HTTP calls.
- Dotted arrows = outbound calls wrapped in Polly (timeout + retry + circuit breaker).
- Only two service-to-service HTTP calls exist, both to Customer & KYC and both using a service token (client credentials): Loan Application checks "does this customer exist / is KYC already valid" at submission, and Disbursement fetches the verified bank account at payout time (so account numbers never travel in messages). Everything else is event-driven.

---

## 3. Service responsibilities

### 3.1 Identity Service (own JWT issuer)
| | |
|---|---|
| **Owns** | Users, roles, password hashes, refresh tokens (hashed), signing keys, service clients, login audit |
| **Does** | Customer self-registration; Admin creates staff users and assigns roles; login → issues **access token (JWT)** + **refresh token**; refresh with rotation; logout/revocation; lockout; optional TOTP MFA for staff; **service tokens** (client credentials) for service-to-service calls; publishes its public keys (JWKS) |
| **Publishes** | `UserRegistered` (→ Customer service creates a customer profile shell) |
| **Consumes** | — |

Token design (details in §7.1).

### 3.2 Customer & KYC Service
| | |
|---|---|
| **Owns** | Customer profile, addresses, bank accounts, KYC records, KYC documents (metadata + file reference), consent records (DPDP Act) |
| **Does** | PAN verification, Aadhaar OKYC/DigiLocker (store **masked Aadhaar + vault reference only**), CKYC search, name/DOB match; manual KYC review by Loan Officer when auto-checks are inconclusive; bank account validation (penny drop) |
| **Publishes** | `KycVerified`, `KycRejected`, `KycManualReviewRequired`, `BankAccountVerified`, `CustomerContactUpdated` |
| **Consumes** | `UserRegistered`, command `VerifyKyc` (from saga) |

### 3.3 Loan Application Service (+ Saga Orchestrator)
| | |
|---|---|
| **Owns** | Product catalog, loan applications, applicant-provided financials, gold collateral details, sanction letters & Key Fact Statement (KFS), customer acceptance, **saga state & timeouts**, outbox/inbox tables |
| **Does** | Create/submit/withdraw applications; validates against product rules; generates sanction terms + KFS (APR disclosure) after approval; records customer acceptance; hosts the **saga orchestrator** (§5, §6) that drives the whole flow |
| **Publishes** | `LoanApplicationSubmitted`, `LoanApplicationStatusChanged`, `SanctionIssued`, `SanctionAccepted`, commands to other services |
| **Consumes** | All result events from KYC / Credit / Disbursement |

### 3.4 Credit Assessment Service
| | |
|---|---|
| **Owns** | Bureau reports (raw + parsed), scorecards, assessments (score, risk grade, FOIR, LTV, eligible amount, suggested rate), **underwriting decisions**, authority matrix, customer **exposure ledger** |
| **Does** | Pulls bureau report; computes eligibility; places application into the **officer review queue**; Loan Officer recommends, Credit Manager approves/rejects (**maker-checker**: recommender ≠ approver; approval limits by role/amount); reserves exposure on approval and releases it on compensation |
| **Publishes** | `CreditAssessmentCompleted`, `CreditAssessmentFailed`, `UnderwritingApproved` (carries the exposure reservation, made in the same transaction), `UnderwritingRejected`, `ExposureReleased` |
| **Consumes** | commands `RunCreditAssessment`, `ReleaseExposure` |

### 3.5 Disbursement Service
| | |
|---|---|
| **Owns** | Loan accounts, disbursement instructions & payout attempts, **EMI/repayment schedules** |
| **Does** | Creates loan account; pays out **only to the borrower's verified bank account** (RBI digital lending rule); idempotent payout via bank adapter (idempotency key = disbursement id); generates the amortisation schedule in the same DB transaction that marks the loan disbursed |
| **Publishes** | `DisbursementCompleted` (incl. schedule summary), `DisbursementFailed`, `DisbursementCancelled` |
| **Consumes** | command `InitiateDisbursement` (on a failed payout it cancels its own loan-account shell before reporting `DisbursementFailed`) |

EMI (reducing balance): `EMI = P·r·(1+r)^n / ((1+r)^n − 1)`, `r` = annual rate / 12, rounded to the paisa with the final instalment absorbing the rounding difference.

### 3.6 Notification Service
| | |
|---|---|
| **Owns** | Templates (SMS DLT template IDs, email), notification log, delivery status, customer notification inbox |
| **Does** | Pure **choreography** consumer: listens to business events and sends SMS/email; idempotent (inbox de-dup on message id); retries with Polly; never blocks the saga |
| **Publishes** | `NotificationFailed` (for ops alerting only) |
| **Consumes** | `UserRegistered` + `CustomerContactUpdated` (local recipient copy), `KycVerified/Rejected`, `LoanApplicationStatusChanged`, `SanctionIssued`, `DisbursementCompleted/Failed`, … |

### 3.7 API Gateway (YARP)
- Routes `/api/v1/{area}/**` to the owning service (`auth`, `users` → Identity; `customers`, `kyc` → Customer; `loans` → Loan Application; `credit` → Credit; `disbursements` → Disbursement; `notifications` → Notification).
- Validates JWT (issuer, audience `nbfc-api`, lifetime, RS256 signature via the Identity Service's JWKS) and rejects early; `/api/v1/auth/*` is anonymous. Coarse route policies (e.g. `/api/v1/admin/**` → `Admin`). **Services re-validate the token and enforce fine-grained policies** (defence in depth).
- Rate limiting (.NET `RateLimiter`): per-user token bucket for authenticated traffic, per-IP fixed window for anonymous, a tighter policy on `POST /auth/login`, `POST /auth/refresh` and `POST /loans/applications`. Returns `429` with `Retry-After`.
- Generates/forwards `X-Correlation-Id`; W3C `traceparent` propagated by OpenTelemetry.

---

## 4. Roles & permissions (summary)

| Capability | Customer | LoanOfficer | CreditManager | Admin |
|---|:-:|:-:|:-:|:-:|
| Register, submit KYC, apply, track **own** applications | ✅ | | | |
| Accept / decline sanction, view own EMI schedule | ✅ | | | |
| Review queue, manual KYC, gold valuation entry, recommend | | ✅ | | |
| Approve / reject within authority limit | | | ✅ | |
| View any application / assessment | | ✅ | ✅ | ✅ (read-only) |
| Manage users, roles, products, view dashboard & audit | | | | ✅ |

Admins **cannot approve loans** (segregation of duties). Ownership checks (`customer_id` claim == resource owner) are enforced as resource-based authorization policies in each service.

---

## 5. Loan saga (orchestration)

The orchestrator is an in-house, persisted state machine in the Loan Application Service (mechanics in §6.5). It sends **commands** and reacts to **events**; every outgoing message goes through the **transactional outbox**, every incoming one through the **inbox** (exactly-once *processing* on top of at-least-once delivery).

### 5.1 States

```mermaid
stateDiagram-v2
    [*] --> Submitted
    Submitted --> KycPending: VerifyKyc
    KycPending --> CreditCheckPending: KycVerified
    KycPending --> Rejected: KycRejected
    CreditCheckPending --> UnderReview: CreditAssessmentCompleted
    CreditCheckPending --> Rejected: CreditAssessmentFailed (ineligible)
    UnderReview --> Approved: UnderwritingApproved (exposure reserved)
    UnderReview --> Rejected: UnderwritingRejected
    Approved --> Sanctioned: SanctionIssued (KFS generated)
    Sanctioned --> DisbursementPending: SanctionAccepted
    Sanctioned --> Compensating: SanctionDeclined / expired (30d timeout)
    DisbursementPending --> Disbursed: DisbursementCompleted (EMI schedule created)
    DisbursementPending --> Compensating: DisbursementFailed (permanent)
    Compensating --> Cancelled: ExposureReleased
    Submitted --> Cancelled: Withdrawn by customer
    KycPending --> Cancelled: Withdrawn by customer
    Disbursed --> [*]
    Rejected --> [*]
    Cancelled --> [*]
```

### 5.2 Happy path and compensation

```mermaid
sequenceDiagram
    autonumber
    participant C as Customer (SPA)
    participant LAS as Loan App + Saga
    participant KYC as Customer & KYC
    participant CAS as Credit Assessment
    participant DIS as Disbursement
    participant N as Notification

    C->>LAS: POST /api/v1/loans/applications/{id}/submit
    LAS-->>N: LoanApplicationSubmitted
    LAS->>KYC: VerifyKyc
    KYC-->>LAS: KycVerified
    LAS->>CAS: RunCreditAssessment
    CAS-->>LAS: CreditAssessmentCompleted (→ review queue)
    Note over CAS: Officer recommends,<br/>Credit Manager approves
    CAS-->>LAS: UnderwritingApproved (exposure reserved)
    LAS-->>N: SanctionIssued (sanction letter + KFS)
    C->>LAS: POST .../sanction/accept
    LAS->>DIS: InitiateDisbursement
    alt payout succeeds
        DIS-->>LAS: DisbursementCompleted (loan a/c + EMI schedule)
        LAS-->>N: LoanApplicationStatusChanged (Disbursed)
    else payout fails permanently
        DIS-->>LAS: DisbursementFailed
        LAS->>CAS: ReleaseExposure (compensation)
        CAS-->>LAS: ExposureReleased
        LAS->>LAS: Revoke sanction, release gold pledge, status = Cancelled
        LAS-->>N: LoanApplicationStatusChanged (DisbursementFailed)
    end
```

### 5.3 Compensation rules

| Failure point | Compensating actions |
|---|---|
| KYC / credit rejection | None needed (nothing reserved yet) → `Rejected` |
| Sanction declined or not accepted within 30 days (saga timeout) | `ReleaseExposure`, mark sanction `Expired`, release gold collateral |
| Disbursement fails **before** money leaves (invalid account, bank rejects) | Disbursement cancels the loan-account shell itself; saga sends `ReleaseExposure`, revokes the sanction, releases gold collateral |
| Transient failure (bank timeout, broker down) | **Not compensated** — Polly retry + delayed redelivery; payout is idempotent so retries can't double-pay |
| Anything after payout succeeds | **Pivot point**: money movement is not auto-reversed. Later steps (schedule, notifications) are retriable-only; schedule generation is in the same local transaction as the payout result |

---

## 6. Messaging on RabbitMQ (no framework)

All services use a small shared building block, `Nbfc.BuildingBlocks.Messaging`, written on top of the official **RabbitMQ.Client 7.x** library. It replaces what MassTransit would have provided.

### 6.1 Topology

| Exchange | Type | Purpose | Routing key |
|---|---|---|---|
| `nbfc.events` | topic, durable | Events, fan-out to any interested service | contract type name, e.g. `KycVerified` |
| `nbfc.commands` | direct, durable | Commands to exactly one service (published `mandatory`, so they stay in the outbox until the target queue exists) | contract type name, e.g. `VerifyKyc` |
| default exchange | — | Delayed retries and dead letters, addressed by queue name | queue name |

Each service declares one **quorum queue** named after itself (`loans`, `credit`, …) bound to every event and command type it handles, plus `{queue}.retry.1|2|3` (TTL 5 s / 30 s / 2 min, dead-lettering back to the main queue) and `{queue}.dlq`.

### 6.2 Message envelope
JSON body; AMQP properties/headers carry `message-id` (GUID v7), `type`, `correlation-id` (= application id, the saga key), `causation-id`, `occurred-at`, and `traceparent` for OpenTelemetry propagation. Messages are persistent; the publisher uses **publisher confirms**.

### 6.3 Transactional outbox
1. The handler writes business data **and** an `outbox_messages` row in the same EF Core transaction.
2. A background `OutboxDispatcher` (per service) polls with `SELECT … FOR UPDATE SKIP LOCKED LIMIT n`, publishes, waits for the broker confirm, then sets `dispatched_at`.
3. Crash between publish and update → message is re-sent → consumers de-duplicate via the inbox. Old rows are purged by a cleanup job.

### 6.4 Consumers, inbox, retries
- Manual ack, bounded prefetch.
- **Inbox**: `inbox_messages(message_id, consumer)` primary key inserted in the same transaction as the handler's changes; a duplicate key means "already processed" → ack and skip.
- **Retries**: a few immediate in-process retries (Polly) → then delayed retry by publishing to `retry.10s → 1m → 5m` queues (TTL + dead-letter back to the main queue) → finally `{queue}.dlq` for manual inspection/replay. Deserialization/unknown-type errors go straight to DLQ.

### 6.5 Saga mechanics
- `loan_saga_state` table: one row per application (`state`, step data, `version` via PostgreSQL `xmin` for optimistic concurrency).
- Transitions are a declarative table `(currentState, messageType) → (newState, commandsToSend)`, unit-testable without a broker.
- Load state → apply transition → write new state + outbox rows → commit. Concurrency conflict → retry the message.
- **Timeouts** (e.g. 30-day sanction acceptance): `saga_timeouts(due_at, correlation_id, type)` rows; a scheduler polls due rows and feeds a timeout message into the saga. No broker plugin needed.
- Unexpected message for the current state → logged and ignored (idempotent), never throws into a retry loop.

### 6.6 Message catalog

Contracts live in `Nbfc.Contracts` (plain records, additive changes only).

| Message | Type | Producer → Consumer |
|---|---|---|
| `UserRegistered` | Event | Identity → Customer, Notification |
| `CustomerContactUpdated` | Event | Customer → Notification |
| `LoanApplicationSubmitted` | Event | Loan App → Saga, Notification |
| `VerifyKyc` | Command | Saga → Customer & KYC |
| `KycVerified` / `KycRejected` | Event | Customer & KYC → Saga, Notification |
| `RunCreditAssessment` | Command (carries applicant snapshot) | Saga → Credit |
| `CreditAssessmentCompleted` / `Failed` | Event | Credit → Saga |
| `UnderwritingApproved` / `Rejected` | Event | Credit → Saga, Notification |
| `ExposureReleased` | Event | Credit → Saga |
| `ReleaseExposure` | Command (compensation) | Saga → Credit |
| `SanctionIssued` / `SanctionAccepted` | Event | Loan App → Notification / Saga |
| `InitiateDisbursement` | Command | Saga → Disbursement |
| `SanctionAcceptanceTimedOut` | Command | Loans timeout scheduler → Saga |
| `DisbursementCompleted` (also used for exposure) | Event | Disbursement → Credit (reserved → utilised) |
| `DisbursementCompleted` / `DisbursementFailed` | Event | Disbursement → Saga, Notification |
| `LoanApplicationStatusChanged` | Event | Loan App → Notification |

---

## 7. Cross-cutting concerns

### 7.1 Authentication (own JWT issuer)

| Element | Design |
|---|---|
| Endpoints | `POST /api/v1/auth/register` · `login` · `refresh` · `logout`; `GET /.well-known/jwks.json` and a minimal `/.well-known/openid-configuration` (only `issuer` + `jwks_uri`, so the standard `JwtBearer` handler can fetch and rotate keys automatically — this is *not* a full OIDC server) |
| Access token | JWT, **RS256**, 15 min; claims `sub`, `role`, `customer_id`, `jti`, `iss`, `aud=nbfc-api` |
| Refresh token | 256-bit random, stored **hashed** with a family id; **rotated on every use**; reuse of an old token revokes the whole family; 7 days (customer) / 12 h (staff) |
| Delivery | Access token in the response body, kept **in memory** in Angular (not localStorage). Refresh token in an `HttpOnly; Secure; SameSite=Strict` cookie scoped to `/api/v1/auth` |
| Passwords | ASP.NET Core Identity hasher (PBKDF2), lockout after 5 failures, password policy; optional TOTP MFA for staff |
| Signing keys | RSA keys with `kid`, rotated with an overlap window so in-flight tokens stay valid |
| Angular | No `angular-auth-oidc-client` (it requires an OIDC server). Instead: `AuthService` (signals), login/register screens, HTTP interceptor that adds the bearer token and does a single-flight refresh on `401`, functional route guards per role |

### 7.2 Other concerns

| Concern | Approach |
|---|---|
| **AuthZ** | Role policies (`RequireRole`) + named policies (`CanApproveLoan`, `IsApplicationOwner`) + resource-based handlers |
| **Resilience** | `Microsoft.Extensions.Http.Resilience` (Polly v8): timeout → retry (exp. backoff + jitter) → circuit breaker per external client; delayed-retry queues for consumers (§6.4) |
| **Rate limiting** | Gateway, .NET built-in limiter (§3.7) |
| **API versioning** | `Asp.Versioning` URL segment: `/api/v{version:apiVersion}/...`; Swagger doc per version |
| **Logging** | Serilog → console (JSON) + **Grafana Loki** (`Serilog.Sinks.Grafana.Loki`). Loki labels kept low-cardinality (`service`, `env`, `level`); `CorrelationId`, `TraceId`, `UserId` as log fields. **PAN/Aadhaar/phone/account numbers masked** by a destructuring policy |
| **Tracing** | OpenTelemetry (ASP.NET Core, HttpClient, EF Core/Npgsql, RabbitMQ.Client activity sources + our envelope propagation) → OTLP → Jaeger |
| **Grafana** | Single UI: Loki + Jaeger data sources; `TraceId` in a log line links straight to the trace |
| **Health checks** | `/health/live`, `/health/ready` (Postgres, RabbitMQ) per service; gateway aggregates |
| **Data protection** | PAN and bank account numbers encrypted at column level; Aadhaar stored masked + vault token only; consent captured before bureau pull (DPDP Act 2023) |
| **Documents** | KYC files on a local Docker volume behind `IDocumentStore` (swappable for cloud storage later) |
| **Audit** | Every state change and decision stored with actor, timestamp, reason (append-only tables) |

### Regulatory notes baked into the design (to validate with your compliance team)
- **RBI Digital Lending Directions**: KFS with all-in APR shown before acceptance; disbursal only to borrower's own account; cooling-off/look-up period allowing exit; grievance redressal contact in communications.
- **Gold loans**: LTV ≤ 75% at sanction; valuation (weight, purity, rate/gram) captured by Loan Officer.
- **SMS**: TRAI DLT — templates and sender IDs registered; template ID stored with each template.

---

## 8. Technology decisions (confirmed)

| Area | Choice | Licence |
|---|---|---|
| Runtime / API | .NET 10, ASP.NET Core Web API | MIT |
| Auth | ASP.NET Core Identity + own JWT issuer | MIT |
| Gateway | YARP + built-in rate limiter | MIT |
| Messaging | RabbitMQ + RabbitMQ.Client 7.x, in-house outbox/inbox/saga | MPL-2.0 / Apache-2.0 |
| Database | PostgreSQL + EF Core + Npgsql (code-first migrations) | PostgreSQL / MIT |
| Resilience | Polly v8 via `Microsoft.Extensions.Http.Resilience` | BSD-3 / MIT |
| Versioning / docs | Asp.Versioning, Swashbuckle | MIT |
| Logging | Serilog → Grafana Loki, viewed in Grafana | Apache-2.0 / AGPL-3.0 (free to self-host, unmodified) |
| Tracing | OpenTelemetry → Jaeger (also viewable in Grafana) | Apache-2.0 |
| In-process | Plain application services + manual mapping (no MediatR/AutoMapper); DataAnnotations validation | MIT |
| Tests | xUnit, Shouldly, Testcontainers | Apache-2.0 / BSD / MIT |
| Frontend | Angular 17+, custom auth service (no OIDC library) | MIT |
