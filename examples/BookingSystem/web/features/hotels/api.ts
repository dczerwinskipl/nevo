import { http } from '../../shared/api/http';

export interface NamedHotel {
  hotelId: string;
  name: string;
}

/** A1: a hotel that is not in the list gets into it, with its name. */
export const addHotel = async (hotel: NamedHotel): Promise<void> => {
  await http.post('/room-management/hotels', hotel);
};

/** A2 */
export const renameHotel = async (hotel: NamedHotel): Promise<void> => {
  await http.post('/room-management/hotels/rename', hotel);
};

/** A3 */
export const deleteHotel = async (hotelId: string): Promise<void> => {
  await http.post('/room-management/hotels/delete', { hotelId });
};
