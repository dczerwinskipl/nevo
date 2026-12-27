import { madeUpHotels } from '../../../made-up';
import { http } from '../../../shared/api/http';
import type { Hotel } from './types';

/** The most the service gives at once. */
const PAGE = 100;

async function readAllPages(): Promise<Hotel[]> {
  const hotels: Hotel[] = [];
  for (;;) {
    const { items, total } = await http.get<{ items: Hotel[]; total: number }>(
      `/hotels?skip=${hotels.length}&take=${PAGE}`,
    );
    hotels.push(...items);
    // An empty page: hotels were deleted while the pages were read.
    if (hotels.length >= total || items.length === 0) {
      return hotels;
    }
  }
}

/** All hotels of the list in which the user may read rooms (R4). */
export const readHotels = (): Promise<readonly Hotel[]> => madeUpHotels(readAllPages);
