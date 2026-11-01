import { HttpClient } from '@angular/common/http';
import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, defer, finalize, firstValueFrom, map, Observable, of, retry, shareReplay, tap, throwError, timer } from 'rxjs';
import { NBFC_CONFIG } from '../config';
import { ApiError } from '../http/api-error';
import { RegisterRequest, Role, TokenResponse, UserDto } from '../models';

interface Session {
  accessToken: string;
  expiresAt: number;
  user: UserDto;
}

const CHANNEL = 'nbfc-auth';
const REFRESH_LOCK = 'nbfc-auth-refresh';

/**
 * Holds the session for the shell and every remote (shared singleton via @nbfc/shared).
 *
 * - The access token lives only in memory — never in localStorage — so XSS cannot lift a long-lived credential.
 * - The refresh token is an HttpOnly, SameSite=Strict cookie scoped to /api/v1/auth that this code never sees.
 * - A page reload restores the session with POST /auth/refresh.
 * - Refreshes are single-flight within a tab and serialised across tabs with the Web Locks API, because the
 *   Identity service rotates refresh tokens and treats a replayed (already rotated) token as theft.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly config = inject(NBFC_CONFIG);

  private readonly session = signal<Session | null>(null);
  private refreshInFlight: Observable<string> | null = null;
  private refreshTimer: ReturnType<typeof setTimeout> | undefined;
  private readonly channel = typeof BroadcastChannel !== 'undefined' ? new BroadcastChannel(CHANNEL) : null;

  readonly user = computed(() => this.session()?.user ?? null);
  readonly isAuthenticated = computed(() => this.session() !== null);
  readonly roles = computed<readonly Role[]>(() => this.session()?.user.roles ?? []);
  readonly isStaff = computed(() => this.session()?.user.userType === 'Staff');

  constructor() {
    // Logging out in one tab signs out every tab.
    this.channel?.addEventListener('message', (e: MessageEvent<string>) => {
      if (e.data === 'logout' && this.session()) {
        this.clear();
        void this.router.navigate(['/login']);
      }
    });
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(this.refreshTimer);
      this.channel?.close();
    });
  }

  accessToken(): string | null {
    return this.session()?.accessToken ?? null;
  }

  hasAnyRole(...roles: readonly Role[]): boolean {
    const mine = this.roles();
    return roles.some((r) => mine.includes(r));
  }

  /** Landing page for the signed-in user's primary role. */
  homeUrl(): string {
    if (this.hasAnyRole('Admin')) return '/admin';
    if (this.hasAnyRole('LoanOfficer', 'CreditManager')) return '/review';
    if (this.hasAnyRole('Customer')) return '/applications';
    return '/forbidden';
  }

  /** App initializer: silently resume the session from the refresh cookie. Never rejects. */
  restoreSession(): Promise<void> {
    return firstValueFrom(this.refresh().pipe(map(() => undefined), catchError(() => of(undefined))));
  }

  login(email: string, password: string): Observable<UserDto> {
    return this.http
      .post<TokenResponse>(this.url('/auth/login'), { email, password }, { withCredentials: true })
      .pipe(
        tap((r) => this.start(r)),
        map((r) => r.user),
      );
  }

  register(request: RegisterRequest): Observable<UserDto> {
    return this.http.post<UserDto>(this.url('/auth/register'), request);
  }

  /** Rotates the refresh cookie and returns a fresh access token. Concurrent callers share one request. */
  refresh(): Observable<string> {
    this.refreshInFlight ??= defer(() =>
      withCrossTabLock(() =>
        firstValueFrom(
          this.http.post<TokenResponse>(this.url('/auth/refresh'), null, { withCredentials: true }).pipe(
            // A 429 is rejected by the gateway before Identity sees it, so the cookie was not rotated and a retry is
            // safe. Anything else is not retried: replaying a token that may have been rotated revokes the session.
            retry({
              count: 2,
              delay: (e: unknown) =>
                e instanceof ApiError && e.status === 429
                  ? timer(Math.min(e.retryAfterSeconds || 2, 10) * 1000)
                  : throwError(() => e),
            }),
          ),
        ),
      ),
    ).pipe(
      tap((r) => this.start(r)),
      map((r) => r.accessToken),
      finalize(() => (this.refreshInFlight = null)),
      shareReplay({ bufferSize: 1, refCount: false }),
    );
    return this.refreshInFlight;
  }

  logout(): void {
    this.http
      .post<void>(this.url('/auth/logout'), null, { withCredentials: true })
      .pipe(catchError(() => of(undefined)))
      .subscribe(() => {
        this.clear();
        this.channel?.postMessage('logout');
        void this.router.navigate(['/login']);
      });
  }

  /** Called by the interceptor when a refresh fails: the session is gone, send the user to sign in. */
  sessionExpired(): void {
    if (!this.session()) return;
    const returnUrl = this.router.url;
    this.clear();
    void this.router.navigate(['/login'], { queryParams: { returnUrl, expired: 1 } });
  }

  private start(r: TokenResponse): void {
    this.session.set({ accessToken: r.accessToken, expiresAt: Date.now() + r.expiresIn * 1000, user: r.user });
    clearTimeout(this.refreshTimer);
    const dueIn = Math.max(r.expiresIn - this.config.refreshLeewaySeconds, 10) * 1000;
    this.refreshTimer = setTimeout(() => this.refresh().subscribe({ error: () => this.sessionExpired() }), dueIn);
  }

  private clear(): void {
    clearTimeout(this.refreshTimer);
    this.session.set(null);
  }

  private url(path: string): string {
    return this.config.apiBaseUrl + path;
  }
}

function withCrossTabLock<T>(work: () => Promise<T>): Promise<T> {
  const locks = typeof navigator !== 'undefined' ? navigator.locks : undefined;
  // lib.dom types request() as Promise<Promise<T>> for async callbacks; at runtime it resolves to T.
  return locks ? (locks.request(REFRESH_LOCK, work) as unknown as Promise<T>) : work();
}
