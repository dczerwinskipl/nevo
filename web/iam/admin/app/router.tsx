import { createRootRoute, createRoute, createRouter, redirect } from '@tanstack/react-router';
import type { ReactNode } from 'react';

import { ApplicationPage } from '../features/applications/ApplicationPage';
import { ApplicationsPage } from '../features/applications/ApplicationsPage';
import { EventsPage } from '../features/events/EventsPage';
import { ProfilePage } from '../features/profile/ProfilePage';
import { RolePage, roleTabs, type RoleTab } from '../features/roles/RolePage';
import { RolesPage } from '../features/roles/RolesPage';
import { EffectivePage } from '../features/users/access/EffectivePage';
import { UserPage, userTabs, type UserTab } from '../features/users/UserPage';
import { UsersPage } from '../features/users/UsersPage';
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
export const createAdminRouter = () =>
  createRouter({ routeTree, basepath: new URL(document.baseURI).pathname, scrollRestoration: true });

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createAdminRouter>;
  }
}
