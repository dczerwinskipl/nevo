import type { Client } from './api';

export const clientKinds = ['web', 'browser', 'service'] as const;

export type ClientKind = (typeof clientKinds)[number];

export const kindOf = ({ grantTypes, type }: Client): ClientKind =>
  grantTypes.includes('authorization_code') ? (type === 'public' ? 'browser' : 'web') : 'service';

/** Changing or deleting the console here would lock everybody out of it. */
export const isConsole = ({ clientId }: Client) => clientId === 'iam-admin';
