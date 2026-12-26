import { createRootRoute, createRoute, createRouter } from '@tanstack/react-router';
import type { ReactNode } from 'react';

import { HotelsPage } from '../features/hotels/list/HotelsPage';
import { NewStayPage } from '../features/new-stay/find/NewStayPage';
import { ReservationsPage } from '../features/reservations/list/ReservationsPage';
import { ReservationPage } from '../features/reservations/page/ReservationPage';
import { RoomsPage } from '../features/rooms/list/RoomsPage';
import { AppLayout } from './AppLayout';
import { NEW_STAY, PATHS } from './paths';

const rootRoute = createRootRoute({ component: AppLayout });
const page = <const Path extends string>(path: Path, component: () => ReactNode) =>
  createRoute({ getParentRoute: () => rootRoute, path, component });
const routeTree = rootRoute.addChildren([
  // The layout sends this address, and every other without a place of the user, to the start page.
  page('/', () => null),
  page(PATHS.reservations, ReservationsPage),
  page(NEW_STAY, NewStayPage),
  page('/reservations/$reservationId', ReservationPage),
  page(PATHS.rooms, RoomsPage),
  page(PATHS.hotels, HotelsPage),
]);

// Nothing to show for an address nothing answers: the layout leads from it to the start page.
export const createBookingRouter = () =>
  createRouter({ routeTree, scrollRestoration: true, defaultNotFoundComponent: () => null });

declare module '@tanstack/react-router' {
  interface Register {
    router: ReturnType<typeof createBookingRouter>;
  }
}
