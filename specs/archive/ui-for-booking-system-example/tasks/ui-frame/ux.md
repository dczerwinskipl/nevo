# UX: the frame of the application

What the owner accepts in this Task: sign-in, navigation, the choice of the hotel and what somebody without rights sees. Pictures of the running application on made-up data are
beside this document (`s0` to `s9`).

## Screens to accept

Start the `microservices` setup of Aspire, run the demo script, then `npm run dev` in `examples/BookingSystem/web` and open `http://localhost:7209`. The password of the demo users is in
`docs/development/local-setup.md`. A state is chosen with `?state=…` on any address and stays until `?state=normal` (all of them: `docs/development/booking-frontend.md`).

| Screen or state | How to open | Picture |
| --- | --- | --- |
| Manager: three places, "Add reservation" on the start page | sign in as `maria` (the picture: Rooms) | `s1-manager.png` |
| Reception: Reservations and New stay opened by the button | `rafal` | `s2-reception.png` |
| Several hotels: the picker, the name under the title | `anna`; at 375 px also `/reservations/x` | `s3-several.png` |
| Very long names | `anna` and `rafal`, `?state=long-names` | `s4-long.png` |
| No access | `piotr` | `s5-noaccess.png` |
| A part of the rights unknown | `rafal`, `?state=rooms-rights-unknown` | `s6-partly.png` |
| Rights could not be checked | `?state=rights-unknown` | `s7-unchecked.png` |
| No hotel to choose | `maria`, `?state=no-hotels`, `no-hotels-reception`, `hotels-unreadable` | `s8-nohotel.png` |
| Language, theme, sign-out | the user menu | `s9-dark.png` |
| The addresses | `/reservations`, `/reservations/new`, `/reservations/x`, `/rooms`, `/hotels` | `s0-addresses.png` |

Until its Task is done, a screen shows only its heading (and "Add reservation" on Reservations).

## Differences from the mockup

Asked for by the owner when the first result was returned:

| What | How it is now |
| --- | --- |
| New stay is not a place in the navigation | "Add reservation" on Reservations opens it at `/reservations/new`, with a way back. Reservations is the start page. The button is there only with the rights New stay needed. The page is still headed "New stay" / "Nowy pobyt" |
| The top of the navigation | "nevo booking", and below it the choice of the hotel. No hotel icon |
| Choice between several hotels | A picker (`Select`). A long name is cut with "…" in it and whole in the list. With one hotel its name is text and wraps, because nothing else would show the rest |

Others:

| What | Why |
| --- | --- |
| The navigation is behind a menu button below 1108 px of window width, not from about 830 px | `AppShell` of Nevo UI decides it. At 1024 px the navigation is closed |
| At 375 px "Add reservation" is a "+" button | The page header of Nevo UI does it with a main action that has an icon |
| Grey initial of the user, the user's name on top of its menu | The components of Nevo UI |
| The line about unknown rights is an `Alert` with a button | As "Not in the mock" of the UX says |
| The page of one reservation is headed "Reservation" / "Rezerwacja" | Its heading comes with `one-reservation`; this text is not in the table of texts |
| No number at "Reservations" | It comes with `hold-and-confirm` |
| "No hotels yet. Add the first one." has no button | "Add hotel" comes with `hotels-screen` |

Decided here and easy to change: an address of a place the user may not see leads to the start page; the text of the button is "Add reservation" / "Dodaj rezerwację".
