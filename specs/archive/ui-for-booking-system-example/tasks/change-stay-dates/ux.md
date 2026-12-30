# Moving a stay in the reservation panel

## Screens to accept

Run `npm run dev` in `examples/BookingSystem/web` with the booking services running. Sign in as anna. Start at `/reservations/51000000-0000-0000-0000-000000000007?state=dates` and press **Change dates**. The second step also opens directly at `/reservations/51000000-0000-0000-0000-000000000007/dates?state=dates`. The examples move with today. The date actions only change the preview until reload. Use `?state=normal` to leave the preview.

- **Change dates** (change1440.png). The frame marks the current stay. Stripes cover occupied nights. Pick the present departure as arrival and a day three days later as departure. The line goes from the arrival prompt to the departure prompt and then the result. A free result enables **Hold new dates**. The back arrow leaves the stay alone.
- **Reservation** (proposal1440.png). Hold the chosen days. Compare both periods in the facts and on the calendar. The countdown and the note explain what stays valid and which nights will become free. Confirm to take the new dates or keep the present ones to withdraw the proposal.
- **New reservation** (same1440.png). From Change dates choose **Reserve the next nights**. The first night begins on departure. A 104 stands alone above the other rooms. Select two nights starting six days after the original departure to see the unavailable line. The four Polish phone views are in phone.png.
- **Availability and holding** (checks.png). Replace the state on the dates address with `dates-slow`, `dates-unchecked` (retry succeeds), `dates-unavailable` or `dates-failed` (press Hold). With `dates-refused` the hold finds the room unavailable and the choice stays. With `long-names` the name wraps.
- **Other reservation states** (expired.png). On the first address use `dates-pending` for two unconfirmed periods, `dates-over` to choose again, or `dates-taken` to try to confirm. All offer keeping the current dates. For an inactive room replace the last three digits of the id with 010. Use `dates-inactive` for a disabled **Choose new dates** or `dates` for a disabled **Change dates**.

## Differences from the mockup

The existing five-week React Aria calendar opens on the week of today when the stay fits. It uses the reservation panel’s end marks and continuous hatching. A shared boundary can carry both an end mark and blue selection. The key uses sentence case to match the period labels. The proposal facts use the installed description list and wrap on phones. A successful confirmation or withdrawal appears in the panel. The unavailable expired proposal and failed check follow the written UX, including retry with the chosen days intact.
