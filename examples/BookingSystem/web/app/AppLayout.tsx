import { AppShell, AppWorkspaceProvider } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { Navigate, Outlet, useNavigate, useRouterState } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { HotelContext } from '../shared/hotel';
import { mayIn } from './applicationState';
import { FullPage, LoadingPage } from './FullPage';
import { Navigation } from './Navigation';
import { redirectFor } from './paths';
import { useApplication } from './useApplication';
import { useNavigationFocus, useViewFocus, type View } from './useNavigationFocus';

/** Inside the shell, and there at every width. */
function NavigationFocus({ view }: { view?: View }) {
  useNavigationFocus();
  useViewFocus(view);

  return null;
}

/** The frame around every page: decides what the user gets to see and gives the pages the chosen hotel. */
export function AppLayout() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pathname = useRouterState({ select: (router) => router.location.pathname });
  const { state, rights, choose, retry } = useApplication();
  const open = state.kind === 'open' ? state : undefined;
  const redirect = open && redirectFor(pathname, open.places, mayIn(rights, open.hotel));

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
        <NavigationFocus
          view={
            state.kind === 'loading'
              ? undefined
              : { hotelId: open?.hotel?.hotelId, screen: `${state.kind} ${rights.rooms ? '' : 'partly'}` }
          }
        />
        {state.kind === 'loading' ? (
          <LoadingPage />
        ) : state.kind !== 'open' ? (
          <FullPage kind={state.kind} onRetry={retry} />
        ) : redirect ? (
          <Navigate replace to={redirect} />
        ) : (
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
        )}
      </AppShell>
    </AppWorkspaceProvider>
  );
}
