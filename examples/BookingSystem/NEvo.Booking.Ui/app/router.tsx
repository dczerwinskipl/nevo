import { createRootRoute, createRoute, createRouter } from '@tanstack/react-router';
import { HotelsPage } from '../features/hotels/list/HotelsPage';
import { listSearch, type ListSearch } from '../features/reservations/list/listAddress';
import { ReservationsPage } from '../features/reservations/list/ReservationsPage';
import { staySearch, type StaySearch } from '../features/reservations/reserve/stayDays';
import { RoomsPage } from '../features/rooms/list/RoomsPage';
import { roomsSearch } from '../features/rooms/list/roomsSearch';
import { AppLayout } from './AppLayout';
import { PATHS } from './paths';

const rootRoute = createRootRoute({ component: AppLayout });
// A list is one route and a panel a route inside it, so the list keeps its rows and its position. The route of a panel
// draws nothing: the list reads the address and opens the panel beside itself.
// The parameters are checked on the route of the list, which a panel of that list reads them from too.
const getParentRoute = () => rootRoute;
const reservations = createRoute({
  getParentRoute,
  path: PATHS.reservations,
  component: ReservationsPage,
  validateSearch: (raw: Record<string, unknown>): ListSearch & StaySearch => ({ ...listSearch(raw), ...staySearch(raw) }),
});
const rooms = createRoute({ getParentRoute, path: PATHS.rooms, component: RoomsPage, validateSearch: roomsSearch });
const hotels = createRoute({ getParentRoute, path: PATHS.hotels, component: HotelsPage });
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
