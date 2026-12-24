import { expect, it } from 'vitest';

import type { Scope } from '../../../shared/api/scope';
import { mergeHeld } from './held';

interface Grant {
  permission: string;
  source: string;
  scope: Scope;
}

const everywhere: Scope = { dimensions: {} };
const companies = (...values: string[]): Scope => ({
  dimensions: { company: { values, unrestricted: false } },
});
const allCompanies: Scope = { dimensions: { company: { values: null, unrestricted: true } } };
const grant = (permission: string, source: string, scope: Scope): Grant => ({ permission, source, scope });
const merge = (...grants: Grant[]) =>
  mergeHeld(
    grants,
    ({ permission }) => permission,
    ({ source }) => source,
  );

it('shows a permission given twice once, with everything that gives it', () => {
  const [held, ...rest] = merge(
    grant('invoices.read', 'accounting', everywhere),
    grant('invoices.read', 'direct', everywhere),
  );

  expect(rest).toEqual([]);
  expect(held!.id).toBe('invoices.read');
  expect(held!.sources.map(({ source }) => source)).toEqual(['accounting', 'direct']);
});

it('keeps different permissions apart', () => {
  const held = merge(
    grant('invoices.read', 'accounting', everywhere),
    grant('invoices.approve', 'accounting', everywhere),
  );

  expect(held.map(({ id }) => id)).toEqual(['invoices.read', 'invoices.approve']);
});

it('adds the companies of every source, sorted and without repeats', () => {
  const [held] = merge(
    grant('invoices.read', 'accounting', companies('Nordwind', 'Baltic')),
    grant('invoices.read', 'sales', companies('Alfa', 'Baltic')),
  );

  expect(held!.scope).toEqual(companies('Alfa', 'Baltic', 'Nordwind'));
});

it('is unrestricted when one source is', () => {
  const [held] = merge(
    grant('invoices.read', 'accounting', companies('Nordwind')),
    grant('invoices.read', 'management', allCompanies),
  );

  expect(held!.scope).toEqual(allCompanies);
});

it('does not merge scopes of two dimensions, which would add access nobody gave', () => {
  const scope = (company: string, region: string): Scope => ({
    dimensions: {
      company: { values: [company], unrestricted: false },
      region: { values: [region], unrestricted: false },
    },
  });
  const held = merge(
    grant('invoices.read', 'accounting', scope('Nordwind', 'north')),
    grant('invoices.read', 'sales', scope('Alfa', 'south')),
  );

  expect(held.map(({ scope: { dimensions } }) => dimensions.company!.values)).toEqual([
    ['Nordwind'],
    ['Alfa'],
  ]);
});
