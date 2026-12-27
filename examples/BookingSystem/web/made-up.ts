import type { Hotel } from './features/hotels/read-model/types';
import type { Module, ModuleRights, Right } from './shared/rights';

/**
 * States that are hard to reach, so that somebody can look at them and accept them. Nothing made here is true. Without
 * a state chosen with `?state=…` every answer is the real one, and the built application knows no state at all. The
 * only file that invents data. See booking-frontend.md.
 */

const STATE = 'nevo-booking.made-up-state';

export const madeUpStates = [
  'rooms-rights-unknown',
  'availability-rights-unknown',
  'reservations-rights-unknown',
  'rights-unknown',
  'names-unreadable',
  'long-names',
  'no-hotels',
  'no-hotels-reception',
  'hotels-unreadable',
  'loading',
] as const;

export type MadeUpState = (typeof madeUpStates)[number];

/**
 * `?state=normal` goes back to the real answers. Says whether the address named a state: the `state` of a sign-in
 * answer is another thing.
 */
export function chooseMadeUpState(search: string): boolean {
  if (!import.meta.env.DEV) {
    return false;
  }
  const chosen = new URLSearchParams(search).get('state');
  if (chosen === 'normal') {
    localStorage.removeItem(STATE);
    return true;
  }
  if (madeUpStates.some((state) => state === chosen)) {
    localStorage.setItem(STATE, chosen!);
    return true;
  }

  return false;
}

const state = () => localStorage.getItem(STATE) as MadeUpState | null;

// --- Rights (R1 to R3) ----------------------------------------------------------------------------

/** The states in which the user has a right for all hotels and no right names one. */
const forAllHotels: Partial<Record<MadeUpState, 'reception' | 'hotel-manager'>> = {
  'no-hotels': 'hotel-manager',
  'no-hotels-reception': 'reception',
  'hotels-unreadable': 'hotel-manager',
};

const permissions: Record<'reception' | 'hotel-manager', Record<Module, readonly string[]>> = {
  reception: {
    rooms: ['rooms.read'],
    availability: ['availability.read'],
    reservations: ['reservations.read', 'reservations.manage'],
  },
  'hotel-manager': {
    rooms: ['rooms.read', 'rooms.manage', 'hotels.manage'],
    availability: ['availability.read'],
    reservations: ['reservations.read', 'reservations.manage'],
  },
};

/** The rights to a module: those of `real`, unless the chosen state says otherwise. */
export async function madeUpRights(module: Module, real: () => Promise<ModuleRights>): Promise<ModuleRights> {
  // Here and not in `state`: so the build drops everything below.
  if (!import.meta.env.DEV) {
    return real();
  }
  const chosen = state();
  if (chosen === 'loading') {
    return new Promise(() => undefined);
  }
  if (chosen === 'rights-unknown' || chosen === `${module}-rights-unknown`) {
    throw new Error(`The rights to ${module} are not known.`);
  }
  const role = chosen ? forAllHotels[chosen] : undefined;

  return role
    ? { rights: permissions[role][module].map((permission): Right => ({ permission, allHotels: true, hotels: [] })) }
    : real();
}

// --- Hotels (R4) ----------------------------------------------------------------------------------

/** The list of hotels: that of `real`, unless the chosen state says otherwise. */
export async function madeUpHotels(real: () => Promise<readonly Hotel[]>): Promise<readonly Hotel[]> {
  if (!import.meta.env.DEV) {
    return real();
  }
  const chosen = state();
  if (chosen === 'hotels-unreadable' || chosen === 'names-unreadable' || chosen === 'rooms-rights-unknown') {
    throw new Error('The names of the hotels cannot be read.');
  }
  if (chosen === 'no-hotels' || chosen === 'no-hotels-reception') {
    return [];
  }
  const hotels = await real();

  return chosen === 'long-names'
    ? hotels.map((hotel) => ({
        ...hotel,
        name: `Ośrodek Wypoczynkowy i Konferencyjny Nad Jeziorem Wielkim Szczytnickim, ${hotel.name}`,
      }))
    : hotels;
}
