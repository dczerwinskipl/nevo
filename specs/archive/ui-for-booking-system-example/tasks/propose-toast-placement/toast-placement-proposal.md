# A place for short messages in Nevo UI

Sent as https://github.com/dczerwinskipl/nevo-specflow/issues/580 ("feat(ui): a setting for the place of ToastViewport").

## Problem

`ToastViewport` of `@nevo/ui` always stands at the bottom right (`fixed bottom-0 right-0`, and full width below the `sm` breakpoint). It has no setting for its place. In an application whose panels have their actions at the bottom, a short message covers these buttons until it leaves, about 5 seconds with the default duration.

`className` is merged into the viewport's classes, so an application can move it, but every application then has to know the default classes and undo them, and work out the header and safe-area distances itself.

## Where it is seen

- A booking application built on Nevo UI: on a phone the panel's action bar is fixed to the bottom edge, and a success message lies over its buttons. It now works around this with `className="bottom-auto top-14"`.
- An administration console built on Nevo UI: when a change makes new buttons appear at the bottom, it takes the last message away early so that the message does not cover them.

## Suggested

A setting of `ToastViewport` for its place, for example `placement="bottom-end" | "top-end" | "top-center"`. A distance to the edge that the application gives (for example a CSS variable for the height of its bottom bar) would solve it too.

The present place stays the default, so nothing changes for applications that do not set it.

Every place should respect:

- the header and the floating navigation buttons at the top of the shell (a message at the top stands below them);
- the space of the system bars on a phone (`env(safe-area-inset-top)` / `env(safe-area-inset-bottom)`, as the top and bottom `Drawer` do; the viewport does not use them now);
- a width of 320 px: the message stays fully on the screen and its text wraps.
