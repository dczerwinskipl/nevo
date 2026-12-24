import { useQuery } from '@tanstack/react-query';

import { reading } from '../../../shared/rights';
import { listClients } from './api';

export const useClients = () =>
  useQuery({ queryKey: ['clients'], queryFn: reading('applications', listClients) });
