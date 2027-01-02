# Review recovery after a lost answer

**Accepted by the owner** ("Screens accepted", step 1 of this Task): the screens, the flow and the wording below, as in the pictures of this Task
(commit `973e3253`). Step 2 finished the components and tested them. The look is the accepted one. After its review, the flow below says what
"Try again" does with what was entered since, and screen 23 is added to the list.

No existing reading says what a tab kept, so these states are still on made-up data, only in the development server. Nothing is kept and nothing is sent.

| What is made up | Where it comes in | Task that connects it |
|---|---|---|
| Unfinished operation: not known, too old, changed since | `shared/step/useRecovery.ts` | `web-core` (store), then `management-ui` and `reservation-ui` (answers) |
| Restored drafts, a lost right, a held reservation after a reload | `shared/step/restored.ts` | the same |

## Screens to accept

### How to open them

Run the booking system as [the guide says](../../../../../docs/development/booking-frontend.md#commands) and `npm run dev`, sign in as `maria`, open the
address of the screen and add `?madeUp=…` to it (`&madeUp=…` when the address has a `?` already), then load the page. `&action=other` takes the second
action of a panel (cancel, take out of use, delete). The made-up values work only in the development server.
The value stays in the address, so a step reached afterwards shows a made-up message of its own: after a repeated hold, the reservation asks about
"Confirm reservation". With the step store only a real unfinished operation is shown.

| `madeUp` | State |
|---|---|
| `unknown` | An earlier operation without a result. "Try again" finds it done. |
| `unknown-changed` | The same; "Try again" finds it done and changed since. |
| `unknown-lost` | The same; "Try again" gets no answer either. |
| `expired` | The operation is too old. |
| `held-unread` | A reservation that was just held and cannot be read, after a reload. |
| `draft` | A draft restored after a reload or a renewed sign-in. |
| `draft-no-right` | A restored draft after the right to read was lost. |

| # | Screen | Address and value |
|---|---|---|
| 1–3 | Result not known, trying again, still no answer | `/reservations/{id}` of an unconfirmed reservation, `unknown` or `unknown-lost`, then "Try again" |
| 4 | Done, changed since | `/reservations/{id}` of a reservation with waiting new dates, `unknown-changed`, then "Try again" |
| 5 | Done | `/reservations/{id}` of a confirmed one, `unknown`, then "Try again" |
| 6 | Too old | `/reservations/{id}`, `expired` |
| 7 | Another action | `/reservations/{id}`, `unknown&action=other` |
| 8 | Held, cannot be read | `/reservations/{id}`, `held-unread` |
| 9 | New reservation | the summary of a new reservation, `unknown` |
| 10–13 | Change dates, room, add room, add hotel | `/reservations/{id}/dates`, `/rooms/{id}`, `/rooms/new`, `/hotels/new`, `unknown` |
| 14 | Room already out of use | `/rooms/{id}` of a room out of use, `unknown&action=other` |
| 15 | Hotel already gone | `/hotels/{an id that is not in the list}`, `unknown&action=other` |
| 16 | Days restored, nothing wrong | `/reservations/{id}/dates`, `draft` |
| 17 | Days, the reservation was cancelled | the same of a cancelled reservation |
| 18 | Days, right lost | the same, `draft-no-right` |
| 19 | Room out of use | `/rooms/{id}` of a room out of use, `draft` |
| 20, 22 | Room, hotel: right lost | `/rooms/{id}`, `/hotels/{an id that is not in the list}`, `draft-no-right` |
| 21 | Hotel gone | `/hotels/{an id that is not in the list}`, `draft` |
| 23 | Reservation not there | `/reservations/{id}` or `/reservations/{id}/dates` of a reservation that does not exist, `unknown` |

### Flow

- Nothing is sent by itself. The message about an earlier operation stands at the top of the panel, above the present state.
- It names the button that started the operation, so that the user knows what "Try again" repeats.
- "Try again" repeats the operation with the contents it was sent with, whatever the form holds by then.
- While "Try again" runs, its button says so and the other actions of the panel cannot be used, "Reserve the next nights" among them. The fields of a
  room or a hotel can only be read, and Enter saves nothing. In "Change dates" the calendar can still be used, and other days chosen there stay.
- Done: the message goes and the usual notification of the action appears, with the values that were sent. A draft that still equals them is cleared;
  anything else that was entered since stays. Deleting a hotel says what it says today: a user who does not manage all hotels is told that the name was
  removed.
- A hold has no notification. Done, the step goes back to the reservation, as after a hold today. With other days chosen meanwhile, or with a choice
  of days under way, the step stays and keeps them.
- Done and changed since: the message is replaced by one line, without a button, which stays until the panel is left. A draft is cleared under the same
  rule as when done.
- No answer again: the message stays, and its second line says that there is still no answer.
- "Close" removes the message. A message that is too old has only "Close".
- A restored draft that can be saved looks as if it had never been gone, with no message of its own.
- A draft that cannot be saved keeps what the user entered, with the reason. Without the right to read, or without the entity, only the entered
  values are listed and there is no button.

### Wording

| Place | English | Polish |
|---|---|---|
| Result not known | We do not know whether “{button}” was done | Nie wiemy, czy wykonano działanie „{button}” |
| Its second line | Try again. It is not done twice. | Spróbuj ponownie. Działanie nie zostanie wykonane dwa razy. |
| After a second lost answer | There is still no answer. Try again: it is not done twice. | Nadal brak odpowiedzi. Spróbuj ponownie: działanie nie zostanie wykonane dwa razy. |
| Buttons | Try again, Close | Spróbuj ponownie, Zamknij |
| While it runs | Trying again | Ponawiam |
| Too old | It can no longer be found out whether “{button}” was done | Nie można już sprawdzić, czy wykonano działanie „{button}” |
| Its second line | This is the present state. | To jest obecny stan. |
| Done, changed since | This was done. It has been changed since. | To zostało zrobione. Później wprowadzono zmiany. |
| Held, name not known | The room is held | Pokój jest trzymany |
| Its second line (present text) | Until when could not be read. The reservation is waiting for confirmation. | Nie udało się odczytać, do kiedy. Rezerwacja czeka na potwierdzenie. |
| Draft, right lost (present texts) | You no longer have access to this. It cannot be saved. What you typed is still here. | Nie masz już do tego dostępu. Nie można tego zapisać. Twoje wpisy są zachowane. |
| Days, right lost (present texts) | You no longer have access to this. The days you chose are still here. | Nie masz już do tego dostępu. Wybrane dni są zachowane. |
| Draft, hotel or room gone (present texts) | This hotel is no longer in the list / This room is not here. It cannot be saved. What you typed is still here. | Tego hotelu nie ma już na liście / Nie ma tu takiego pokoju. Nie można tego zapisać. Twoje wpisy są zachowane. |

The other texts on these screens are the present ones.

### Focus

- A message that is there when the page opens does not take the focus. It is announced as an alert.
- When the pressed button goes with its message ("Close", or "Try again" that ends), the focus goes to the state of the panel, or to its heading
  where there is none. While "Try again" runs it stays on the button.
- A reservation that is held and cannot be read takes the focus, as that message does today.

### Widths, languages, themes

- Looked at in headless Edge with a made-up identity host and API: all 22 states at 1440, 1024, 375 and 320 px in English and Polish in the light
  theme, in the dark theme in English at 1440 and 375 and in Polish at 1024 and 320, and long names at 320. Nothing was wider than the window and
  nothing was sent.
- Checked for focus at 1440 and 375: "Close" and a successful "Try again".
- Step 2: the same states, widths, languages and themes again, with the addresses of the `routes` Task. They match the accepted pictures.
- Not tried: a real backend, a real reload that keeps anything, a screen reader, a real phone, and a pass with the Tab key through each state.

## Differences from the mockup

There was no initial mockup and no earlier preview. Compared with the present screens:

- Today a reload or a renewed sign-in loses the lost answer and everything typed or chosen, without a word. The messages of screens 1 to 7 and 9 to
  15, and the restored drafts of screens 16 to 22, are new (V8, V9).
- Behaviour gives the meaning "We do not know whether your earlier action was done". The proposed title names the button instead of "your earlier
  action", and so does the message that is too old.
- A draft without the right to read is a list of the entered values instead of the form (N8, AC34). In the running application a lost right to a
  whole place still leads to the start page; the Task that connects the step store has to let the step with a draft stay.
- A room that is taken out of use keeps the present text "This room was just taken out of use", also when a reload has passed since.
- A hotel that is not in the list has the present heading with the end of its id, because its name is not kept (N9).
- A restored draft of a room or a hotel that somebody else changed meanwhile is not shown here: it is the comparison accepted in the Task
  `comparison-screen`.
