import { expect, it } from 'vitest';

import { freeId } from './freeId';

it('makes an id of a name in any language', () => {
  expect(freeId('Obsługa klienta')).toBe('obsluga-klienta');
  expect(freeId('  Faktury (EU) ')).toBe('faktury-eu');
  expect(freeId('!')).toBe('');
});

it('takes the first free number when the id is taken', () => {
  expect(freeId('Sales', ['sales'])).toBe('sales-2');
  expect(freeId('Sales', ['sales', 'sales-2', 'sales-4'])).toBe('sales-3');
});
