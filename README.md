# My Budget

A phone-first personal budgeting web app: monthly category budgets, transactions, savings goals,
debts and accounts, with shared household budgets.

Built with React 19, TypeScript, Vite, React Router, TanStack Query and Radix UI. Tested with
Vitest, Testing Library and MSW.

> **Frontend only.** This repo is the web client. It talks to a private ASP.NET Core JSON API
> (`/api`, cookie auth + antiforgery `X-CSRF-TOKEN` header) that is not included here, so the
> app needs that backend to do anything beyond the login redirect. The test suite mocks the API
> with MSW and runs without it.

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
