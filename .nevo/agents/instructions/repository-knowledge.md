### Using repository documentation

Load required document IDs first with `nevo-specflow docs get --content <id...>`.

When working beyond the required baseline, discover relevant NEvo architecture, package, and engineering docs before making assumptions:

```bash
nevo-specflow docs find messaging transactions persistence
nevo-specflow docs search "how does inbox outbox interact with transactions"
```

Prefer authoritative documentation under `docs/` over guesswork. If code contradicts documented architecture, report the conflict explicitly instead of silently choosing one side.
