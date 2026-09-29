# Lessons Learned

> Append-only register of recurring rules and patterns. Re-read at start by /10x-frame, /10x-research, /10x-plan, /10x-plan-review, /10x-implement, /10x-impl-review.

## Bypassing the account barrier needs a written justification

- **Context:** Data/RewiseDbContext.cs (EnforceAccountBarrier, global query filter on IAccountOwned) — impl-review S-01, F1
- **Problem:** The write barrier runs only in SaveChanges for tracked entities, the read barrier only through the global query filter. ExecuteUpdate/ExecuteDelete skip SaveChanges (SetProperty(x => x.AccountId, …) moves rows into another account), ExecuteSql*/FromSql*/SqlQuery* skip both, IgnoreQueryFilters() removes the read side. None of them fails loudly.
- **Rule:** In app code, never use IgnoreQueryFilters, raw SQL or an ExecuteUpdate that sets AccountId on owned data without a `// barrier-exception: <why>` comment on the same line or the line above; tests/rewise.Tests/BarrierGuardTests.cs enforces it. Prefer tracked-entity SaveChanges for owned writes.
- **Applies to:** Every slice that adds or queries an IAccountOwned entity (S-02 onward), and any reviewer of such changes.
