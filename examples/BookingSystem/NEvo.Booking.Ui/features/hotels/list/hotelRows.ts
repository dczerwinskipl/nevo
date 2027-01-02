import type { ManagedHotel } from '../../../shared/hotel';

/** The rows of Hotels: those without a name first, the others by name. */
export const hotelRows = (hotels: readonly ManagedHotel[]) =>
  [...hotels].sort((one, other) =>
    one.name && other.name
      ? one.name.localeCompare(other.name, 'pl', { numeric: true })
      : Number(Boolean(one.name)) - Number(Boolean(other.name)) || one.hotelId.localeCompare(other.hotelId),
  );
