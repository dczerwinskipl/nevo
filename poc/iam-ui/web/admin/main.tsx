import '../shared/app.css';

import { Alert, Button, ThemeProvider } from '@nevo/ui';
import { MutationCache, QueryCache, QueryClient, QueryClientProvider } from '@tanstack/react-query';
import {
  createRootRoute,
  createRoute,
  createRouter,
  redirect,
  RouterProvider,
} from '@tanstack/react-router';
import { StrictMode, type ReactNode } from 'react';
import { createRoot } from 'react-dom/client';
import { I18nextProvider } from 'react-i18next';

import { ProductStandaloneShell } from '../shared/from-specflow/ProductStandaloneShell';
import { createI18n } from '../shared/i18n';
import { THEME_STORAGE_KEY } from '../shared/theme';
import { EffectivePage } from './access';
import { AdminLayout } from './AdminLayout';
import { statusOf } from './api';
import { ApplicationPage } from './application';
import { ApplicationsPage } from './applications';
import { EventsPage } from './events';
import { messages } from './messages';
import { NotifyProvider } from './notify';
import { PRODUCT } from './product';
import { RolePage, roleTabs, type RoleTab } from './role';
import { RolesPage } from './roles';
import { ensureSession, isSignedOut, signIn } from './session';
import { UserPage, userTabs, type UserTab } from './user';
import { UsersPage } from './users';

const i18n = createI18n(messages);
const root = createRoot(document.getElementById('root')!);
const render = (content: ReactNode) =>
  root.render(
    <StrictMode>
      <I18nextProvider i18n={i18n}>
        <ThemeProvider storageKey={THEME_STORAGE_KEY}>{content}</ThemeProvider>
      </I18nextProvider>
    </StrictMode>,
  );

const rootRoute = createRootRoute({ component: AdminLayout });
const page = <const Path extends string>(path: Path, component: () => ReactNode) =>
  createRoute({ getParentRoute: () => rootRoute, path, component });
const routeTree = rootRoute.addChildren([
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/',
    beforeLoad: () => {
      throw redirect({ to: '/users' });
    },
  }),
  page('/users', UsersPage),
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/users/$userId',
    component: UserPage,
    // The tab is a part of the address, so a link opens the same tab.
    validateSearch: ({ tab }: Record<string, unknown>): { tab?: UserTab } => ({
      tab: userTabs.find((known) => known === tab),
    }),
  }),
  page('/users/$userId/permissions', EffectivePage),
  page('/applications', ApplicationsPage),
  page('/applications/$clientId', ApplicationPage),
  page('/roles', RolesPage),
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/roles/$roleId',
    component: RolePage,
    validateSearch: ({ tab }: Record<string, unknown>): { tab?: RoleTab } => ({
      tab: roleTabs.find((known) => known === tab),
    }),
  }),
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/events',
    component: EventsPage,
    validateSearch: ({ user }: Record<string, unknown>): { user?: string } => ({
      user: typeof user === 'string' ? user : undefined,
    }),
  }),
]);
const createAdminRouter = () =>
  createRouter({ routeTree, basepath: new URL(document.baseURI).pathname });

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createAdminRouter>;
  }
}

/** The access token has expired: signing in again is silent while the session at IAM lasts. */
const onError = (error: Error) => {
  if (statusOf(error) === 401) {
    void signIn();
  }
};
const queries = new QueryClient({
  defaultOptions: { queries: { retry: false, staleTime: 30_000 } },
  mutationCache: new MutationCache({ onError }),
  queryCache: new QueryCache({ onError }),
});

document.title = PRODUCT;
if (isSignedOut()) {
  await signIn(document.baseURI);
} else {
  try {
    await ensureSession();
    render(
      <QueryClientProvider client={queries}>
        <NotifyProvider>
          <RouterProvider router={createAdminRouter()} />
        </NotifyProvider>
      </QueryClientProvider>,
    );
  } catch (error) {
    render(
      <ProductStandaloneShell product={PRODUCT}>
        <div className="grid gap-6">
          <Alert role="alert" title={i18n.t('signInFailed')} tone="danger">
            {error instanceof Error ? error.message : String(error)}
          </Alert>
          <Button width="full" onClick={() => void signIn(document.baseURI)}>
            {i18n.t('retry')}
          </Button>
        </div>
      </ProductStandaloneShell>,
    );
  }
}
