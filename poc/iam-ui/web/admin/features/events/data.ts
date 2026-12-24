import { useQuery } from '@tanstack/react-query';

import { listEvents } from './api';

export const useEvents = () => useQuery({ queryKey: ['events'], queryFn: listEvents });
