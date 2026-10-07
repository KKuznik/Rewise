# Ścieżki awarii generowania (test-plan, faza 4) — plan implementacji

## Overview

Faza 4 rolloutu z `context/foundation/test-plan.md` (ryzyko #4). Chcemy udowodnić testami, że żadna awaria modelu ani restart nie gubi ani nie zawiesza artykułu. Konkretnie:

- po każdej awarii artykuł istnieje z treścią i kończy w `Failed` albo `Ready`;
- nic nie wisi po upływie lease;
- ponowienie nie dubluje pytań.

Research (`research.md`) pokazał, że kod produkcyjny zamyka to ryzyko na każdej sprawdzonej ścieżce. Luki są w testach. Fałszywy generator nie umie zasymulować większości realnych awarii, a `OpenAiQuestionGenerator` nie jest testowany wcale. Plan dokłada brakujące testy z dowodem mutacyjnym i osobną fazę ręcznego smoke z kluczem.

## Current State Analysis

- **Kolejność zapis → model jest poprawna.** `CreateAsync` zapisuje artykuł jako `Queued` razem z `GenerationRequest`, commituje i dopiero wtedy zwraca 201 (`Api/ArticleEndpoints.cs:130-133`). Endpoint nie woła modelu (`:57`). Treść zapisuje się po `Trim()` (`:86`).
- **Maszyna stanów** (`Generation/GenerationProcessor.cs`):
  - Predykat pobrania: `Queued` bez prób, `Queued` po `RetryDelaySeconds` albo `Generating` starsze niż lease (`:36-38`). Ten sam warunek jest powtórzony w pamięci jako `IsClaimable` (`:57`, `:152-155`).
  - Porzucone `Generating` z wyczerpanymi próbami przechodzi w `Failed` bez wywołania modelu (`:65-69`).
  - Mapowanie wyjątków (`:87-99`):
    - `QuestionGenerationException` niesie własną kategorię;
    - każdy inny wyjątek to `Transient`, poza OCE przy anulowanym tokenie hosta — ten przechodzi wyżej, a artykuł zostaje w `Generating`.
  - Zapis pytań i `Ready` to jeden `SaveChanges` (`:101-123`). Konflikt `xmin` albo indeksu `ix_questions_article_id_position` odrzuca przegranego writera (`:133-148`).
  - Zapisy wyniku idą z `CancellationToken.None` (`:120`, `:174`).
- **Pętla workera** wychodzi przy anulowaniu (`Generation/GenerationWorker.cs:202-206`), a inny wyjątek loguje i idzie dalej (`:207-212`).
- **`OpenAiQuestionGenerator`** buduje `ChatClient` w konstruktorze, z `maxRetries: 0` i `NetworkTimeout` (`Generation/OpenAiQuestionGenerator.cs:58-62`). Mapuje statusy, timeout, błędy sieci i wyjście modelu na kategorie (`:84-137`). Test nie ma jak podać mu transportu.
- **Testy dziś** (`tests/rewise.Tests/GenerationProcessorTests.cs`, 14 metod `async` i test reguły startu przy `:259`):
  - Pokrywają ponowienie, `Failed` po dwóch `Transient`, `Permanent`, `InvalidOutput`, przejęcie po lease, porzucone `Generating`, opóźnienie ponowienia i retry przez API.
  - Drugi writer jest symulowany zapisem do bazy w callbacku fałszywki (`:219`, `:240`).
  - `FakeQuestionGenerator` rzuca tylko `QuestionGenerationException`, działa synchronicznie i ignoruje `ct` (`FakeQuestionGenerator.cs:24-36`).
  - Czas jest „przesuwany” zapisem `GenerationStartedAt`/`UpdatedAt` do bazy (`:185`, `:273`), a taki zapis sam zmienia `xmin`.
- **Ręczne kroki S-02 3.5, 3.6 i 4.8** czekają na klucz OpenAI (`context/changes/article-paste-question-generation/plan.md:385,386,402`; impl-review F10 ACCEPTED).

## Desired End State

Każde przejście z tabel w `research.md` (sekcje „Exception mapping” oraz „Duplicates and races”) ma test, który robi się czerwony po celowym zepsuciu odpowiedniego miejsca w kodzie produkcyjnym. W szczególności:

- inny wyjątek i timeout (OCE bez anulowania) dają `Transient`, potem `Failed` z treścią i bez pytań;
- anulowanie przez host zostawia `Generating`, a po upływie lease artykuł kończy w `Ready`;
- równoległe przejęcie jednego artykułu daje dokładnie jedno wywołanie modelu;
- prawdziwe przejęcie lease zostawia wyłącznie zestaw drugiego wywołania;
- spóźniony sukces po `Failed` zostaje odrzucony (zachowanie utrwalone świadomie);
- statusy i wyjście OpenAI mapują się na kategorie zgodnie z tabelą, przy 429/500 idzie dokładnie jedno żądanie, a log nie niesie treści ani klucza;
- treść po 201 równa się `Trim()` wysłanej.

Cały zestaw `dotnet test rewise.sln` jest zielony. `test-plan.md` §6.5 opisuje wzorzec. Faza ręczna z kluczem jest jawnie otwarta w Progress, dopóki autor jej nie wykona.

### Key Discoveries:

- Każda klasa testowa ma własny kontener Postgres (`tests/rewise.Tests/ApiFactory.cs:18-33`, `IClassFixture`). Nowa klasa testów nie dzieli kolejki z `GenerationProcessorTests`.
- `Program.cs:63` rejestruje zegar przez `TryAddSingleton(TimeProvider.System)`, więc `ConfigureTestServices` może go podmienić w hoście z `WithWebHostBuilder`. To pozwala przesuwać czas bez zapisu do bazy, czyli bez zmiany `xmin`.
- Wzorzec konstruktora `internal` dla testów już istnieje (`Sessions/WeightedSessionQuestionSelector.cs:21`), a `rewise.csproj:27` ma `InternalsVisibleTo rewise.Tests`. DI wybiera tylko konstruktory publiczne, więc rejestracja w `Program.cs:108` się nie zmienia.
- Test bramki startowej i dokładnych liczb jest opisany w `lessons.md` („An invariant checked by an application-side read races…”) i w `test-plan.md` §6.4a (`DailyLimitConcurrencyTests`).
- Testy w jednej klasie startują od opróżnionej kolejki (`GenerationProcessorTests.cs:29-30,377-388`, `DrainAsync`), bo `ProcessNextAsync` bierze najstarsze zadanie z całej bazy.

## What We're NOT Doing

- **Zmiany zachowania kodu produkcyjnego.** Jedyną zmianą produkcyjną jest konstruktor `internal` w `OpenAiQuestionGenerator`. Spóźniony sukces po `Failed` zostaje odrzucony, tak jak dziś (decyzja: utrwalić, nie zmieniać).
- **Testy pętli `GenerationWorker`.** Wyjście przy anulowaniu i logowanie wyjątku są trywialne. Zachowanie artykułu przy anulowaniu dowodzi test procesora, a prawdziwy restart sprawdza krok ręczny 3.6.
- **Test zapisu w trakcie zatrzymania hosta** (`CancellationToken.None` przy zapisie wyniku). Jest niedeterministyczny, co odnotował już impl-review F3 w S-02.
- **Blokowanie kolejki przez wyjątek przed przejęciem zadania.** To wniosek researchu, a w modelu nie znaleziono żadnego wyzwalacza.
- **Burza logów przy niedostępnej bazie** (S-02 F6). Przeniesiona do F-01.
- **Jakość pytań z prawdziwego modelu** (krok S-02 3.4, `test-plan.md` §7).
- **Testy e2e** (faza 6 test-planu).
- **Wywołania prawdziwego API OpenAI w testach automatycznych.**

## Implementation Approach

1. **Narzędzia.** Najpierw rozszerzamy narzędzia testowe (asynchroniczne wyniki fałszywki i podmieniany zegar), nie ruszając istniejących testów.
2. **Testy procesora** idą do nowej klasy `GenerationFailurePathTests` z własnym kontenerem i hostem z `WithWebHostBuilder`, który ma `MutableTimeProvider`:
   - faza 2 — wyjątki i anulowanie;
   - faza 3 — wyścigi.
   Małe brakujące asercje dopisujemy do istniejących testów.
3. **`OpenAiQuestionGenerator`** dostaje konstruktor `internal` z transportem. Testy jednostkowe działają bez bazy, z fałszywym `HttpMessageHandler`.
4. **Dowód mutacyjny w każdej fazie testów.** Celowo psujemy jedno miejsce w kodzie produkcyjnym, sprawdzamy, że nazwane testy są czerwone, i cofamy zmianę. Tak samo robiły fazy 2 i 3 test-planu (§6.7). Mutacje nie trafiają do commitu.
5. **Dokumentacja, potem faza ręczna z kluczem.** Zmiana czeka z archiwizacją na wykonanie fazy ręcznej, tak jak w S-02 (F10).

## Critical Implementation Details

- **Zegar zamiast zapisu do bazy w testach wyścigów.** W teście przejęcia lease nie wolno cofać `GenerationStartedAt` zapisem do bazy, bo to zmienia `xmin`. Późny zapis pierwszego wywołania zostałby wtedy odrzucony przez zmianę zrobioną w teście, a nie przez przejęcie, i test przechodziłby bez względu na kod. Czas przesuwa `MutableTimeProvider`. Zegar startuje od bieżącego `DateTimeOffset.UtcNow`, bo seedy zapisują czasy rzeczywiste.
- **Sygnał wejścia do generatora.** Testy wyścigów i anulowania muszą wiedzieć, że pierwsze wywołanie już weszło do generatora, czyli przejęcie jest zapisane. Dopiero wtedy przesuwają zegar albo uruchamiają drugie `ProcessNextAsync`. Fałszywka zwraca więc obiekt bramki z zadaniem „weszło” i metodą „zwolnij z wynikiem”. Żadnych stałych `Task.Delay`.
- **Każdy test kończy swój artykuł w stanie końcowym.** Dotyczy to też testu anulowania, który na końcu doprowadza artykuł do `Ready`. Inaczej porzucone `Generating` przejąłby następny test po przesunięciu zegara. Klasa opróżnia kolejkę na starcie każdego testu, jak `GenerationProcessorTests.DrainAsync`.

## Faza 1: Narzędzia testowe — asynchroniczna fałszywka i zegar

### Overview

`FakeQuestionGenerator` dostaje wyniki asynchroniczne, które mogą blokować, rzucać dowolny wyjątek i reagować na `ct`. Do tego testowy `TimeProvider` z ręcznie przesuwanym czasem. Istniejące testy przechodzą bez zmian.

### Changes Required:

#### 1. Asynchroniczne wyniki fałszywki

**File**: `tests/rewise.Tests/FakeQuestionGenerator.cs`

**Intent**: Dodać skrypt asynchroniczny obok obecnego synchronicznego. Nowe testy potrzebują wyników, które czekają na zwolnienie, wiszą do anulowania `ct` albo rzucają wyjątek spoza domeny. Obecne `Script`/`Succeed`/`Fail`/`Return` mają działać dokładnie jak dziś.

**Contract**:
- Kolejka per tytuł przechowuje wyniki postaci `Func<CancellationToken, Task<IReadOnlyList<GeneratedQuestion>>>`. Synchroniczne `Script(title, params Func<IReadOnlyList<GeneratedQuestion>>[])` opakowuje swoje wyniki w tę postać.
- Nowe `ScriptAsync(title, params Func<CancellationToken, Task<…>>[])`.
- Licznik `CallsFor` liczy wejścia do generatora, jak dziś.
- Nowe fabryki:
  - `Throw(Exception)` — dowolny wyjątek;
  - `HangUntilCancelled()` — czeka na `ct`, potem OCE;
  - `Gate()` — zwraca obiekt bramki z `Task Entered`, metodą „zwolnij z wynikiem” (sukces albo wyjątek) i wynikiem do użycia w `ScriptAsync`.
- Po wyczerpaniu skryptu generator nadal zwraca poprawny zestaw.

#### 2. Podmieniany zegar

**File**: `tests/rewise.Tests/MutableTimeProvider.cs` (nowy)

**Intent**: Testowy `TimeProvider`, którego `GetUtcNow()` zwraca czas ustawiany w teście. Pozwala przesunąć czas za lease albo za opóźnienie ponowienia bez zapisu do bazy.

**Contract**: `sealed class MutableTimeProvider : TimeProvider`, konstruowany z czasem startowym. Ma `Advance(TimeSpan)` i nadpisuje `GetUtcNow()`. Jest bezpieczny wątkowo, bo wyścigi czytają go równolegle. Podpinany w hoście testowym przez `ConfigureTestServices` z `services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock))`.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Istniejące testy generowania zielone bez zmian w ich treści: `dotnet test rewise.sln --filter "FullyQualifiedName~GenerationProcessorTests|FullyQualifiedName~ArticleEndpointsTests"`

#### Manual Verification:

- Diff istniejących testów pusty — zmieniły się tylko `FakeQuestionGenerator.cs` i nowy `MutableTimeProvider.cs`

**Implementation Note**: Po zielonych sprawdzeniach automatycznych zatrzymaj się i poczekaj na potwierdzenie przed fazą 2. Odpowiednie pola `- [ ]` są w sekcji `## Progress`.

---

## Faza 2: Procesor — wyjątki i anulowanie

### Overview

Nowa klasa `GenerationFailurePathTests` z własnym kontenerem i hostem z `MutableTimeProvider` pokrywa gałęzie wyjątków, których dziś nie ma w żadnym teście. Do istniejących testów dopisujemy brakujące asercje treści i kategorii.

### Changes Required:

#### 1. Nowa klasa testów

**File**: `tests/rewise.Tests/GenerationFailurePathTests.cs` (nowy)

**Intent**: Testy na granicy `GenerationProcessor.ProcessNextAsync`, z wyrocznią z reguły (guardrail PRD + CLAUDE.md: treść zostaje, stan końcowy `Failed`/`Ready`, ponowienie ograniczone `MaxAttempts`), nie z kodu procesora. Treść, kategoria, liczba prób, liczba wywołań i liczba pytań są czytane z bazy przez barierę właściciela.

**Contract**:
- Konstrukcja:
  - `IClassFixture<ApiFactory>`;
  - host z `api.WithWebHostBuilder`, w którym `TimeProvider` to `MutableTimeProvider`;
  - fałszywka i procesor brane z tego hosta;
  - `DrainAsync` na starcie testu;
  - helpery seed i odczytu jak w `GenerationProcessorTests` (konto jako wiersz `asp_net_users`, artykuł przez kontekst właściciela).
- Testy:
  - `A_non_domain_exception_is_retried_once_then_fails_with_content_kept`: `Throw(new InvalidOperationException())` dwa razy. Po pierwszym wywołaniu `Queued`, próby 1, błąd `null`, 0 pytań. Po drugim `Failed`, `"Transient"`, próby 2, treść bez zmian, 0 pytań, 2 wywołania.
  - `A_timeout_cancellation_not_requested_by_the_host_counts_as_transient`: `Throw(new TaskCanceledException())` przy nieanulowanym `ct`, dwa razy. Wynik jak wyżej. Wyjątek nie wychodzi z `ProcessNextAsync`.
  - `A_host_shutdown_mid_call_leaves_generating_until_the_lease_then_finishes`:
    1. `HangUntilCancelled()` i własny `CancellationTokenSource`; po `Entered` anuluj.
    2. `ProcessNextAsync` rzuca OCE. Wiersz: `Generating`, próby 1, błąd `null`, treść bez zmian, 0 pytań.
    3. `ProcessNextAsync` przed upływem lease niczego nie bierze.
    4. `Advance(LeaseMinutes + 1 min)`, potem `ProcessNextAsync` z `CancellationToken.None`. Wynik: `Ready`, próby 2, 5 pytań, 2 wywołania.

> **Aktualizacja 2026-10-07 (impl-review F4):** test zatrzymania hosta używa `Gate()` zamiast `HangUntilCancelled()` — bramka daje sygnał `Entered` i respektuje token. Fabryka `HangUntilCancelled()` z fazy 1 nie miała wywołań i została usunięta.

#### 2. Brakujące asercje w istniejących testach

**File**: `tests/rewise.Tests/GenerationProcessorTests.cs`

**Intent**: Domknąć dwie asercje, które research wskazał jako brakujące.

**Contract**:
- `Bad_model_output_is_treated_as_invalid_output` (`:131`) sprawdza też treść bez zmian.
- `Abandoned_generating_with_no_attempts_left_fails_without_calling_the_model` (`:201`) sprawdza `GenerationError == "Transient"`.

**File**: `tests/rewise.Tests/ArticleEndpointsTests.cs`

**Intent**: Wyzwanie z test-planu: „201 znaczy, że treść jest bezpieczna”. Po 201 w bazie leży dokładnie wysłana treść po `Trim()`. Przy okazji usunąć nieaktualny komentarz „There is no generation worker yet” (`:16`) i zastąpić go zdaniem, że worker jest wyłączony w `ApiFactory`.

**Contract**: `Add_returns_201…` (`:22`), albo nowy test obok niego, wysyła treść z białymi znakami na brzegach i porównuje `Article.Content` z `content.Trim()`.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Nowe i zmienione testy zielone: `dotnet test rewise.sln --filter "FullyQualifiedName~GenerationFailurePathTests|FullyQualifiedName~GenerationProcessorTests|FullyQualifiedName~ArticleEndpointsTests"`

#### Manual Verification:

- Mutacja M1 (filtr w `GenerationProcessor.cs:92` zmieniony na `when (ex is not OperationCanceledException)`) daje czerwony `A_timeout_cancellation_not_requested_by_the_host_counts_as_transient`; cofnięta
- Mutacja M2 (filtr w `GenerationProcessor.cs:92` usunięty, czyli łapany każdy wyjątek) daje czerwony `A_host_shutdown_mid_call_leaves_generating_until_the_lease_then_finishes`; cofnięta
- Mutacja M3 (inny wyjątek zapisywany jako `Permanent` w `GenerationProcessor.cs:97`) daje czerwony `A_non_domain_exception_is_retried_once_then_fails_with_content_kept`; cofnięta

**Implementation Note**: Po zielonych sprawdzeniach automatycznych i mutacjach zatrzymaj się i poczekaj na potwierdzenie przed fazą 3.

---

## Faza 3: Procesor — wyścigi i przejęcie lease

### Overview

Prawdziwe wyścigi dwóch `ProcessNextAsync` w tym samym hoście zamiast symulacji zapisem w callbacku. Czas przesuwa zegar, nie zapis do bazy.

### Changes Required:

#### 1. Testy wyścigów

**File**: `tests/rewise.Tests/GenerationFailurePathTests.cs`

**Intent**: Udowodnić „ponowienie nie dubluje pytań” i „przegrany writer niczego nie nadpisuje” na prawdziwej współbieżności. Wzorzec: bramka startowa i dokładne liczby z `lessons.md` oraz `test-plan.md` §6.4a.

**Contract**:
- `Parallel_pickups_of_one_article_call_the_model_once`:
  1. Jeden `Queued` artykuł. Pierwsze wywołanie fałszywki to `Gate()`.
  2. 8 wywołań `ProcessNextAsync` zbudowanych najpierw; każde czeka na wspólną bramkę `TaskCompletionSource(RunContinuationsAsynchronously)`.
  3. `SetResult`. Po `Entered` i zakończeniu pozostałych zadań zwolnij bramkę sukcesem, potem `Task.WhenAll`.
  4. Asercje: dokładnie 1 wywołanie, `Ready`, próby 1, 5 pytań z pozycjami 1–5, żadne zadanie nie rzuciło.
- `A_lease_takeover_keeps_only_the_second_set_when_the_first_call_returns_late`:
  1. Pierwsze wywołanie to `Gate()`, drugie to sukces z innym tekstem pytań, żeby było widać, który zestaw wygrał. Zadanie A to `ProcessNextAsync`.
  2. Po `Entered`: `Advance(LeaseMinutes + 1 min)`, potem B = `ProcessNextAsync`, które przejmuje i kończy.
  3. Zwolnij bramkę A sukcesem.
  4. Asercje: A nie rzuca, `Ready`, próby 2, dokładnie 5 pytań i wszystkie z zestawu B, 2 wywołania.
- `A_late_success_after_an_exhausted_takeover_failed_the_article_is_discarded` (zachowanie utrwalone świadomie, zob. „What We're NOT Doing”):
  1. Seed `Queued` z próbami `MaxAttempts − 1`. A wchodzi przez `Gate()`, więc próby rosną do `MaxAttempts`.
  2. `Advance(LeaseMinutes + 1 min)`. B daje `Failed` (`"Transient"`) bez wywołania.
  3. Zwolnij A sukcesem.
  4. Asercje: A nie rzuca, `Failed`, `"Transient"`, treść bez zmian, 0 pytań, 1 wywołanie. Komentarz w teście mówi, że to zachowanie jest przyjęte (treść zostaje, jest „Try again”), a nie gwarantowane przez PRD.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy wyścigów zielone w 5 kolejnych przebiegach: `dotnet test rewise.sln --filter "FullyQualifiedName~GenerationFailurePathTests"` (pięć razy)

#### Manual Verification:

- Mutacja M4 (usunięte ponowne sprawdzenie `IsClaimable` w `GenerationProcessor.cs:57`, zostaje tylko `article is null`) daje czerwony `Parallel_pickups_of_one_article_call_the_model_once`; cofnięta
- Mutacja M5 (blok `catch` w `TrySaveAsync`, `GenerationProcessor.cs:142-147`, rzuca dalej zamiast zwracać `false`) daje czerwone oba testy przejęcia; cofnięta

> **Aktualizacja 2026-10-07 (impl-review F3):** M4 zostało zielone w 10/10 przebiegach — okno, które chroni ponowne sprawdzenie `IsClaimable`, jest za wąskie dla testu równoległego, a przegranego odrzuca konflikt `xmin`. Kryterium 3.3 zaliczyła mutacja zastępcza M4′ (ignorowany konflikt `xmin` przy przejęciu) → czerwony `Parallel_pickups_of_one_article_call_the_model_once`. Zob. 287ab00, `test-plan.md` §6.7 i komentarz w `GenerationFailurePathTests.cs`.

**Implementation Note**: Po zielonych sprawdzeniach automatycznych i mutacjach zatrzymaj się i poczekaj na potwierdzenie przed fazą 4.

---

## Faza 4: `OpenAiQuestionGenerator` — mapowanie przez fałszywy handler HTTP

### Overview

Konstruktor `internal` przyjmuje transport HTTP. Testy jednostkowe (bez bazy) sprawdzają każde przejście z tabeli „Exception mapping” w researchu, brak wbudowanych ponowień, przepuszczanie anulowania wywołującego i brak treści oraz klucza w logu.

> **Aktualizacja 2026-10-07 (impl-review F5):** kontrakt niżej opisuje stan z 0194c88. Późniejsze zmiany S-08 (`account-model-api-key`) i `generation-failure-logging` przerobiły tę klasę i jej testy: 401/403 i 429 `insufficient_quota` dają `ApiKeyRejected` (400 zostaje `Permanent`), klucz przychodzi w każdym wywołaniu `GenerateAsync(apiKey, …)`, a konstruktor nie ma loggera ani klucza. Sprawdzanie wycieku w `OpenAiQuestionGeneratorTests` obejmuje `Message` wyjątku (także `error.message` OpenAI), a linie logu pilnuje `GenerationLoggingTests`. Intencja fazy — kategoria decyduje o ponowieniu płatnego wywołania, brak ponowień SDK, anulowanie wywołującego jako OCE — jest zachowana.

### Changes Required:

#### 1. Punkt wstrzyknięcia transportu

**File**: `Generation/OpenAiQuestionGenerator.cs`

**Intent**: Pozwolić testowi podać `HttpClient` z fałszywym handlerem, bez zmiany zachowania w aplikacji. Wzorzec: `Sessions/WeightedSessionQuestionSelector.cs:21`.

**Contract**:
- Publiczny konstruktor (`:48-65`) deleguje do nowego konstruktora `internal`, który przyjmuje te same opcje i logger oraz `PipelineTransport? transport`.
- Gdy `transport` nie jest `null`, trafia do `OpenAIClientOptions.Transport`. `RetryPolicy` (`maxRetries: 0`) i `NetworkTimeout` zostają bez zmian.
- Rejestracja w `Program.cs:108` się nie zmienia, bo DI wybiera tylko konstruktory publiczne.

#### 2. Testy mapowania

**File**: `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs` (nowy)

**Intent**: Wyrocznią jest reguła kategorii z planu S-02 (`plan.md:177`) i komentarze `IQuestionGenerator.cs:290-300`: kategoria decyduje o tym, czy płatne wywołanie zostanie powtórzone. Kod mapowania nie jest wyrocznią. Fałszywy handler liczy żądania i zwraca odpowiedzi w formacie Chat Completions.

**Contract**:
- `[Theory]` po statusach:
  - 400, 401, 403 → `QuestionGenerationException` z `Permanent`;
  - 408, 429, 500, 503 → `Transient`;
  - przy 429 i 500 handler dostał dokładnie 1 żądanie.
- Błąd sieci (handler rzuca `HttpRequestException`) → `Transient`.
- Timeout: `OpenAI:TimeoutSeconds = 1`, handler czeka na anulowanie swojego żądania → `QuestionGenerationException` z `Transient`. Test sprawdza tylko kategorię, bo SDK może zgłosić timeout jako OCE (`:99-104`) albo jako `ClientResultException` ze statusem 0 (`:93`). Obie drogi to `Transient`. W notatce fazy zapisać, która ścieżka zadziałała.
- Wyjście modelu → `InvalidOutput`:
  - `finish_reason: "length"`;
  - pole `refusal` ustawione;
  - pusta treść;
  - treść, która nie jest JSON-em;
  - JSON bez `questions`.
- Poprawna odpowiedź → lista pytań z tekstem, opcjami i indeksem jak w JSON-ie.
- Anulowanie przez wywołującego: `ct` anulowany, handler czeka → `OperationCanceledException`, a nie `QuestionGenerationException`. Na tym polega ścieżka zatrzymania hosta z fazy 2.
- Log i komunikat wyjątku: logger zbierający komunikaty. Po każdej awarii ani komunikaty logu, ani `Message` wyjątku nie zawierają treści artykułu, tytułu ani klucza API. To automatyczna część kroku S-02 3.5.

Odpowiedź Chat Completions dla handlera (minimalny kształt, który parsuje SDK):

```json
{"id":"x","object":"chat.completion","created":0,"model":"test-model",
 "choices":[{"index":0,"finish_reason":"stop",
   "message":{"role":"assistant","content":"{\"questions\":[…]}","refusal":null}}]}
```

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy mapowania zielone: `dotnet test rewise.sln --filter "FullyQualifiedName~OpenAiQuestionGeneratorTests"`
- Brak podatnych pakietów: `dotnet list package --vulnerable --include-transitive`

#### Manual Verification:

- Mutacja M6 (401 mapowany na `Transient` w `OpenAiQuestionGenerator.cs:93`) daje czerwony przypadek 401; cofnięta
- Mutacja M7 (`maxRetries: 2` w `OpenAiQuestionGenerator.cs:60`) daje czerwone sprawdzenie jednego żądania przy 429/500; cofnięta
- Mutacja M8 (usunięty filtr `when (!ct.IsCancellationRequested)` w `OpenAiQuestionGenerator.cs:99`) daje czerwony test anulowania przez wywołującego; cofnięta

**Implementation Note**: Po zielonych sprawdzeniach automatycznych i mutacjach zatrzymaj się i poczekaj na potwierdzenie przed fazą 5.

---

## Faza 5: Dokumentacja i plan testów

### Overview

Wzorzec testu ścieżki awarii generowania trafia do cookbooka test-planu, a nowe klasy na listę testów w CLAUDE.md.

### Changes Required:

#### 1. Cookbook i notatki fazy

**File**: `context/foundation/test-plan.md`

**Intent**: Zastąpić „TBD” w §6.5 wzorcem z tej fazy. Dopisać notatkę do §6.7 z wynikami mutacji M1–M8. Nie zmieniać §1–§5 poza ewentualną korektą źródła ryzyka #4, jeśli implementacja coś skoryguje.

**Contract**:
- §6.5 w układzie poprzednich podsekcji: Kiedy / Gdzie / Asercja / Wyrocznia / Dowód skuteczności / Pułapki. Pułapki do opisania:
  - czas przesuwany zapisem do bazy zmienia `xmin`;
  - stałe opóźnienia zamiast `Entered`;
  - artykuł testu zostawiony w `Generating`.
- §6.7 dostaje punkt „Phase 4” z listą testów, mutacjami i ścieżką timeoutu SDK z fazy 4.
- Status w §3 przesuwa orkiestrator `/10x-test-plan`, nie ta zmiana.

#### 2. Lista testów w CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: Sekcja „Repository state” wymienia klasy testów. Trzeba dopisać `GenerationFailurePathTests` (wyjątki, anulowanie, wyścigi, `MutableTimeProvider`) i `OpenAiQuestionGeneratorTests` (fałszywy handler przez konstruktor `internal`).

**Contract**: Jedno zdanie przy istniejącej liście `tests/rewise.Tests`, bez zmiany innych reguł.

### Success Criteria:

#### Automated Verification:

- Cały zestaw zielony: `dotnet test rewise.sln`
- Testy frontendu nadal zielone: `npm test -- --watch=false` (w `web/`)

#### Manual Verification:

- §6.5 w `test-plan.md` opisuje wzorzec bez „TBD”, a §6.7 ma notatkę fazy 4 z wynikami M1–M8

**Implementation Note**: Po fazie 5 część automatyczna jest skończona. Faza 6 czeka na klucz OpenAI.

---

## Faza 6: Ręczny smoke z kluczem OpenAI

### Overview

Kroki S-02 3.5, 3.6 i 4.8 na prawdziwym kluczu: druga połowa „integracja + ręczny smoke” z test-planu. Wykonuje je autor po otrzymaniu klucza. Do tego czasu zmiana nie idzie do archiwum (tak jak F10 w S-02).

> **Aktualizacja 2026-10-07 (po S-08 `account-model-api-key`):** faza przepisana na model klucza konta. Nie ma globalnego `OpenAI:ApiKey` w `user-secrets` — klucz zapisuje konto na `/settings`, a `PUT /api/settings/api-key` sprawdza go u OpenAI przed zapisem, więc „zły klucz” nie da się już zapisać. Ścieżka odrzuconego klucza to teraz klucz zapisany poprawnie i potem unieważniony u OpenAI → `ApiKeyRejected` (`OpenAiQuestionGenerator.cs:125`, 401/403); kategoria `Permanent` w tym kroku już nie występuje. `ApiKeyMissing` i 409 `api-key-required` pokrywają testy automatyczne S-08 (`SettingsEndpointsTests`, `GenerationProcessorTests`), więc smoke ich nie powtarza.

### Changes Required:

#### 1. Przygotowanie lokalne (bez zmian w repozytorium)

**File**: brak — tylko `appsettings.Development.json` i `dotnet user-secrets` na czas smoke

**Intent**: Uruchomić API z `Generation:Generator = OpenAI` na koncie z własnym kluczem. Żeby nie czekać 10 minut na lease w kroku restartu, ustawić krótszy lease i timeout tylko na tej maszynie.

**Contract**:
- `Generation:Generator` = `OpenAI` w `appsettings.Development.json` na czas smoke (nie commitować); po smoke wrócić do `Sample`.
- Klucz wpisuje autor w aplikacji na `/settings` (konto smoke) — nigdy w pliku, `user-secrets` ani w rozmowie. Do kroku 6.1 potrzebny klucz, który można unieważnić w panelu OpenAI (osobny klucz tylko na smoke), i drugi, ważny klucz do kroku 6.3.
- Opcjonalnie `dotnet user-secrets set "Generation:LeaseMinutes" "1"` i `dotnet user-secrets set "OpenAI:TimeoutSeconds" "30"`. Reguła startu wymaga, żeby timeout był krótszy niż lease (`Program.cs:114-115`). Po smoke usunąć oba wpisy przez `dotnet user-secrets remove`.

### Success Criteria:

#### Manual Verification:

- Klucz smoke zapisany na `/settings`, a potem unieważniony w panelu OpenAI: nowo dodany artykuł kończy w `Failed` (`ApiKeyRejected`) bez ponawiania i bez utraty treści, ekran artykułu pokazuje komunikat z linkiem do Settings, a log API nie zawiera treści artykułu, klucza ani `error.message` OpenAI (S-02 3.5)
- Restart API w trakcie `Generating` (zatrzymanie w VS w czasie wywołania, ważny klucz), a po upływie lease artykuł kończy w `Ready` (S-02 3.6)
- Artykuł w `Failed` (`ApiKeyRejected`): po zapisaniu ważnego klucza na `/settings` „Try again” kończy w `Ready` (S-02 4.8)
- Ustawienia smoke przywrócone (`Generator` = `Sample`, lease, timeout), klucz smoke usunięty z `/settings` lub unieważniony, w repozytorium brak zmian po smoke

---

## Testing Strategy

### Unit Tests:

- `OpenAiQuestionGeneratorTests`: mapowanie statusów, sieci, timeoutu i wyjścia modelu na kategorie; jedno żądanie bez ponowień SDK; anulowanie wywołującego; brak treści i klucza w logu i w komunikacie wyjątku.

### Integration Tests:

- `GenerationFailurePathTests` (Testcontainers, prawdziwy schemat):
  - inny wyjątek, timeout i zatrzymanie hosta z odzyskaniem po lease;
  - równoległe pobranie, przejęcie lease i spóźniony sukces po `Failed`.
- Uzupełnione asercje w `GenerationProcessorTests` i `ArticleEndpointsTests` (treść po 201 i po `InvalidOutput`, kategoria porzuconego `Generating`).

### Manual Testing Steps:

1. Mutacje M1–M8: każda daje nazwane czerwone testy i zostaje cofnięta (fazy 2–4).
2. Smoke z kluczem: kroki 3.5, 3.6 i 4.8 (faza 6).

## Performance Considerations

- **Timeout w testach OpenAI** trwa około 1 s (`TimeoutSeconds` ma minimum 1, `OpenAiOptions.cs:20`), to jedyny test z realnym czekaniem.
- **Testy wyścigów** czekają na sygnały, nie na stałe opóźnienia.
- **Nowa klasa** dokłada jeden kontener Postgres na przebieg.

## Migration Notes

Nie dotyczy: brak zmian schematu i migracji.

## References

- Research: `context/changes/testing-generation-failure-paths/research.md`
- Test plan: `context/foundation/test-plan.md` §2 (ryzyko #4), §3 (faza 4), §6.4a (bramka startowa), §6.7
- Lessons: `context/foundation/lessons.md` (wyścig przy Read Committed, bariera)
- Plan S-02: `context/changes/article-paste-question-generation/plan.md:177,385,386,402`; review `reviews/impl-review.md` F1, F3, F10
- Wzorzec konstruktora `internal`: `Sessions/WeightedSessionQuestionSelector.cs:21`
- Wzorzec testu równoległego: `tests/rewise.Tests/DailyLimitConcurrencyTests.cs`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Narzędzia testowe — asynchroniczna fałszywka i zegar

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 4183a0b
- [x] 1.2 Istniejące testy generowania zielone bez zmian w ich treści: `dotnet test rewise.sln --filter "FullyQualifiedName~GenerationProcessorTests|FullyQualifiedName~ArticleEndpointsTests"` — 4183a0b

#### Manual

- [x] 1.3 Diff istniejących testów pusty — zmieniły się tylko `FakeQuestionGenerator.cs` i nowy `MutableTimeProvider.cs` — 4183a0b

### Phase 2: Procesor — wyjątki i anulowanie

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 6e286b6
- [x] 2.2 Nowe i zmienione testy zielone: `dotnet test rewise.sln --filter "FullyQualifiedName~GenerationFailurePathTests|FullyQualifiedName~GenerationProcessorTests|FullyQualifiedName~ArticleEndpointsTests"` — 6e286b6

#### Manual

- [x] 2.3 Mutacja M1 (filtr w `GenerationProcessor.cs:92` zmieniony na `when (ex is not OperationCanceledException)`) daje czerwony `A_timeout_cancellation_not_requested_by_the_host_counts_as_transient`; cofnięta — 6e286b6
- [x] 2.4 Mutacja M2 (filtr w `GenerationProcessor.cs:92` usunięty, czyli łapany każdy wyjątek) daje czerwony `A_host_shutdown_mid_call_leaves_generating_until_the_lease_then_finishes`; cofnięta — 6e286b6
- [x] 2.5 Mutacja M3 (inny wyjątek zapisywany jako `Permanent` w `GenerationProcessor.cs:97`) daje czerwony `A_non_domain_exception_is_retried_once_then_fails_with_content_kept`; cofnięta — 6e286b6

### Phase 3: Procesor — wyścigi i przejęcie lease

#### Automated

- [x] 3.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 287ab00
- [x] 3.2 Testy wyścigów zielone w 5 kolejnych przebiegach: `dotnet test rewise.sln --filter "FullyQualifiedName~GenerationFailurePathTests"` (pięć razy) — 287ab00

#### Manual

- [x] 3.3 Mutacja M4 (usunięte ponowne sprawdzenie `IsClaimable` w `GenerationProcessor.cs:57`, zostaje tylko `article is null`) daje czerwony `Parallel_pickups_of_one_article_call_the_model_once`; cofnięta — 287ab00
- [x] 3.4 Mutacja M5 (blok `catch` w `TrySaveAsync`, `GenerationProcessor.cs:142-147`, rzuca dalej zamiast zwracać `false`) daje czerwone oba testy przejęcia; cofnięta — 287ab00

### Phase 4: `OpenAiQuestionGenerator` — mapowanie przez fałszywy handler HTTP

#### Automated

- [x] 4.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 0194c88
- [x] 4.2 Testy mapowania zielone: `dotnet test rewise.sln --filter "FullyQualifiedName~OpenAiQuestionGeneratorTests"` — 0194c88
- [x] 4.3 Brak podatnych pakietów: `dotnet list package --vulnerable --include-transitive` — 0194c88

#### Manual

- [x] 4.4 Mutacja M6 (401 mapowany na `Transient` w `OpenAiQuestionGenerator.cs:93`) daje czerwony przypadek 401; cofnięta — 0194c88
- [x] 4.5 Mutacja M7 (`maxRetries: 2` w `OpenAiQuestionGenerator.cs:60`) daje czerwone sprawdzenie jednego żądania przy 429/500; cofnięta — 0194c88
- [x] 4.6 Mutacja M8 (usunięty filtr `when (!ct.IsCancellationRequested)` w `OpenAiQuestionGenerator.cs:99`) daje czerwony test anulowania przez wywołującego; cofnięta — 0194c88

### Phase 5: Dokumentacja i plan testów

#### Automated

- [x] 5.1 Cały zestaw zielony: `dotnet test rewise.sln` — 264688f
- [x] 5.2 Testy frontendu nadal zielone: `npm test -- --watch=false` (w `web/`) — 264688f

#### Manual

- [x] 5.3 §6.5 w `test-plan.md` opisuje wzorzec bez „TBD”, a §6.7 ma notatkę fazy 4 z wynikami M1–M8 — 264688f

### Phase 6: Ręczny smoke z kluczem OpenAI

#### Manual

- [x] 6.1 Klucz zapisany na `/settings`, potem unieważniony u OpenAI: artykuł kończy w `Failed` (`ApiKeyRejected`) bez ponawiania i bez utraty treści, komunikat z linkiem do Settings, log bez treści artykułu, klucza i `error.message` (S-02 3.5) — 4a7a628
- [x] 6.2 Restart API w trakcie `Generating` (zatrzymanie w VS w czasie wywołania), a po upływie lease artykuł kończy w `Ready` (S-02 3.6) — 4a7a628
- [x] 6.3 Artykuł w `Failed` (`ApiKeyRejected`): po zapisaniu ważnego klucza „Try again” kończy w `Ready` (S-02 4.8) — 4a7a628
- [x] 6.4 Ustawienia smoke przywrócone (`Generator` = `Sample`, lease, timeout), klucz smoke usunięty, w repozytorium brak zmian po smoke — 4a7a628
