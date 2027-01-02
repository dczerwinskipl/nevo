import { AppShell } from '@nevo/ui';
import { defaultNevoBrand } from '@nevo/ui/brand';
import { Navigate, Outlet, useNavigate, useRouter, useRouterState } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

import { HotelContext } from '../shared/hotel';
import { NotifyProvider } from '../shared/notify';
import { FailuresProvider } from '../shared/panel/failures';
import { PanelProvider } from '../shared/panel/nevo/PanelProvider';
import { mayForAll } from '../shared/rights';
import { isRecord } from '../shared/step/steps';
import { useStepStore } from '../shared/step/useStep';
import { mayIn, type ApplicationState } from './applicationState';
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
  const matched = matchedBy(router, pathname);
  const draftStep = draftStepOf(matched);
  const draft = draftStep === undefined ? undefined : steps.draft(draftStep);
  const unfinished = draftStep === undefined ? undefined : steps.unfinished(draftStep);
  // Entries stay readable until the user leaves them also when the last right is gone (N8): then the shell has no place
  // and the step alone is there, for the hotel of the entries, in which nothing may be done.
  const keptOnly: Extract<ApplicationState, { kind: 'open' }> | undefined =
    state.kind === 'no-access' && isRecord(draft) && typeof draft.hotelId === 'string'
      ? { kind: 'open', places: [], hotels: [], hotel: { hotelId: draft.hotelId } }
      : undefined;
  const open = state.kind === 'open' ? state : keptOnly;
  const shown = useShownHotel(pathname, open?.hotel?.hotelId, choose);
  // A step with entries or an unfinished operation stays when the right is lost or unknown, so nothing is lost (N8).
  const redirect =
    open && draft === undefined && unfinished === undefined
      ? redirectFor(matched, {
          places: open.places,
          rights,
          hotelId: open.hotel?.hotelId,
          shownReservation: shown.reservation,
          search,
        })
      : undefined;

  return (
    <FailuresProvider>
      {/* Drop the outgoing panel with its hotel context when the user loses access. */}
      <PanelProvider key={open ? 'open' : 'closed'}>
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
            ) : !open ? (
              // Only a state that is not open has no `open`.
              <FullPage kind={state.kind as Exclude<ApplicationState['kind'], 'open'>} onRetry={retry} />
            ) : redirect ? (
              <Navigate replace search={redirect.keepSearch ? true : {}} to={redirect.to} />
            ) : (
              <HotelContext.Provider
                value={{
                  hotelId: open.hotel?.hotelId,
                  name: open.hotel?.name,
                  several: open.hotels.length > 1,
                  hotels: open.hotels,
                  managed: managedHotels(rights, open.hotels),
                  managesAll: mayForAll(rights, 'hotels.manage') === true,
                  showHotel: shown.showHotel,
                  may: mayIn(rights, open.hotel),
                  retryRights: rights.rooms ? undefined : retry,
                  readRightsAgain: retry,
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
