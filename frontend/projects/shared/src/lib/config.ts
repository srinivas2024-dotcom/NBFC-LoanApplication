import { InjectionToken } from '@angular/core';

export interface NbfcConfig {
  /** Gateway base path. Relative so the dev proxy / nginx forwards it and the refresh cookie stays same-origin. */
  apiBaseUrl: string;
  /** Refresh the access token this many seconds before it expires. */
  refreshLeewaySeconds: number;
}

export const NBFC_CONFIG = new InjectionToken<NbfcConfig>('NBFC_CONFIG', {
  providedIn: 'root',
  factory: () => ({ apiBaseUrl: '/api/v1', refreshLeewaySeconds: 60 }),
});
