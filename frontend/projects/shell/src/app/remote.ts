import { loadRemoteModule } from '@angular-architects/native-federation';
import { Routes } from '@angular/router';
import { RemoteUnavailablePage } from './pages/status-pages';

export type RemoteName = 'mfeApplications' | 'mfeUnderwriting' | 'mfeAdmin';

/**
 * Lazy-loads a remote's exposed `./routes`. If the remote is down (not deployed, network error) the user
 * gets a friendly page for that area instead of a broken navigation, and the rest of the shell keeps working.
 */
export function loadRemoteRoutes(remoteName: RemoteName): () => Promise<Routes> {
  return () =>
    loadRemoteModule({ remoteName, exposedModule: './routes' })
      .then((m: { REMOTE_ROUTES: Routes }) => m.REMOTE_ROUTES)
      .catch((err: unknown) => {
        console.error(`[shell] Could not load remote "${remoteName}"`, err);
        return [{ path: '**', component: RemoteUnavailablePage, data: { remoteName } }] satisfies Routes;
      });
}
