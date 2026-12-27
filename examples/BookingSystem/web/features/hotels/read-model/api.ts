import { madeUpHotels } from '../../../made-up';
import { readAll } from '../../../shared/api/pages';
import type { Hotel } from './types';

/** All hotels of the list in which the user may read rooms (R4). */
export const readHotels = (): Promise<readonly Hotel[]> => madeUpHotels(() => readAll<Hotel>('/hotels'));
