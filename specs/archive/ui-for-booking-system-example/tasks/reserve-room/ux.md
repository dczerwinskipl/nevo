# Reserve a room

## Screens to accept

In the development server sign in as anna and open `/reservations/new?state=reservations`. Choose a free room and press **Reserve room**. For the other cases replace the state in this address and repeat. Reload to reset the examples.

| State | What to check |
| --- | --- |
| reservations | The summary says nothing is held yet. The hold replaces it with Unconfirmed, time left and Confirm reservation. The row and Waiting count update. Confirm removes the countdown. Browser Back leads to the choice. |
| reservation-taken | The same dates and people remain. The refreshed list omits the room. A warning at the bottom names it. |
| reserve-arrival | The first permissible arrival appears above the calendar. The preview simulates the refusal without moving the clock. |
| reservation-action-failed | Failure or no answer keeps the summary. The alert immediately above Reserve room says retrying is safe. Retry shows the hold. This example also fails subsequent confirmation. |
| reservation-action-forbidden | A lost right leaves the details in place with an explanation above the button. |
| reserve-rights | Sign in as piotr. Initially the list cannot load. After refusal, the rights check replaces the panel with the full no-access page. |
| reservation-unread | The room is held. No estimated time appears until Try again reads the details. |
| reservation-action-slow | Spinner and disabled actions, then a line after two seconds. Go back during the eight-second delay to see the short message without reopening the panel. |
| long-names | Choose the unbroken name. It wraps in the summary and reservation. |

See the desktop view and panel comparisons, phone flow, refusals, slow answer, late message and access page attached to this Task. The development preview keeps holds in this page only.

## Differences from the mockup

The reservation uses the accepted calendar, action bar and list from the earlier Tasks. The mock has no separate picture for a failed read after a hold or an invalid arrival. The former uses the existing attention alert and read-only retry, the latter the existing earliest-day note. Unknown rights use the existing full-page access message. The phone pins the lost-room warning below the scrolling list so it is visible immediately.
