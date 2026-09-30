<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Lista artykułów i test do wybranego

- **Plan**: context/changes/article-library-list/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2
- **Date**: 2026-09-30
- **Verdict**: APPROVED
- **Findings**: 0 critical, 0 warnings, 3 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | PASS |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Automatyczne kryteria uruchomione ponownie 2026-09-30: `dotnet build rewise.sln` (0 ostrzeżeń), `dotnet test rewise.sln` (129/129, w tym `BarrierGuardTests`), `npm test -- --watch=false` (132/132), `npm run lint`, `npm run build` — wszystkie PASS. Ręczne 1.4 i 2.5–2.8 potwierdzone przez autora.

Drift: każdy element „Changes Required” i każdy wymieniony przypadek testowy — MATCH; nic z „What We're NOT Doing” nie zostało zrobione. Dodatki w zakresie: test odrzuconej nawigacji w bibliotece, test „Continue test” przy otwartym post-add, CSS wiersza biblioteki.

## Findings

### F1 — „Ostatni ukończony test” na liście bez pasującego indeksu

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/ArticleEndpoints.cs:145
- **Detail**: Lista liczy per wiersz skorelowane podzapytania; wyszukanie ostatniego ukończonego testu nie ma indeksu (`test_sessions.article_id` ma tylko indeksy częściowe `completed_at IS NULL` / post-add), więc Postgres idzie przez `ix_test_sessions_account_id` + filtr. Szczegóły robią 6 sekwencyjnych zapytań. Przy skali jednego użytkownika pomijalne; plan (Performance Considerations) świadomie to odkłada.
- **Fix**: Nic teraz; jeśli S-05/S-06 mocno zwiększą liczbę testów — indeks `test_sessions(article_id, completed_at desc)` w osobnej migracji.
- **Decision**: ACCEPTED — zgodnie z planem (Performance Considerations), indeks dopiero gdy S-05/S-06 zwiększą liczbę testów

### F2 — `loadArticles` bez `takeUntilDestroyed`

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/src/app/library/library.ts:91
- **Detail**: `startTest` używa `takeUntilDestroyed`, a `loadArticles` (także przeładowanie po 404) nie — tak jak kod sprzed zmiany i wywołanie `/api/me`. Skutek to najwyżej zapis sygnału po zniszczeniu komponentu; żądanie ma timeout.
- **Fix**: Dodać `takeUntilDestroyed(this.destroyRef)` w `loadArticles` dla spójności ze `startTest`.
- **Decision**: FIXED — `takeUntilDestroyed(this.destroyRef)` w `loadArticles`

### F3 — `lastCompletedTest` (lista) i `lastTest` (szczegóły) znaczą co innego

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Architecture
- **Location**: Api/ArticleEndpoints.cs:18
- **Detail**: Lista wlicza test post-add, szczegóły go wykluczają. Zamierzone (decyzja planu) i opisane w komentarzach rekordów, typach TS, `rewise.http` i CLAUDE.md; `ArticleDetail` celowo pomija `lastCompletedTest`.
- **Fix**: Bez zmian w kodzie; zachować komentarze.
- **Decision**: ACCEPTED — zamierzona decyzja planu, udokumentowana
