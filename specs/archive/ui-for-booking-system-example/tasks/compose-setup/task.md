# Start everything with Docker Compose

One command starts the UI, the three services, the identity host, the database and the mailbox (AC15, U3).

## Scope

- `compose.yaml` and the images of the UI and the .NET hosts in `examples/BookingSystem`, as in "Docker Compose" of `backend.md`: one network for the four .NET hosts, ports on `127.0.0.1` only, a volume for the
  database, a health check in every container.
- The web server of the UI: static files, `config.json`, and requests passed on by path. Only the paths in the picture; every other `/api/…` is 404, also `/api/messages`.
- `demo/prepare-compose.mjs`: exports the development certificate and writes `.env` with random passwords and client secrets, once. Git ignores both.
- CI: the image of the UI and `nginx -t` in the job `web`.
- `README.md` of the example and `development.local-setup`: the commands, addresses and containers; that Aspire and Compose use the same ports; that a new `.env` needs an empty volume.
- The place of the UI in the Compose setup may still show made-up data; connecting it is not part of this Task.

**What must be right**

- A service can be stopped and started again without restarting the UI. While it is stopped, the UI gets 502 at once; an action may take up to 20 seconds.
- Aspire, `examples/IamConsole` and the settings files they share stay as they work today (C8). The connection strings with `Persist Security Info=True` are in Compose only.
- No secret is committed (C7).

## Verification

- `nginx -t` in the image, and `docker compose config`
- **From a clean checkout and an empty volume:** the documented commands, until every container is healthy. Then the demo script, signing in at `http://localhost:7209` as `rafal`, stopping and starting each of the
  three services, `docker compose down` and `up` with the data kept. Record what you saw.
- The Aspire setup `microservices` still starts and becomes healthy
- `nevo-specflow docs check`
- Without Docker this Task cannot be finished: ask for it instead of reporting success.

Tried before with a throwaway copy, without a UI ("What was tried"). Not tried yet: signing in with the client `booking`, and the health checks.
