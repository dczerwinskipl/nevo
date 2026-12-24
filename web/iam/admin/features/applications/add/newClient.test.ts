import { expect, it } from 'vitest';

import { type ApplicationDraft, isReady, newClient } from './newClient';

const draft: ApplicationDraft = {
  name: ' Obsługa zamówień ',
  kind: 'web',
  signedIn: 'https://orders.example/callback\n\n https://orders.example/silent ',
  signedOut: '',
};
const ready = (changes: Partial<ApplicationDraft>) =>
  isReady(newClient({ ...draft, ...changes }), changes.kind ?? draft.kind);

it('makes the id of the name until one is typed', () => {
  expect(newClient(draft).clientId).toBe('obsluga-zamowien');
  expect(newClient(draft, ['obsluga-zamowien']).clientId).toBe('obsluga-zamowien-2');
  expect(newClient({ ...draft, typedId: 'orders' }).clientId).toBe('orders');
});

it('takes one address from each line', () => {
  expect(newClient(draft).redirectUris).toEqual([
    'https://orders.example/callback',
    'https://orders.example/silent',
  ]);
});

it('leaves the addresses of a service out, also those typed before it was chosen', () => {
  expect(newClient({ ...draft, kind: 'service' })).toMatchObject({
    confidential: true,
    grantTypes: ['client_credentials'],
    redirectUris: [],
  });
});

it('is ready with a name, an id and valid addresses', () => {
  expect(ready({})).toBe(true);
  expect(ready({ name: ' ' })).toBe(false);
  expect(ready({ typedId: '' })).toBe(false);
  expect(ready({ signedIn: '' })).toBe(false);
  expect(ready({ signedOut: 'orders' })).toBe(false);
  expect(ready({ kind: 'service', signedIn: '' })).toBe(true);
});
