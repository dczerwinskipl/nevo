import { madeUpRights } from '../made-up';
import { http } from '../shared/api/http';
import type { Module, ModuleRights } from '../shared/rights';

/** The rights of the signed-in user in one module (R1 to R3). */
export const readRights = (module: Module): Promise<ModuleRights> =>
  madeUpRights(module, () => http.get<ModuleRights>(`/${module}/my-rights`));
