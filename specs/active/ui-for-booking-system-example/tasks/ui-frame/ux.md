# UX: the frame of the application

What the owner accepts in this Task: sign-in, navigation, the choice of the hotel and what somebody without rights sees. Pictures of the running application on made-up data are
beside this document (`s0` to `s9`).

## Screens to accept

Start the `microservices` setup of Aspire, run the demo script, then `npm run dev` in `examples/BookingSystem/web` and open `http://localhost:7209`. The password of the demo users is in
`docs/development/local-setup.md`. A state is chosen with `?state=…` on any address and stays until `?state=normal` (all of them: `docs/development/booking-frontend.md`).

| Screen or state | How to open | Picture |
| --- | --- | --- |
| Manager: four places | sign in as `maria` | `s1-manager.png` |
| Reception: two places | `rafal` | `s2-reception.png` |
| Several hotels: menu, hotel without a name, name under the title | `anna`; at 375 px also `/reservations/x` | `s3-several.png` |
| Very long names | `anna`, `?state=long-names` | `s4-long.png` |
| No access | `piotr` | `s5-noaccess.png` |
| A part of the rights unknown | `rafal`, `?state=rooms-rights-unknown` | `s6-partly.png` |
| Rights could not be checked | `?state=rights-unknown` | `s7-unchecked.png` |
| No hotel to choose | `maria`, `?state=no-hotels`, `no-hotels-reception`, `hotels-unreadable` | `s8-nohotel.png` |
| Language, theme, sign-out | the user menu | `s9-dark.png` |
| The addresses of the places | `/new-stay`, `/reservations`, `/reservations/x`, `/rooms`, `/hotels` | `s0-addresses.png` |

Until its Task is done, a place shows only its heading.

## Differences from the mockup

| What | Why |
| --- | --- |
| The navigation is behind a menu button below 1108 px of window width, not from about 830 px | `AppShell` of Nevo UI decides it. At 1024 px the navigation is closed |
| A long hotel name wraps in the navigation and in its menu, which makes the top high | The whole name has to be readable there; the header under the title cuts it |
| The arrows of the hotel menu stand before the edge of the navigation rows | `AppNavigationFrame` keeps that room for the close button of the drawer |
| In the drawer the close button is higher than the middle of the hotel's two lines | The frame of Nevo UI is made for a one-line logo |
| Line under the hotel, grey initial of the user, the user's name on top of its menu | The components of Nevo UI |
| The line about unknown rights is an `Alert` with a button | As "Not in the mock" of the UX says |
| The page of one reservation is headed "Reservation" / "Rezerwacja" | Its heading comes with `one-reservation`; this text is not in the table of texts |
| No number at "Reservations" | It comes with `hold-and-confirm` |
| "No hotels yet. Add the first one." has no button | "Add hotel" comes with `hotels-screen` |

Decided here and easy to change: an address of a place the user may not see leads to the start page.
