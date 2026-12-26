// @vitest-environment jsdom
import { cleanup, render } from '@testing-library/react';
import { createElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { HotelContext } from '../hotel';
import { Page } from './Page';

const layout = vi.hoisted(() => ({ split: true, inDrawer: false }));

vi.mock('@nevo/ui', async (original) => ({
  ...(await original<typeof import('@nevo/ui')>()),
  useWorkspaceCapabilities: () => ({ supportsSplit: layout.split }),
}));
vi.mock('./useNavigationInDrawer', () => ({ useNavigationInDrawer: () => layout.inDrawer }));
vi.mock('react-i18next', () => ({ useTranslation: () => ({ t: (key: string) => key }) }));

afterEach(cleanup);
// The workspace measures itself, which jsdom does not do.
vi.stubGlobal(
  'ResizeObserver',
  class {
    observe() {}
    unobserve() {}
    disconnect() {}
  },
);

/** A page under another one, as a new stay is under Reservations. */
function show(several: boolean) {
  const view = render(
    createElement(
      HotelContext.Provider,
      { value: { hotelId: 'a', name: 'Hotel A', several, may: () => true } },
      createElement(Page, { title: 'New stay', parent: { name: 'Reservations', back: 'Back', onOpen: () => {} } }),
    ),
  );

  return view.container.textContent ?? '';
}

describe('a page under another one', () => {
  it.each([
    ['a split layout with the navigation closed', true, true],
    ['a stacked layout', false, true],
  ])('names the hotel in %s', (_, split, inDrawer) => {
    Object.assign(layout, { split, inDrawer });

    expect(show(true)).toContain('Hotel A');
  });

  it.each([
    ['the navigation is open', true, false],
    ['there is one hotel', false, true],
  ])('does not name it when %s', (_, several, inDrawer) => {
    Object.assign(layout, { split: true, inDrawer });

    expect(show(several)).not.toContain('Hotel A');
  });
});
