import { expect, it } from 'vitest';

import { dimensionsOf } from './roleDimensions';
import { usedValuesOf } from './usedValues';

const scope = (dimensions: Record<string, string[] | null>) => ({
  dimensions: Object.fromEntries(
    Object.entries(dimensions).map(([id, values]) => [id, { values, unrestricted: values === null }]),
  ),
});

it('asks for every dimension of what the role allows, once', () => {
  const catalog = [
    { permission: 'read', dimensions: ['company'] },
    { permission: 'write', dimensions: ['company', 'region'] },
    { permission: 'delete', dimensions: ['country'] },
  ];

  expect(dimensionsOf(['read', 'write'], catalog)).toEqual(['company', 'region']);
  expect(dimensionsOf([], catalog)).toEqual([]);
});

it('offers the values that roles and permissions of others already have', () => {
  const used = usedValuesOf([
    {
      assignments: [
        {
          assignmentId: '1',
          roleId: 'sales',
          restrictions: {},
          scope: scope({ company: ['South', 'North'] }),
        },
      ],
      grants: [{ grantId: '2', permission: 'read', scope: scope({ company: ['East'], region: ['A'] }) }],
    },
    {
      assignments: [
        { assignmentId: '3', roleId: 'sales', restrictions: {}, scope: scope({ company: ['North'] }) },
        { assignmentId: '4', roleId: 'sales', restrictions: {}, scope: scope({ company: null }) },
      ],
      grants: [],
    },
  ]);

  expect([...used]).toEqual([
    ['company', ['East', 'North', 'South']],
    ['region', ['A']],
  ]);
});
