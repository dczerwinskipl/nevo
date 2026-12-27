/** Where the pointer was pressed, or which key. */
export type Press = { x: number; y: number } | { key: string };

/** How long after a button appeared or changed a second click in the same place does nothing. */
export const HELD_BACK = 700;

/** How far apart two clicks still are in the same place, in px. */
const NEAR = 24;

export const samePlace = (one: Press, other: Press) =>
  'key' in one || 'key' in other
    ? 'key' in one && 'key' in other && one.key === other.key
    : Math.hypot(one.x - other.x, one.y - other.y) <= NEAR;

let previous: Press | undefined;
let present: Press | undefined;

const pressed = (press: Press) => {
  previous = present;
  present = press;
};

// A click made by a key has no detail; the key was noted when it went down.
const click = (event: MouseEvent) => event.detail > 0 && pressed({ x: event.clientX, y: event.clientY });
const keydown = (event: KeyboardEvent) => (event.key === 'Enter' || event.key === ' ') && pressed({ key: event.key });

let watching = 0;

/** Notes every press on the page, also those before a bar of actions is there. Returns how to stop. */
export function watchPresses() {
  if (watching++ === 0) {
    document.addEventListener('click', click, true);
    document.addEventListener('keydown', keydown, true);
  }

  return () => {
    if (--watching === 0) {
      document.removeEventListener('click', click, true);
      document.removeEventListener('keydown', keydown, true);
      previous = present = undefined;
    }
  };
}

/** Whether the press that is being handled is in the same place as the one before it. */
export const repeatsPlace = () => previous !== undefined && present !== undefined && samePlace(previous, present);
