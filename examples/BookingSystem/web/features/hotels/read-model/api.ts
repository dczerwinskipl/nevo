import { madeUpHotels } from '../../../made-up';
import type { Hotel } from './types';

/** All hotels of the list in which the user may read rooms. Made up until `connect-rights-and-hotels`. */
export const readHotels = (): Promise<readonly Hotel[]> => madeUpHotels();
