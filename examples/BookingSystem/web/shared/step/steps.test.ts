import { describe, expect, it } from 'vitest';

import { createSteps, KEPT_FOR, type Unfinished } from './steps';

/** The storage of a tab. */
function tab(first: Record<string, string> = {}): Storage {
  const held = new Map(Object.entries(first));

  return {
    get length() {
      return held.size;
    },
    key: (index) => [...held.keys()][index] ?? null,
    getItem: (key) => held.get(key) ?? null,
    setItem: (key, value) => void held.set(key, value),
    removeItem: (key) => void held.delete(key),
    clear: () => held.clear(),
  };
}

const NOW = Date.UTC(2027, 0, 1, 12);
const STEP = 'room:1/room';
const sent: Unfinished = { id: 'id-1', operation: 'room.save', contents: { name: 'Oak' }, at: NOW };
const keys = (storage: Storage) => Array.from({ length: storage.length }, (_, index) => storage.key(index));
const steps = (storage: Storage, owner = 'anna', now = NOW) => createSteps({ storage, owner, now: () => now });

describe('what the tab keeps of the steps', () => {
  it('is there again after a reload', () => {
    const storage = tab();
    const first = steps(storage);
    first.setDraft(STEP, { name: 'Oak' });
    first.keep(STEP, sent);

    const again = steps(storage);

    expect([again.draft(STEP), again.unfinished(STEP)]).toEqual([{ name: 'Oak' }, sent]);
  });

  it('is for one user of one application: what others left is removed before it can be shown', () => {
    const storage = tab();
    steps(storage).setDraft(STEP, { name: 'Oak' });

    const other = steps(storage, 'maria');

    expect(other.draft(STEP)).toBeUndefined();
    expect(keys(storage)).toEqual([]);
  });

  it('goes 24 hours after the last change', () => {
    const storage = tab();
    steps(storage).setDraft(STEP, { name: 'Oak' });

    expect(steps(storage, 'anna', NOW + KEPT_FOR - 1).draft(STEP)).toEqual({ name: 'Oak' });
    expect(steps(storage, 'anna', NOW + KEPT_FOR).draft(STEP)).toBeUndefined();
    expect(keys(storage)).toEqual([]);
  });

  it('goes with the step that is left, and a late answer for it writes nothing back', () => {
    const storage = tab();
    const store = steps(storage);
    store.open([STEP]);
    store.setDraft(STEP, { name: 'Oak' });
    store.keep(STEP, sent);

    store.open([]);
    store.setDraft(STEP, { name: 'Pine' });
    store.keep(STEP, sent);

    expect([store.isLeft(STEP), store.draft(STEP), store.unfinished(STEP)]).toEqual([true, undefined, undefined]);
    expect(keys(storage)).toEqual([]);
  });

  it('keeps the step that the address still asks for after a reload, and drops the others', () => {
    const storage = tab();
    const first = steps(storage);
    first.setDraft(STEP, { name: 'Oak' });
    first.setDraft('hotel:1/hotel', { name: 'Grand' });

    const again = steps(storage);
    again.open([STEP]);

    expect([again.draft(STEP), again.draft('hotel:1/hotel')]).toEqual([{ name: 'Oak' }, undefined]);
  });

  it('holds what is said of an operation in memory until the step is left', () => {
    const storage = tab();
    const store = steps(storage);
    store.open([STEP]);
    const visit = store.visit(STEP);
    const said = { action: 'Save changes', kind: 'running' } as const;

    store.say(STEP, said);
    store.open([STEP, 'room:1/more']);
    expect([store.said(STEP), store.visit(STEP), keys(storage)]).toEqual([said, visit, []]);

    store.open([]);
    store.open([STEP]);
    expect([store.said(STEP), store.visit(STEP)]).toEqual([undefined, visit + 1]);
  });

  it('holds runningAction, outcome and press guards in memory and clears them when the step is left', () => {
    const storage = tab();
    const store = steps(storage);
    store.open([STEP]);

    const stop = store.run(STEP, 'save');
    expect([store.running(STEP), store.runningAction(STEP)]).toEqual([true, 'save']);
    stop();
    expect([store.running(STEP), store.runningAction(STEP)]).toEqual([false, undefined]);

    const firstPress = store.press(STEP);
    expect([firstPress.left(), firstPress.overtaken()]).toEqual([false, false]);
    const secondPress = store.press(STEP);
    expect([firstPress.overtaken(), secondPress.overtaken()]).toEqual([true, false]);

    store.setOutcome(STEP, { failure: 'failed' });
    expect([store.outcome(STEP), keys(storage)]).toEqual([{ failure: 'failed' }, []]);

    store.open([]);
    expect([store.outcome(STEP), secondPress.left()]).toEqual([undefined, true]);
    store.setOutcome(STEP, { failure: 'late' });
    expect(store.outcome(STEP)).toBeUndefined();

    // A handoff for the step that opens next is accepted in memory even after it was left before.
    store.setNextOutcome(STEP, { arrived: true });
    expect([store.outcome(STEP), keys(storage)]).toEqual([{ arrived: true }, []]);
    store.open([STEP]);
    expect(store.outcome(STEP)).toEqual({ arrived: true });
  });

  it('forgets only the operation that is named', () => {
    const store = steps(tab());
    store.keep(STEP, sent);

    store.forget(STEP, 'another');
    expect(store.unfinished(STEP)).toEqual(sent);
    store.forget(STEP, sent.id);
    expect(store.unfinished(STEP)).toBeUndefined();
  });

  it('is empty after signing out', () => {
    const storage = tab();
    const store = steps(storage);
    store.setDraft(STEP, { name: 'Oak' });

    store.clear();

    expect([store.draft(STEP), keys(storage)]).toEqual([undefined, []]);
  });

  it.each(['not JSON', 'null', '{"room:1/room":null}', '{"room:1/room":{"unfinished":{"id":1},"at":"now"}}'])(
    'takes %s as nothing',
    (kept) => {
      const store = steps(tab({ 'nevo-booking.steps:anna': kept }));

      expect([store.draft(STEP), store.unfinished(STEP)]).toEqual([undefined, undefined]);
    },
  );

  it('works in memory when the tab keeps nothing', () => {
    const storage = tab();
    storage.setItem = () => {
      throw new Error('full');
    };
    const store = steps(storage);

    store.setDraft(STEP, { name: 'Oak' });

    expect(store.draft(STEP)).toEqual({ name: 'Oak' });
  });
});
