<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: poziomy i przyczyny w logach porażek generowania pytań

- **Plan**: context/changes/generation-failure-logging/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-10-06
- **Verdict**: APPROVED
- **Findings**: 0 critical, 3 warnings, 4 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Kryteria automatyczne uruchomione ponownie na `ab735fc`:
- build: 0 ostrzeżeń;
- `dotnet test rewise.sln`: 272/272;
- `OpenAiQuestionGeneratorTests` + `GenerationLoggingTests`: 39/39;
- `grep Log` w generatorze: 0 trafień;
- Warning/Error w procesorze zgodnie z planem;
- log prób: `invalid_api_key` ×1, „Expected 5-10 questions, got 0” ×2.

Kryteria ręczne 1.4, 2.5 i 3.4 zostały potwierdzone przez autora w rozmowie, a 3.4 jest poparte tabelą przed/po z `probe/out/api.log`.

Dodatkowy plik w diffie: raport audytu w commicie p1. Autor dołączył go świadomie.

## Findings

### F1 — Catch-all workera loguje pełny obiekt wyjątku

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Generation/GenerationWorker.cs:29
- **Detail**: `logger.LogError(ex, "Generation job failed unexpectedly")` wypisuje `ex.ToString()`, czyli komunikaty całego łańcucha wyjątków wewnętrznych. Trafia tu wszystko, co ucieknie z `ProcessNextAsync`, głównie błędy bazy z `TrySaveAsync`. Kłóci się to z zasadą wprowadzoną tą zmianą („komunikatów wewnętrznych nie logujemy”), choć dziś ryzyko jest niskie, bo Npgsql domyślnie ukrywa `Detail`. Linia nie ma też `EventId`. Plik był świadomie poza zakresem (G5).
- **Fix A ⭐ Recommended**: Dopisać do follow-upu G5 (worker): przenieść `DescribeTypes`/`DescribeStack` w miejsce wspólne, a linię workera zalogować przez nie z własnym `EventId`.
  - Strength: Zamyka niespójność tam, gdzie i tak planowana jest praca nad workerem (scope z ArticleId, backoff).
  - Tradeoff: Do czasu tej zmiany niespójność zostaje w kodzie.
  - Confidence: HIGH — G5 z audytu dotyczy dokładnie tej linii.
  - Blind spot: Nie sprawdzono, czy któryś wyjątek EF/Npgsql w praktyce niesie dane wiersza w `Message`.
- **Fix B**: Poprawić teraz, w tej zmianie.
  - Strength: Zasada obowiązuje w całym `Generation/` od razu.
  - Tradeoff: Wychodzi poza „What We're NOT Doing”; przy błędach bazy traci się komunikat (np. nazwę constraintu), który bywa jedyną wskazówką.
  - Confidence: MED — wybór między prywatnością a diagnozą błędów bazy wymaga decyzji.
  - Blind spot: Wpływ na diagnozę awarii bazy.
- **Decision**: DEFERRED via Fix A — zapisane w `follow-ups/review-fixes.md` (razem z G5)

### F2 — Wielowierszowy stos w szablonie zdarzenia 2003

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Generation/GenerationProcessor.cs:99-101
- **Detail**: Szablon ma literalne `\n` przed `{StackTrace}`, a `DescribeStack` łączy ramki przez `Environment.NewLine`, więc znaki końca linii są mieszane. Przy prostym formatterze konsoli (brak `AddJsonConsole`) Log Analytics zapisze każdą linię jako osobny wiersz i tylko pierwszy będzie miał id zdarzenia. Lokalnie i w testach to nie przeszkadza.
- **Fix A ⭐ Recommended**: Usunąć `{StackTrace}` z tekstu szablonu i zostawić go tylko jako pole stanu. Dopisać do deploy-plan (F-01) konsolę JSON w Production.
  - Strength: Jedna linia na zdarzenie przy każdym formatterze; stos zostaje w danych strukturalnych.
  - Tradeoff: Przy prostym formatterze stos nie będzie widoczny w konsoli, dopóki nie wejdzie JSON.
  - Confidence: MED — zależy od tego, jak platforma zbiera stdout (założenie z audytu).
  - Blind spot: Zachowanie Log Analytics przy wielowierszowym wpisie nie było obserwowane.
- **Fix B**: Zostawić i rozwiązać całościowo w F-01 (`AddJsonConsole`), dopisując to do deploy-plan.
  - Strength: Zero zmian kodu teraz; JSON rozwiązuje problem dla wszystkich linii, także Kestrela.
  - Tradeoff: Do F-01 lokalne logi pozostają wielowierszowe (dziś bez skutków).
  - Confidence: HIGH — standardowe rozwiązanie w .NET.
  - Blind spot: Ktoś musi o tym pamiętać przy F-01.
- **Decision**: FIXED via Fix A — `LogUnexpectedException` loguje jedną linię tekstu, a `StackTrace` trafia tylko do stanu; asercja `DoesNotContain('\n')` w teście (celowe zepsucie dało czerwony test); punkt „Logi jako JSON w Production” w banerze deploy-plan

### F3 — Test wycieku nie sprawdza `entry.Exception`

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/GenerationLoggingTests.cs:191-198
- **Detail**: `AssertNoLeak` sprawdza komunikat i pola stanu, ale nie obiekt wyjątku przekazany do loggera. `Exception == null` jest sprawdzane tylko dla zdarzenia 2003. Gdyby ktoś przekazał `ex` do `GenerationFailed`/`GenerationRequeued`, formatter wypisałby komunikaty wewnętrzne, a testy przeszłyby.
- **Fix**: W `AssertNoLeak` dodać `Assert.Null(entry.Exception)` dla każdego wpisu z `rewise.Generation`.
- **Decision**: FIXED — `Assert.Null(entry.Exception)` w `AssertNoLeak` (celowe zepsucie: wyjątek przekazany do `GenerationFailed` dał czerwone testy)

### F4 — Podwójna interpunkcja „….; now X”

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: Generation/GenerationProcessor.cs:199
- **Detail**: Przyczyny z wyjątków kończą się kropką, a szablon dokleja `; now {Status}`. Powstaje np. `…invalid_request_error).; now Failed`. Przyczyny procesora („unexpected X”) kropki nie mają, więc format jest niespójny.
- **Fix**: Zmienić szablon na `"Article {ArticleId} generation failed ({Category}, attempt {Attempt}), now {Status}: {Reason}"`.
- **Decision**: FIXED — szablon i kolejność argumentów zmienione; `GenerationLoggingTests` 5/5

### F5 — Odmowa modelu raportowana jako „finished with Stop”

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Generation/OpenAiQuestionGenerator.cs:146-149
- **Detail**: Gdy `Refusal is not null` przy `FinishReason == Stop`, komunikat brzmi „OpenAI finished with Stop.”. Ten tekst jest teraz logowaną przyczyną i wprowadza w błąd.
- **Fix**: Osobny komunikat „OpenAI refused the request.” dla `Refusal is not null` (bez treści odmowy) oraz test.
- **Decision**: FIXED — odmowa sprawdzana przed `FinishReason`, komunikat „OpenAI refused the request.”; dokładne komunikaty dla odmowy i `Length` sprawdzane w testach (34/34)

### F6 — Nieaktualny komentarz przy teście timeoutu

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs:168-169
- **Detail**: Komentarz mówi, że sprawdzana jest tylko kategoria, a test sprawdza dokładny komunikat „OpenAI call timed out after 1 s.”.
- **Fix**: Zaktualizować komentarz: SDK zgłasza timeout jako `OperationCanceledException`, a test sprawdza kategorię i komunikat z limitem.
- **Decision**: FIXED — komentarz zaktualizowany

### F7 — Trzecia kopia pomocników seedowania w testach generowania

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/GenerationLoggingTests.cs (DrainAsync, CreateAccountAsync, SeedArticleAsync)
- **Detail**: Pomocniki są skopiowane z `GenerationFailurePathTests`. To zgodne z tym, jak działają klasy siostrzane, ale to już trzecia kopia.
- **Fix**: Przy następnej zmianie testów generowania przenieść je do `ApiFactory`, obok `SeedArticleAsync`.
- **Decision**: FIXED — `ApiFactory.CreateAccountRowAsync`, `SeedGenerationJobAsync` i `DrainGenerationQueueAsync`; w `GenerationProcessorTests`, `GenerationFailurePathTests` i `GenerationLoggingTests` zostały jednolinijkowe delegacje (własna treść i zegar), wywołania bez zmian; `dotnet test` 272/272

## Triage summary

- Fixed: F2 (Fix A), F3, F4, F5, F6, F7
- Deferred: F1 (Fix A → `follow-ups/review-fixes.md`, razem z G5)
