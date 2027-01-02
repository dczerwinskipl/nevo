// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { createElement as h } from 'react';
import { afterEach, expect, it, vi } from 'vitest';

import { RecoveryNotice } from './RecoveryNotice';
import type { Recovery, StepRecovery } from './useRecovery';

vi.mock('react-i18next', () => ({
  useTranslation: () => ({
    t: (key: string, values?: { action: string }) => (values ? `${key} ${values.action}` : key),
  }),
}));
afterEach(cleanup);

const of = (recovery: Recovery | undefined): StepRecovery => ({
  recovery,
  action: 'Save changes',
  running: recovery?.kind === 'unknown' && recovery.running,
  dismiss: vi.fn(),
  tryAgain: vi.fn(),
});

/** A panel with its state, as the notice finds it. */
const panel = (shown: StepRecovery) =>
  h('div', { 'data-panel': true }, h('p', { 'data-panel-state': true }, 'state'), h(RecoveryNotice, { of: shown }));

const button = (name: string) => screen.queryByRole('button', { name });
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));

it('says which action has no known result, and repeats it or goes only when asked', () => {
  const shown = of({ kind: 'unknown', running: false, again: false });
  render(panel(shown));

  expect(screen.getByRole('alert').textContent).toContain('recovery.unknown Save changes');
  expect(screen.getByRole('alert').textContent).toContain('recovery.safe');
  expect(shown.tryAgain).not.toHaveBeenCalled();
  press('retry');
  press('dismiss');
  expect(shown.tryAgain).toHaveBeenCalledOnce();
  expect(shown.dismiss).toHaveBeenCalledOnce();
});

it('cannot be pressed twice or closed while it tries again', () => {
  const shown = of({ kind: 'unknown', running: true, again: false });
  render(panel(shown));

  press('recovery.trying');
  expect(shown.tryAgain).not.toHaveBeenCalled();
  expect(button('recovery.trying')?.getAttribute('aria-disabled')).toBe('true');
  expect(button('dismiss')).toBeNull();
});

it('says that there is still no answer', () => {
  render(panel(of({ kind: 'unknown', running: false, again: true })));

  expect(screen.getByRole('alert').textContent).toContain('recovery.stillUnknown');
});

it('offers no "Try again" for an operation that is too old', () => {
  render(panel(of({ kind: 'expired' })));

  expect(screen.getByRole('alert').textContent).toContain('recovery.expired Save changes');
  expect(button('retry')).toBeNull();
  expect(button('dismiss')).not.toBeNull();
});

it('says in one line, without a button, that it was done and changed since', () => {
  render(panel(of({ kind: 'changed' })));

  expect(screen.getByRole('alert').textContent).toBe('recovery.changedSince');
  expect(screen.queryByRole('button')).toBeNull();
});

it('gives the focus to the state when the message goes with its button', () => {
  const view = render(panel(of({ kind: 'expired' })));
  screen.getByRole('button', { name: 'dismiss' }).focus();

  view.rerender(panel(of(undefined)));

  expect(screen.queryByRole('alert')).toBeNull();
  expect(document.activeElement?.textContent).toBe('state');
});

it('does not take the focus of a user who is elsewhere, or when the page opens', () => {
  const view = render(h('div', null, h('input'), panel(of({ kind: 'expired' }))));
  expect(document.activeElement).toBe(document.body);
  screen.getByRole('textbox').focus();

  view.rerender(h('div', null, h('input'), panel(of(undefined))));

  expect(document.activeElement).toBe(screen.getByRole('textbox'));
});
