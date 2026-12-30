# Open the application, sign in and see the right places

The first screens of the UI and the project they live in: sign-in, navigation, the choice of the hotel, and what somebody without rights sees. Every other screen Task builds on it.

## Scope

**The project** `examples/BookingSystem/web`, as decided in "The UI" of `backend.md`:

- React with the package versions of `web/iam`; Nevo UI and the HTTP client from `web/iam/vendor`; `react-aria-components` 1.23.0 and `@internationalized/date` 3.12.4. No other new package.
- The structure of `development.react-code`, with an own copy of the test for the directions between features. Session, configuration, languages, theme and page frame are copied from `web/iam` and adapted;
  `web/iam` does not change.
- A development server on port 7209 that passes `/api/…` on by path to 7211, 7212 and 7213, as the container will do later. So the screens can be used with the Aspire setup `microservices`.
- The client `booking` in `NEvo.Booking.Identity.Api/appsettings.Development.json`: `/callback` and `/signed-out` under `http://localhost:7209`, and this address in `TrustedRedirectUris` and `AllowedOrigins`.
- CI: types, tests and build of the UI in the job `web`.
- A short document `docs/development/booking-frontend.md` in the manner of `development.iam-frontend`: commands, features, directions, and the rule for made-up data below.

**The screens** of "The whole application" and "Rights that cannot be read":

- Navigation with three places by rights: Reservations, Rooms, Hotels. Reservations is the start page. New stay is not a place in the navigation: the button "Add reservation" on Reservations opens it,
  with the rights that New stay needs, and it has a way back.
- At the top of the navigation "nevo booking", and below it the hotel, without a hotel icon: with several hotels a picker that cuts a long name with "…" and shows it whole in its list; with one hotel its
  name as text. User menu with language, theme and sign-out.
- "You have no access to reservations", "Your rights could not be checked", the line for a part of the rights, "No hotel to choose".
- The hotel under the title in a narrow window; a hotel without a name.
- Addresses of the three places and of New stay (`/reservations/new`). After signing in again the user is back at the address, with its parameters. Until its Task is done, a place shows only its heading.

**Made-up data** (for all screen Tasks)

- `made-up.ts` is the only file that invents data. It has the shapes of the contracts and is reached through the read models and `api.ts`, so that connecting the API later changes no component.
- It answers what the API does not have yet: rights (R1 to R3), hotels (R4, A1 to A3), and everything about reservations. Reserving, confirming and the other actions exist, but every one of them has to read the
  reservation before or after (R6), so reads and actions of reservations stay made up together until they are connected.
- Rooms and free rooms come from the API that exists, from the beginning. Made-up data use the ids of the demo hotels and rooms.
- What the user changes in made-up data is kept in the browser: it survives a reload and a new sign-in, also of another user, and all windows of this browser see it. There is a way back to the first state. Without this,
  examples 2, 5 and 12 of `ux.md` cannot be checked.
- The two kinds of data meet in one place, the read model of free rooms: from the real answer it takes away the rooms that a made-up reservation holds in these days (a hold or proposal whose time runs, or a confirmed
  stay). So a room is gone from the list after "Reserve", and free again after cancelling. This goes away when reservations are connected.
- Every state that the owner has to accept can be opened in the development server without stopping a service. How is up to this Task; the document says it.

## Tests

- Places and actions by rights as plain functions: one hotel, two hotels with different roles, all hotels, none, unknown in part and in whole, no hotel to choose.
- The chosen hotel: remembered, no longer allowed, first by name.
- Sign-in: 401 leads to the identity host and back to the same address.
- Made-up data: kept after a reload, seen by a second window, and free rooms without the held ones.
- Directions between features.

## Verification

- In `examples/BookingSystem/web`: `npm ci`, `npm run typecheck`, `npm test`, `npm run build`
- `dotnet build` and `dotnet test tests/NEvo.Booking.Tests`, because the settings of the identity host change
- In a browser with the Aspire setup `microservices`: sign in as `rafal`, change language and theme, sign out, sign in again
- The check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14), for every state above, next to the mock
- `nevo-specflow docs check`
- The owner accepts the screens on made-up data
