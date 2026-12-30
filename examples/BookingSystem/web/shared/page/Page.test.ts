// @vitest-environment jsdom
import { AppShell, AppWorkspaceProvider } from '@nevo/ui';
import { cleanup, render } from '@testing-library/react';
import { createElement } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { HotelContext } from '../hotel';
import { Page } from './Page';

const layout = vi.hoisted(() => ({ inDrawer: false }));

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

function show(several: boolean, allHotels = false) {
  const hotel = {
    hotelId: 'a',
    name: 'Hotel A',
    several,
    hotels: [],
    managed: [], managesAll: false,
    showHotel: () => {},
    may: () => true,
  };
  const view = render(
    createElement(
      AppWorkspaceProvider,
      null,
      createElement(
        AppShell,
        { labels: { closeNavigation: 'close', navigationTitle: 'navigation' }, navigation: null } as never,
        createElement(HotelContext.Provider, { value: hotel }, createElement(Page, { allHotels, title: 'Rooms' })),
      ),
    ),
  );

  return view.container.textContent ?? '';
}

describe('the name of the hotel under the title', () => {
  it('is there when the navigation is closed', () => {
    layout.inDrawer = true;

    expect(show(true)).toContain('Hotel A');
  });

  it.each([
    ['the navigation is open', true, false, false],
    ['there is one hotel', false, true, false],
    ['the page is about all hotels', true, true, true],
  ])('is not there when %s', (_, several, inDrawer, allHotels) => {
    layout.inDrawer = inDrawer;

    expect(show(several, allHotels)).not.toContain('Hotel A');
  });
});
