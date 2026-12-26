import { AppShell, AppWorkspaceProvider } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { Navigate, Outlet, useNavigate, useRouterState } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { HotelContext } from '../shared/hotel';
import { mayReserve } from '../shared/rights';
import { mayIn } from './applicationState';
import { FullPage, LoadingPage } from './FullPage';
import { Navigation } from './Navigation';
import { NEW_STAY, PATHS, placeAt } from './paths';
import { useApplication } from './useApplication';

/** The frame around every page: decides what the user gets to see and gives the pages the chosen hotel. */
export function AppLayout() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { state, rights, choose, retry } = useApplication();
  const open = state.kind === 'open' ? state : undefined;
  const place = placeAt(pathname);
  // A new stay needs more rights than the place it is part of.
  const refused = pathname === NEW_STAY && !mayReserve(mayIn(rights, open?.hotel));

  return (
    <AppWorkspaceProvider>
      <AppShell
        brandPrimary={defaultNevoBrand.coreColor}
        labels={{ closeNavigation: t('navigation.close'), navigationTitle: t('navigation.title') }}
        navigation={
          <Navigation
            hotel={open?.hotel}
            hotels={open?.hotels ?? []}
            places={open?.places ?? []}
            onChooseHotel={(hotelId) => {
              choose(hotelId);
              // The start page of the other hotel.
              void navigate({ to: '/' });
            }}
          />
        }
      >
        {state.kind === 'loading' ? (
          <LoadingPage />
        ) : state.kind !== 'open' ? (
          <FullPage kind={state.kind} onRetry={retry} />
        ) : place && state.places.includes(place) && !refused ? (
          <HotelContext.Provider
            value={{
              hotelId: state.hotel?.hotelId,
              name: state.hotel?.name,
              several: state.hotels.length > 1,
              may: mayIn(rights, state.hotel),
              retryRights: rights.rooms ? undefined : retry,
            }}
          >
            <Outlet />
          </HotelContext.Provider>
        ) : (
          <Navigate replace to={refused ? PATHS.reservations : PATHS[state.places[0]!]} />
        )}
      </AppShell>
    </AppWorkspaceProvider>
  );
}
