import type { Hotel } from './features/hotels/read-model/types';
import type { Reservation, ReservationPage, ReservationQuery } from './features/reservations/read-model/types';
import type { FreeRoom, Room } from './features/rooms/read-model/types';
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
  'usual-rooms',
  'many-rooms',
  'no-free-rooms',
  'no-rooms-in-use',
  'rooms-loading',
  'rooms-slow',
  'free-rooms-unreadable',
  'free-rooms-forbidden',
  'all-hotels',
  'many-hotels',
  'hotel-rooms-unknown',
  'hotel-save-failed',
  'hotel-save-slow',
  'hotel-save-unread',
  'hotel-already-named',
  'hotel-has-rooms',
  'hotel-gone',
  'hotel-forbidden',
  'hotel-add-failed',
  'reservations',
  'reservations-running-out',
  'reservations-many',
  'reservations-more-unreadable',
  'no-reservations',
  'reservations-loading',
  'reservations-unreadable',
  'reservations-forbidden',
  'reservations-only-read',
  'room-names-unreadable',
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
  'all-hotels': 'hotel-manager',
  'many-hotels': 'hotel-manager',
  'hotel-has-rooms': 'hotel-manager',
  'hotel-add-failed': 'hotel-manager',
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

  if (chosen === 'reservations-only-read' && module === 'rooms') {
    return { rights: [] };
  }
  if (chosen === 'reservations-only-read' && module === 'reservations') {
    const { rights } = await real();

    return { rights: rights.filter(({ permission }) => permission === 'reservations.read') };
  }

  return role
    ? { rights: permissions[role][module].map((permission): Right => ({ permission, allHotels: true, hotels: [] })) }
    : real();
}

// --- Hotels (R4) ----------------------------------------------------------------------------------

/** For a user with a right for all hotels: name and number of rooms. */
const FEW_HOTELS: readonly (readonly [string, number])[] = [
  ['Modrzewiowy Dwór', 19],
  ['Pod Kasztanami', 7],
  ['Zajazd nad Potokiem', 0],
];

const inventedHotels: Partial<Record<MadeUpState, readonly (readonly [string, number])[]>> = {
  'all-hotels': FEW_HOTELS,
  // The refusal needs a hotel that looks as if it could be deleted.
  'hotel-has-rooms': FEW_HOTELS,
  'hotel-add-failed': FEW_HOTELS,
  'many-hotels': [
    ['Ośrodek Wypoczynkowy i Konferencyjny Nad Jeziorem Wielkim Szczytnickim w Dolinie Trzech Młynów', 120],
    ['X'.repeat(100), 1],
    ...Array.from({ length: 30 }, (_, index) => [`Pensjonat ${index + 1}`, index % 6] as const),
  ],
};

const hotelIdAt = (index: number) => `40000000-0000-0000-0000-${String(index + 1).padStart(12, '0')}`;

/** What was done with actions that were not sent, until the page is loaded again. `null`: deleted. */
const changed = new Map<string, string | null>();

let failNextReading = false;

export type HotelChange =
  | { kind: 'add' | 'rename'; hotelId: string; name: string }
  | { kind: 'delete'; hotelId: string };

/** The states in which an action on a hotel is not sent: the hotels are invented, or the answer is. */
const pretendsChanges = (chosen: MadeUpState) =>
  chosen === 'no-hotels' ||
  chosen in inventedHotels ||
  (chosen.startsWith('hotel-') && chosen !== 'hotel-rooms-unknown');

/** A1 to A3: those of `real`, unless the chosen state says otherwise. */
export async function madeUpHotelChange(change: HotelChange, real: () => Promise<unknown>): Promise<void> {
  if (!import.meta.env.DEV) {
    await real();
    return;
  }
  const chosen = state();
  if (!chosen || !pretendsChanges(chosen)) {
    await real();
    return;
  }
  await later(chosen === 'hotel-save-slow' ? 8000 : 500);
  // As the HTTP client has a refusal.
  const refuse = (status: number, nevoCode?: string) => Promise.reject({ status, data: { nevoCode } });
  if (chosen === 'hotel-save-failed' || chosen === 'hotel-add-failed') {
    return refuse(500);
  }
  if (chosen === 'hotel-forbidden') {
    return refuse(403);
  }
  if (chosen === 'hotel-already-named' && change.kind !== 'delete') {
    changed.set(change.hotelId, 'Hotel Bałtyk');
    return refuse(409, 'hotel.already-added');
  }
  if (chosen === 'hotel-gone' && change.kind !== 'add') {
    changed.set(change.hotelId, null);
    return refuse(404);
  }
  if (chosen === 'hotel-has-rooms' && change.kind === 'delete') {
    return refuse(409, 'hotel.has-rooms');
  }
  changed.set(change.hotelId, change.kind === 'delete' ? null : change.name);
  failNextReading = chosen === 'hotel-save-unread';
}

/** The list of hotels: that of `real`, unless the chosen state says otherwise. */
export async function madeUpHotels(real: () => Promise<readonly Hotel[]>): Promise<readonly Hotel[]> {
  if (!import.meta.env.DEV) {
    return real();
  }
  const chosen = state();
  if (failNextReading) {
    failNextReading = false;
    throw new Error('The names of the hotels cannot be read.');
  }
  if (chosen === 'hotels-unreadable' || chosen === 'names-unreadable' || chosen === 'rooms-rights-unknown') {
    throw new Error('The names of the hotels cannot be read.');
  }
  const invented = chosen ? inventedHotels[chosen] : undefined;
  const none = chosen === 'no-hotels' || chosen === 'no-hotels-reception';
  const hotels = none
    ? []
    : invented
      ? invented.map(([name], index) => ({ hotelId: hotelIdAt(index), name }))
      : await real();
  const present = [
    ...hotels.filter((hotel) => !changed.has(hotel.hotelId)),
    ...[...changed].flatMap(([hotelId, name]) => (name === null ? [] : [{ hotelId, name }])),
  ];

  return chosen === 'long-names'
    ? present.map((hotel) => ({
        ...hotel,
        name: `Ośrodek Wypoczynkowy i Konferencyjny Nad Jeziorem Wielkim Szczytnickim, ${hotel.name}`,
      }))
    : present;
}

// --- Rooms and free rooms of a hotel --------------------------------------------------------------

const VERY_LONG =
  'Apartament rodzinny z widokiem na jezioro, tarasem, kominkiem i osobnym wejściem od strony ogrodu';

/** As in the mockup: name and for how many people. */
const USUAL: readonly (readonly [string, number])[] = [
  ['A 102', 2],
  ['A 106', 2],
  ['A 202', 2],
  ['A 301', 2],
  ['A 302', 2],
  ['A 204', 3],
  ['A 205', 3],
  ['A 206', 4],
  ['A 303', 4],
  ['Domek w ogrodzie', 6],
];

const inventedRooms: Partial<Record<MadeUpState, readonly (readonly [string, number])[]>> = {
  'usual-rooms': USUAL,
  'many-rooms': Array.from({ length: 120 }, (_, index) => [`A ${101 + index}`, 1 + (index % 4)] as const),
  // Names of 100 characters, and two rooms with the same name.
  'long-names': [
    [`${VERY_LONG} 1`.slice(0, 100), 4],
    ['X'.repeat(100), 2],
    ['A 101', 2],
    ['A 101', 3],
  ],
};

/** As in the mockup, for the reservations. */
const RESERVED: readonly (readonly [string, number])[] = [
  ['A 101', 2],
  ['A 102', 2],
  ['A 103', 2],
  ['A 104', 2],
  ['A 105', 2],
  ['A 106', 2],
  ['A 201', 2],
  ['A 203', 2],
  ['A 204', 2],
  ['A 205', 2],
  ['A 206', 2],
  ['A 302', 4],
  ['A 303', 4],
  ['A 304', 4],
  ['Apartament Trzy Korony', 4],
  ['Domek w ogrodzie', 4],
  ['A 001', 2],
];

/** The last of them is out of use. */
const OUT_OF_USE = 'A 001';

/** The states with invented reservations; their rooms are invented with them. */
const INVENTED_RESERVATIONS: readonly string[] = [
  'reservations',
  'reservations-running-out',
  'reservations-many',
  'reservations-more-unreadable',
];

const roomIdAt = (index: number) => `30000000-0000-0000-0000-${String(index + 1).padStart(12, '0')}`;

const invented = (hotelId: string, rooms: readonly (readonly [string, number])[]): Room[] =>
  rooms.map(([name, capacity], index) => ({
    roomId: roomIdAt(index),
    hotelId,
    name,
    capacity,
    status: name === OUT_OF_USE ? 'Inactive' : 'Active',
  }));

const never = () => new Promise<never>(() => undefined);

const later = (time = 8000) => new Promise((done) => setTimeout(done, time));

/** The rooms of a hotel: those of `real`, unless the chosen state says otherwise. */
export async function madeUpRooms(
  hotelId: string,
  real: () => Promise<readonly Room[]>,
): Promise<readonly Room[]> {
  if (!import.meta.env.DEV) {
    return real();
  }
  const chosen = state();
  if (chosen === 'rooms-rights-unknown' || chosen === 'hotel-rooms-unknown' || chosen === 'room-names-unreadable') {
    throw new Error('The rooms cannot be read.');
  }
  const hotels = chosen ? inventedHotels[chosen] : undefined;
  if (hotels) {
    const count = hotels.find((_, index) => hotelIdAt(index) === hotelId)?.[1] ?? 0;

    return invented(
      hotelId,
      Array.from({ length: count }, (_, index) => [`A ${101 + index}`, 2] as const),
    );
  }
  if (chosen === 'no-rooms-in-use') {
    return [];
  }
  if (chosen && INVENTED_RESERVATIONS.includes(chosen)) {
    return invented(hotelId, RESERVED);
  }
  const rooms = chosen ? inventedRooms[chosen] : undefined;

  return rooms ? invented(hotelId, rooms) : real();
}

/** The rooms free in a period: those of `real`, unless the chosen state says otherwise. */
export async function madeUpFreeRooms(
  hotelId: string,
  real: () => Promise<readonly FreeRoom[]>,
): Promise<readonly FreeRoom[]> {
  if (!import.meta.env.DEV) {
    return real();
  }
  const chosen = state();
  if (chosen === 'free-rooms-unreadable' || chosen === 'availability-rights-unknown') {
    throw new Error('The free rooms cannot be read.');
  }
  if (chosen === 'free-rooms-forbidden') {
    return Promise.reject({ status: 403 });
  }
  if (chosen === 'rooms-loading') {
    return never();
  }
  if (chosen === 'no-free-rooms') {
    return [];
  }
  if (chosen === 'rooms-slow') {
    await later();
  }
  const rooms = chosen ? inventedRooms[chosen] : undefined;

  return rooms ? invented(hotelId, rooms).map(({ roomId }) => ({ roomId, hotelId })) : real();
}

// --- Reservations of a place on the screen (R5) ----------------------------------------------------

/** The moment the invented times count from, so that they run while the page is open. */
const loadedAt = Date.now();

const two = (value: number) => String(value).padStart(2, '0');

/** A day counted from today, as the API writes it. */
function dayIn(offset: number) {
  const day = new Date(loadedAt);
  day.setDate(day.getDate() + offset);

  return `${day.getFullYear()}-${two(day.getMonth() + 1)}-${two(day.getDate())}`;
}

const minutesAfter = (minutes: number) => new Date(loadedAt + minutes * 60_000).toISOString();

type Invented = Pick<Reservation, 'start' | 'end' | 'status' | 'confirmBy' | 'proposal'> & { room: number };

const stay = (
  room: number,
  arrival: number,
  nights: number,
  status: Reservation['status'] = 'Confirmed',
): Invented => ({
  room,
  start: dayIn(arrival),
  end: dayIn(arrival + nights),
  status,
  confirmBy: null,
  proposal: null,
});

/** Arrival counted from today, nights, and the place of the room in `RESERVED`. */
const CURRENT: readonly (readonly [number, number, number])[] = [
  [-3, 5, 2], [-2, 4, 7], [-1, 3, 0], [-1, 2, 11], [0, 2, 4], [1, 4, 3], [1, 2, 6], [1, 3, 14], [2, 5, 5],
  [2, 3, 9], [3, 2, 11], [4, 3, 2], [4, 4, 10], [4, 7, 15], [5, 2, 0], [5, 3, 4], [5, 3, 12], [6, 4, 7],
  [6, 14, 14], [9, 2, 13], [10, 4, 6], [12, 5, 9], [400, 2, 1],
];

/** Waiting for a confirmation: a proposal and two unconfirmed ones. */
function waitingOnes(shortest: number): Invented[] {
  const ranOut = stay(1, 2, 1, 'Pending');
  const held = stay(8, 8, 3, 'Pending');
  const proposed = stay(3, 7, 3);

  return [
    { ...ranOut, confirmBy: minutesAfter(-12) },
    { ...held, confirmBy: minutesAfter(shortest) },
    { ...proposed, proposal: { start: dayIn(8), end: dayIn(11), confirmBy: minutesAfter(10.99) } },
  ];
}

const past = (count: number): Invented[] => [
  stay(4, 12, 2, 'Cancelled'),
  stay(10, 10, 3, 'Cancelled'),
  ...Array.from({ length: count }, (_, index) =>
    stay(index % 16, -8 - Math.floor(index / 3), 2 + (index % 4), index % 9 === 4 ? 'Cancelled' : 'Confirmed'),
  ),
];

function inventedReservations(chosen: MadeUpState): Invented[] {
  const shortest = chosen === 'reservations-running-out' ? 0.34 : 4.2;
  const many = chosen === 'reservations-many' || chosen === 'reservations-more-unreadable';
  const current = CURRENT.map(([arrival, nights, room]) => stay(room, arrival, nights));

  return [
    ...current,
    // Several hundred, most of them cancelled.
    ...(many ? Array.from({ length: 180 }, (_, index) => stay(index % 16, 13 + (index >> 3), 1 + (index % 3))) : []),
    ...waitingOnes(shortest),
    ...(many
      ? past(420).map((one, index) => (index % 4 ? { ...one, status: 'Cancelled' as const } : one))
      : past(85)),
  ];
}

const untilOf = ({ proposal, confirmBy }: Reservation) => Date.parse(proposal?.confirmBy ?? confirmBy!);

function inView(rows: readonly Reservation[], view: ReservationQuery['view']) {
  const today = new Date().toISOString().slice(0, 10);
  const over = (row: Reservation) => row.status === 'Cancelled' || row.end <= today;
  if (view === 'Current') {
    return rows.filter((row) => !over(row)).sort((one, other) => one.start.localeCompare(other.start));
  }
  if (view === 'Past') {
    return rows.filter(over).sort((one, other) => other.start.localeCompare(one.start));
  }
  const now = Date.now();

  return rows
    .filter((row) => row.status === 'Pending' || row.proposal)
    .sort((one, other) => {
      const [a, b] = [untilOf(one), untilOf(other)];

      return Number(a <= now) - Number(b <= now) || (a <= now ? b - a : a - b);
    });
}

/** The page that R5 answers: that of `real`, unless the chosen state says otherwise. */
export async function madeUpReservations(
  query: ReservationQuery,
  real: () => Promise<ReservationPage>,
): Promise<ReservationPage> {
  if (!import.meta.env.DEV) {
    return real();
  }
  const chosen = state();
  if (chosen === 'reservations-loading') {
    return never();
  }
  if (chosen === 'reservations-unreadable' || chosen === 'reservations-rights-unknown') {
    throw new Error('The reservations cannot be read.');
  }
  if (chosen === 'reservations-forbidden') {
    return Promise.reject({ status: 403 });
  }
  if (chosen === 'no-reservations' || chosen === 'no-rooms-in-use') {
    return { items: [], total: 0 };
  }
  const namesMissing = chosen === 'room-names-unreadable';
  if (!chosen || !(INVENTED_RESERVATIONS.includes(chosen) || namesMissing || chosen === 'long-names')) {
    return real();
  }
  if (chosen === 'reservations-more-unreadable' && query.skip > 0) {
    throw new Error('The next page cannot be read.');
  }
  const rooms = chosen === 'long-names' ? inventedRooms['long-names']! : RESERVED;
  const rows = inventedReservations(chosen).map(({ room, ...reservation }, index): Reservation => {
    const at = room % rooms.length;

    return {
      ...reservation,
      reservationId: `50000000-0000-0000-0000-${String(index + 1).padStart(12, '0')}`,
      hotelId: query.hotelId,
      roomId: roomIdAt(at),
      roomName: namesMissing ? null : rooms[at]![0],
    };
  });
  const { start, end } = query;
  const shares = (period: { start: string; end: string }) => period.start < end! && period.end > start!;
  const found = inView(rows, query.view).filter(
    (row) =>
      (!query.roomId || row.roomId === query.roomId) &&
      (!start || !end || shares(row) || (row.proposal !== null && shares(row.proposal))),
  );

  return { items: found.slice(query.skip, query.skip + query.take), total: found.length };
}
