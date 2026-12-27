# Show the real rights and names of hotels

The frame of the application still invents who may do what and what the hotels are called. The API for both exists (R1 to R4). After this Task every later screen starts from real data (AC9, AC10).

## Scope

- Rights from the three services, put together. An answer that did not come is "unknown", not "no right".
- Hotels from all pages of R4.
- Free rooms come from the API alone: the part that takes away rooms held by made-up reservations goes (`features/rooms/read-model`), and so do the made-up rights, hotels and reservations.
- **The rule for made-up data changes**, in `made-up.ts` and `development.booking-frontend`:
  - Without a chosen state everything is real.
  - `made-up.ts` only answers for a state that somebody chose with `?state=…`, so that states which are hard to reach can be looked at and accepted. It works in the development server only; the built application ignores it.
  - A later Task may invent data while its screens wait for acceptance. When it is finished, only its states are left. `whole-application-check` deletes the file.
- The present states of the frame still work.

**What must be right**

- The requests change in `app/api.ts` and the read models, not in components. When a component has to change, say why.
- Rights that are known stay in use when a later reading fails.
- 502 and 504 without JSON are failures like 500. A 401 leads to the sign-in and back to the address.

## Tests

- The requests with the answers of the contracts: one part missing, all missing, no rights, all hotels, several pages of hotels, 401, 502 without JSON.
- The built application does not know `?state=…`.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In the running Compose setup with the demo data: examples 9 and 16 of `ux.md`, and example 15 as far as the frame shows it; `anna` has different places in A and B, and her third hotel is shown by the end of its id
- `nevo-specflow docs check`
