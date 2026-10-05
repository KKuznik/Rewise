# Lessons Learned

> Append-only register of recurring rules and patterns. Re-read at start by /10x-frame, /10x-research, /10x-plan, /10x-plan-review, /10x-implement, /10x-impl-review.

## Bypassing the account barrier needs a written justification

- **Context:** Data/RewiseDbContext.cs (EnforceAccountBarrier, global query filter on IAccountOwned) — impl-review S-01, F1
- **Problem:** The write barrier runs only in SaveChanges for tracked entities, the read barrier only through the global query filter. ExecuteUpdate/ExecuteDelete skip SaveChanges (SetProperty(x => x.AccountId, …) moves rows into another account), ExecuteSql*/FromSql*/SqlQuery* skip both, IgnoreQueryFilters() removes the read side. None of them fails loudly.
- **Rule:** In app code, never use IgnoreQueryFilters, raw SQL or an ExecuteUpdate that sets AccountId on owned data without a `// barrier-exception: <why>` comment on the same line or the line above; tests/rewise.Tests/BarrierGuardTests.cs enforces it. Prefer tracked-entity SaveChanges for owned writes.
- **Applies to:** Every slice that adds or queries an IAccountOwned entity (S-02 onward), and any reviewer of such changes.

## An invariant checked by an application-side read races under Read Committed

- **Context:** Api/ArticleEndpoints.cs (daily generation limit in CreateAsync/RetryAsync) — testing-account-barrier-abuse, phases 2–3 (9e99152, a71c7de)
- **Problem:** The limit was COUNT then INSERT in two statements. Under Postgres's default Read Committed, parallel requests of one account all counted before any of them committed: 10 parallel adds at L − 1 were all accepted, 25 from zero gave 24–25. Sequential tests were green, and wrapping the two statements in a transaction alone does not help — a break-check that kept the transaction but dropped the lock turned every concurrency test red.
- **Rule:** An invariant over existing rows (a limit, "only one of", "at most N") is decided by the database — a unique or partial unique index, as for open tests and sessions — or by a lock taken before the read in the same transaction (per-account `pg_advisory_xact_lock`, as in `BeginLimitTransactionAsync`). Prove it with a parallel test: requests built first, released by one start gate, exact counts asserted with a status histogram (pattern: tests/rewise.Tests/DailyLimitConcurrencyTests.cs).
- **Applies to:** Any endpoint or job that checks a count or an existence before writing, and any reviewer of such changes.
