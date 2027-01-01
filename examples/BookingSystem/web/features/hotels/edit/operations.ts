import type { Operation } from '../../../shared/step/operation';
import { addHotel, deleteHotel, renameHotel, type HotelDelete, type HotelRename, type NewHotel } from '../api';

type Contents<Command> = Omit<Command, 'operationId'>;

export const renameHotelOperation: Operation<Contents<HotelRename>> = { name: 'hotel.rename', send: renameHotel };

export const addHotelOperation: Operation<Contents<NewHotel>> = { name: 'hotel.add', send: addHotel };

export const deleteHotelOperation: Operation<Contents<HotelDelete>> = { name: 'hotel.delete', send: deleteHotel };
