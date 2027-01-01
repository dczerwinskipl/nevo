import { AppShell } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { Navigate, Outlet, useNavigate, useRouter, useRouterState } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { HotelContext } from '../shared/hotel';
import { NotifyProvider } from '../shared/notify';
import { FailuresProvider } from '../shared/panel/failures';
import { PanelProvider } from '../shared/panel/nevo/PanelProvider';
import { mayForAll } from '../shared/rights';
import { useStepStore } from '../shared/step/useStep';
import { mayIn } from './applicationState';
import { FullPage, LoadingPage } from './FullPage';
import { managedHotels } from './hotelChoice';
import { Navigation } from './Navigation';
import { draftStepOf, matchedBy, redirectFor } from './paths';
import { useApplication } from './useApplication';
import { useShownHotel } from './useShownHotel';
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
  const router = useRouter();
  const steps = useStepStore();
  const { pathname, search } = useRouterState({ select: (router) => router.location });
  const { state, rights, choose, retry } = useApplication();
  const open = state.kind === 'open' ? state : undefined;
  const shown = useShownHotel(pathname, open?.hotel?.hotelId, choose);
  const matched = matchedBy(router, pathname);
  const led =
    open &&
    redirectFor(matched, {
      places: open.places,
      rights,
      hotelId: open.hotel?.hotelId,
      shownReservation: shown.reservation,
      search,
    });
  // A step with entries that are not saved stays when the right is lost, so that they are seen (N8).
  const draftStep = draftStepOf(matched);
  const redirect = draftStep !== undefined && steps.draft(draftStep) !== undefined ? undefined : led;

  return (
    <FailuresProvider>
      {/* Drop the outgoing panel with its hotel context when the user loses access. */}
      <PanelProvider key={state.kind === 'open' ? 'open' : 'closed'}>
        <NotifyProvider>
          <AppShell
            brandPrimary={defaultNevoBrand.coreColor}
            labels={{ closeNavigation: t('navigation.close'), navigationTitle: t('navigation.title') }}
            navigation={
              <Navigation
                hotel={open?.hotel}
                hotels={open?.hotels ?? []}
                places={open?.places ?? []}
                onChooseHotel={(hotelId) => {
                  // The start page of the other hotel. The address moves first: a panel that is still there must not choose
                  // its own hotel again.
                  void navigate({ to: '/' });
                  shown.forget();
                  choose(hotelId);
                }}
              />
            }
          >
            <NavigationFocus
              view={
                state.kind === 'loading'
                  ? undefined
                  : {
                      hotelId: open?.hotel?.hotelId,
                      screen: `${state.kind} ${rights.rooms ? '' : 'partly'}`,
                      byPanel: shown.byPanel,
                    }
              }
            />
            {state.kind === 'loading' ? (
              <LoadingPage />
            ) : state.kind !== 'open' ? (
              <FullPage kind={state.kind} onRetry={retry} />
            ) : redirect ? (
              <Navigate replace search={redirect.keepSearch ? true : {}} to={redirect.to} />
            ) : (
              <HotelContext.Provider
                value={{
                  hotelId: state.hotel?.hotelId,
                  name: state.hotel?.name,
                  several: state.hotels.length > 1,
                  hotels: state.hotels,
                  managed: managedHotels(rights, state.hotels),
                  managesAll: mayForAll(rights, 'hotels.manage') === true,
                  showHotel: shown.showHotel,
                  may: mayIn(rights, state.hotel),
                  retryRights: rights.rooms ? undefined : retry,
                }}
              >
                <Outlet />
              </HotelContext.Provider>
            )}
          </AppShell>
        </NotifyProvider>
      </PanelProvider>
    </FailuresProvider>
  );
}
