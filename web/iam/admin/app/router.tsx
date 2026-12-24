import { createRootRoute, createRoute, createRouter, redirect } from '@tanstack/react-router';
import type { ReactNode } from 'react';

import { EffectivePage } from '../features/access/effective/EffectivePage';
import { ApplicationsPage } from '../features/applications/list/ApplicationsPage';
import { ApplicationPage } from '../features/applications/page/ApplicationPage';
import { EventsPage } from '../features/events/page/EventsPage';
import { ProfilePage } from '../features/profile/ProfilePage';
import { RolesPage } from '../features/roles/list/RolesPage';
import { RolePage } from '../features/roles/page/RolePage';
import { roleTabs } from '../features/roles/page/tabs';
import { UsersPage } from '../features/users/list/UsersPage';
import { userTabs } from '../features/users/page/tabs';
import { UserPage } from '../features/users/page/UserPage';
import { tabSearch } from '../shared/page/PageTabs';
import { AdminLayout } from './AdminLayout';
import { openSections } from './sections';

const rootRoute = createRootRoute({ component: AdminLayout });
const page = <const Path extends string>(path: Path, component: () => ReactNode) =>
  createRoute({ getParentRoute: () => rootRoute, path, component });
const routeTree = rootRoute.addChildren([
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/',
    beforeLoad: () => {
      throw redirect({ to: openSections()[0]!.to });
    },
  }),
  page('/profile', ProfilePage),
  page('/users', UsersPage),
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/users/$userId',
    component: UserPage,
    validateSearch: tabSearch(userTabs),
  }),
  page('/users/$userId/permissions', EffectivePage),
  page('/applications', ApplicationsPage),
  page('/applications/$clientId', ApplicationPage),
  page('/roles', RolesPage),
  createRoute({
    getParentRoute: () => rootRoute,
    path: '/roles/$roleId',
    component: RolePage,
    validateSearch: tabSearch(roleTabs),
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
export const createAdminRouter = () =>
  createRouter({ routeTree, basepath: new URL(document.baseURI).pathname, scrollRestoration: true });

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createAdminRouter>;
  }
}
