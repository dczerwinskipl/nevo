import type { Operation } from '../../../shared/step/operation';
import { changeRoom, deactivateRoom, registerRoom, type NewRoom, type RoomDeactivation, type RoomUpdate } from '../api';

type Contents<Command> = Omit<Command, 'operationId'>;

export const saveRoomOperation: Operation<Contents<RoomUpdate>> = { name: 'room.save', send: changeRoom };

export const takeRoomOperation: Operation<Contents<RoomDeactivation>> = { name: 'room.take', send: deactivateRoom };

export const addRoomOperation: Operation<Contents<NewRoom>> = { name: 'room.add', send: registerRoom };
