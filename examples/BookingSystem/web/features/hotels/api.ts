import { madeUpHotelChange } from '../../made-up';
import { http } from '../../shared/api/http';

export interface NamedHotel {
  hotelId: string;
  name: string;
}

/** A1: a hotel that is not in the list gets into it, with its name. */
export const addHotel = (hotel: NamedHotel) =>
  madeUpHotelChange({ kind: 'add', ...hotel }, () => http.post('/hotels', hotel));

/** A2 */
export const renameHotel = (hotel: NamedHotel) =>
  madeUpHotelChange({ kind: 'rename', ...hotel }, () => http.post('/hotels/rename', hotel));

/** A3 */
export const deleteHotel = (hotelId: string) =>
  madeUpHotelChange({ kind: 'delete', hotelId }, () => http.post('/hotels/delete', { hotelId }));
