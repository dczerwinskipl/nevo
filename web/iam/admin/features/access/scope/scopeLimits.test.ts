import { expect, it } from 'vitest';

import type { Scope } from '../../../shared/api/scope';
import { isComplete, limitsOf, toScope } from './scopeLimits';

const scope: Scope = {
  dimensions: {
    company: { values: ['Nordwind'], unrestricted: false },
    region: { values: null, unrestricted: true },
  },
};

it('gives back the scope it was made of', () => {
  expect(toScope(['company', 'region'], limitsOf(scope))).toEqual(scope);
});

it('has only the dimensions of what is chosen now', () => {
  expect(toScope(['region'], { company: ['Nordwind'] })).toEqual({
    dimensions: { region: { values: null, unrestricted: true } },
  });
});

it('is complete when every limit has a value', () => {
  expect(isComplete(['company'], {})).toBe(true);
  expect(isComplete(['company'], { company: [] })).toBe(false);
  expect(isComplete(['region'], { company: [] })).toBe(true);
});
