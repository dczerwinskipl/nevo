/** The rights of the signed-in user as each module tells them (R1 to R3). */
export interface Right {
  permission: string;
  allHotels: boolean;
  /** Empty when the right is for all hotels. */
  hotels: readonly string[];
}

export interface ModuleRights {
  rights: readonly Right[];
}

export type Module = 'rooms' | 'availability' | 'reservations';

/** A module that did not answer is missing here: its rights are unknown, which is not the same as none. */
export type Rights = Partial<Record<Module, ModuleRights>>;

export type Permission =
  | 'rooms.read'
  | 'rooms.manage'
  | 'hotels.manage'
  | 'availability.read'
  | 'reservations.read'
  | 'reservations.manage';

const moduleOf = (permission: Permission): Module =>
  permission.startsWith('availability.')
    ? 'availability'
    : permission.startsWith('reservations.')
      ? 'reservations'
      : 'rooms';

/** `undefined`: nobody knows. */
export function may(rights: Rights, permission: Permission, hotelId: string): boolean | undefined {
  return rights[moduleOf(permission)]?.rights.some(
    (right) =>
      right.permission === permission && (right.allHotels || right.hotels.includes(hotelId)),
  );
}

/** Reserving takes rights in all three modules; an unknown one does not rule it out. */
export const MAY_RESERVE: readonly Permission[] = [
  'rooms.read',
  'availability.read',
  'reservations.read',
  'reservations.manage',
];

export const mayReserve = (may: (permission: Permission) => boolean | undefined) =>
  MAY_RESERVE.every((permission) => may(permission) !== false);

/** Whether the user has the permission in some hotel. */
export function mayAnywhere(rights: Rights, permission: Permission): boolean | undefined {
  return rights[moduleOf(permission)]?.rights.some((right) => right.permission === permission);
}

/** Whether the user has the permission in every hotel, also in one that does not exist yet. */
export const mayForAll = (rights: Rights, permission: Permission) =>
  rights[moduleOf(permission)]?.rights.some((right) => right.permission === permission && right.allHotels);
