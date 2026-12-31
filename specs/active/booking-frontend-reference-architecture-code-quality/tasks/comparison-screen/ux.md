# Rooms and hotels: edits beside the present values

Accepted by the owner on 2026-12-31 ("Screens accepted"), with the wording below. Since step 2 the screens work on the refusals and readings of
today's API; only "Room added already" is still made up.

## Accepted screens

### How to reach them

| # | Screen | What brings it |
|---|---|---|
| 1 | Room, save refused | The save is answered with `concurrency-conflict`. |
| 2 | Room, take out of use refused | The confirmed action is answered with `concurrency-conflict`. |
| 3 | Room added already | **Made up**, in development only: `/rooms/new?madeUp=added`, type the name of the first room and another number, "Add room". |
| 4 | Room out of use meanwhile | `room.inactive`, or a later reading that has the room out of use. |
| 5 | Hotel, save refused | `concurrency-conflict`. |
| 6 | Hotel, delete refused | `concurrency-conflict`. |
| 7 | Hotel added already | `hotel.already-added` for "Add hotel", with another name than the typed one. |
| 8 | Hotel deleted meanwhile | The save is answered with 404, or the hotel left the list while something was typed. |
| 9 | Hotel named meanwhile | `hotel.already-added` for "Save name" of a hotel without a name. |

The API has no versions yet: it answers `concurrency-conflict` only for writes at the same moment. A save over an earlier change of somebody else is
not refused until management-ui connects versions.

### What each state shows

- Under a field whose content is not the present value: "Present value: …". A field the user did not touch shows the present value itself, without a note.
- The message stands above the button it is about, where a failure stands today.
- "Use present values" drops what was typed; the focus goes to the name field. It is offered only while a field differs.
- The comparison lasts until a save or another action is done, "Use present values" is pressed, or the panel is left. A later failure (added after the
  acceptance, after its review) says so in its own message, which then carries "Use present values".
- A hotel that has no name after a refused save was deleted meanwhile and is shown as in state 8; after a refused "Delete hotel" it counts as done.
- After a refused "Take out of use" or "Delete hotel" the question is closed, and only a new question and confirmation act.
- Out of use or deleted: what was typed stays, read only, and can be selected. "Save" cannot be used; "Take out of use" and "Delete hotel" are not there.
  A deleted hotel has no present value to show.

### Wording

| Place | English | Polish |
|---|---|---|
| Title, room changed | Somebody changed this room | Ktoś zmienił ten pokój |
| Title, hotel changed | Somebody changed this hotel | Ktoś zmienił ten hotel |
| Title, room added already | This room was already added | Ten pokój został już dodany |
| Title, hotel added already | This hotel was already added | Ten hotel został już dodany |
| Title, hotel named meanwhile (present text) | This hotel already has a name | Ten hotel ma już nazwę |
| Title, room out of use (present text) | This room was just taken out of use | Ten pokój został przed chwilą wyłączony |
| Title, hotel deleted (present text) | This hotel is no longer in the list | Tego hotelu nie ma już na liście |
| Save refused | Your entries are still here. Compare them with the present values and save again. | Twoje wpisy są zachowane. Porównaj je z obecnymi wartościami i zapisz ponownie. |
| Take out of use or delete refused | Look at the present state and confirm again. | Sprawdź obecny stan i potwierdź ponownie. |
| Added already | Compare your entries with the present values. Nothing is saved until you press “Save changes” / “Save name”. | Porównaj swoje wpisy z obecnymi wartościami. Nic nie zostanie zapisane, dopóki nie naciśniesz „Zapisz zmiany” / „Zapisz nazwę”. |
| No field differs | The present values are the same as yours. There is nothing to save. | Obecne wartości są takie same jak Twoje. Nie ma czego zapisywać. |
| Cannot be saved | It cannot be saved. What you typed is still here. | Nie można tego zapisać. Twoje wpisy są zachowane. |
| Under a field | Present value: {value} | Obecna wartość: {value} |
| Button | Use present values | Użyj obecnych wartości |

The messages after a done action ("Changes saved: …" and the others) are the present ones.

### Focus, widths, themes

- After a refused save the focus stays on the pressed button. After a refused confirmation it returns to the button that asked. When the save button can no
  longer be used, it goes to the heading of the panel. Enter in a field does what the save button does.
- Step 2 looked at in headless Edge with a made-up identity host and an API that refuses as the services do: states 1 to 8 at 1440, 1024, 375 and 320 px
  in English and Polish in the light theme, in the dark theme in English at 1440 and 375 and in Polish at 1024 and 320. Longest names at 1440 and 320
  (states 1 and 5). Nothing was wider than the window. State 9 was looked at in step 1 and is covered by the same component.
- Not tried: a real backend, a screen reader, a real phone, and a pass with the Tab key through each state.

## Differences from the mockup

There was no mockup and no earlier preview. Compared with the present screens, only the states above are new. Choices made here that the owner accepts or
changes with these screens:

- "Use present values" is a new button, for "or drops the draft" of scenario S1.
- What somebody else changed in a field the user did not touch is not marked.
- "No field differs" is a text that Behaviour does not name.

A hotel that left the list has no name any more, so the heading of its panel shows the short id instead of the former name; the typed name stays in the
field. Drafts after a reload and lost rights belong to the recovery screens.
