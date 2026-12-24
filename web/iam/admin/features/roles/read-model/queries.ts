import { useQuery } from '@tanstack/react-query';

import { reading } from '../../../shared/rights';
import { listPermissions, listRoles } from './api';

/** Changing a role also puts the new state here, so the old one does not show up in between. */
export const rolesKey = ['roles'];

export const useRoles = () => useQuery({ queryKey: rolesKey, queryFn: reading('roles', listRoles) });

export const usePermissions = () =>
  useQuery({ queryKey: ['permissions'], queryFn: reading('permissions', listPermissions) });
