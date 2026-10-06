# Follow-upy z przeglądu implementacji

Źródło: `reviews/impl-review.md` (2026-10-06).

## F1 — linia catch-all workera według zasady „typy i stos, bez komunikatów” (razem z G5 z audytu)

- **Gdzie**: `Generation/GenerationWorker.cs:29`, `logger.LogError(ex, "Generation job failed unexpectedly")`.
- **Co**: przenieść `DescribeTypes`/`DescribeStack` z `GenerationProcessor` w miejsce wspólne (np. `GenerationLogEvents`). Linię workera zalogować przez nie, bez przekazywania `ex`, i z własnym `EventId` (np. 2006). Przy okazji zrobić to, czego dotyczy G5: zakres (scope) z ArticleId/AccountId/etapem oraz backoff przy powtarzającej się awarii bazy.
- **Decyzja do podjęcia w tej zmianie**: przy błędach bazy komunikat (np. nazwa constraintu) bywa jedyną wskazówką. Trzeba rozstrzygnąć, czy dopuścić `PostgresException.SqlState`/`ConstraintName` jako pola bezpieczne.
