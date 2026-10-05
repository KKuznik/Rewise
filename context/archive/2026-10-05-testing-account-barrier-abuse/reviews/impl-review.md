<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Bariera kont i nadużycia

- **Plan**: context/changes/testing-account-barrier-abuse/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3, 4
- **Date**: 2026-10-05
- **Verdict**: APPROVED
- **Findings**: 0 critical, 2 warnings, 2 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | WARNING |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Weryfikacja przy przeglądzie: `dotnet build rewise.sln` 0 ostrzeżeń; `dotnet test rewise.sln` 225/225; `DailyLimitConcurrencyTests|ApiRouteRegistryTests` 3 przebiegi po 17/17. Wszystkie kontrakty planu trzymają: migawka porównuje kolumny + `xmin`, gałęzie 429 nic nie zapisują, blokada w `RetryAsync` stoi po 404/409 i przed COUNT, konflikt `xmin` robi rollback, SQL blokady jest sparametryzowany i oznaczony.

## Findings

### F1 — Rejestr nie sprawdza rodzaju trasy względem jej metadanych

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/ApiRouteRegistryTests.cs:76-101
- **Detail**: Detektor porównuje zbiory (metoda, wzorzec), ale nie `RouteKind` z endpointem. Przypadkowe `.AllowAnonymous()` na istniejącej trasie (albo wpis `CallerScoped` dla trasy anonimowej) przechodzi zielono — dokładnie pułapka z CLAUDE.md („`IAllowAnonymous` wins over `RequireAuthorization()`”). Sonda tego nie łapie: na trasie anonimowej `CurrentAccountFilter` nie ustawia konta, filtr zapytań zwraca zero wierszy, więc B nadal dostaje 404, a migawka A się nie zmienia.
- **Fix**: W detektorze dla każdego zamapowanego endpointu `/api` sprawdzić `(Metadata.GetMetadata<IAllowAnonymous>() is not null) == (kind == RouteKind.Anonymous)`.
- **Decision**: FIXED — asercja `IAllowAnonymous` ↔ `RouteKind.Anonymous` w detektorze; break-check `.AllowAnonymous()` na `GET /api/me` → czerwony

### F2 — Odstępstwa od planu zapisane tylko w commitach

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Scope Discipline
- **Location**: context/changes/testing-account-barrier-abuse/plan.md:41,94,134,316
- **Detail**: plan.md nadal mówi o 13 trasach (jest 15 — zapisane tylko w test-plan §6.7 i commicie p1). Nieodnotowane w planie: faza 3 zrobiona w kontekście (nie przez subagenta), edycje `CLAUDE.md` poza dwoma planowanymi bulletami („two writers”, lista testów w „Repository state”), §6.4a zamiast przenumerowania. Kod jest zgodny z intencją; luka dotyczy tylko śladu decyzji przed archiwizacją.
- **Fix**: Dopisać w plan.md krótką sekcję „Odstępstwa przy implementacji” (bez zmiany bloków faz i tytułów Progress).
- **Decision**: FIXED — sekcja „Odstępstwa przy implementacji” w plan.md

### F3 — Brak testu równoległych ponowień tego samego artykułu

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: tests/rewise.Tests/DailyLimitConcurrencyTests.cs
- **Detail**: Testy pokrywają ponowienia różnych artykułów. Ponowienia jednego artykułu chroni `xmin` (drugi dostaje 409 i nie zużywa limitu), ale żaden test tego nie przypina.
- **Fix**: Dodać przypadek: N równoległych `retry` jednego artykułu `Failed` → dokładnie 1 × 202, reszta 409, jeden nowy wiersz `generation_requests`.
- **Decision**: FIXED — `Parallel_retries_of_one_article_accept_exactly_one_and_log_one_request`; break-check bez `IsRowVersion` → czerwony

### F4 — Czekanie na blokadę bez `lock_timeout`; połączenie na każde czekające żądanie

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/ArticleEndpoints.cs:388-406
- **Detail**: Czekające żądanie trzyma połączenie z puli (domyślnie 100) i jest ograniczone tylko `CommandTimeout` (30 s → 500). Blokada trwa milisekundy, więc dla MVP bez znaczenia; >100 równoległych żądań jednego konta mogłoby chwilowo wyczerpać pulę — kolejny argument za limitem per IP w F-01.
- **Fix**: Dopisać to jako argument przy „Rate limiting per IP” w banerze `context/deployment/deploy-plan.md` (F-01); kodu nie zmieniać.
- **Decision**: FIXED — argument dopisany przy „Rate limiting per IP” w banerze `context/deployment/deploy-plan.md`; kod bez zmian
