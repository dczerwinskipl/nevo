# IAM with its admin console in Docker

An identity host with the login pages, the [admin console](../../web/iam/README.md) as a separate application, and a mailbox for the
messages IAM sends. The data stays in a SQLite file in a volume.

## Running it

```bash
dotnet dev-certs https -ep ./cert/localhost.pfx -p localhost   # once
docker compose up --build -d
node demo/demo-data.mjs                                        # once: four example applications, eight users with roles, MFA and history
```

| Address | What |
| --- | --- |
| <http://localhost:5190> | the console; sign in as `admin` / `Admin123` |
| <https://localhost:7443> | IAM. It also serves the console itself, at `/admin` |
| <http://localhost:8025> | the mailbox with the invitations and password links ([Mailpit](https://mailpit.axllent.org)); nothing leaves this computer |

The [Aspire example](../../docs/usage/example-app-walkthrough.md#the-admin-console) runs the console with its own identity host.

Without Docker: `npm ci && npm run build` in `web/iam`, then
`ASPNETCORE_ENVIRONMENT=Development dotnet run --project NEvo.IamConsole.Host` here.

The host has a weaker password policy than IAM's default (`PasswordPolicy` in its `appsettings.json`), and five wrong passwords lock an
account for a day. A restart unlocks `admin`.

## The console image with another IAM

The image of the console (`--target admin`) takes two variables when the container starts. Its web server answers them in `config.json`,
so the built files are the same for every IAM.

| Variable | Default | What |
| --- | --- | --- |
| `IAM_URL` | `https://$host:7443` | the public address of IAM; `$host` is the name the console was opened with |
| `IAM_API_PATH` | `/iam` | where that IAM has the management API, for example `/api/iam`; its `MapNevoIam` and `MapNevoIamIdentity` must have this same prefix |

The console sends every management request below `IAM_URL` and `IAM_API_PATH`, its request for the signed-in user (`/me`) included, which
`MapNevoIamIdentity` maps below that prefix. The addresses for signing in (`/connect/…`, `/Account/…`) do not depend on it. The host of this
example has the API at `/iam`, so `compose.yaml` sets neither variable.

## What is here

| Path | What |
| --- | --- |
| `NEvo.IamConsole.Host` | the standalone identity host. `Authorization/` has the example permissions and `ExampleApplication.cs` the roles made of them; `ExampleSetup.cs`, `PasswordMail.cs`, `PublicAddress.cs` and `PlainHttpRedirect.cs` make trying it easier without depending on any other example |
| `docker` | the web server of the console image, and the certificate for another address |
| `demo` | example data, and `mailbox.mjs`, which reads a link from the mailbox for scripts and end-to-end tests |

## On a phone or another computer

`compose.network.yaml` adds one more address; its header says what to put into `.env`. Signing in needs https on every address other than
localhost, so `docker/network-cert.sh` makes a certificate and the browser warns about it once for the console and once for IAM. With
Tailscale:

```bash
tailscale serve --bg --tcp 5190 tcp://127.0.0.1:5191       # console, https://<address>:5190
tailscale serve --bg --tcp 7443 tcp://127.0.0.1:7443       # IAM
tailscale serve --bg --tcp 8025 tcp://127.0.0.1:8025       # mailbox, http://<address>:8025
for port in 5190 7443 8025; do tailscale serve --tcp=$port off; done
```

Every device in the private network can then try the default password; `ADMIN_PASSWORD` in `.env` sets another one.
