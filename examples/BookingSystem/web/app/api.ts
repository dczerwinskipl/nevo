import { madeUpRights } from '../made-up';
import type { Module, ModuleRights } from '../shared/rights';

/** The rights of the signed-in user in one module. Made up until `connect-rights-and-hotels`. */
export const readRights = (module: Module): Promise<ModuleRights> => madeUpRights(module);
