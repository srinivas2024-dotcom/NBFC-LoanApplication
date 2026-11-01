# NBFC LOS — Angular micro frontends

Angular 20 workspace using [Native Federation](https://www.npmjs.com/package/@angular-architects/native-federation) (MIT, esbuild-based Module Federation).

| App | Port | Mounted at | Roles | Screens |
|---|---|---|---|---|
| `shell` (host) | 4200 | `/` | everyone | login, register, layout + role-filtered nav, 403/404, remote loading |
| `mfe-applications` | 4201 | `/applications` | Customer | my applications, 3-step loan application form, status tracking + sanction KFS accept/decline, my loans (loan account, payout, EMI schedule), profile / KYC / bank account |
| `mfe-underwriting` | 4202 | `/review` | LoanOfficer, CreditManager | officer review queue, task detail (assessment, recommend / approve / reject), KYC manual-review queue + decision, all applications, loan accounts, gold valuation |
| `mfe-admin` | 4203 | `/admin` | Admin (dashboard also CreditManager) | portfolio dashboard, users, products, delegated authority limits |
| `projects/shared` | — | `@nbfc/shared` | — | auth service, guards, interceptors, API clients, models, UI widgets, design system |

`@nbfc/shared` is a tsconfig path mapping, which Native Federation shares as a **singleton**, so the shell and every remote use one `AuthService` / `HttpClient` interceptor chain.

## Run

```bash
npm install
npm start          # shell + 3 remotes (needs the gateway on :5000 — see deploy/docker-compose.yml)
```

Open http://localhost:4200. Dev users (seeded by Identity in Development): `admin@nbfc.local / Admin@12345`, `officer@nbfc.local / Officer@12345`, `manager@nbfc.local / Manager@12345`. Customers register at `/register`.

End-to-end check of the whole workflow (Application → KYC → Credit check → Underwriting → Sanction → Disbursement → EMI schedule, plus the KYC manual-review path) against the running stack: `node deploy/scripts/e2e-workflow.js`.

Each remote also runs on its own (`npm run start:applications`, etc.) with its own login page, at the same URLs it has inside the shell.

`/api` is proxied to the gateway (`proxy.conf.json`), so the SPA and the refresh cookie are same-origin. In production, serve the apps behind a reverse proxy that does the same, and point `projects/shell/public/federation.manifest.json` at the deployed remotes' `remoteEntry.json`.

## Authentication

The Identity service is a JWT issuer, not a full OIDC provider, so login is a first-party form (no OIDC library):

- `POST /auth/login` returns the access token in the body; it is kept **in memory only** (never localStorage).
- The refresh token is an HttpOnly, SameSite=Strict cookie scoped to `/api/v1/auth`; a page reload restores the session via `POST /auth/refresh` in an app initializer.
- The token is refreshed 60 s before expiry; refreshes are single-flight per tab and serialised across tabs with the Web Locks API (Identity treats a replayed rotated token as theft and revokes the family).
- Logout is broadcast to other tabs (`BroadcastChannel`).

Interceptors (order matters, outermost first): `errorInterceptor` (ProblemDetails → `ApiError`, global toasts for network/429/5xx) → `correlationIdInterceptor` (`X-Correlation-Id`) → `authInterceptor` (bearer token; on 401 refresh once and replay).

Guards: `authGuard`, `roleGuard(...roles)` (as `canMatch`, so a remote's code is not even downloaded for the wrong role), `guestGuard`, and a role-based home redirect. The gateway and services enforce the same policies; the UI guards are for UX, not security.
