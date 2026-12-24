import { useQuery } from '@tanstack/react-query';

import { reading } from '../../shared/rights';
import { listPermissions, listRoles } from './api';

export const useRoles = () => useQuery({ queryKey: ['roles'], queryFn: reading('roles', listRoles) });

export const usePermissions = () =>
  useQuery({ queryKey: ['permissions'], queryFn: reading('permissions', listPermissions) });
