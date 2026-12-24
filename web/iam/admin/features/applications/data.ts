import { useQuery } from '@tanstack/react-query';

import { reading } from '../../shared/rights';
import { type Client, listClients } from './api';

export const useClients = () =>
  useQuery({ queryKey: ['clients'], queryFn: reading('applications', listClients) });

export type ClientKind = 'web' | 'browser' | 'service';

export const kindOf = ({ grantTypes, type }: Client): ClientKind =>
  grantTypes.includes('authorization_code') ? (type === 'public' ? 'browser' : 'web') : 'service';
