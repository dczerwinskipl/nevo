import { AppWindow, Server } from 'lucide-react';

import { applicationOfClient } from '../../made-up';
import { AppTile } from '../../shared/Avatar';
import type { Client } from './read-model';
import { kindOf } from './client';

export const ClientTile = ({ client, size }: { client: Client; size?: 'sm' | 'lg' }) => (
  <AppTile
    icon={kindOf(client) === 'service' ? Server : AppWindow}
    name={applicationOfClient(client)}
    size={size}
  />
);
