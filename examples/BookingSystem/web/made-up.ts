import type { Hotel } from './features/hotels/read-model/types';
import type { Reservation } from './features/reservations/read-model/types';
import { currentUserName } from './shared/session';
import type { Module, ModuleRights, Right } from './shared/rights';

/**
 * What the screens show and the API does not give them yet. Nothing here is true. The only file that invents data;
 * when a part is connected, its functions go, and `connect-reservations` deletes the file.
 */

const DATA = 'nevo-booking.made-up';
const STATE = 'nevo-booking.made-up-state';

/** States that cannot be had without stopping a service, chosen with `?state=…`. See booking-frontend.md. */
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
 * `?state=normal` goes back to the usual answers, `?state=reset` also to the first data. Says whether the address named a
 * state: the `state` of a sign-in answer is another thing.
 */
export function chooseMadeUpState(search: string): boolean {
  const chosen = new URLSearchParams(search).get('state');
  if (chosen === 'reset') {
    localStorage.removeItem(DATA);
  }
  if (chosen === 'normal' || chosen === 'reset') {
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

// The ids of the demo data (`demo/demo-data.mjs`).
const [A, B, C] = ['a', 'b', 'c'].map((last) => `00000000-0000-0000-0000-00000000000${last}`) as [
  string,
  string,
  string,
];

// --- Rights (R1 to R3), as the settings of the services give them to the demo users ---------------

type Role = 'reception' | 'hotel-manager' | 'maintenance-planner';

const users: Record<string, readonly (readonly [Role, ...string[]])[]> = {
  maria: [['hotel-manager', A]],
  ewa: [['hotel-manager', B]],
  rafal: [['reception', A]],
  piotr: [['maintenance-planner', A]],
  anna: [['reception', A], ['hotel-manager', B, C]],
};

const roles: Record<Module, Record<Role, readonly string[]>> = {
  rooms: {
    reception: ['rooms.read'],
    'hotel-manager': ['rooms.read', 'rooms.manage', 'hotels.manage'],
    'maintenance-planner': ['rooms.read'],
  },
  availability: {
    reception: ['availability.read'],
    'hotel-manager': ['availability.read', 'maintenance.manage'],
    'maintenance-planner': ['availability.read', 'maintenance.manage'],
  },
  reservations: {
    reception: ['reservations.read', 'reservations.manage'],
    'hotel-manager': ['reservations.read', 'reservations.manage'],
    'maintenance-planner': [],
  },
};

/** The states in which the user has a right for all hotels and no right names one. */
const forAllHotels: Partial<Record<MadeUpState, Role>> = {
  'no-hotels': 'hotel-manager',
  'no-hotels-reception': 'reception',
  'hotels-unreadable': 'hotel-manager',
};

export async function madeUpRights(module: Module): Promise<ModuleRights> {
  const chosen = state();
  if (chosen === 'loading') {
    return new Promise(() => undefined);
  }
  if (chosen === 'rights-unknown' || chosen === `${module}-rights-unknown`) {
    throw new Error(`The rights to ${module} are not known.`);
  }

  const everywhere = chosen ? forAllHotels[chosen] : undefined;
  const held = new Map<string, Set<string>>();
  for (const [role, ...hotels] of everywhere ? [[everywhere] as const] : (users[currentUserName()] ?? [])) {
    for (const permission of roles[module][role]) {
      held.set(permission, new Set([...(held.get(permission) ?? []), ...hotels]));
    }
  }

  return {
    rights: [...held].map(
      ([permission, hotels]): Right => ({
        permission,
        allHotels: everywhere !== undefined,
        hotels: [...hotels],
      }),
    ),
  };
}

// --- What is kept in the browser: it survives a reload and a new sign-in, and all windows see it ---

export interface MadeUpData {
  hotels: Hotel[];
  reservations: Reservation[];
}

const day = (from: Date, days: number) =>
  new Date(from.getTime() + days * 86_400_000).toISOString().slice(0, 10);

/** Reservations in every state, in the demo rooms, counted from the moment they are first asked for. */
function firstData(now: Date): MadeUpData {
  const minutes = (count: number) => new Date(now.getTime() + count * 60_000).toISOString();
  const reserve = (
    number: number,
    hotelId: string,
    room: readonly [string, string],
    from: number,
    nights: number,
    change: Partial<Reservation> = {},
  ): Reservation => ({
    reservationId: `30000000-0000-0000-0000-${String(number).padStart(12, '0')}`,
    hotelId,
    roomId: room[0],
    roomName: room[1],
    start: day(now, from),
    end: day(now, from + nights),
    status: 'Confirmed',
    confirmBy: null,
    proposal: null,
    ...change,
  });
  const a101 = ['10000000-0000-0000-0000-000000000101', 'A 101'] as const;
  const a102 = ['10000000-0000-0000-0000-000000000102', 'A 102'] as const;
  const b201 = ['20000000-0000-0000-0000-000000000201', 'B 201'] as const;

  return {
    hotels: [
      { hotelId: A, name: 'Hotel A' },
      { hotelId: B, name: 'Hotel B' },
    ],
    reservations: [
      reserve(1, A, a101, 8, 3, { status: 'Pending', confirmBy: minutes(12) }),
      reserve(2, A, a102, 2, 1, { status: 'Pending', confirmBy: minutes(-34) }),
      reserve(3, A, a101, 3, 4),
      reserve(4, A, a102, 12, 3, {
        proposal: { start: day(now, 16), end: day(now, 19), confirmBy: minutes(11) },
      }),
      reserve(5, A, a102, 22, 2, { status: 'Cancelled' }),
      reserve(6, B, b201, 5, 3),
    ],
  };
}

function data(): MadeUpData {
  const kept = localStorage.getItem(DATA);
  if (kept) {
    return JSON.parse(kept) as MadeUpData;
  }
  const first = firstData(new Date());
  localStorage.setItem(DATA, JSON.stringify(first));

  return first;
}

/** Reads the present data, which another window may have changed, and keeps what `change` does to them. */
export function changeMadeUp(change: (present: MadeUpData) => void): void {
  const present = data();
  change(present);
  localStorage.setItem(DATA, JSON.stringify(present));
}

// --- Hotels (R4) and reservations -----------------------------------------------------------------

export async function madeUpHotels(): Promise<Hotel[]> {
  const chosen = state();
  if (chosen === 'hotels-unreadable' || chosen === 'names-unreadable' || chosen === 'rooms-rights-unknown') {
    throw new Error('The names of the hotels cannot be read.');
  }
  if (chosen === 'no-hotels' || chosen === 'no-hotels-reception') {
    return [];
  }
  const { hotels } = data();

  return chosen === 'long-names'
    ? hotels.map((hotel) => ({
        ...hotel,
        name: `Ośrodek Wypoczynkowy i Konferencyjny Nad Jeziorem Wielkim Szczytnickim, ${hotel.name}`,
      }))
    : hotels;
}

export async function madeUpReservations(): Promise<Reservation[]> {
  return data().reservations;
}
