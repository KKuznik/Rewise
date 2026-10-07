<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Kontrakt frontend↔API i macierz stanów biblioteki

- **Plan**: context/changes/testing-api-contract-library/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-10-03
- **Verdict**: APPROVED
- **Findings**: 0 critical, 1 warning, 6 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Bramki powtórzone podczas przeglądu:

- `dotnet build`: 0 ostrzeżeń.
- `dotnet test`: 203/203.
- `ContractFixtureTests` bez flagi: 5/5, fikstury bez zmian.
- `npm test`: 253/253.
- `npm run lint`: czysto.
- `npm run build`: OK.

Ręczne kroki 1.5, 2.4 i 3.4 mają dowód w sesji: wykonane celowe zepsucia, potem przywrócenie. Krok 3.5 potwierdził autor.

## Findings

### F1 — Oczekiwane daty w specach zależą od strefy czasowej

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: web/src/app/library/library.matrix.spec.ts:33, web/src/app/article/article.contract.spec.ts:146
- **Detail**:
  - Fikstury mają czasy 08:10 UTC, a `| date` formatuje je w lokalnej strefie maszyny.
  - Literały „Oct 9/10/7, 2026” są poprawne tylko w strefach od UTC-8 do UTC+14. W UTC-9 i dalej na zachód spec pada.
  - `article.contract.spec.ts` nie ma komentarza o tym ograniczeniu.
  - Strefy nic nie przypina. Istniejący `library.spec.ts` ma to samo ograniczenie.
- **Fix A ⭐ Recommended**: Przypiąć `TZ=UTC` dla przebiegu testów, przez plik `setupFiles` w opcjach targetu `test` w `angular.json` albo zmienną w skrypcie `test`.
  - Strength: Jedno miejsce, chroni wszystkie spece z datami (także istniejące), bez regeneracji fikstur.
  - Tradeoff: Ustawienie `process.env.TZ` musi zadziałać przed pierwszym użyciem `Date`/`Intl` w procesie workera Vitest; skrypt npm z env wymaga składni działającej na Windows.
  - Confidence: MED — Node honoruje dynamiczną zmianę `TZ` od v13, ale nie sprawdzono tego z builderem `@angular/build:unit-test`.
  - Blind spot: Nie wiadomo, czy builder przekazuje `setupFiles` przed inicjalizacją ICU w workerach.
- **Fix B**: Przesunąć czasy seedów na ok. 12:00 UTC, zregenerować fikstury i dopisać komentarz w `article.contract.spec.ts`.
  - Strength: Bez zmian konfiguracji; zakres poprawnych stref UTC-11…UTC+11.
  - Tradeoff: Nadal zależy od strefy (NZ +12/+13 padnie), a oprócz tego wymaga regeneracji fikstur i aktualizacji literałów.
  - Confidence: HIGH — czysta arytmetyka stref.
  - Blind spot: None significant.
- **Decision**: FIXED via Fix A — `web/src/testing/timezone.setup.ts` ustawia `process.env['TZ'] = 'UTC'`, podpięty przez `setupFiles` w `angular.json`. Zweryfikowane: z ustawionym `Pacific/Honolulu` padały 4 testy w 2 plikach; z `UTC` przechodzą wszystkie (253/253). Komentarz w `library.matrix.spec.ts:33` zaktualizowany.

### F2 — Tryb regeneracji przechodzi po cichu

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/ContractFixture.cs:41-46
- **Detail**: Z `UPDATE_CONTRACT_FIXTURES=1` test zapisuje plik i jest zielony. Gdyby zmienna została w profilu powłoki albo w CI, kontrola kontraktu przestaje działać bez sygnału.
- **Fix**: Dopisać w CLAUDE.md (bullet „Contract fixtures”), że zmiennej nigdy nie ustawia się na stałe ani w CI.
- **Decision**: FIXED — CLAUDE.md, bullet „Contract fixtures”: zmiennej nie zostawia się w profilu powłoki ani w CI.

### F3 — Zepsuty komentarz o formacie dat

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/ContractFixture.cs:19
- **Detail**: Komentarz brzmi `Readable dates ("+00:00", not "+00:00")`, czyli obie strony są identyczne. Zaginęła postać escapowana `\u002B00:00`.
- **Fix**: Zmienić na `not "\u002B00:00"`.
- **Decision**: FIXED — komentarz poprawiony na `\u002B00:00` (ten sam błąd mógł powstać przy pierwszym zapisie: narzędzie zamieniło escape na `+`).

### F4 — Mieszane końce linii fikstur w drzewie roboczym

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/testing/contract/*.json
- **Detail**:
  - `core.autocrlf=true` i brak `.gitattributes`. Indeks ma LF, a drzewo robocze jest mieszane (3×CRLF, 2×LF).
  - Porównanie jest semantyczne, więc testy są odporne.
  - Skutek jest tylko kosmetyczny: churn końców linii przy regeneracji.
- **Fix**: Dodać `.gitattributes` z `web/src/testing/contract/*.json text eol=lf`.
- **Decision**: FIXED — nowy `.gitattributes`: `web/src/testing/contract/*.json text eol=lf`.

### F5 — `contract.ts` sprawdzany typami w buildzie aplikacji

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Architecture
- **Location**: web/tsconfig.app.json (include `src/**/*.ts`)
- **Detail**:
  - `contract.ts` i jego importy JSON są sprawdzane przez `npm run build`, ale nie trafiają do bundla.
  - Zmiana typów frontendu bez aktualizacji `Shape<T>` łamie build produkcyjny, nie tylko testy. To zamierzone przez plan, ale wiąże build aplikacji z kodem testowym.
- **Fix**: Dodać `"src/testing/**"` do `exclude` w `tsconfig.app.json`. Spece nadal sprawdzają plik przez import.
- **Decision**: FIXED — `"src/testing/**"` w `exclude` w `web/tsconfig.app.json`; `npm run build` przechodzi.

### F6 — Seed przez statyczną `ConditionalWeakTable`

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/ContractFixtureTests.cs:82,131
- **Detail**:
  - Seed raz na `ApiFactory` jest poprawny: testy tylko czytają, a klasa ma własny kontener.
  - Mechanizm jest jednak nietypowy wobec reszty klas testów, które seedują per test.
  - Błąd seedu cache'uje się na wszystkie 5 testów, co jest akceptowalne.
- **Fix**: Zastąpić `IAsyncLifetime` na klasie testów (seed w `InitializeAsync`).
- **Decision**: DISMISSED — proponowana poprawka była błędna: xUnit tworzy instancję klasy per test, więc `IAsyncLifetime` seedowałby 5 razy do wspólnego kontenera i kolidował na stałych Id. `ConditionalWeakTable` zostaje (poprawny, skomentowany, wyizolowany); alternatywa wymagałaby odpieczętowania `ApiFactory`.

### F7 — `sessionShortage()` zwraca `Record<string, unknown>`, nie `unknown`

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: web/src/testing/contract.ts:225
- **Detail**: Drobny dryf względem planu, wymuszony typem parametru `HttpTestingController.flush`. Ciało jest nadal surowe i sprawdzone strażnikiem. Nieszkodliwe.
- **Fix**: Bez zmian w kodzie; przyjąć jako udokumentowaną adaptację.
- **Decision**: ACCEPTED — przyjęta adaptacja, bez zmian w kodzie.
