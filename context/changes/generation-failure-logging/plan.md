# Plan: poziomy i przyczyny w logach porażek generowania pytań

## Overview

Porażki generowania pytań (FR-007) dziś nigdy nie dochodzą w logu do poziomu Error i tracą przyczynę. W efekcie martwy klucz OpenAI może wyłączyć generowanie na stałe, a w logach będą wyłącznie ostrzeżenia bez powodu.

Po zmianie:

- każda porażka daje **jedną** linię w procesorze, z id artykułu, kategorią, próbą i przyczyną;
- końcowe `Failed` jest logowane jako Error, ponowienie jako Warning;
- bug w generatorze jest logowany jako Error z typami wyjątków i stosem, ale bez komunikatów.

Gwarancja prywatności zostaje: do logów nie trafia treść artykułu, odpowiedź modelu ani klucz.

Źródło: ustalenia G1, G2, G3 i G6 (oraz G8 przy okazji) z `context/audits/observability/2026-10-05_article-generation-test-session-accounts.md`.

## Current State Analysis

- `Generation/GenerationProcessor.cs:87-91`: `catch (QuestionGenerationException ex)` przekazuje dalej tylko `ex.Category`, a komunikat przepada.
- `Generation/GenerationProcessor.cs:92-98`: nieoczekiwany wyjątek trafia do logu jako `LogWarning` z samą nazwą typu, bez stosu i bez id artykułu, potem dostaje kategorię `Transient`. Komentarz uzasadnia brak komunikatu tym, że może cytować odpowiedź modelu. Ten powód nadal obowiązuje.
- `Generation/GenerationProcessor.cs:63-69`: porzucony artykuł bez prób w zapasie przechodzi przez `RecordFailureAsync(…, Transient, …)` i w logu nie różni się od zwykłego 429.
- `Generation/GenerationProcessor.cs:178-179`: jedyna linia o wyniku porażki to `LogWarning`, zarówno dla ponowienia, jak i dla końcowego `Failed`.
- `Generation/OpenAiQuestionGenerator.cs:106-127`: generator loguje własne `LogWarning` (status bez kodu błędu, timeout, nazwa typu przy błędzie sieci) bez id artykułu. To duplikuje linię procesora i łączy się z nią tylko po czasie. Klasyfikacja: `0/408/429/>=500` → `Transient`, reszta → `Permanent`, więc `429 insufficient_quota` też jest `Transient`.
- `Generation/OpenAiQuestionGenerator.cs:129-155` i `Generation/QuestionSetValidator.cs`: komunikaty `QuestionGenerationException` są pisane przez nas i bezpieczne (`QuestionSetValidator.cs:76`: „names counts and positions only… safe to log”). Przykłady: „OpenAI finished with Length.”, „Expected 5-10 questions, got 0.”.
- Testy: `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs:159-178` (`AssertFailsAsync`) sprawdza, że ani logi generatora, ani `ex.Message` nie zawierają tytułu, znacznika `LEAK-MARKER` ani klucza. Testy procesora (`GenerationProcessorTests`, `GenerationFailurePathTests`) w ogóle nie sprawdzają logów.
- Dowód runtime z audytu, sekcja 3:
  - P6 (model zwraca 401): dwa `warn:`, zero Error, brak kodu `invalid_api_key`.
  - P7 (0 pytań): dwa `warn:` z samą kategorią i dwa płatne wywołania.

## Desired End State

- **Ponowienie** (artykuł wraca do `Queued`): jedna linia **Warning** z procesora z ArticleId, kategorią, próbą i przyczyną.
- **Końcowe `Failed`**: jedna linia **Error** z procesora z tymi samymi polami. Martwy klucz (401) daje Error już przy pierwszym artykule, bo jest `Permanent`.
- **Nieoczekiwany wyjątek z generatora**: przy każdym wystąpieniu linia **Error** z ArticleId, próbą, łańcuchem typów wyjątków (z wewnętrznymi) i stosem, bez żadnego `Message`. Potem zwykła linia wyniku (Warning albo Error) z przyczyną „unexpected `<Typ>`”.
- **Przyczyna dla OpenAI**: status, kod i typ błędu z body (np. `401 invalid_api_key`, `429 insufficient_quota`), limit czasu przy timeoucie, `HttpRequestError` przy błędzie sieci. Generator sam nic nie loguje.
- **`429 insufficient_quota`** jest `Permanent`: jedno wywołanie, potem `Failed` i Error. Zwykłe `429 rate_limit_exceeded` zostaje `Transient`.
- **Linie mają stałe `EventId`**, żeby dało się je filtrować i alarmować bez parsowania tekstu.
- **Weryfikacja:** nowe testy logów procesora oraz ponowny `probe/suite.sh` z audytu. P6 pokazuje Error z `invalid_api_key`, a P7 Warning, potem Error z „Expected 5-10 questions, got 0”.

### Key Discoveries:

- Wyjątek wewnętrzny `ClientResultException` ma komunikat z tekstem błędu od OpenAI (np. „Incorrect API key provided: sk-…”, czyli fragment klucza). Procesor nie może więc logować łańcucha komunikatów `QuestionGenerationException`, tylko jego własny `Message` (`OpenAiQuestionGenerator.cs:115` przekazuje `ex` jako inner).
- `FinishReason` jest już w komunikacie („OpenAI finished with {FinishReason}.”, `OpenAiQuestionGenerator.cs:133`), więc samo logowanie `ex.Message` zamyka G2.
- `FakeQuestionGenerator.Fail(category)` rzuca wyjątek z komunikatem `"Scripted {category} failure."` (`tests/rewise.Tests/FakeQuestionGenerator.cs:40-41`), a `Throw(exception)` rzuca dowolny wyjątek (`:46-47`). Na tym oprze się nowy test.
- Host testowy wyprowadza się przez `api.WithWebHostBuilder(…ConfigureTestServices…)` (`GenerationFailurePathTests.cs:37-41`), a konto przez `ApiFactory.CreateCallerAsync(host)` (`ApiFactory.cs:126-140`). Tam da się dodać przechwytujący `ILoggerProvider`.
- Interfejs pokazuje dla `Permanent` komunikat „Questions could not be generated for this article.” (`web/src/app/article/article.ts:14`). Przy wyczerpanej kwocie jest trafny, więc frontend zostaje bez zmian.

## What We're NOT Doing

- Zapisywanie szczegółowej przyczyny na artykule i zwracanie jej w API (G7). Kategoria dla UI zostaje bez zmian.
- Log przejęcia dzierżawy, stan workera przy starcie, wiek najstarszego `Queued` (G4, poza gałęzią „próby wyczerpane”). Również backoff i zakres (scope) w `GenerationWorker` (G5).
- Logowanie łańcucha komunikatów wyjątków wewnętrznych, `error.message` od OpenAI i treści odpowiedzi modelu.
- Zmiany w `appsettings.json`, formatterze konsoli i logach EF (P2, P3), w pipeline żądań (P1) i we frontendzie.
- Zmiany w `SampleQuestionGenerator` i w liczbie prób.

## Implementation Approach

Przyczyna podróżuje w wyjątku, a log powstaje w jednym miejscu: w procesorze, który zna artykuł.

- Generator przestaje logować. Wszystko, co dziś wpisuje do logu, przenosi do komunikatu `QuestionGenerationException`, tylko z wartości bezpiecznych: status, kod i typ z białej listy znaków, liczby, nazwy enumów.
- Procesor przekazuje przyczynę (`string reason`) do `RecordFailureAsync` i tam wybiera poziom na podstawie wyniku: ponowienie → Warning, `Failed` → Error.
- Nieoczekiwany wyjątek dostaje osobną linię Error z opisem zbudowanym wyłącznie z typów i `StackTrace`.

## Critical Implementation Details

- **Nie logować `Exception.ToString()` ani `Message` dla nieoczekiwanego wyjątku**, ani komunikatów wyjątków wewnętrznych. Każdy z nich może zawierać odpowiedź modelu albo fragment klucza. Opis to wyłącznie `GetType().FullName` i `StackTrace` każdego ogniwa łańcucha `InnerException` (dla `AggregateException` wystarczy łańcuch `InnerException`). Nie przekazywać obiektu wyjątku do `logger.LogError(ex, …)`: formatter konsoli wypisałby wtedy `Message`.
- **Kod i typ z body OpenAI przepuszczać przez białą listę** (`[a-z0-9_.-]`, maks. ok. 64 znaki), a w pozostałych przypadkach pomijać. Body może być puste, mieć inny kształt albo nie być JSON-em, więc parsowanie nie może rzucić. Najgorszy wynik to brak kodu, a klasyfikacja wraca do samego statusu.

## Faza 1: Generator — przyczyna w wyjątku, nie w logu

### Overview

`OpenAiQuestionGenerator` przestaje logować. Przyczynę niesie komunikat `QuestionGenerationException`. `insufficient_quota` staje się błędem trwałym (`Permanent`). Testy generatora (bez Dockera) potwierdzają nowe komunikaty, nową klasyfikację i brak wycieku.

### Changes Required:

#### 1. Komunikaty i klasyfikacja błędów OpenAI

**File**: `Generation/OpenAiQuestionGenerator.cs`

**Intent**: Przenieść informację z dzisiejszych `LogWarning` do komunikatu wyjątku i wzbogacić ją o kod i typ błędu z body odpowiedzi. Wyczerpana kwota nie jest ponawiana. Generator nie loguje nic, bo procesor zaloguje tę samą przyczynę raz, z id artykułu.

**Contract**:

- `catch (ClientResultException)`: z `ex.GetRawResponse()?.Content` odczytać `error.code` i `error.type` (tylko po białej liście, bez `error.message`).
  - Klasyfikacja: `429` z kodem `insufficient_quota` → `Permanent`. Poza tym bez zmian (`0/408/429/>=500` → `Transient`, reszta → `Permanent`).
  - Komunikat: `"OpenAI returned status {status}"` plus `" ({code}, {type})"`, gdy są dostępne. Przykład: `OpenAI returned status 401 (invalid_api_key, invalid_request_error).`
- `catch (OperationCanceledException)` (timeout klienta): komunikat zawiera skonfigurowany limit, np. `OpenAI call timed out after 120 s.`
- `catch (HttpRequestException or IOException)`: komunikat zawiera nazwę typu i, dla `HttpRequestException`, `HttpRequestError`, np. `OpenAI call failed (HttpRequestException, NameResolutionError).`
- Wyjątek wewnętrzny dalej podpinany jako `innerException` (bez zmian).
- Usunąć wszystkie `_logger.Log*`. Pole i parametr `ILogger<OpenAiQuestionGenerator>` usunąć z obu konstruktorów, publicznego i `internal` testowego. Zaktualizować komentarz klasy („Nothing here logs…”), żeby mówił, że generator nie loguje, a przyczynę niesie komunikat wyjątku.
- `IQuestionGenerator.cs`: komentarz przy `QuestionGenerationException` uzupełnić o to, że `Message` jest bezpieczny do logowania (tylko status, kody, liczby i nazwy), a wyjątku wewnętrznego logować nie wolno.

#### 2. Testy generatora

**File**: `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs`

**Intent**: Dostosować testy do konstruktora bez loggera i potwierdzić nowe komunikaty i klasyfikację. Sprawdzenie wycieku zostaje: dotyczy `ex.Message`, a dla pewności także komunikatów wewnętrznych, które teraz idą tylko do wyjątku.

**Contract**:

- `CreateGenerator` bez loggera. `CollectingLogger` w tej klasie usunąć, jeśli nie jest już używany.
- `AssertFailsAsync` sprawdza, że `ex.Message` nie zawiera tytułu, `LEAK-MARKER` ani klucza.
- Nowe przypadki:
  - `429` z body `{"error":{"code":"insufficient_quota","type":"insufficient_quota",…}}` → `Permanent`, a komunikat zawiera `insufficient_quota`;
  - `429` z `rate_limit_exceeded` → `Transient`, a komunikat zawiera kod;
  - `401` z `invalid_api_key` → `Permanent`, a komunikat zawiera kod;
  - body błędu, którego nie da się sparsować (pusty albo nie-JSON), → klasyfikacja po samym statusie, bez wyjątku z parsowania;
  - `error.message` zawierające `LEAK-MARKER` i klucz → nie ma ich w `ex.Message`;
  - kod spoza białej listy (np. ze spacją albo bardzo długi) → pominięty;
  - timeout → komunikat zawiera limit w sekundach;
  - błąd sieci → komunikat zawiera `HttpRequestError`.
- `ErrorResponse(status)` przyjmuje opcjonalny `code` i `type` (dziś `code: null`).

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy generatora przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~OpenAiQuestionGeneratorTests`
- W `Generation/OpenAiQuestionGenerator.cs` nie ma wywołań `Log`: `grep -n "Log" Generation/OpenAiQuestionGenerator.cs` zwraca pusto

#### Manual Verification:

- Przegląd komunikatów wyjątków w generatorze: żaden nie interpoluje tekstu z odpowiedzi modelu ani `error.message`

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymać się na potwierdzenie przeglądu ręcznego przed fazą 2.

---

## Faza 2: Procesor — polityka poziomów i przyczyna w logu

### Overview

`GenerationProcessor` loguje każdą porażkę raz:

- ponowienie jako Warning;
- końcowe `Failed` jako Error;
- przyczyna z `QuestionGenerationException.Message`;
- nieoczekiwany wyjątek dodatkowo jako Error z typami i stosem.

Linie dostają stałe `EventId`. Nowa klasa testów sprawdza poziomy, przyczyny i brak wycieku na prawdziwym hoście.

### Changes Required:

#### 1. Zdarzenia logu generowania

**File**: `Generation/GenerationLogEvents.cs` (nowy)

**Intent**: Stałe `EventId` dla linii generowania, żeby alert i zapytanie w Log Analytics mogły celować w zdarzenie, a nie w tekst.

**Contract**: statyczna klasa z `EventId`:

| Zdarzenie | Poziom |
|---|---|
| `GenerationRequeued` | Warning |
| `GenerationFailed` | Error |
| `GeneratorUnexpectedException` | Error |
| `GenerationReady` | Information |
| `GenerationJobDropped` | Warning |

Numery z jednego zakresu (np. 2001–2005) i nazwy zgodne z polami.

#### 2. Przyczyna i poziom w procesorze

**File**: `Generation/GenerationProcessor.cs`

**Intent**: Przekazać przyczynę do miejsca, które wie, czy artykuł wraca do kolejki, czy kończy się porażką. Tam wybrać poziom. Nieoczekiwany wyjątek zalogować jako bug, bez komunikatów.

**Contract**:

- `RecordFailureAsync(db, article, category, string reason, settings)`.
  - Po udanym zapisie: gdy `retry`, `LogWarning(GenerationRequeued, …)`, w przeciwnym razie `LogError(GenerationFailed, …)`.
  - Pola: `ArticleId`, `Category`, `Attempt`, `Status`, `Reason`.
  - Szablon np. `"Article {ArticleId} generation failed ({Category}, attempt {Attempt}): {Reason}; now {Status}"`.
- `catch (QuestionGenerationException ex)`: `reason = ex.Message`. Nigdy komunikaty wyjątków wewnętrznych.
- `catch (Exception ex)` (nieoczekiwany):
  - najpierw `LogError(GeneratorUnexpectedException, …)` z `ArticleId`, `Attempt`, `ExceptionTypes` (łańcuch `FullName` przez `InnerException`, np. `System.InvalidOperationException <- System.Text.Json.JsonException`) i `StackTrace` (stosy kolejnych ogniw, tylko ramki);
  - **bez** przekazywania `ex` do loggera;
  - potem `RecordFailureAsync(…, Transient, $"unexpected {ex.GetType().Name}", …)`.
  - Komentarz przy catch zaktualizować: typy i stos tak, komunikaty nie.
- Gałąź „próby wyczerpane przez porzucone przebiegi” (`:63-69`): `reason = "attempts exhausted by abandoned runs"` (wynik `Failed`, więc Error).
- Dotychczasowe linie dostają `EventId` bez zmiany poziomu: „ready” (`:124`) to `GenerationReady`, „changed by another writer” (`:145`) to `GenerationJobDropped`.
- Pomocnicza metoda prywatna (albo statyczna w `GenerationLogEvents`) buduje `ExceptionTypes` i `StackTrace` z łańcucha. Nie dotyka `Message`.

#### 3. Testy logów procesora

**File**: `tests/rewise.Tests/GenerationLoggingTests.cs` (nowy), ewentualnie wspólny `tests/rewise.Tests/CapturingLoggerProvider.cs`

**Intent**: Na prawdziwym hoście (Testcontainers) dowieść polityki poziomów, obecności przyczyny i braku wycieku treści. To testy wymagające Dockera (bez traitu `NoDocker`).

**Contract**:

- **Host:** `api.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(capture)))`. `capture` zbiera wpisy kategorii `rewise.Generation.*`: poziom, `EventId`, sformatowany komunikat i wartości stanu (`IReadOnlyList<KeyValuePair<string, object?>>`).
- **Seed:** artykuł przez API albo przez seed (wzór z `GenerationFailurePathTests`). Treść i tytuł zawierają znacznik `LEAK-MARKER`, a fake jest skryptowany po tytule.
- **Przypadki:**

| Scenariusz | Oczekiwane logi |
|---|---|
| `Permanent` (`Fail(Permanent)`) | dokładnie jeden `GenerationFailed` (Error) z ArticleId i przyczyną `Scripted Permanent failure.`; żadnego `GenerationRequeued` |
| `Transient` → sukces | jeden `GenerationRequeued` (Warning), jeden `GenerationReady`, zero Error |
| dwa razy niepoprawny zestaw (np. 4 pytania) | `GenerationRequeued`, potem `GenerationFailed`, obie z przyczyną `Expected 5-10 questions, got 4.` |
| dwa razy `Throw(new InvalidOperationException("LEAK-MARKER …", new FormatException("LEAK-MARKER inner")))` | dwa `GeneratorUnexpectedException` (Error) z `ExceptionTypes` zawierającym oba typy i niepustym `StackTrace`; `GenerationRequeued`, potem `GenerationFailed` z przyczyną `unexpected InvalidOperationException` |
| porzucony artykuł bez prób w zapasie | `GenerationFailed` z przyczyną `attempts exhausted by abandoned runs` |

- **We wszystkich przypadkach:** żaden zebrany komunikat ani wartość stanu nie zawiera `LEAK-MARKER`.
- Dla scenariusza z porzuconym artykułem: wzór seedowania stanu i zegara z `GenerationProcessorTests.Abandoned_generating_with_no_attempts_left_fails_without_calling_the_model`.

#### 4. Opis w CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: Sekcja „Repository state” opisuje `OpenAiQuestionGeneratorTests` („nothing leaks into logs”). Po zmianie generator nie loguje, a nową klasę testów trzeba dopisać.

**Contract**: w liście testów zmienić opis `OpenAiQuestionGeneratorTests` na „status/kod błędu/timeout/output → kategoria i komunikat, nic z artykułu ani klucza w komunikacie” i dopisać `GenerationLoggingTests`: poziomy (`Queued` → Warning, `Failed` → Error, bug → Error z typami i stosem), przyczyna w linii, brak treści w logach.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Pełny zestaw testów przechodzi (Docker włączony): `dotnet test rewise.sln`
- Nowe testy logów przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~GenerationLoggingTests`
- Żadne `LogWarning` nie zostało przy wyniku porażki w procesorze (Warning tylko z `GenerationRequeued` i `GenerationJobDropped`): `grep -n "LogWarning\|LogError" Generation/GenerationProcessor.cs`

#### Manual Verification:

- Przegląd: procesor nigdzie nie przekazuje obiektu wyjątku do loggera ani nie loguje `Message` wyjątku nieoczekiwanego czy wewnętrznego

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymać się na potwierdzenie przeglądu ręcznego przed fazą 3.

---

## Faza 3: Dowód przed i po w środowisku prób

### Overview

Uruchomić ten sam `probe/suite.sh` z audytu na kodzie po zmianie i porównać P6/P7 z wynikami z 2026-10-05. Nic nie trafia do repo. Wynik staje się materiałem dla `/10x-observability-audit --verify`.

### Changes Required:

#### 1. Aktualizacja worktree prób

**File**: worktree `…/scratchpad/probe-wt` (poza repo)

**Intent**: Przenieść zmiany z faz 1–2 do worktree prób, zachowując dwa wstrzyknięcia (wyzwalacz `?probe=throw`, `OPENAI_PROBE_ENDPOINT`), i powtórzyć suite.

**Contract**:

- W worktree zastosować diff zmian (`git diff`/`git stash` z głównego drzewa albo `git checkout <commit> -- Generation/`), ponownie nałożyć linię `OPENAI_PROBE_ENDPOINT` w konstruktorze generatora.
- Kontener `rewise-probe-pg` musi działać (albo uruchomić nowy na `127.0.0.1:55432` i `dotnet ef database update` w worktree).
- Uruchomić `dotnet build rewise.csproj -c Release && bash probe/suite.sh`.
- Fałszywy OpenAI w trybie `401` musi zwracać `code: invalid_api_key`; już tak zwraca.

### Success Criteria:

#### Automated Verification:

- Suite kończy się i zapisuje `probe/out/api.log`: `bash probe/suite.sh` w worktree
- P6: w logu jest `fail: rewise.Generation.GenerationProcessor` z `invalid_api_key`: `grep -A2 "^fail: rewise.Generation" probe/out/api.log`
- P7: `warn:`, potem `fail:` z `Expected 5-10 questions, got 0`

#### Manual Verification:

- Porównanie P6/P7 z tabelą w sekcji 3 raportu audytu: przyczyna widoczna, Error tylko na końcowym `Failed`, jedna linia na porażkę (brak linii z `rewise.Generation.OpenAiQuestionGenerator`)

---

## Testing Strategy

### Unit Tests:

- `OpenAiQuestionGeneratorTests` (NoDocker):
  - klasyfikacja z kodem (`insufficient_quota` → `Permanent`, `rate_limit_exceeded` → `Transient`);
  - komunikaty z kodem, typem, limitem i `HttpRequestError`;
  - odporność na nieparsowalne body;
  - biała lista kodu;
  - brak `error.message`, tytułu, treści i klucza w `ex.Message`.

### Integration Tests:

- `GenerationLoggingTests` (Testcontainers): poziomy i `EventId` dla `Permanent`, `Transient` + sukces, podwójnego InvalidOutput, podwójnego nieoczekiwanego wyjątku i porzuconego artykułu; przyczyna w linii; brak `LEAK-MARKER` w każdym komunikacie i polu stanu.
- Istniejące `GenerationProcessorTests` i `GenerationFailurePathTests` przechodzą bez zmian asercji. Zmienia się tylko sygnatura `RecordFailureAsync` (metoda prywatna).

### Manual Testing Steps:

1. Faza 3: `bash probe/suite.sh` w worktree prób.
2. `grep -E "^(fail|warn): rewise.Generation" -A1 probe/out/api.log`: P6 daje jedną linię `fail:` z `401 (invalid_api_key, invalid_request_error)`, P7 daje `warn:`, potem `fail:` z `Expected 5-10 questions, got 0.`.
3. Upewnić się, że w logu nie ma treści artykułu ze skryptu (`Probe article sentence`).

## Performance Considerations

Brak istotnych. Parsowanie małego body błędu tylko na ścieżce porażki, budowa opisu stosu tylko przy nieoczekiwanym wyjątku.

## Migration Notes

Brak zmian schematu i API. Zmiana zachowania dla użytkownika: przy `429 insufficient_quota` artykuł od razu kończy się `Failed`/`Permanent` („Questions could not be generated for this article.”), bez drugiej próby i 30 s czekania. Po doładowaniu kredytu użytkownik klika „Try again”.

## References

- Raport audytu: `context/audits/observability/2026-10-05_article-generation-test-session-accounts.md` (G1, G2, G3, G6; dowód P6/P7)
- Środowisko prób: worktree `C:\Users\KONRAD~1.KUZ\AppData\Local\Temp\claude\C--Testowe-Projekty-10xDevs-4-0\26e3bba7-7a4e-431e-851b-888c2132e2ee\scratchpad\probe-wt`, `probe/suite.sh`, `probe/fake-openai.mjs`
- Wzór przechwytywania logów: `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs:244-275`
- Wzór hosta z podmienionymi usługami: `tests/rewise.Tests/GenerationFailurePathTests.cs:37-41`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Generator — przyczyna w wyjątku, nie w logu

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — a31b6e6
- [x] 1.2 Testy generatora przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~OpenAiQuestionGeneratorTests` — a31b6e6
- [x] 1.3 W `Generation/OpenAiQuestionGenerator.cs` nie ma wywołań `Log`: `grep -n "Log" Generation/OpenAiQuestionGenerator.cs` zwraca pusto — a31b6e6

#### Manual

- [x] 1.4 Przegląd komunikatów wyjątków w generatorze: żaden nie interpoluje tekstu z odpowiedzi modelu ani `error.message` — a31b6e6

### Phase 2: Procesor — polityka poziomów i przyczyna w logu

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 2a64494
- [x] 2.2 Pełny zestaw testów przechodzi (Docker włączony): `dotnet test rewise.sln` — 2a64494
- [x] 2.3 Nowe testy logów przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~GenerationLoggingTests` — 2a64494
- [x] 2.4 Żadne `LogWarning` nie zostało przy wyniku porażki w procesorze (Warning tylko z `GenerationRequeued` i `GenerationJobDropped`): `grep -n "LogWarning\|LogError" Generation/GenerationProcessor.cs` — 2a64494

#### Manual

- [x] 2.5 Przegląd: procesor nigdzie nie przekazuje obiektu wyjątku do loggera ani nie loguje `Message` wyjątku nieoczekiwanego czy wewnętrznego — 2a64494

### Phase 3: Dowód przed i po w środowisku prób

#### Automated

- [x] 3.1 Suite kończy się i zapisuje `probe/out/api.log`: `bash probe/suite.sh` w worktree — 4b68897
- [x] 3.2 P6: w logu jest `fail: rewise.Generation.GenerationProcessor` z `invalid_api_key`: `grep -A2 "^fail: rewise.Generation" probe/out/api.log` — 4b68897
- [x] 3.3 P7: `warn:`, potem `fail:` z `Expected 5-10 questions, got 0` — 4b68897

#### Manual

- [x] 3.4 Porównanie P6/P7 z tabelą w sekcji 3 raportu audytu: przyczyna widoczna, Error tylko na końcowym `Failed`, jedna linia na porażkę (brak linii z `rewise.Generation.OpenAiQuestionGenerator`) — 4b68897
