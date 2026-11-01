import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import { EnvironmentProviders, inject, makeEnvironmentProviders, provideAppInitializer, Provider } from '@angular/core';
import { AuthService } from './auth/auth.service';
import { NBFC_CONFIG, NbfcConfig } from './config';
import { authInterceptor, correlationIdInterceptor, errorInterceptor } from './http/interceptors';

/**
 * Everything an NBFC app (the shell, or a remote running standalone) needs: HttpClient with the
 * interceptor chain and session restore before the first navigation. When remotes are loaded into the
 * shell they run inside the shell's injector, so these providers are registered exactly once.
 *
 * Interceptor order matters: errorInterceptor is outermost so it sees the final outcome *after*
 * authInterceptor has had its chance to refresh and replay a 401.
 */
export function provideNbfc(config?: Partial<NbfcConfig>): EnvironmentProviders {
  const providers: (Provider | EnvironmentProviders)[] = [
    provideHttpClient(withFetch(), withInterceptors([errorInterceptor, correlationIdInterceptor, authInterceptor])),
    provideAppInitializer(() => inject(AuthService).restoreSession()),
  ];
  if (config) {
    providers.push({ provide: NBFC_CONFIG, useValue: { apiBaseUrl: '/api/v1', refreshLeewaySeconds: 60, ...config } });
  }
  return makeEnvironmentProviders(providers);
}
