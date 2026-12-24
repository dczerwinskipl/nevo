import { AppWorkspaceProvider } from '@nevo/ui';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  RouterProvider,
} from '@tanstack/react-router';
import { render } from '@testing-library/react';
import type { ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';

import { createI18n } from '../../shared/i18n';
import { messages } from '../app/messages';
import { NotifyProvider } from '../shared/notify';

// jsdom has no layout, so it does not have these. Nothing in a test depends on them.
globalThis.ResizeObserver ??= class {
  observe() {}
  unobserve() {}
  disconnect() {}
};
Element.prototype.scrollIntoView ??= () => undefined;
window.scrollTo = () => undefined;

/** What every screen of the console has around it, except the router. */
export function createSurroundings() {
  const i18n = createI18n(messages);
  const queries = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 30_000 } } });

  return {
    queries,
    Surroundings: ({ children }: { children: ReactNode }) => (
      <I18nextProvider i18n={i18n}>
        <QueryClientProvider client={queries}>
          <NotifyProvider>{children}</NotifyProvider>
        </QueryClientProvider>
      </I18nextProvider>
    ),
  };
}

/** A page at its address. A link in it leads to an empty page. */
export function renderPage(path: string, page: () => ReactNode, address: string) {
  const rootRoute = createRootRoute();
  const router = createRouter({
    routeTree: rootRoute.addChildren([
      createRoute({ getParentRoute: () => rootRoute, path, component: page }),
    ]),
    defaultNotFoundComponent: () => null,
    history: createMemoryHistory({ initialEntries: [address] }),
  });
  const { queries, Surroundings } = createSurroundings();
  render(
    <Surroundings>
      <AppWorkspaceProvider>
        {/* The types of the console's own router do not fit a router with one page. */}
        <RouterProvider router={router as never} />
      </AppWorkspaceProvider>
    </Surroundings>,
  );

  return { queries, open: (to: string) => router.navigate({ to: to as never }) };
}
