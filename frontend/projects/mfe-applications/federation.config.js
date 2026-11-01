const { withNativeFederation, shareAll } = require('@angular-architects/native-federation/config');

// Customer self-service: loan application form, status tracking, profile/KYC/bank prerequisites.
module.exports = withNativeFederation({
  name: 'mfe-applications',

  exposes: {
    './routes': './projects/mfe-applications/src/app/remote.routes.ts',
  },

  shared: {
    ...shareAll({ singleton: true, strictVersion: true, requiredVersion: 'auto' }),
  },

  skip: ['rxjs/ajax', 'rxjs/fetch', 'rxjs/testing', 'rxjs/webSocket'],

  features: {
    ignoreUnusedDeps: true,
  },
});
