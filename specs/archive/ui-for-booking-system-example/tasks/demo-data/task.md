# Prepare demo data the screens can show

The demo has no reservation, no name of a hotel and no user with several hotels. AC16 and AC9 need them.

## Scope

- User `anna`: `reception` in A, `hotel-manager` in B and in the third hotel `…00000c`, which gets no name and no rooms. In the settings of the three services and in the demo script. In the monolith the script
  assigns both roles; its check "has this role already" must work for a user with two roles and for a role in two hotels.
- The script names hotel A as `maria` and hotel B as `ewa`. `hotel.already-added` is fine, and a name that somebody changed stays.
- Reservations in the coming weeks as `rafal`: one waiting, one confirmed, one confirmed with a proposal, one cancelled. The script asks R5 first and makes only what is missing.
- The addresses are those of Aspire; Compose will use the same ones.
- `development.local-setup` and the user table of the walkthrough: `anna`, hotels, reservations.

**What must be right**

- The script can be run again in both setups. When the time of the waiting reservation has run out, the second run adds a new waiting one and nothing else.
- With `claims-roles` (`ROOMS_TOKEN`) the script does as much as today and says what it leaves out.
- No past stays: the domain refuses them.

## Verification

- `dotnet build` and `dotnet test` from the root
- **With Docker:** start both Aspire setups (`monolith`, `microservices`), run the script twice in each, and record what R4 and R5 answer afterwards. `anna` must have
  the rights above in both setups without anything assigned by hand.
- `nevo-specflow docs check`
- Without Docker this Task cannot be finished: ask for it instead of reporting success.
