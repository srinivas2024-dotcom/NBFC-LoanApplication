const { withNativeFederation, shareAll } = require('@angular-architects/native-federation/config');

// Back office: portfolio dashboard, staff users, products, delegated authority limits.
module.exports = withNativeFederation({
  name: 'mfe-admin',

  exposes: {
    './routes': './projects/mfe-admin/src/app/remote.routes.ts',
  },

  shared: {
    ...shareAll({ singleton: true, strictVersion: true, requiredVersion: 'auto' }),
  },

  skip: ['rxjs/ajax', 'rxjs/fetch', 'rxjs/testing', 'rxjs/webSocket'],

  features: {
    ignoreUnusedDeps: true,
  },
});
