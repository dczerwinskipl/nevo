import { http } from '../../shared/api/http';

export interface NewHotel {
  operationId: string;
  hotelId: string;
  name: string;
}

export interface HotelRename {
  operationId: string;
  version: string;
  hotelId: string;
  name: string;
}

export interface HotelDelete {
  operationId: string;
  version: string;
  hotelId: string;
}

/** A1: a hotel that is not in the list gets into it, with its name. */
export const addHotel = async (hotel: NewHotel): Promise<void> => {
  await http.post('/room-management/hotels', hotel);
};

/** A2 */
export const renameHotel = async (hotel: HotelRename): Promise<void> => {
  await http.post('/room-management/hotels/rename', hotel);
};

/** A3 */
export const deleteHotel = async (hotel: HotelDelete): Promise<void> => {
  await http.post('/room-management/hotels/delete', hotel);
};
