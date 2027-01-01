/**
 * What belongs to the open steps of panels: the draft of a form, an operation without a result, and a note for the step
 * that opens next. A step is named by its panel and itself, `reservation:<id>/dates`. It is kept in the browser tab, so
 * that a reload and a sign-in keep it (N9), for one signed-in user of one application and for 24 hours.
 */

/** How long after the last change something is kept, and how long after it was made an operation can be tried again. */
export const KEPT_FOR = 24 * 60 * 60 * 1000;

const PREFIX = 'nevo-booking.steps:';

/** An operation that was sent and has no result: what is needed to send exactly the same once more. */
export interface Unfinished {
  /** The identity of the operation. */
  id: string;
  /** Its name, such as `room.save`. */
  operation: string;
  contents: Record<string, unknown>;
  /** When the identity was made. */
  at: number;
}

interface Entry {
  draft?: unknown;
  unfinished?: Unfinished;
  note?: string;
  /** The last change. */
  at: number;
}

export function createSteps({
  storage,
  owner,
  now = Date.now,
}: {
  /** Missing in a tab that cannot keep anything: then the store is in memory only. */
  storage?: Storage;
  /** Who and which application; without it nothing is kept. */
  owner?: string;
  now?: () => number;
}) {
  const key = owner === undefined ? undefined : PREFIX + owner;
  const entries = new Map<string, Entry>();
  /** The steps whose operation was read from the tab and was not sent in this visit. */
  const restored = new Set<string>();
  const running = new Set<string>();
  const listeners = new Set<() => void>();
  /** The steps the address asks for; `undefined` before it has said. */
  let open: readonly string[] | undefined;
  const left = new Set<string>();
  let version = 0;

  function read() {
    try {
      // What another user or another application left, before anything of it can be shown.
      const others = Array.from({ length: storage!.length }, (_, index) => storage!.key(index)!).filter(
        (one) => one.startsWith(PREFIX) && one !== key,
      );
      others.forEach((one) => storage!.removeItem(one));
      const kept = JSON.parse((key && storage!.getItem(key)) || '{}') as Record<string, Partial<Entry> | null>;
      for (const [step, entry] of Object.entries(kept)) {
        if (entry && typeof entry.at === 'number' && now() - entry.at < KEPT_FOR) {
          const unfinished = unfinishedFrom(entry.unfinished);
          entries.set(step, {
            draft: entry.draft,
            unfinished,
            note: typeof entry.note === 'string' ? entry.note : undefined,
            at: entry.at,
          });
          if (unfinished) {
            restored.add(step);
          }
        }
      }
    } catch {
      // What cannot be read is not there.
    }
  }

  function write() {
    try {
      if (!storage || !key) {
        return;
      }
      if (entries.size) {
        storage.setItem(key, JSON.stringify(Object.fromEntries(entries)));
      } else {
        storage.removeItem(key);
      }
    } catch {
      // A tab that cannot keep anything works as a store in memory.
    }
  }

  function changed() {
    version += 1;
    write();
    listeners.forEach((listener) => listener());
  }

  function update(step: string, change: Partial<Omit<Entry, 'at'>>) {
    const entry: Entry = { ...entries.get(step), ...change, at: now() };
    if (entry.draft === undefined && entry.unfinished === undefined && entry.note === undefined) {
      if (!entries.delete(step)) {
        return;
      }
    } else {
      entries.set(step, entry);
    }
    changed();
  }

  if (storage) {
    read();
    write();
  }

  return {
    subscribe(listener: () => void) {
      listeners.add(listener);

      return () => void listeners.delete(listener);
    },
    /** Changes with everything here. */
    version: () => version,
    draft: (step: string) => entries.get(step)?.draft,
    setDraft(step: string, draft: unknown) {
      // A late answer for a step that was left writes nothing back.
      if (!left.has(step)) {
        update(step, { draft });
      }
    },
    unfinished: (step: string) => entries.get(step)?.unfinished,
    restored: (step: string) => restored.has(step),
    keep(step: string, unfinished: Unfinished) {
      restored.delete(step);
      if (!left.has(step)) {
        update(step, { unfinished });
      }
    },
    /** Takes the operation of a step away; with `id` only that one. */
    forget(step: string, id?: string) {
      const kept = entries.get(step)?.unfinished;
      if (kept && (id === undefined || kept.id === id)) {
        restored.delete(step);
        update(step, { unfinished: undefined });
      }
    },
    note: (step: string) => entries.get(step)?.note,
    /** A note is written for the step that opens next, so also for one that was left before. */
    setNote(step: string, note: string | undefined) {
      left.delete(step);
      update(step, { note });
    },
    running: (step: string) => running.has(step),
    setRunning(step: string, value: boolean) {
      if (value) {
        running.add(step);
      } else {
        running.delete(step);
      }
      version += 1;
      listeners.forEach((listener) => listener());
    },
    isLeft: (step: string) => left.has(step),
    /**
     * The address asks for these steps. What is no longer asked for was left, and its entry goes. Going to the sign-in
     * and reloading do not change the address, so they remove nothing.
     */
    open(steps: readonly string[]) {
      const former = open ?? [...entries.keys()];
      open = steps;
      steps.forEach((step) => left.delete(step));
      const gone = former.filter((step) => !steps.includes(step));
      gone.forEach((step) => {
        left.add(step);
        restored.delete(step);
      });
      if (gone.filter((step) => entries.delete(step)).length) {
        changed();
      }
    },
    /** On signing out. */
    clear() {
      entries.clear();
      restored.clear();
      changed();
    },
  };
}

/** What was kept is read as anything: what is not recognised is not there. */
function unfinishedFrom(value: unknown): Unfinished | undefined {
  const { id, operation, contents, at } = (value ?? {}) as Partial<Record<keyof Unfinished, unknown>>;

  return typeof id === 'string' && typeof operation === 'string' && typeof at === 'number' && isRecord(contents)
    ? { id, operation, contents, at }
    : undefined;
}

export const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

export type Steps = ReturnType<typeof createSteps>;

let current = createSteps({});

/** Once, after the sign-in and before the first page. */
export function startSteps(owner: string | undefined) {
  let storage: Storage | undefined;
  try {
    storage = window.sessionStorage;
  } catch {
    storage = undefined;
  }
  current = createSteps({ storage, owner });
}

export const stepStore = () => current;
