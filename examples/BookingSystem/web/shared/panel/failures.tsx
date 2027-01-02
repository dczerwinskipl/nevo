import { createContext, useContext, useEffect, useRef, useState, type ReactNode, type RefObject } from 'react';
import { useTranslation } from 'react-i18next';

/** An action that failed after its panel was left, in the texts of the feature. */
export interface LeftFailure {
  /** The sentence of the action: what could not be done. */
  title: ReactNode;
  /** For what, as it was called when the button was pressed. */
  subject: ReactNode;
  /** The hotel of a thing in it, named when another one is chosen. Not set when the subject is a hotel itself. */
  hotel?: { id: string; name: string };
}

export type ToldFailure = LeftFailure & { id: number };

interface Failures {
  /** The newest first. */
  told: readonly ToldFailure[];
  tell: (failure: LeftFailure) => void;
  close: (id: number) => void;
  /** A failure came that no list has been at its top for. */
  unseen: RefObject<boolean>;
}

const FailuresContext = createContext<Failures | undefined>(undefined);

export function useFailures(): Failures {
  const failures = useContext(FailuresContext);
  if (!failures) {
    throw new Error('There is nothing around this component that keeps failures.');
  }

  return failures;
}

/** A text of the application, in the language there is when it is shown. */
export function Translated({ id, values }: { id: string; values?: Record<string, unknown> }) {
  const { t } = useTranslation();

  return t(id as never, values as never) as unknown as string;
}

/** How long a new failure stays in the region that a screen reader hears. */
const SAID_FOR = 10_000;

/**
 * Keeps the failures until the user closes them. It stands above the pages: a page goes with its place. A screen reader
 * hears a new one here, because a phone covers the list with the open panel.
 */
export function FailuresProvider({ children }: { children: ReactNode }) {
  const [told, setTold] = useState<readonly ToldFailure[]>([]);
  const [said, setSaid] = useState<ToldFailure>();
  const last = useRef(0);
  const unseen = useRef(false);
  const [tell] = useState(() => (failure: LeftFailure) => {
    const one = { ...failure, id: ++last.current };
    unseen.current = true;
    setTold((former) => [one, ...former]);
    setSaid(one);
  });
  const [close] = useState(() => (id: number) => {
    setTold((former) => former.filter((one) => one.id !== id));
    setSaid((one) => (one?.id === id ? undefined : one));
  });
  useEffect(() => {
    const timer = said && setTimeout(() => setSaid(undefined), SAID_FOR);

    return () => clearTimeout(timer);
  }, [said]);

  return (
    <FailuresContext value={{ told, tell, close, unseen }}>
      {children}
      <div aria-atomic aria-live="assertive" className="sr-only">
        {said ? (
          <div key={said.id}>
            <p>{said.title}</p>
            <p>{said.subject}</p>
            {said.hotel ? <p>{said.hotel.name}</p> : null}
          </div>
        ) : null}
      </div>
    </FailuresContext>
  );
}
