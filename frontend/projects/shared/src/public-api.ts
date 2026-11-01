// @nbfc/shared — shared by the shell and every remote. Native Federation shares this mapped path as a
// singleton, so AuthService, ToastService and the API clients have one instance across micro frontends.

export * from './lib/config';
export * from './lib/models';
export * from './lib/provide-nbfc';

export * from './lib/auth/auth.service';
export * from './lib/auth/guards';
export * from './lib/auth/login-page';
export * from './lib/auth/forbidden-page';

export * from './lib/http/api-error';
export * from './lib/http/interceptors';

export * from './lib/api/apis';

export * from './lib/ui/toast';
export * from './lib/ui/formatting';
export * from './lib/ui/widgets';
export * from './lib/ui/forms';
export * from './lib/ui/loan-account';
export * from './lib/ui/application-documents';
