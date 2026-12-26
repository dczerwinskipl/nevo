// @vitest-environment jsdom
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  Outlet,
  RouterProvider,
} from '@tanstack/react-router';
import { act, render, waitFor } from '@testing-library/react';
import { createElement } from 'react';
import { expect, it } from 'vitest';

import { useNavigationFocus } from './useNavigationFocus';

function Frame() {
  useNavigationFocus();

  return createElement(Outlet);
}

/** A page as the workspace of Nevo UI marks it. */
const page = (title: string) => () =>
  createElement('div', { 'data-workspace-active': 'true' }, createElement('h1', null, title));

it('moves the focus to the heading of the next page, and leaves it alone on the first one', async () => {
  const root = createRootRoute({ component: Frame });
  const router = createRouter({
    routeTree: root.addChildren(
      ['one', 'two'].map((name) => createRoute({ getParentRoute: () => root, path: name, component: page(name) })),
    ),
    history: createMemoryHistory({ initialEntries: ['/one'] }),
  });
  const view = render(createElement(RouterProvider, { router } as never));
  await view.findByText('one');
  await new Promise((done) => setTimeout(done, 50));
  expect(document.activeElement).toBe(document.body);

  await act(() => router.navigate({ to: '/two' } as never));

  await waitFor(() => expect(document.activeElement).toBe(view.getByRole('heading', { name: 'two' })));
});
