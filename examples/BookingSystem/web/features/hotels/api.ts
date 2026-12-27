import { madeUpHotelChange } from '../../made-up';

/** The three actions on hotels (A1 to A3). Nothing is sent yet: see made-up.ts. */
export const addHotel = (hotel: { hotelId: string; name: string }) => madeUpHotelChange({ kind: 'add', ...hotel });

export const renameHotel = (hotel: { hotelId: string; name: string }) =>
  madeUpHotelChange({ kind: 'rename', ...hotel });

export const deleteHotel = (hotelId: string) => madeUpHotelChange({ kind: 'delete', hotelId });
