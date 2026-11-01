const { withNativeFederation, shareAll } = require('@angular-architects/native-federation/config');

// Staff underwriting: officer review queue, task detail, recommendation / credit decision, gold valuation.
module.exports = withNativeFederation({
  name: 'mfe-underwriting',

  exposes: {
    './routes': './projects/mfe-underwriting/src/app/remote.routes.ts',
  },

  shared: {
    ...shareAll({ singleton: true, strictVersion: true, requiredVersion: 'auto' }),
  },

  skip: ['rxjs/ajax', 'rxjs/fetch', 'rxjs/testing', 'rxjs/webSocket'],

  features: {
    ignoreUnusedDeps: true,
  },
});
