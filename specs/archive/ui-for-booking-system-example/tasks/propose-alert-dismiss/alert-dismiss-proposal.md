# An Alert that can be closed in Nevo UI

Sent as https://github.com/dczerwinskipl/nevo-specflow/issues/587 ("feat(ui): an Alert that the user can close").

## Problem

`Alert` of `@nevo/ui` cannot be closed by the user. It has no property for that. A close button cannot be passed in `actions` either: they go under the text in a narrow alert and beside it only in a wide one, so they do not keep a button in the top corner.

An application that needs it has to position its own `IconButton` over the alert, with its own distance to the edges and extra padding so that the text does not run under the button.

## Where it is seen

A booking application built on Nevo UI shows the failures of earlier actions as `danger` alerts, one under another, above a list. The user closes each one after reading it. It now works around the missing setting with an absolutely positioned `IconButton` in the corner and a larger right padding of the `Alert`.

## Suggested

`onDismiss` and `dismissLabel` on `Alert`, the label as `ToastClose` has its `dismissLabel`. With `onDismiss` the alert shows a close button in its top corner; without it an alert looks as today.

It should respect:

- the button stays in the corner in a narrow alert too, and a long title does not run under it;
- several alerts under each other have the same button, so a screen reader has to hear which one it closes, for example by the button being described by its alert's title and text;
- `onDismiss` only tells that the button was pressed: removing the alert, and where the focus goes afterwards, is for the application to decide.
