import { http } from '../shared/api/http';
import type { Module, ModuleRights } from '../shared/rights';

/** The name of each module in its addresses. Rooms and hotels are one module of the backend. */
const ADDRESSES: Record<Module, string> = {
  rooms: 'room-management',
  availability: 'availability',
  reservations: 'reservations',
};

/** The rights of the signed-in user in one module (R1 to R3). */
export const readRights = (module: Module): Promise<ModuleRights> =>
  http.get<ModuleRights>(`/${ADDRESSES[module]}/my-rights`);
