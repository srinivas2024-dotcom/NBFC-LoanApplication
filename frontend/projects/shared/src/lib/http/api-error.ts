import { HttpErrorResponse } from '@angular/common/http';

/**
 * Normalised form of the gateway's RFC 7807 problem details. `code` is the service's error code
 * (e.g. "customer.kyc_missing"); `fieldErrors` holds ASP.NET model-validation messages keyed by property path.
 */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly code: string | null = null,
    readonly fieldErrors: Record<string, string[]> = {},
    readonly retryAfterSeconds: number | null = null,
  ) {
    super(message);
    this.name = 'ApiError';
  }

  get allMessages(): string[] {
    const fields = Object.values(this.fieldErrors).flat();
    return fields.length ? fields : [this.message];
  }

  static from(err: unknown): ApiError {
    if (err instanceof ApiError) return err;
    if (!(err instanceof HttpErrorResponse)) {
      return new ApiError(-1, err instanceof Error ? err.message : 'Something went wrong.');
    }
    if (err.status === 0) {
      return new ApiError(0, 'Cannot reach the server. Check your connection and try again.', 'network');
    }

    const body = (typeof err.error === 'object' && err.error) || {};
    const retryAfter = Number(err.headers?.get('Retry-After')) || null;
    const fieldErrors = normaliseFieldErrors(body.errors);
    const fallback = DEFAULT_MESSAGES[err.status] ?? 'Something went wrong. Please try again.';
    const message =
      err.status === 429
        ? `Too many requests. Please wait${retryAfter ? ` ${retryAfter}s` : ''} and try again.`
        : (body.title as string | undefined) || fallback;

    return new ApiError(err.status, message, (body.code as string | undefined) ?? null, fieldErrors, retryAfter);
  }
}

const DEFAULT_MESSAGES: Record<number, string> = {
  400: 'Please check the highlighted details.',
  401: 'Your session has expired. Please sign in again.',
  403: 'You are not allowed to perform this action.',
  404: 'The requested record was not found.',
  409: 'This record was changed by someone else. Reload and try again.',
  500: 'An unexpected error occurred on the server.',
  502: 'The service is temporarily unavailable.',
  503: 'The service is temporarily unavailable.',
};

function normaliseFieldErrors(raw: unknown): Record<string, string[]> {
  if (!raw || typeof raw !== 'object') return {};
  const out: Record<string, string[]> = {};
  for (const [key, value] of Object.entries(raw as Record<string, unknown>)) {
    // "Applicant.MonthlyIncome" / "$.amount" → "applicant.monthlyIncome" / "amount" to match form control paths.
    const path = key
      .replace(/^\$\.?/, '')
      .split('.')
      .map((p) => (p ? p[0].toLowerCase() + p.slice(1) : p))
      .join('.');
    out[path || 'form'] = Array.isArray(value) ? value.map(String) : [String(value)];
  }
  return out;
}
