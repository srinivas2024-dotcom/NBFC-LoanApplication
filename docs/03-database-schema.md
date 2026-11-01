# 03 — Database Schema per Service

Each service owns one PostgreSQL database. **No cross-database joins or foreign keys** — another service's id (e.g. `customer_id` in `loan_db`) is just a value, kept consistent by events.
Schemas are created by **EF Core code-first migrations**; this document is the design those entity configurations will implement.

---

## 1. Conventions (all databases)

| Topic | Rule |
|---|---|
| Naming | `snake_case` tables/columns (via `EFCore.NamingConventions`), plural table names |
| Primary keys | `uuid`, generated in the app with `Guid.CreateVersion7()` (time-ordered → index-friendly). Append-only log tables use `bigint` identity |
| Business numbers | Human-readable unique numbers from PostgreSQL sequences: `CUS-2026-000123`, `LA-2026-000045`, `SN-…`, `LAN-…` |
| Money | `numeric(18,2)` in INR (shown as `money` below). Never `float` |
| Rates / percentages | `numeric(7,4)` (`rate`), e.g. `14.5000` = 14.5% p.a. |
| Gold weight | `numeric(10,3)` grams (`weight`) |
| Time | `timestamptz` stored in UTC (`ts`); calendar dates (DOB, EMI due date) as `date` |
| Enums | `text` + `CHECK` constraint (readable in SQL, easy to extend) |
| Concurrency | PostgreSQL `xmin` system column mapped as the EF concurrency token on every aggregate root |
| Audit | Aggregate roots carry `created_at, created_by, updated_at, updated_by` (set by an EF interceptor; omitted from diagrams below) |
| Deletion | No hard deletes of business data; lifecycle is expressed with `status` |
| PII | PAN and bank account numbers: AES-GCM encrypted `bytea` + `HMAC-SHA256` hash (`bytea`) for uniqueness/lookup + `last4` for display. Aadhaar: **never stored** — only a vault reference token + last 4 digits |
| Large/raw payloads | `jsonb` (bureau responses, rule results, message payloads) |

### Type aliases used in the diagrams
`money` = numeric(18,2) · `rate` = numeric(7,4) · `weight` = numeric(10,3) · `ts` = timestamptz

### Messaging tables (present in every service database)

```mermaid
erDiagram
    outbox_messages {
        uuid id PK "message id (UUIDv7)"
        text exchange
        text routing_key
        text message_type
        uuid correlation_id
        uuid causation_id
        jsonb payload
        jsonb headers "traceparent, user id"
        ts occurred_at
        ts dispatched_at "NULL = pending"
        int attempts
        text last_error
    }
    inbox_messages {
        uuid message_id PK
        text consumer PK "handler name"
        ts processed_at
    }
```

- Partial index `ix_outbox_pending ON outbox_messages (occurred_at) WHERE dispatched_at IS NULL` — the dispatcher's `FOR UPDATE SKIP LOCKED` query uses it.
- Cleanup job deletes dispatched outbox rows and inbox rows older than 7 days.

---

## 2. Identity — `identity_db`

Built on ASP.NET Core Identity (`IdentityDbContext<User, Role, Guid>`), renamed to snake_case. `user_logins` (external logins) is not used.

```mermaid
erDiagram
    users ||--o{ user_roles : has
    roles ||--o{ user_roles : grants
    roles ||--o{ role_claims : has
    users ||--o{ user_claims : has
    users ||--o{ refresh_tokens : owns
    users ||--o{ login_audit : logs

    users {
        uuid id PK "= customers.id for customers"
        text user_name UK
        text normalized_user_name UK
        text email
        text normalized_email UK
        bool email_confirmed
        text phone_number
        bool phone_number_confirmed
        text password_hash
        text security_stamp
        text concurrency_stamp
        bool two_factor_enabled
        ts lockout_end
        bool lockout_enabled
        int access_failed_count
        text full_name
        text user_type "Customer | Staff"
        bool is_active
        ts last_login_at
    }
    roles {
        uuid id PK
        text name UK "Customer, LoanOfficer, CreditManager, Admin"
        text normalized_name UK
        text concurrency_stamp
    }
    user_roles {
        uuid user_id PK, FK
        uuid role_id PK, FK
    }
    role_claims {
        int id PK
        uuid role_id FK
        text claim_type "e.g. permission"
        text claim_value "e.g. loans.approve"
    }
    user_claims {
        int id PK
        uuid user_id FK
        text claim_type "e.g. approval_limit"
        text claim_value
    }
    refresh_tokens {
        uuid id PK
        uuid user_id FK
        bytea token_hash UK "SHA-256 of token"
        uuid family_id "rotation chain"
        ts created_at
        ts expires_at
        ts revoked_at
        text revoked_reason "Rotated | Reuse | Logout | Admin"
        uuid replaced_by_id
        text created_by_ip
        text user_agent
    }
    login_audit {
        bigint id PK
        uuid user_id "NULL if unknown user"
        text user_name
        bool succeeded
        text failure_reason
        text ip_address
        text user_agent
        ts occurred_at
    }
    signing_keys {
        text kid PK
        text algorithm "RS256"
        bytea private_key_protected "ASP.NET Data Protection"
        text public_key_jwk
        ts created_at
        ts activates_at
        ts retires_at "stop signing"
        ts expires_at "drop from JWKS"
    }
    service_clients {
        uuid id PK
        text client_id UK "loans-svc, disbursements-svc"
        text secret_hash
        text allowed_scopes "customers.read"
        bool is_active
    }
```

| Index / constraint | Purpose |
|---|---|
| `ix_refresh_tokens_family_id`, `ix_refresh_tokens_user_id` | Revoke a whole family / all sessions of a user |
| `ix_login_audit_user_id_occurred_at` | Security reports |
| `CHECK (user_type IN ('Customer','Staff'))` | |

`service_clients` supports a `client_credentials` token endpoint for the two service-to-service HTTP calls (Loans → Customers, Disbursements → Customers); see §8.

---

## 3. Customer & KYC — `customer_db`

```mermaid
erDiagram
    customers ||--o{ addresses : has
    customers ||--o{ bank_accounts : has
    customers ||--o{ kyc_cases : undergoes
    kyc_cases ||--o{ kyc_checks : runs
    customers ||--o{ kyc_documents : uploads
    kyc_cases ||--o{ kyc_documents : references
    customers ||--o{ consents : gives

    customers {
        uuid id PK "= identity users.id"
        text customer_number UK "CUS-2026-000123"
        text first_name
        text middle_name
        text last_name
        date date_of_birth
        text gender
        text email
        text mobile UK "+91XXXXXXXXXX"
        bytea pan_encrypted
        bytea pan_hash UK
        text pan_last4
        text aadhaar_vault_ref "token only"
        text aadhaar_last4
        text ckyc_number
        text occupation_type "Salaried | SelfEmployed | Business"
        text kyc_status "NotStarted | Pending | ManualReview | Verified | Rejected | Expired"
        ts kyc_verified_at
        ts kyc_valid_until
    }
    addresses {
        uuid id PK
        uuid customer_id FK
        text address_type "Current | Permanent | Office"
        text line1
        text line2
        text city
        text district
        text state_code "MH, KA, ..."
        text pincode "6 digits"
        bool is_verified
    }
    bank_accounts {
        uuid id PK
        uuid customer_id FK
        text account_holder_name
        bytea account_number_encrypted
        bytea account_number_hash
        text account_last4
        text ifsc "11 chars"
        text bank_name
        text account_type "Savings | Current"
        text verification_status "Pending | Verified | Failed"
        text verified_name "name returned by penny drop"
        rate name_match_score
        ts verified_at
        bool is_primary
    }
    kyc_cases {
        uuid id PK
        uuid customer_id FK
        uuid loan_application_id "NULL if customer-initiated"
        text status "Pending | ManualReview | Verified | Rejected"
        text triggered_by "Saga | Customer"
        ts started_at
        ts completed_at
        uuid reviewed_by "LoanOfficer id"
        text decision_reason
    }
    kyc_checks {
        uuid id PK
        uuid kyc_case_id FK
        text check_type "Pan | Aadhaar | Ckyc | NameMatch | AgeCheck | FaceMatch"
        text status "Passed | Failed | Inconclusive | Error"
        text provider
        text provider_reference
        rate score
        jsonb response_masked
        ts checked_at
    }
    kyc_documents {
        uuid id PK
        uuid customer_id FK
        uuid kyc_case_id FK "nullable"
        text document_type "PanCard | AadhaarMasked | Photo | AddressProof"
        text storage_key
        text file_name
        text content_type
        bigint size_bytes
        text sha256
        text verification_status
        ts uploaded_at
    }
    consents {
        uuid id PK
        uuid customer_id FK
        text purpose "KycVerification | BureauPull | Communication"
        text consent_text_version
        ts granted_at
        ts revoked_at
        text ip_address
        text channel "Web | Mobile | Branch"
    }
```

| Index / constraint | Purpose |
|---|---|
| `UNIQUE (pan_hash)` | One customer per PAN |
| `UNIQUE (customer_id, account_number_hash)` | No duplicate bank accounts |
| Partial `UNIQUE (customer_id) WHERE is_primary` | Exactly one primary account |
| Partial `UNIQUE (customer_id) WHERE status IN ('Pending','ManualReview')` on `kyc_cases` | One open KYC case at a time |
| `ix_kyc_cases_status` | Officer's manual-KYC queue |

---

## 4. Loan Application — `loan_db`

```mermaid
erDiagram
    loan_products ||--o{ loan_applications : "applied for"
    loan_applications ||--|| applicant_details : has
    loan_applications ||--o{ application_status_history : tracks
    loan_applications ||--o{ application_documents : has
    loan_applications ||--o| gold_pledges : secures
    gold_pledges ||--o{ gold_items : contains
    loan_applications ||--o{ sanctions : receives
    loan_applications ||--|| loan_saga_state : "orchestrated by"
    loan_saga_state ||--o{ saga_timeouts : schedules

    loan_products {
        uuid id PK
        text code UK "PL, BL, GL"
        text name
        text product_type "Personal | Business | Gold"
        bool is_secured
        money min_amount
        money max_amount
        int min_tenure_months
        int max_tenure_months
        rate min_rate_annual
        rate max_rate_annual
        rate processing_fee_pct
        money processing_fee_min
        rate max_foir_pct "nullable"
        rate max_ltv_pct "Gold: 75"
        text repayment_types "EMI or EMI,Bullet"
        jsonb extra_rules
        bool is_active
    }
    loan_applications {
        uuid id PK "= saga correlation id"
        text application_number UK "LA-2026-000045"
        uuid customer_id "from Customers"
        uuid product_id FK
        text product_code
        money requested_amount
        int requested_tenure_months
        text repayment_type "EMI | Bullet"
        text purpose
        text status "Draft | Submitted | KycPending | ... | Disbursed | Rejected | Cancelled"
        text status_reason
        text channel "Web | Branch"
        text branch_code
        ts submitted_at
        ts closed_at
    }
    applicant_details {
        uuid application_id PK, FK
        text employment_type "Salaried | SelfEmployed | Business"
        text employer_name
        text business_name
        int business_vintage_months
        text gstin
        money monthly_income
        money monthly_obligations "existing EMIs"
        money annual_turnover
        text residence_type "Owned | Rented | Family"
        int years_at_residence
    }
    application_status_history {
        bigint id PK
        uuid application_id FK
        text from_status
        text to_status
        text reason
        text changed_by "user id or system"
        ts changed_at
    }
    application_documents {
        uuid id PK
        uuid application_id FK
        text document_type "SalarySlip | BankStatement | Itr | GstReturn | BusinessProof | GoldPhoto"
        text storage_key
        text file_name
        text content_type
        bigint size_bytes
        text sha256
        uuid uploaded_by
        ts uploaded_at
    }
    gold_pledges {
        uuid id PK
        uuid application_id FK, UK
        text packet_number UK
        text status "Proposed | Valued | Pledged | Released"
        weight total_gross_weight_g
        weight total_net_weight_g
        money rate_per_gram_22k
        money valuation_amount
        uuid valued_by "LoanOfficer"
        ts valued_at
        ts pledged_at
        ts released_at
        text branch_code
    }
    gold_items {
        uuid id PK
        uuid pledge_id FK
        text item_type "Chain | Ring | Bangle | Coin | Other"
        int quantity
        weight gross_weight_g
        weight net_weight_g
        rate purity_karat "e.g. 22.0"
        money item_value
    }
    sanctions {
        uuid id PK
        uuid application_id FK
        text sanction_number UK
        money sanctioned_amount
        rate interest_rate_annual
        int tenure_months
        text repayment_type
        money emi_amount
        money processing_fee
        money gst_on_fee
        money net_disbursal_amount
        rate apr "annual percentage rate (KFS)"
        money total_interest
        money total_repayable
        text status "Issued | Accepted | Declined | Expired | Revoked"
        ts issued_at
        ts expires_at
        ts accepted_at
        text acceptance_ip
        text acceptance_otp_ref
        ts cooling_off_ends_at
        text decline_or_revoke_reason
        text kfs_document_key
        text sanction_letter_key
        text terms_version
    }
    loan_saga_state {
        uuid correlation_id PK "= application id"
        text current_state
        uuid customer_id
        text product_code
        uuid kyc_case_id
        uuid assessment_id
        uuid exposure_reservation_id
        uuid sanction_id
        uuid disbursement_id
        uuid loan_account_id
        text failure_reason
        ts started_at
        ts updated_at
        ts completed_at
    }
    saga_timeouts {
        uuid id PK
        uuid correlation_id FK
        text timeout_type "SanctionAcceptance"
        ts due_at
        jsonb payload
        ts fired_at "NULL = pending"
        ts cancelled_at
    }
```

| Index / constraint | Purpose |
|---|---|
| `ix_loan_applications_customer_id_created_at` | "My applications" |
| `ix_loan_applications_status` | Dashboards / officer views |
| Partial `UNIQUE (application_id) WHERE status IN ('Issued','Accepted')` on `sanctions` | Only one live sanction per application |
| Partial `ix_saga_timeouts_due ON (due_at) WHERE fired_at IS NULL AND cancelled_at IS NULL` | Timeout scheduler |
| `CHECK (requested_amount > 0)`, `CHECK (requested_tenure_months > 0)` | |

`loan_saga_state` is separate from `loan_applications` on purpose: the application is the business record the UI reads; the saga row is workflow bookkeeping that can be versioned or rebuilt independently.

---

## 5. Credit Assessment — `credit_db`

```mermaid
erDiagram
    bureau_reports ||--o{ credit_assessments : "used by"
    credit_assessments ||--o{ review_tasks : creates
    review_tasks ||--o{ underwriting_decisions : records
    customer_exposures ||--o{ exposure_entries : "ledger of"

    bureau_reports {
        uuid id PK
        uuid customer_id
        uuid application_id
        uuid consent_id "from Customers"
        text bureau "Cibil | Experian | Equifax | Crif"
        text request_reference
        int score "NULL = no hit"
        int active_accounts
        money total_outstanding
        money overdue_amount
        int max_dpd_12m
        int enquiries_6m
        bool has_write_off
        bytea raw_report_encrypted
        ts pulled_at
        ts valid_until "reuse for 30 days"
    }
    credit_assessments {
        uuid id PK
        uuid application_id UK
        uuid customer_id
        text product_code
        uuid bureau_report_id FK
        text status "Pending | Completed | Failed"
        text outcome "Eligible | Ineligible | Refer"
        int internal_score
        text risk_grade "A | B | C | D | E"
        money monthly_income
        money existing_emi
        money proposed_emi
        rate foir_pct
        rate ltv_pct "Gold only"
        money eligible_amount
        rate recommended_rate
        int recommended_tenure_months
        jsonb rule_results "per-rule pass/fail + values"
        text scorecard_version
        ts assessed_at
    }
    review_tasks {
        uuid id PK
        uuid application_id
        uuid assessment_id FK
        text stage "OfficerReview | CreditApproval"
        text status "Open | Claimed | Completed | Cancelled"
        int priority
        uuid assigned_to
        ts claimed_at
        ts due_at "SLA"
        ts created_at
        ts completed_at
    }
    underwriting_decisions {
        uuid id PK
        uuid application_id
        uuid review_task_id FK
        text decision "Recommend | NotRecommend | Approve | Reject | ReferBack"
        uuid decided_by
        text decided_by_role
        money approved_amount
        rate approved_rate
        int approved_tenure_months
        text conditions
        text remarks
        ts decided_at
    }
    authority_matrix {
        uuid id PK
        text role "LoanOfficer | CreditManager"
        text product_code
        money max_amount
        text max_risk_grade
        bool is_active
    }
    customer_exposures {
        uuid customer_id PK
        money exposure_limit
        money reserved_amount
        money utilised_amount
    }
    exposure_entries {
        uuid id PK
        uuid customer_id FK
        uuid application_id
        text entry_type "Reserve | Release | Utilise | Repay"
        money amount
        ts created_at
    }
```

| Index / constraint | Purpose |
|---|---|
| `ix_review_tasks_stage_status_priority_created_at` | **Officer review queue / approvals queue** (claim with `FOR UPDATE SKIP LOCKED`) |
| Partial `UNIQUE (application_id, stage) WHERE status IN ('Open','Claimed')` | One open task per stage |
| `UNIQUE (application_id, entry_type)` on `exposure_entries` | Reserve/Release are idempotent — a redelivered command can't double-reserve |
| `CHECK (reserved_amount >= 0 AND utilised_amount >= 0)` | |
| `ix_bureau_reports_customer_id_pulled_at` | Reuse a recent report |

**Maker-checker** (recommender ≠ approver) is enforced in the domain when an `Approve` decision is recorded, by comparing with the `Recommend` decision's `decided_by`.

---

## 6. Disbursement — `disbursement_db`

```mermaid
erDiagram
    loan_accounts ||--o{ disbursements : funds
    disbursements ||--o{ payout_attempts : tries
    loan_accounts ||--o{ repayment_schedules : has
    repayment_schedules ||--o{ schedule_installments : contains

    loan_accounts {
        uuid id PK
        text loan_account_number UK "LAN-..."
        uuid application_id UK
        uuid customer_id
        text product_code
        money principal
        rate interest_rate_annual
        int tenure_months
        text repayment_type "EMI | Bullet"
        money emi_amount
        money processing_fee_deducted
        money net_disbursed_amount
        text status "Created | Active | Cancelled | Closed"
        ts disbursed_at
        date first_due_date
        date maturity_date
    }
    disbursements {
        uuid id PK
        uuid loan_account_id FK
        uuid application_id UK
        money amount
        text beneficiary_name
        bytea beneficiary_account_encrypted
        text beneficiary_account_last4
        text ifsc
        text mode "IMPS | NEFT | RTGS"
        text status "Pending | Processing | Succeeded | Failed | Cancelled"
        text idempotency_key UK
        text utr "bank reference"
        text failure_code
        text failure_reason
        bool is_retryable
        ts requested_at
        ts completed_at
    }
    payout_attempts {
        uuid id PK
        uuid disbursement_id FK
        int attempt_no
        text status
        text provider_reference
        jsonb request_masked
        jsonb response_masked
        ts started_at
        ts completed_at
    }
    repayment_schedules {
        uuid id PK
        uuid loan_account_id FK
        int version "1; >1 after restructuring"
        text method "ReducingBalance | Bullet"
        money total_principal
        money total_interest
        money total_amount
        bool is_current
        ts generated_at
    }
    schedule_installments {
        uuid id PK
        uuid schedule_id FK
        int installment_no
        date due_date
        money opening_balance
        money principal_component
        money interest_component
        money installment_amount
        money closing_balance
        text status "Due | Paid | Overdue"
    }
```

| Index / constraint | Purpose |
|---|---|
| `UNIQUE (application_id)` on `disbursements` | One disbursement per loan — duplicate `InitiateDisbursement` can't pay twice |
| `UNIQUE (idempotency_key)` | Passed to the bank adapter |
| `UNIQUE (disbursement_id, attempt_no)` | |
| `UNIQUE (loan_account_id, version)`, partial `UNIQUE (loan_account_id) WHERE is_current` | Schedule versioning |
| `UNIQUE (schedule_id, installment_no)`, `ix_schedule_installments_due_date` | Due-date queries |

---

## 7. Notification — `notification_db`

```mermaid
erDiagram
    notification_templates ||--o{ notifications : renders
    recipients ||--o{ notifications : receives
    recipients ||--o{ user_notifications : sees

    recipients {
        uuid user_id PK "local copy from events"
        text full_name
        text email
        text mobile
        text preferred_language "en | hi | ..."
        bool sms_opt_in
        bool email_opt_in
        ts updated_at
    }
    notification_templates {
        uuid id PK
        text code "SANCTION_ISSUED"
        text channel "Sms | Email | InApp"
        text language
        text subject
        text body "placeholders: {{name}}, {{amount}}"
        text dlt_template_id "SMS only"
        text sender_id
        int version
        bool is_active
    }
    notifications {
        uuid id PK
        uuid user_id FK
        text channel
        text template_code
        text recipient_address_masked
        jsonb model "placeholder values"
        text status "Pending | Sent | Delivered | Failed"
        text provider
        text provider_message_id
        int attempts
        text last_error
        uuid source_message_id "triggering event"
        ts created_at
        ts sent_at
        ts delivered_at
    }
    user_notifications {
        uuid id PK
        uuid user_id FK
        text title
        text body
        text link "/applications/{id}"
        bool is_read
        ts created_at
        ts read_at
    }
```

| Index / constraint | Purpose |
|---|---|
| `UNIQUE (code, channel, language, version)` on templates | |
| `UNIQUE (source_message_id, channel, template_code)` on notifications | An event never sends the same SMS twice |
| `ix_user_notifications_user_id_is_read_created_at` | In-app inbox |

---

## 8. Data ownership across services (decisions made in this deliverable)

| Need | How it is met | Why |
|---|---|---|
| Customer's `customer_id` in the JWT | `customers.id` **=** Identity `users.id` (assigned at registration, carried in `UserRegistered`) | No extra mapping table or event round-trip; the token's `sub` is the customer id |
| Notifications needs email/mobile | Local `recipients` table maintained from `UserRegistered` and a new `CustomerContactUpdated` event | Sends never depend on the Customers service being up |
| Disbursement needs the bank account number | **Sync call** Disbursements → Customers (`GET internal/v1/customers/{id}/beneficiary`) at payout time, authenticated with a service token (`service_clients`, client-credentials) | Keeps full account numbers out of message payloads and outbox tables |
| Credit needs income/obligations | Carried in the `RunCreditAssessment` command (applicant snapshot) | Assessment is reproducible from what was submitted |
| Loans needs product rules | Owned by Loans (`loan_products`) | Product rules are validated at application time |

These add one sync call and one event to the architecture; `01-architecture.md` is updated accordingly.
