import { useLayoutEffect, useRef, type ReactNode, type RefObject } from 'react';

/** When what is in here goes while it has the focus, the focus goes to `target` and is not lost. */
export function KeepFocus({ target, children }: { target: RefObject<HTMLElement | null>; children: ReactNode }) {
  const box = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const own = box.current!;
    const next = target.current;

    return () => {
      if (own.contains(document.activeElement)) {
        queueMicrotask(() => next?.focus());
      }
    };
  }, [target]);

  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-4" ref={box}>
      {children}
    </div>
  );
}
