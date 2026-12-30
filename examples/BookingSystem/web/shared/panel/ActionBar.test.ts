// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { createElement as h, useEffect } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { ActionBar, type ActionBarProps, type BarAction } from './ActionBar';
import { watchPresses } from './presses';

const layout = vi.hoisted(() => ({ split: true }));

vi.mock('@nevo/ui', async (original) => ({
  ...(await original<typeof import('@nevo/ui')>()),
  useWorkspaceLayout: () => ({ mode: layout.split ? 'split' : 'stacked' }),
}));
vi.mock('react-i18next', () => ({ useTranslation: () => ({ t: (key: string) => key }) }));

beforeEach(() => {
  layout.split = true;
  vi.useFakeTimers();
  vi.stubGlobal(
    'ResizeObserver',
    class {
      observe() {}
      disconnect() {}
    },
  );
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

/** A panel: its heading, its state, somewhere else to click, and the bar. */
function Panel(props: ActionBarProps & { shownState?: string }) {
  useEffect(watchPresses, []);

  return h(
    'div',
    { 'data-workspace-surface': 'secondary' },
    h('h2', { 'data-workspace-header-title': 'true' }, 'Reservation'),
    h(
      'div',
      { 'data-panel': true },
      props.shownState ? h('p', { 'data-panel-state': true }, props.shownState) : null,
      h(ActionBar, props),
    ),
    h('button', null, 'Elsewhere'),
  );
}

function show(props: ActionBarProps & { shownState?: string }) {
  const view = render(h(Panel, props));

  return { change: (next: typeof props) => view.rerender(h(Panel, next)) };
}

const button = (name: string) => screen.getByRole('button', { name });
/** A click of a pointer at a height of the page. */
const click = (name: string, y = 100) => fireEvent.click(button(name), { detail: 1, clientX: 10, clientY: y });
const key = (name: string) => {
  fireEvent.keyDown(button(name), { key: 'Enter' });
  fireEvent.click(button(name), { detail: 0 });
};
const wait = (milliseconds: number) => act(() => vi.advanceTimersByTime(milliseconds));
const focused = () => document.activeElement?.textContent;

const confirm = (onPress = vi.fn()) => ({ id: 'confirm', label: 'Confirm', busyLabel: 'Confirming', onPress });
const cancel = (onPress = vi.fn()) => ({
  id: 'cancel',
  label: 'Cancel reservation',
  variant: 'secondary' as const,
  onPress,
  question: { text: 'This cannot be undone.', confirm: 'Cancel reservation', keep: 'Keep reservation' },
});

describe('a double click', () => {
  it('does nothing on a button that has just appeared under the click before it', () => {
    const press = vi.fn();
    render(h(Panel, { actions: [] }));
    // The click that opened the panel, for example on a row.
    fireEvent.click(button('Elsewhere'), { detail: 1, clientX: 10, clientY: 100 });
    cleanup();
    const view = render(h(Panel, { actions: [] }));
    fireEvent.click(button('Elsewhere'), { detail: 1, clientX: 10, clientY: 100 });
    view.rerender(h(Panel, { actions: [confirm(press)] }));

    click('Confirm');

    expect(press).not.toHaveBeenCalled();
  });

  it('works at once somewhere else', () => {
    const press = vi.fn();
    const { change } = show({ actions: [] });
    click('Elsewhere', 400);
    change({ actions: [confirm(press)] });

    click('Confirm', 100);

    expect(press).toHaveBeenCalledOnce();
  });

  it('is held back for 0.7 seconds, and starts them again', () => {
    const press = vi.fn();
    const { change } = show({ actions: [] });
    click('Elsewhere');
    change({ actions: [confirm(press)] });

    wait(600);
    click('Confirm');
    wait(600);
    click('Confirm');
    expect(press).not.toHaveBeenCalled();

    wait(700);
    click('Confirm');
    expect(press).toHaveBeenCalledOnce();
  });

  it('is held back when the button got another meaning, and not while it is the same', () => {
    const press = vi.fn();
    const { change } = show({ actions: [confirm(press)] });
    wait(1000);
    click('Confirm');
    click('Confirm');
    expect(press).toHaveBeenCalledTimes(2);

    change({ actions: [{ id: 'reserve', label: 'Reserve again', onPress: press }] });
    click('Reserve again');
    expect(press).toHaveBeenCalledTimes(2);
  });

  it('is held back after an answer', () => {
    const press = vi.fn();
    const { change } = show({ actions: [confirm(press)] });
    wait(1000);
    click('Confirm');
    change({ actions: [confirm(press)], busy: 'confirm' });
    wait(1000);
    change({ actions: [confirm(press)], message: { action: 'confirm', content: 'Failed' } });

    click('Confirm');

    expect(press).toHaveBeenCalledOnce();
  });

  it('is a key pressed twice for the keyboard', () => {
    const press = vi.fn();
    const { change } = show({ actions: [] });
    fireEvent.keyDown(button('Elsewhere'), { key: 'Enter' });
    change({ actions: [confirm(press)] });

    key('Confirm');
    expect(press).not.toHaveBeenCalled();

    wait(700);
    key('Confirm');
    expect(press).toHaveBeenCalledOnce();
  });

  it('does not answer the question it opened, nor cancel', () => {
    const press = vi.fn();
    show({ actions: [confirm(), cancel(press)] });
    wait(1000);

    click('Cancel reservation', 300);
    // The safe button is where the opening one was; the second click lands on it and does nothing.
    click('Keep reservation', 300);

    expect(screen.getByRole('group', { name: 'This cannot be undone.' })).toBeTruthy();
    expect(press).not.toHaveBeenCalled();
  });
});

describe('a question before something final', () => {
  it('replaces the actions, with the safe button last and in focus', () => {
    show({ actions: [confirm(), cancel()] });

    click('Cancel reservation');

    const buttons = screen.getByRole('group').querySelectorAll('button');
    expect([...buttons].map((one) => one.textContent)).toEqual(['Cancel reservation', 'Keep reservation']);
    expect(screen.queryByRole('button', { name: 'Confirm' })).toBeNull();
    expect(focused()).toBe('Keep reservation');
    expect(button('Keep reservation').getAttribute('aria-describedby')).toBeTruthy();
  });

  it('gives the focus back to the button that opened it when it is left', () => {
    show({ actions: [confirm(), cancel()] });
    click('Cancel reservation');
    wait(700);

    click('Keep reservation');

    expect(screen.queryByRole('group')).toBeNull();
    expect(focused()).toBe('Cancel reservation');
  });

  it('asks before it acts, and after the answer the focus goes to the new state', () => {
    const press = vi.fn();
    const { change } = show({ actions: [cancel(press)], shownState: 'Unconfirmed' });
    click('Cancel reservation', 300);
    expect(press).not.toHaveBeenCalled();

    button('Cancel reservation').focus();
    click('Cancel reservation', 100);
    expect(press).toHaveBeenCalledOnce();
    change({ actions: [cancel(press)], busy: 'cancel', shownState: 'Unconfirmed' });
    change({ actions: [], shownState: 'Cancelled' });

    expect(focused()).toBe('Cancelled');
  });

  it('stays after a failure, with the message above the final button', () => {
    const { change } = show({ actions: [cancel()] });
    click('Cancel reservation');
    wait(700);
    click('Cancel reservation', 50);
    change({ actions: [cancel()], busy: 'cancel' });

    change({ actions: [cancel()], message: { action: 'cancel', content: 'Could not cancel' } });

    const group = screen.getByRole('group').textContent!;
    expect(group.indexOf('Could not cancel')).toBeLessThan(group.indexOf('Cancel reservation'));
  });
});

describe('an action under way', () => {
  it('shows the verb, uses no other action and says after 2 seconds that it is slow', () => {
    const press = vi.fn();
    const { change } = show({ actions: [confirm(press), cancel(press)] });

    change({ actions: [confirm(press), cancel(press)], busy: 'confirm' });
    wait(1000);
    click('Confirming');
    click('Cancel reservation', 300);

    expect(press).not.toHaveBeenCalled();
    expect(screen.queryByRole('group')).toBeNull();
    expect(screen.queryByText('panel.slow')).toBeNull();
    wait(1000);
    expect(screen.getByRole('status').textContent).toBe('panel.slow');

    change({ actions: [confirm(press)] });
    expect(screen.queryByText('panel.slow')).toBeNull();
  });

  it('puts the message of a failure above its button', () => {
    show({ actions: [confirm(), cancel()], message: { action: 'cancel', content: 'Could not cancel' } });

    expect(button('Confirm').parentElement!.parentElement!.textContent).toBe('ConfirmCould not cancelCancel reservation');
  });
});

describe('the focus when the pressed button is gone', () => {
  const press = () => {
    button('Confirm').focus();
    click('Confirm');
  };

  it('goes to the new state, also without any action left', () => {
    const { change } = show({ actions: [confirm()], shownState: 'Unconfirmed' });
    press();

    change({ actions: [], shownState: 'Confirmed' });

    expect(focused()).toBe('Confirmed');
  });

  it('goes to the new state when another button takes its place', () => {
    const { change } = show({ actions: [confirm()], shownState: 'Unconfirmed' });
    press();

    change({ actions: [cancel()], shownState: 'Confirmed' });

    expect(focused()).toBe('Confirmed');
  });

  it('goes to the heading of a panel without a state', () => {
    const { change } = show({ actions: [confirm()] });
    press();

    change({ actions: [] });

    expect(focused()).toBe('Reservation');
  });

  it('stays where the user has gone meanwhile', () => {
    const { change } = show({ actions: [confirm()] });
    press();
    change({ actions: [confirm()], busy: 'confirm' });
    button('Elsewhere').focus();

    change({ actions: [] });

    expect(focused()).toBe('Elsewhere');
  });

  it('stays on the button while it is still there', () => {
    const { change } = show({ actions: [confirm()], shownState: 'Unconfirmed' });
    press();
    change({ actions: [confirm()], busy: 'confirm' });
    change({ actions: [confirm()], shownState: 'Unconfirmed' });

    expect(focused()).toBe('Confirm');
  });
});

describe('the focus after an answer whose new state is read later', () => {
  const run = (action: () => BarAction) => {
    const view = show({ actions: [action()], shownState: 'Unconfirmed' });
    const name = action().label;
    button(name).focus();
    click(name);
    if (screen.queryByRole('group')) {
      wait(700);
      button(name).focus();
      click(name, 50);
    }
    view.change({ actions: [action()], busy: action().id, shownState: 'Unconfirmed' });
    view.change({ actions: [action()], shownState: 'Unconfirmed' });

    return view;
  };
  const read = (view: ReturnType<typeof show>) => view.change({ actions: [], shownState: 'Done' });

  it.each([
    ['an action', confirm],
    ['a question', cancel],
  ])('stays in the panel and goes on to the state when the button goes: %s', (_, action) => {
    const view = run(action);
    expect(screen.queryByRole('group')).toBeNull();
    expect(focused()).toBe(action().label);

    read(view);

    expect(focused()).toBe('Done');
  });

  it.each([
    ['focused', () => button('Elsewhere').focus()],
    [
      'pressed',
      () => {
        fireEvent.pointerDown(document.body);
        (document.activeElement as HTMLElement).blur();
      },
    ],
  ])('is not moved when the user has %s something else meanwhile', (_, leave) => {
    const view = run(confirm);
    leave();
    const left = document.activeElement;

    read(view);

    expect(document.activeElement).toBe(left);
  });

  it('goes to the state after an answer to a question when the new state was read first', () => {
    const view = show({ actions: [cancel()], shownState: 'Unconfirmed' });
    click('Cancel reservation');
    wait(700);
    click('Cancel reservation', 50);
    view.change({ actions: [cancel()], busy: 'cancel', shownState: 'Unconfirmed' });
    view.change({ actions: [], busy: 'cancel', shownState: 'Done' });
    view.change({ actions: [], shownState: 'Done' });

    expect(focused()).toBe('Done');
  });
});

it('ends a question for good when its action goes, and sends the focus to the state', () => {
  const view = show({ actions: [cancel()], shownState: 'Unconfirmed' });
  click('Cancel reservation');

  view.change({ actions: [], shownState: 'Cancelled' });
  expect(focused()).toBe('Cancelled');

  view.change({ actions: [cancel()], shownState: 'Unconfirmed' });
  expect(screen.queryByRole('group')).toBeNull();
});

it('holds itself at the lower edge of a phone and leaves as much room under the content', () => {
  layout.split = false;
  vi.spyOn(HTMLElement.prototype, 'offsetHeight', 'get').mockReturnValue(96);

  show({ actions: [confirm()] });

  const fixed = button('Confirm').closest('.fixed') as HTMLElement;
  expect((fixed.previousElementSibling as HTMLElement).style.height).toBe('96px');
});

it('ends a question about an action that cannot be used any more, and sends the focus to the state', () => {
  const view = show({ actions: [cancel()], shownState: 'Unconfirmed' });
  click('Cancel reservation');

  view.change({ actions: [{ ...cancel(), disabled: true, reason: 'Too late' }], shownState: 'Unconfirmed' });

  expect(screen.queryByRole('group')).toBeNull();
  expect(focused()).toBe('Unconfirmed');
  expect(button('Cancel reservation').getAttribute('aria-describedby')).toBe(screen.getByText('Too late').closest('p')!.id);
});

it('leaves the focus on another button of the bar when only the pressed one goes', () => {
  const { change } = show({ actions: [confirm(), cancel()], shownState: 'Unconfirmed' });
  wait(1000);
  click('Confirm');
  change({ actions: [confirm(), cancel()], busy: 'confirm', shownState: 'Unconfirmed' });
  change({ actions: [confirm(), cancel()], shownState: 'Unconfirmed' });
  // With Tab, before the new state is read.
  act(() => button('Cancel reservation').focus());

  change({ actions: [cancel()], shownState: 'Confirmed' });

  expect(document.activeElement).toBe(button('Cancel reservation'));
});
