# My Budget

A phone-first personal budgeting web app: monthly category budgets, transactions, savings goals,
debts and accounts, with shared household budgets.

<p>
  <img src="docs/screenshots/home.png" alt="Home: left to spend, where income flowed, spending by month" width="200">
  <img src="docs/screenshots/budgets.png" alt="Budgets: monthly plan with spend against each category's budget" width="200">
  <img src="docs/screenshots/activity.png" alt="Activity: transactions grouped by day" width="200">
  <img src="docs/screenshots/goals.png" alt="Goals: savings goals with progress toward each target" width="200">
</p>

<p>
  <img src="docs/screenshots/home-dark.png" alt="Home in dark mode" width="200">
  <img src="docs/screenshots/budgets-dark.png" alt="Budgets in dark mode" width="200">
  <img src="docs/screenshots/activity-dark.png" alt="Activity in dark mode" width="200">
  <img src="docs/screenshots/goals-dark.png" alt="Goals in dark mode" width="200">
</p>

<sub>Light and dark themes. Sample data from <code>scripts/seed-demo.js</code>; every name and amount is made up.</sub>

Built with React 19, TypeScript, Vite, React Router, TanStack Query and Radix UI. Tested with
Vitest, Testing Library and MSW.

## The server

`server/` is an ASP.NET Core (.NET 10) backend for the client: a JSON API under `/api` (cookie auth plus
an antiforgery `X-CSRF-TOKEN` header on every write), server-rendered sign-in and account pages under
`/Account`, and the built client served at `/money/`. Data lives in a SQLite file; migrations are applied
at startup. The test suite mocks the API with MSW on the client side and uses real SQLite on the server side.

### Run with Docker

```sh
docker compose up
```

Then open <http://localhost:8080/>, register an account and sign in. The compose file maps port 8080 and
keeps `App_Data/` on a named volume (`mybudget-data`).

The container speaks plain HTTP, so `docker-compose.yml` sets `Cookies__RequireHttps=false`; without it the
browser would drop the Secure-only sign-in cookies. For a real deployment put a TLS reverse proxy in front,
remove that setting (cookies are Secure by default outside development) and make the proxy send
`X-Forwarded-Proto` (and `X-Forwarded-For`); the app honours those headers and trusts any sender, so it must
only be reachable through the proxy. Without `X-Forwarded-Proto: https` the sign-in pages fail over plain HTTP.

### Run for development

```sh
dotnet run --project server/MyBudget.Api --launch-profile https   # API on https://localhost:7136
npm run dev                                                        # Vite dev server, proxies /api and /Account
```

### Email (SMTP)

Email is optional. Configure it with the `Email:Smtp:*` settings (environment variables use `__`, e.g.
`Email__Smtp__Host`): `Host`, `Port` (587), `UseStartTls` (true), `Username`, `Password`, `FromAddress`,
`FromName`.

With a `Host` set, new accounts must confirm their email before signing in, and password reset emails are
sent. **Without SMTP no email is sent at all**: accounts need no confirmation, and "forgot password" does
nothing, so a forgotten password cannot be reset. Configure SMTP if more than one person will use it.

### Backup

`App_Data/` holds the SQLite database **and** the Data Protection keys (`App_Data/keys`). Back up both
together: without the keys, existing sign-in cookies and tokens stop working. On Linux (including the
container) the keys are stored unencrypted on disk, so protect the volume's access accordingly.
Losing `App_Data/keys` makes every vault entry permanently unreadable.
On Windows the keys are also protected with DPAPI, so restoring `App_Data` on a different machine or user account permanently locks every vault entry.

## Getting started

Requires Node 22+.

```sh
npm ci
npm run dev        # Vite dev server; proxies /api and /Account to https://localhost:7136
```

The app is served under the `/money/` base path.

## Scripts

| Command             | What it does                                   |
| ------------------- | ---------------------------------------------- |
| `npm run dev`       | Start the dev server                           |
| `npm run typecheck` | Type-check the project                         |
| `npm run build`     | Type-check and build the production bundle to `dist/` |
| `npm test`          | Run the Vitest suite once                      |

## CI

GitHub Actions (`.github/workflows/ci.yml`) runs typecheck, build and tests on every push and pull
request to `master`, and uploads the built `dist/` from pushes as a workflow artifact.

## License

[MIT](LICENSE)
