const { withNativeFederation, shareAll } = require('@angular-architects/native-federation/config');

module.exports = withNativeFederation({
  name: 'shell',


  shared: {
    ...shareAll({ singleton: true, strictVersion: true, requiredVersion: 'auto' }),
  },

  skip: [
    'rxjs/ajax',
    'rxjs/fetch',
    'rxjs/testing',
    'rxjs/webSocket',
    // Add further packages you don't need at runtime
  ],

  // Please read our FAQ about sharing libs:
  // https://shorturl.at/jmzH0

  features: {
    // Must stay false for the host. With true, the shell only shares the entry points it imports itself, so a
    // remote using e.g. @angular/core/rxjs-interop (toSignal) gets its own copy compiled against a second copy of
    // Angular core internals -> NG0203 "toSignal() can only be used within an injection context" at runtime.
    ignoreUnusedDeps: false
  }
});
