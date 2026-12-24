import { useQuery } from '@tanstack/react-query';

import { reading } from '../../../shared/rights';
import { listEvents } from './api';

export const useEvents = () => useQuery({ queryKey: ['events'], queryFn: reading('events', listEvents) });
