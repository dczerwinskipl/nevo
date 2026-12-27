// @vitest-environment jsdom
import { parseDate } from '@internationalized/date';
import { cleanup, renderHook } from '@testing-library/react';
import { createElement, type ReactNode } from 'react';
import { I18nextProvider } from 'react-i18next';
import { afterEach, expect, it } from 'vitest';

import { createI18n } from '../../shared/i18n';
import { useDayText } from './dayText';

afterEach(cleanup);

it('writes the year of a period when it is not of this year or the next', async () => {
  const i18n = createI18n([]);
  await i18n.changeLanguage('en');
  const { result } = renderHook(() => useDayText(parseDate('2026-12-27')), {
    wrapper: ({ children }: { children: ReactNode }) => createElement(I18nextProvider, { i18n }, children),
  });
  const range = (first: string, last: string) =>
    result.current.range(parseDate(first), parseDate(last)).replace(/\s/g, ' ');

  expect(range('2026-01-05', '2026-01-08')).not.toContain('20');
  expect(range('2027-01-05', '2027-01-08')).not.toContain('20');
  expect(range('2025-01-05', '2025-01-08')).toContain('2025');
  expect(range('2028-01-05', '2028-01-08')).toContain('2028');
});
