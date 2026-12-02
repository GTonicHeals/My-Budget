# Backend ported from an earlier private application

The frontend was first built against a private, closed-source ASP.NET Core backend that also contained unrelated features. Instead of rewriting the API from scratch, we port its money features (budgeting, savings goals, debts, sharing and their tests) into `server/` here, slice by slice, and strip everything else. The ported behaviour has already been through real use, and a rewrite would only rediscover the same edge cases. From the port on, this repository is the source of truth for the money features, and the private copy is frozen.

## Consequences

- The schema starts with one fresh EF Core migration. Data from the private application can't be opened directly: moving it over would be a separate, deliberate migration.
- The frontend's existing `/api` contract (paths, JSON shapes, error bodies) is fixed. The server conforms to it, not the other way round.
- Every ported file is checked for personal details before it is committed, because this repository is public.
