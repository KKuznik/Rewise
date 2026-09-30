# Test do artykułu zaraz po dodaniu (S-03) — plan implementacji

## Overview

Po wygenerowaniu pytań użytkownik uruchamia przyciskiem „Start test” test do artykułu, odpowiada pytanie po pytaniu i po każdej odpowiedzi widzi, czy była poprawna, a na końcu licznik poprawnych i błędnych. Pierwszy test każdego artykułu jest testem „po dodaniu”: serwer zapisuje jego odpowiedzi z `is_post_add = true`, więc nie zasilą doboru pytań (FR-011). Poprawna odpowiedź nie trafia do przeglądarki przed udzieleniem odpowiedzi — podgląd pytań z kluczem z S-02 znika. Realizuje US-01 (część „może od razu przejść test”) i FR-008.

## Current State Analysis

- Brak jakiejkolwiek tabeli testów i odpowiedzi; migracje: `InitialBaseline`, `AddAccounts`, `AddArticles`, `AddArticleRowVersion` (`Migrations/`). To będzie **pierwsza migracja tabeli odpowiedzi** — reguła z CLAUDE.md wymaga w niej `is_post_add boolean not null` (nazwa kolumny „do potwierdzenia przy pierwszej migracji”).
- `GET /api/articles/{id}` zwraca pytania z `CorrectOptionIndex` (`Api/ArticleEndpoints.cs:16`, `:140`), a ekran `/articles/:id` zaznacza poprawny wariant (`web/src/app/article/article.html:38-56`, klasa `.correct` przy `:45`, etykieta przy `:47`). Uwaga F5 z przeglądu S-02: pytania do testu muszą iść osobnym DTO, ocena po stronie serwera.
- Warianty są tasowane przy generowaniu, więc `CorrectOptionIndex` jest losowy dla każdego pytania (`Generation/QuestionSetValidator.cs:22`, `:62-73`); pytania mają `Position` 1..N w kolejności generatora (`Generation/GenerationProcessor.cs:102-111`). Po `Ready` zestaw pytań już się nie zmienia (ponowienie jest możliwe tylko z `Failed`, `Api/ArticleEndpoints.cs:177`).
- Bariera kont: encja implementująca `IAccountOwned` dostaje filtr zapytań, FK do `Account`, indeks `account_id`, `AccountId` jako token współbieżności i stempel w `SaveChanges` (`Data/RewiseDbContext.cs:79-137`). Wzorzec optymistycznej współbieżności: `Article.Version` jako `xmin` (`Data/Article.cs:33`, `Data/RewiseDbContext.cs:59`).
- Endpointy: statyczne klasy `MapXxxEndpoints(this RouteGroupBuilder)`, `TypedResults` + `Results<...>`, `sealed record` DTO; rejestracja w `Program.cs:181-186` (`api.MapArticleEndpoints()`).
- Testy: `ApiFactory` (Testcontainers `postgres:18`, migracje w fikstyrze, `CreateContext(accountId)`, `CreateAuthenticatedClientAsync`) — `tests/rewise.Tests/ApiFactory.cs:19-115`; seed artykułu `Ready` z pytaniami: `ArticleEndpointsTests.SeedArticleAsync` (`:372`), konto z id: `CreateAccountAsync` (`:345`); izolacja: `ArticleIsolationTests.cs:151-176`; `MigrationTests` sprawdza listę migracji i brak różnic modelu (`:13-42`), bez asercji kolumn; `BarrierGuardTests` skanuje kod aplikacji poza `tests/`, `Migrations/`, `web/` (`:203-253`).
- Frontend: trasy lazy z `authGuard` (`web/src/app/app.routes.ts`); serwis `Articles` z `watch()` odpytującym co 2 s do stanu końcowego (`web/src/app/articles/articles.ts:61-110`); `ArticleQuestion.correctOptionIndex` używany tylko w typie (`articles.ts:26`) i w szablonie ekranu artykułu. Testy: `HttpTestingController`, `vi.useFakeTimers()`, stub `ActivatedRoute.snapshot.paramMap` (`web/src/app/article/article.spec.ts:54`). Style: zwykły CSS per komponent. UI po angielsku.

## Desired End State

Po `Ready` strona `/articles/:id` pokazuje liczbę pytań i przycisk „Start test” (bez treści pytań i bez klucza). Przycisk tworzy test i przenosi na `/tests/:id`, gdzie użytkownik widzi pytanie k z N z czterema wariantami; po wybraniu wariantu serwer ocenia odpowiedź, ekran pokazuje „Correct”/„Incorrect” z zaznaczonym poprawnym wariantem i przycisk „Next”. Po ostatnim pytaniu widzi „N correct, M incorrect” i zdanie, że wynik tego testu nie wpływa na dobór pytań w sesjach. Po zamknięciu karty w trakcie i powrocie strona artykułu pokazuje „Continue test”, a test wznawia się od pierwszego pytania bez odpowiedzi. Po ukończeniu strona artykułu pokazuje wynik testu po dodaniu.

W bazie: pierwszy test artykułu ma `is_post_add = true` i wszystkie jego odpowiedzi też; każdy kolejny test tego artykułu (dostępny na razie tylko przez API, przycisk dokłada S-04) i jego odpowiedzi — `false`. Żadne konto nie widzi ani nie zmienia testów i odpowiedzi innego konta.

Weryfikacja: `dotnet test rewise.sln` (w tym migracja, izolacja, reguła post_add, wyścigi), `npm test -- --watch=false` / `npm run lint` / `npm run build` w `web/`, ręczny przebieg w przeglądarce na generatorze `Sample`.

### Key Discoveries:

- Kolumna `is_post_add` musi być na tabeli **odpowiedzi** (CLAUDE.md: „the answers table carries `is_post_add boolean not null`”), nie tylko na teście — zapytania FR-011 w S-06 filtrują `answers` bezpośrednio. Test też ją niesie, bo to on decyduje o wartości; odpowiedź kopiuje ją przy zapisie.
- Postgres pozwala na indeksy częściowe (`HasFilter` w EF Core/Npgsql), co daje w bazie dwie gwarancje, których nie da się utrzymać samym kodem przy dwóch kartach: najwyżej jeden test `is_post_add` na artykuł i najwyżej jeden nieukończony test na artykuł.
- `ApiFactory` wyłącza workera (`Generation:WorkerEnabled=false`), więc testy endpointów seedują artykuł `Ready` bezpośrednio przez `CreateContext(accountId)` — bez generowania.
- Seedowane pytania mają `CorrectOptionIndex = position % 4` (`ArticleEndpointsTests.cs:388-397`) — przewidywalne w asercjach oceny.

## What We're NOT Doing

- Przycisku „Take test again” ani testu z listy biblioteki — S-04 (API kolejnego testu istnieje już tutaj, UI nie).
- Sesji przekrojowej i doboru pytań — S-05/S-06; model danych jest ogólny, ale żaden endpoint sesji nie powstaje.
- Listy pytań z odpowiedziami na ekranie wyniku ani przeglądu błędnych pytań po teście — PRD odkłada to poza MVP (FR-010: sam licznik).
- Podglądu pytań z kluczem przed testem ani po nim — usunięty na stałe.
- Zmiany odpowiedzi po jej udzieleniu — odpowiedź jest niezmienna.
- Limitu liczby testów ani wliczania startu testu do dziennego limitu generowania — test nie woła modelu.
- Automatycznego przejścia do testu po `Ready` — wejście tylko przyciskiem.

## Implementation Approach

Test to ogólna „sesja testowa” z listą pytań zamrożoną przy starcie (`TestSession` + `TestSessionQuestion`), a odpowiedzi to osobne wiersze `Answer` powiązane z pozycją tej listy. Dla testu artykułu lista to pytania artykułu według `Position`; S-05 użyje tych samych tabel z pytaniami z wielu artykułów (`ArticleId` testu jest opcjonalny). O `is_post_add` decyduje wyłącznie serwer przy tworzeniu testu: `true`, jeśli artykuł nie ma jeszcze żadnego testu. Start jest idempotentny — istniejący nieukończony test artykułu jest zwracany zamiast tworzenia nowego — więc przerwany test post_add nie może zostać „zastąpiony” świeżym testem bez flagi. Odpowiedź zapisuje się pojedynczo; serwer ją ocenia, zwraca poprawny wariant dopiero w odpowiedzi na nią i w tym samym `SaveChanges` stempluje ukończenie testu, gdy padła ostatnia odpowiedź.

## Critical Implementation Details

- **State sequencing:** każda odpowiedź modyfikuje wiersz `TestSession` (`UpdatedAt`, a przy ostatniej `CompletedAt`), a `TestSession.Version` to `xmin` (jak `Article.Version`). Dwie równoległe odpowiedzi na różne ostatnie pytania nie mogą więc obie zobaczyć „jeszcze jedna brakuje” i zostawić testu nieukończonego — przegrana dostaje `DbUpdateConcurrencyException` → 409, a klient przeładowuje stan.
- **Timing & lifecycle:** wyścig dwóch startów (dwie karty) rozstrzyga unikalny indeks częściowy, nie odczyt przed zapisem: przegrany `SaveChanges` łapie naruszenie unikalności (Npgsql `PostgresException` z `SqlState` `23505` w `DbUpdateException`), czyści tracker i zwraca test zwycięzcy. Bez tego drugi start mógłby utworzyć test z `is_post_add = false` obok nieukończonego testu post_add.

## Faza 1: Model danych i migracja

### Overview

Trzy nowe encje pod barierą kont, pierwsza migracja tabeli odpowiedzi z `is_post_add boolean not null` i gwarancjami w indeksach, testy migracji i izolacji.

### Changes Required:

#### 1. Encje

**File**: `Data/TestSession.cs`, `Data/TestSessionQuestion.cs`, `Data/Answer.cs`

**Intent**: `TestSession` to jeden test (dziś: do artykułu; w S-05: sesja przekrojowa) i nosi decyzję post_add; `TestSessionQuestion` zamraża przy starcie, które pytania i w jakiej kolejności należą do testu, żeby wznowienie i ocena nie zależały od późniejszego stanu biblioteki; `Answer` to jedna oceniona odpowiedź. Wszystkie implementują `IAccountOwned`.

**Contract**:
- `TestSession`: `Id`, `AccountId`, `ArticleId` (`Guid?`, FK do `Article`, `Restrict` — w S-05 `null`), `IsPostAdd` (bool), `StartedAt`, `UpdatedAt`, `CompletedAt` (`DateTimeOffset?`), `Version` (`uint`, `IsRowVersion()` → `xmin`, bez DDL).
- `TestSessionQuestion`: `Id`, `AccountId`, `TestSessionId` (FK, `Restrict`), `QuestionId` (FK do `Question`, `Restrict`), `Position` (int, 1..N). Unikalne: `(test_session_id, position)` i `(test_session_id, question_id)` — to drugie jest też kluczem alternatywnym dla FK z `answers`.
- `Answer`: `Id`, `AccountId`, `TestSessionId`, `QuestionId`, `SelectedOptionIndex` (0–3), `IsCorrect` (bool, liczone przy zapisie), `IsPostAdd` (bool, **kopiowane z `TestSession.IsPostAdd` przy zapisie, nigdy z żądania**), `AnsweredAt`. FK złożony `(test_session_id, question_id)` → `test_session_questions (test_session_id, question_id)` (`HasPrincipalKey`), więc odpowiedź na pytanie spoza testu nie przejdzie nawet w bazie. Unikalne `(test_session_id, question_id)` — jedna odpowiedź na pytanie w teście. Indeks `(account_id, question_id, is_post_add)` pod zapytania FR-011 w S-06.
- Indeksy częściowe na `test_sessions`: unikalne `(article_id) WHERE is_post_add` i unikalne `(article_id) WHERE completed_at IS NULL`.
- `RewiseDbContext`: trzy `DbSet`y i konfiguracja powyższego w `OnModelCreating` (bariera dochodzi z istniejącej pętli). Komentarz przy `Answer.IsPostAdd` odsyła do FR-008 i reguły z CLAUDE.md.

#### 2. Migracja

**File**: `Migrations/<timestamp>_AddTestSessions.cs` (`dotnet ef migrations add AddTestSessions`)

**Intent**: Tabele `test_sessions`, `test_session_questions`, `answers` w snake_case z FK do `asp_net_users` i indeksami bariery. Uruchamiana wyłącznie przez `dotnet ef database update`, nigdy przy starcie.

**Contract**: `answers.is_post_add boolean not null` bez wartości domyślnej (brak istniejących wierszy, a default ukrywałby pominięcie przy zapisie); `test_sessions.is_post_add boolean not null`; filtry indeksów częściowych w SQL Postgresa (`is_post_add`, `completed_at IS NULL`).

#### 3. Testy migracji i izolacji

**File**: `tests/rewise.Tests/MigrationTests.cs`, `tests/rewise.Tests/TestSessionIsolationTests.cs` (nowy)

**Intent**: Migracja jest zastosowana i model zgodny ze snapshotem; kolumna, której nie da się odtworzyć później, jest w bazie `NOT NULL`. Nowe encje podlegają barierze tak jak artykuły.

**Contract**:
- `MigrationTests`: asercja `_AddTestSessions` na liście zastosowanych; nowy test: `answers.is_post_add` istnieje, `boolean`, `is_nullable = NO`, bez `column_default` (odczyt `information_schema.columns` — testy są poza `BarrierGuardTests`).
- `TestSessionIsolationTests` (wzór: `ArticleIsolationTests`): konto B nie widzi testu, pozycji ani odpowiedzi konta A; kontekst bez konta widzi zero wierszy i nie może zapisać; zmiana `AccountId` istniejącego wiersza rzuca.
- Testy indeksów w bazie: drugi test `is_post_add` dla tego samego artykułu i drugi nieukończony test dla artykułu → `DbUpdateException`; odpowiedź z `question_id` spoza testu → naruszenie FK.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Migracja stosuje się lokalnie: `dotnet ef database update`
- Brak zaległych zmian modelu: `dotnet ef migrations has-pending-model-changes`
- Testy przechodzą (w tym `MigrationTests`, `TestSessionIsolationTests`, `BarrierGuardTests`): `dotnet test rewise.sln`

#### Manual Verification:

- W pgAdminie `answers.is_post_add` jest `boolean NOT NULL` bez domyślnej wartości, a `test_sessions` ma oba indeksy częściowe

**Implementation Note**: Po tej fazie i przejściu weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przed fazą 2 — tej migracji nie da się „naprawić później” dla danych, które już zapiszą.

---

## Faza 2: Endpointy testu

### Overview

Start/wznowienie testu, odczyt stanu bez klucza, ocena odpowiedzi po stronie serwera; szczegóły artykułu tracą pytania z kluczem, a zyskują liczbę pytań i podsumowanie testu po dodaniu.

### Changes Required:

#### 1. Endpointy testów

**File**: `Api/TestSessionEndpoints.cs` (nowy), `Program.cs`

**Intent**: Cały cykl testu przez grupę `/api` z filtrem konta; każde zapytanie idzie przez filtrowane `DbSet`y, więc obcy artykuł lub test to 404.

**Contract**:
- `POST /api/articles/{id}/tests` → artykuł obcy/nieistniejący: 404; nie `Ready`: 409. Istnieje nieukończony test artykułu → `200` z jego stanem. W przeciwnym razie tworzy `TestSession` (`IsPostAdd` = artykuł nie ma jeszcze żadnego testu) i `TestSessionQuestion` dla wszystkich pytań artykułu w kolejności `Position` (pozycje 1..N) w jednym `SaveChanges` → `201` z `Location: /api/tests/{testId}`. Naruszenie indeksu częściowego przy równoległym starcie → zwraca istniejący test (patrz Critical Implementation Details).
- `GET /api/tests/{id}` → `TestSessionResponse(Id, ArticleId, ArticleTitle, IsPostAdd, StartedAt, CompletedAt, CorrectCount, IncorrectCount, Questions)`, gdzie `Questions` to `TestQuestionResponse(QuestionId, Position, Text, Options, Answer?)`, a `Answer` = `TestAnswerResponse(SelectedOptionIndex, IsCorrect, CorrectOptionIndex)` **tylko dla pytań z odpowiedzią**. DTO pytania nie ma pola z poprawną odpowiedzią.
- `POST /api/tests/{id}/answers` z `SubmitAnswerRequest(Guid? QuestionId, int? SelectedOptionIndex)` → 404 test obcy/nieistniejący; 400 brak pól, indeks poza 0–3 albo pytanie spoza testu; 409 test ukończony albo pytanie już ma odpowiedź; 409 przy `DbUpdateConcurrencyException`. Sukces → `200` `AnswerResultResponse(IsCorrect, CorrectOptionIndex, Completed, CorrectCount, IncorrectCount)`. Zapis: `Answer` z `IsPostAdd = session.IsPostAdd`, `session.UpdatedAt = now`, a gdy to ostatnie pytanie — `session.CompletedAt = now`, wszystko w jednym `SaveChanges`.
- Odpowiedzi można udzielać w dowolnej kolejności pytań testu; UI prowadzi po pozycjach.
- `Program.cs`: `api.MapTestSessionEndpoints();` obok `MapArticleEndpoints()`.

#### 2. Szczegóły artykułu bez klucza

**File**: `Api/ArticleEndpoints.cs`

**Intent**: Poprawna odpowiedź przestaje wychodzić z endpointu szczegółów (F5); ekran artykułu dostaje dokładnie to, czego potrzebuje do „Start test” / „Continue test” / wyniku.

**Contract**: `ArticleDetailsResponse` traci `Questions` (i rekord `QuestionResponse` znika), zyskuje `QuestionCount` (int, 0 poza `Ready`) i `PostAddTest` (`PostAddTestSummary(Id, CompletedAt, CorrectCount, IncorrectCount)` albo `null`) — podsumowanie testu artykułu z `IsPostAdd = true`.

#### 3. Testy endpointów

**File**: `tests/rewise.Tests/TestSessionEndpointsTests.cs` (nowy), `tests/rewise.Tests/ArticleEndpointsTests.cs`

**Intent**: Reguła post_add, niewidoczność klucza i ocena są sprawdzone testem, nie przeglądem — pominięcie flagi nie rzuca błędu, tylko po cichu psuje sygnał FR-011.

**Contract** (seed: `SeedArticleAsync(..., Ready, questionPositions: [1, 2, 3])`):
- pierwszy start → 201, `IsPostAdd = true`, pytania w kolejności `Position`;
- drugi start przy nieukończonym teście → 200 i ten sam `Id`, nadal jeden wiersz w `test_sessions`;
- po ukończeniu testu kolejny start → 201, `IsPostAdd = false`, a zapisane odpowiedzi tego testu mają `is_post_add = false`; odpowiedzi pierwszego testu — `true`;
- przerwany test post_add (część odpowiedzi) → start zwraca go, wznowienie nie tworzy testu bez flagi;
- artykuł `Queued`/`Generating`/`Failed` → 409; artykuł i test innego konta → 404 (start, odczyt, odpowiedź);
- JSON `GET /api/tests/{id}` przed odpowiedzią nie zawiera `correctOptionIndex` w żadnym pytaniu; po odpowiedzi zawiera go tylko dla pytania z odpowiedzią;
- odpowiedź poprawna i błędna → `IsCorrect` zgodnie z seedem (`position % 4`); powtórna odpowiedź → 409; indeks 4 i pytanie spoza testu → 400;
- ostatnia odpowiedź → `Completed = true`, liczniki zgodne; odpowiedź do ukończonego testu → 409;
- dwa równoległe starty (`Task.WhenAll`) → jeden test `is_post_add` dla artykułu, oba wywołania zwracają ten sam `Id`;
- `ArticleEndpointsTests`: szczegóły `Ready` nie zawierają `questions` ani `correctOptionIndex`, zawierają `questionCount` i `postAddTest` (null → po starcie z `completedAt: null` → po ukończeniu z licznikami).

#### 4. Plik REST

**File**: `rewise.http`

**Intent**: Ręczny przebieg: start testu, odczyt, odpowiedź.

**Contract**: trzy żądania na zmiennych `@articleId` / `@testId`, w stylu istniejących żądań artykułów.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy przechodzą (w tym `TestSessionEndpointsTests`, `ArticleEndpointsTests`, `BarrierGuardTests`): `dotnet test rewise.sln`

#### Manual Verification:

- Przez `rewise.http` lub Swagger: start → odpowiedzi → ukończenie; w pgAdminie odpowiedzi pierwszego testu mają `is_post_add = true`, a drugiego (start po ukończeniu) — `false`

**Implementation Note**: Po tej fazie i przejściu weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przed fazą 3.

---

## Faza 3: Frontend i dokumentacja

### Overview

Ekran testu pytanie po pytaniu z informacją zwrotną i wynikiem, strona artykułu bez klucza z wejściem do testu, aktualizacja reguł projektu.

### Changes Required:

#### 1. Serwis testów i typy artykułu

**File**: `web/src/app/tests/tests.ts` (nowy), `web/src/app/articles/articles.ts`

**Intent**: Jedno miejsce kontaktu z endpointami testów; typ artykułu odzwierciedla nowy DTO, więc kompilator wyłapie każde użycie usuniętego klucza.

**Contract**: `Tests` (`providedIn: 'root'`): `start(articleId)` → `TestSession`, `get(testId)`, `answer(testId, questionId, selectedOptionIndex)` → `AnswerResult`, z `timeout(API_TIMEOUT_MS)` jak w `Articles`. Typy `TestSession`, `TestQuestion`, `TestAnswer`, `AnswerResult` bez pola poprawnej odpowiedzi w `TestQuestion`. `ArticleDetail` traci `questions` (i `ArticleQuestion`), zyskuje `questionCount` i `postAddTest`.

#### 2. Ekran testu

**File**: `web/src/app/test/test.ts`, `test.html`, `test.css` (nowe), `web/src/app/app.routes.ts`

**Intent**: Rytm quizu: jedno pytanie na ekranie, odpowiedź jednym kliknięciem, natychmiastowa ocena z serwera, potem „Next”; po ostatnim — wynik.

**Contract**:
- Trasa `tests/:id` z `authGuard`, lazy `loadComponent`.
- Po wejściu `get(id)`; bieżące pytanie = pierwsze bez odpowiedzi (wznowienie); nagłówek „Question k of N”.
- Wybór wariantu → `answer(...)`; w trakcie żądania warianty zablokowane; po odpowiedzi „Correct”/„Incorrect”, zaznaczony poprawny i wybrany wariant, przycisk „Next” (na ostatnim pytaniu „See result”).
- 409 przy odpowiedzi → ponowne `get(id)` i kontynuacja od stanu serwera; 404 → komunikat „Test not found” z linkiem do biblioteki; inny błąd → komunikat i możliwość ponowienia kliknięcia.
- Ukończony test: „N correct, M incorrect”; gdy `isPostAdd` — zdanie, że wynik testu po dodaniu nie wpływa na dobór pytań w przyszłych sesjach; link „Back to the article”.

#### 3. Strona artykułu

**File**: `web/src/app/article/article.ts`, `article.html`, `article.css`

**Intent**: Po `Ready` żadnej treści pytań ani klucza — tylko wejście do testu albo jego wynik.

**Contract**: blok `Ready`: „N questions”; `postAddTest == null` → „Start test” (`Tests.start` → nawigacja na `/tests/{id}`, błąd start → komunikat); `postAddTest.completedAt == null` → „Continue test” (nawigacja na `/tests/{postAddTest.id}`); ukończony → „Post-add test: N correct, M incorrect”. Usunięte `ol.questions`, `.correct`, `.correct-label`.

#### 4. Testy frontendu

**File**: `web/src/app/tests/tests.spec.ts`, `web/src/app/test/test.spec.ts` (nowe), `web/src/app/article/article.spec.ts`

**Intent**: Wzorce z istniejących specyfikacji (`HttpTestingController`, stub `ActivatedRoute`, `fixture.whenStable()`).

**Contract**: serwis — właściwe URL-e i metody; ekran testu — wznowienie od pierwszego pytania bez odpowiedzi, informacja zwrotna po odpowiedzi, zablokowane warianty w trakcie, 409 → przeładowanie stanu, wynik z notatką post_add; strona artykułu — test „shows the questions with the correct answer marked” zastąpiony trzema stanami (Start / Continue / wynik) i asercją, że w DOM nie ma żadnego wariantu odpowiedzi.

#### 5. Dokumentacja

**File**: `CLAUDE.md`

**Intent**: Reguły odzwierciedlają stan po S-03; nazwa kolumny jest potwierdzona.

**Contract**: w „Hard rules” usunięte „(Column name assumed; confirm it at the first migration.)” i dopisane, że wartość ustala serwer (pierwszy test artykułu) i odpowiedź kopiuje ją z testu; w „Repository state” — encje testu, endpointy, migracja `AddTestSessions`, nowe klasy testów, ekran `/tests/:id`, szczegóły artykułu bez klucza; „no answers, tests or sessions yet” zamienione na aktualny stan.

### Success Criteria:

#### Automated Verification:

- Testy frontendu przechodzą: `npm test -- --watch=false` (w `web/`)
- Lint czysty: `npm run lint` (w `web/`)
- Build frontendu: `npm run build` (w `web/`)
- Testy backendu nadal przechodzą: `dotnet test rewise.sln`

#### Manual Verification:

- W przeglądarce (API z VS, generator `Sample`): dodanie artykułu → `Ready` → „Start test” → 5 pytań z informacją zwrotną → wynik z notatką post_add → strona artykułu pokazuje wynik
- Zamknięcie karty po 2 odpowiedziach i powrót na stronę artykułu → „Continue test” wznawia od 3. pytania
- W DevTools (Network) odpowiedzi `GET /api/articles/{id}` i `GET /api/tests/{id}` przed udzieleniem odpowiedzi nie zawierają `correctOptionIndex`
- Rytm quizu: przejście do kolejnego pytania bez zauważalnej zwłoki

**Implementation Note**: Po tej fazie i przejściu weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie.

---

## Testing Strategy

### Unit Tests:

- Frontend: serwis `Tests` i komponenty `Test`/`Article` na `HttpTestingController`.

### Integration Tests:

- Testcontainers (`postgres:18`): migracja i kolumna `is_post_add NOT NULL`; izolacja trzech encji; reguła post_add (pierwszy test, wznowienie, kolejny test); niewidoczność klucza w JSON; ocena i niezmienność odpowiedzi; ukończenie; równoległy start.

### Manual Testing Steps:

1. Dodać artykuł na generatorze `Sample`, poczekać na `Ready`, przejść test do końca, sprawdzić licznik.
2. Rozpocząć test drugiego artykułu, zamknąć kartę po 2 odpowiedziach, wrócić — test wznawia się.
3. Przez `rewise.http` uruchomić kolejny test ukończonego artykułu i w pgAdminie porównać `is_post_add` obu testów.

## Performance Considerations

Jedno żądanie na odpowiedź, każde to kilka zapytań po indeksach (`test_session_id`, klucz główny) — bez wpływu na rytm quizu lokalnie. Zimny start po wdrożeniu rozstrzyga pomiar w F-01.

## Migration Notes

Tabele są nowe i puste, więc `is_post_add` nie potrzebuje wartości domyślnej ani backfillu. Zgodnie z regułą z CLAUDE.md migracja idzie osobnym krokiem przed przełączeniem ruchu; rollback obrazu nie usunie tabel, a stary obraz ich nie dotyka.

## References

- Roadmap S-03 i uwaga F5: `context/foundation/roadmap.md`
- Przegląd S-02 (F5, F9): `context/changes/article-paste-question-generation/reviews/impl-review.md`
- Wzorzec encji i bariery: `Data/Article.cs`, `Data/RewiseDbContext.cs:79-137`
- Wzorzec endpointów: `Api/ArticleEndpoints.cs`
- Wzorzec testów: `tests/rewise.Tests/ArticleEndpointsTests.cs:340-397`, `tests/rewise.Tests/ArticleIsolationTests.cs`
- Lekcja o barierze: `context/foundation/lessons.md`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Model danych i migracja

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — aeef901
- [x] 1.2 Migracja stosuje się lokalnie: `dotnet ef database update` — aeef901
- [x] 1.3 Brak zaległych zmian modelu: `dotnet ef migrations has-pending-model-changes` — aeef901
- [x] 1.4 Testy przechodzą (w tym `MigrationTests`, `TestSessionIsolationTests`, `BarrierGuardTests`): `dotnet test rewise.sln` — aeef901

#### Manual

- [x] 1.5 W pgAdminie `answers.is_post_add` jest `boolean NOT NULL` bez domyślnej wartości, a `test_sessions` ma oba indeksy częściowe — aeef901

### Phase 2: Endpointy testu

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 345da4b
- [x] 2.2 Testy przechodzą (w tym `TestSessionEndpointsTests`, `ArticleEndpointsTests`, `BarrierGuardTests`): `dotnet test rewise.sln` — 345da4b

#### Manual

- [x] 2.3 Przez `rewise.http` lub Swagger: start → odpowiedzi → ukończenie; w pgAdminie odpowiedzi pierwszego testu mają `is_post_add = true`, a drugiego (start po ukończeniu) — `false` — 345da4b

### Phase 3: Frontend i dokumentacja

#### Automated

- [x] 3.1 Testy frontendu przechodzą: `npm test -- --watch=false` (w `web/`) — 5c807cc
- [x] 3.2 Lint czysty: `npm run lint` (w `web/`) — 5c807cc
- [x] 3.3 Build frontendu: `npm run build` (w `web/`) — 5c807cc
- [x] 3.4 Testy backendu nadal przechodzą: `dotnet test rewise.sln` — 5c807cc

#### Manual

- [x] 3.5 W przeglądarce (API z VS, generator `Sample`): dodanie artykułu → `Ready` → „Start test” → 5 pytań z informacją zwrotną → wynik z notatką post_add → strona artykułu pokazuje wynik — 5c807cc
- [x] 3.6 Zamknięcie karty po 2 odpowiedziach i powrót na stronę artykułu → „Continue test” wznawia od 3. pytania — 5c807cc
- [x] 3.7 W DevTools (Network) odpowiedzi `GET /api/articles/{id}` i `GET /api/tests/{id}` przed udzieleniem odpowiedzi nie zawierają `correctOptionIndex` — 5c807cc
- [x] 3.8 Rytm quizu: przejście do kolejnego pytania bez zauważalnej zwłoki — 5c807cc
