// @vitest-environment jsdom
import {
  createMemoryHistory,
  createRootRoute,
  createRoute,
  createRouter,
  Outlet,
  RouterProvider,
} from '@tanstack/react-router';
import { act, cleanup, render, renderHook, waitFor } from '@testing-library/react';
import { createElement } from 'react';
import { afterEach, expect, it } from 'vitest';

import { useNavigationFocus, useViewFocus, type View } from './useNavigationFocus';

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

afterEach(cleanup);

/** The page in front with a button on it, and the hook told what is shown. */
function shown(first: View | undefined) {
  document.body.innerHTML = '<button>Try again</button><div data-workspace-active="true"><h1>Title</h1></div>';
  const view = renderHook(({ present }) => useViewFocus(present), { initialProps: { present: first } });
  const button = document.querySelector('button')!;
  const heading = document.querySelector('h1')!;
  const frame = () => new Promise((done) => requestAnimationFrame(done));

  return { ...view, button, heading, frame };
}

const unknown: View = { hotelId: 'a', screen: 'open partly' };
const known: View = { hotelId: 'a', screen: 'open' };

it('moves to the heading when another hotel is shown, from wherever the focus is', async () => {
  const { rerender, button, heading, frame } = shown(known);
  button.focus();

  rerender({ present: { ...known, hotelId: 'b' } });
  await frame();

  expect(document.activeElement).toBe(heading);
});

it.each([
  ['a part of the rights', unknown],
  ['all rights', { screen: 'rights-unchecked' }],
])('moves to the heading when the button that read %s again is gone', async (_, before) => {
  const { rerender, button, heading, frame } = shown(before);
  button.focus();

  // Nothing is decided while it loads.
  rerender({ present: undefined });
  button.remove();
  rerender({ present: known });
  await frame();

  expect(document.activeElement).toBe(heading);
});

it('leaves the focus where the user has it when rights come back by themselves', async () => {
  const { rerender, button, frame } = shown(unknown);
  button.focus();

  rerender({ present: known });
  await frame();

  expect(document.activeElement).toBe(button);
});

it('does not move the focus on the first view', async () => {
  const { rerender, frame } = shown(undefined);

  rerender({ present: known });
  await frame();

  expect(document.activeElement).toBe(document.body);
});
