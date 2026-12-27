import { createRootRoute, createRoute, createRouter } from '@tanstack/react-router';
import type { ReactNode } from 'react';

import { HotelsPage } from '../features/hotels/list/HotelsPage';
import { ReservationsPage } from '../features/reservations/list/ReservationsPage';
import { RoomsPage } from '../features/rooms/list/RoomsPage';
import { AppLayout } from './AppLayout';
import { PATHS } from './paths';

const rootRoute = createRootRoute({ component: AppLayout });
// A list is one route and a panel a route inside it, so the list keeps its rows and its position. The route of a panel
// draws nothing: the list reads the address and opens the panel beside itself.
const list = <const Path extends string>(path: Path, component: () => ReactNode) =>
  createRoute({ getParentRoute: () => rootRoute, path, component });

const reservations = list(PATHS.reservations, ReservationsPage);
const rooms = list(PATHS.rooms, RoomsPage);
const hotels = list(PATHS.hotels, HotelsPage);
const routeTree = rootRoute.addChildren([
  // The layout sends this address, and every other without a place of the user, to the start page.
  createRoute({ getParentRoute: () => rootRoute, path: '/', component: () => null }),
  reservations.addChildren([
    createRoute({ getParentRoute: () => reservations, path: 'new' }),
    createRoute({ getParentRoute: () => reservations, path: 'new/summary' }),
    createRoute({ getParentRoute: () => reservations, path: '$reservationId' }),
    createRoute({ getParentRoute: () => reservations, path: '$reservationId/dates' }),
  ]),
  rooms.addChildren([createRoute({ getParentRoute: () => rooms, path: '$roomId' })]),
  hotels.addChildren([createRoute({ getParentRoute: () => hotels, path: '$hotelId' })]),
]);

// Nothing to show for an address nothing answers: the layout leads from it to the start page.
export const createBookingRouter = () =>
  createRouter({ routeTree, scrollRestoration: true, defaultNotFoundComponent: () => null });

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createBookingRouter>;
  }
}
