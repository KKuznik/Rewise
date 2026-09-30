# Sesja przekrojowa jednym przyciskiem — plan implementacji

## Overview

S-05 z roadmapy: użytkownik jednym przyciskiem w bibliotece uruchamia sesję o stałej liczbie pytań (10) dobranych z całej swojej biblioteki (FR-009). Gdy w puli jest mniej pytań, zamiast sesji dostaje komunikat, ile materiału brakuje. Po ostatniej odpowiedzi widzi liczbę odpowiedzi poprawnych i błędnych (FR-010). Na tym etapie dobór jest celowo losowy, a regułę z historii odpowiedzi (FR-011) dołoży S-06, podmieniając tylko selektor pytań, a nie sesję.

## Current State Analysis

- **Model danych przewiduje sesję przekrojową.** `TestSession.ArticleId` jest `Guid?`, a komentarz nazywa przypadek `null` sesją przekrojową (`Data/TestSession.cs:3-12`). FK do `Article` ma `Restrict` i jest opcjonalny (`Data/RewiseDbContext.cs:95`). S-03 zaplanował to wprost: „S-05 użyje tych samych tabel” (`context/archive/2026-09-30-post-add-article-test/plan.md:44`).
- **Przebieg testu działa bez artykułu.** `GET /api/tests/{id}` i `POST /api/tests/{id}/answers` (`Api/TestSessionEndpoints.cs:47-49`) nie zakładają artykułu. Ocena idzie przez zamrożone `TestSessionQuestion`, `Answer.IsPostAdd` kopiuje się z testu (`:218`), a tytuł ładuje się tylko przy `ArticleId` (`:271-279`). `TestSessionResponse` ma już `ArticleId`/`ArticleTitle` jako nullable (`:17-27`).
- **Brak startu sesji i brak ochrony przed drugą otwartą sesją.** Jedyny start testu to `POST /api/articles/{id}/tests` (`:45`). Oba częściowe indeksy unikalne stoją na `article_id` (`Data/RewiseDbContext.cs:99-106`), a przy `NULL` Postgres ich nie egzekwuje. Dwie otwarte sesje jednego konta są więc dziś dopuszczalne dla bazy.
- **Nic w bazie nie zabrania sesji bez artykułu z `is_post_add = true`.** Reguła „post-add = pierwszy test artykułu” (`Api/TestSessionEndpoints.cs:76`) żyje wyłącznie w kodzie startu testu artykułu.
- **Frontend częściowo gotowy.** `/tests/:id` przy `articleId === null` linkuje do biblioteki (`web/src/app/test/test.html:54-58`), ale w nagłówku pokazuje ogólne „Test” (`:5`). `Tests` (`web/src/app/tests/tests.ts`) zna tylko start testu artykułu. Biblioteka (`web/src/app/library/library.html`) nie ma przycisku sesji.
- **Podsumowania artykułów nie widzą sesji.** `openTestId`, `lastCompletedTest`, `postAddTest`, `lastTest`, `completedTestCount` filtrują po `ArticleId == a.Id` (`Api/ArticleEndpoints.cs:140-218`), więc sesja z `ArticleId = null` do nich nie wchodzi. Tak ma zostać.

## Desired End State

- W bibliotece, nad listą artykułów, jest przycisk „Start session”. Gdy konto ma nieukończoną sesję, w jego miejscu jest link „Continue session”.
- „Start session” przy puli ≥ 10 pytań tworzy sesję 10 różnych pytań w losowej kolejności i przenosi na `/tests/{id}`. Przy puli < 10 zostaje w bibliotece i pokazuje komunikat, np. „A session needs 10 questions; you have 4 (6 missing). Finish the first test of 2 articles to add their questions.” Drugie zdanie pojawia się tylko wtedy, gdy są artykuły czekające na pierwszy test.
- Pula to pytania artykułów `Ready`, które mają **ukończony** test post-add. Świeżo dodany artykuł nie trafia do sesji, dopóki użytkownik nie skończy jego pierwszego testu.
- Sesja przebiega jak test artykułu: pytanie po pytaniu, ocena na serwerze, wznowienie od pierwszego pytania bez odpowiedzi. Nagłówek to „Cross-library session”, a ekran końca pokazuje „X correct, Y incorrect” i link do biblioteki.
- Każda odpowiedź w sesji ma `is_post_add = false`. Baza odrzuca sesję bez artykułu z `is_post_add = true` i drugą nieukończoną sesję tego samego konta.
- Żadne konto nie widzi pytań, sesji ani otwartej sesji innego konta.

Weryfikacja: `dotnet test rewise.sln`, w `web/`: `npm test -- --watch=false`, `npm run lint`, `npm run build`, ręczny przebieg w przeglądarce na generatorze `Sample`.

### Key Discoveries:

- `Api/TestSessionEndpoints.cs:70-73,115-128` — wzorzec „otwarty test się wznawia, a wyścig rozstrzyga indeks unikalny i przegrany zwraca zwycięzcę”. Sesja powtarza go 1:1, zmienia się tylko klucz: konto zamiast artykułu.
- `Api/TestSessionEndpoints.cs:254-259` — `LoadExistingStateAsync`/`LoadStateAsync` są prywatne w tym pliku, więc nowe endpointy sesji trafiają do tego samego pliku.
- `Data/RewiseDbContext.cs:99-106` — częściowe indeksy nazwane jawnie (`HasDatabaseName`) i nazwane w modelu (drugi argument `HasIndex`). Bez tego dwa indeksy na tych samych kolumnach zlewają się w jeden.
- `Articles/ArticleOptions.cs` + `Program.cs:65-66` — wzorzec opcji z walidacją przy starcie (`BindConfiguration` + `ValidateDataAnnotations` + `ValidateOnStart`).
- `tests/rewise.Tests/ApiFactory.cs:144,179` — `SeedArticleAsync` (z `questionPositions`) i `SeedTestSessionAsync(isPostAdd, completedAt, …)` wystarczą do zbudowania puli w testach bez nowych seederów.
- `tests/rewise.Tests/MigrationTests.cs` — `Model_has_no_changes_missing_a_migration` wyłapie zmianę modelu bez migracji. Nowa migracja trafia też do listy `Assert.Contains`.
- .NET 8 ma `Random.Shuffle<T>(T[])` (nowość w .NET 8), więc losowanie bez zwracania nie wymaga własnego algorytmu.

## What We're NOT Doing

- Doboru według historii odpowiedzi (FR-011): S-06 podmienia implementację `ISessionQuestionSelector`.
- Wyłączania artykułu z losowania (FR-006): S-07 dołoży warunek do reguły puli.
- Porzucania otwartej sesji i „przelosowania”: otwarta sesja zawsze się wznawia.
- Wyniku ostatniej sesji ani historii sesji w bibliotece: wynik tylko na ekranie końca sesji (FR-010).
- Wskazania błędnych pytań po sesji: PRD Non-Goals, otwarte pytanie 4.
- Proaktywnego wyliczania puli w bibliotece: komunikat o brakach przychodzi wyłącznie z odpowiedzi 409 na start.
- Równego rozkładu miejsc po artykułach: losowanie jednostajne z całej puli.
- Zmian w testach artykułu, w regule `is_post_add` testu artykułu i w podsumowaniach artykułów.
- Limitu liczby sesji na dobę: sesja nie woła modelu, więc nie kosztuje nic poza bazą.

## Implementation Approach

Najpierw API i baza: opcja `Sessions:QuestionCount`, selektor za interfejsem, dwa endpointy w pliku testów i migracja z indeksem i ograniczeniem CHECK. Wszystko pokrywają testy integracyjne na Testcontainers. Potem frontend: metody w `Tests`, blok sesji w bibliotece, nagłówek w `/tests/:id`, specy i dokumentacja. Nowa sesja to zwykły `TestSession` z `ArticleId = null` i `IsPostAdd = false`, więc odpowiedzi, ocena, wznowienie i wynik idą istniejącymi ścieżkami.

Definicje, które obie fazy stosują dosłownie:

- **Artykuł kwalifikujący się** — `generation_status = Ready` **i** istnieje test tego artykułu z `is_post_add = true` i `completed_at IS NOT NULL`.
- **Artykuł czekający na pierwszy test** — `Ready` i bez ukończonego testu post-add. Obejmuje też artykuł z otwartym, nieukończonym testem post-add.
- **Pula** — wszystkie pytania artykułów kwalifikujących się, każde raz.
- **Próg** — `Sessions:QuestionCount` (domyślnie 10). Sesja powstaje wtedy i tylko wtedy, gdy `|pula| ≥ QuestionCount`, i ma dokładnie `QuestionCount` pytań. Brak drugiej wartości progu: próg = wielkość sesji.
- **Otwarta sesja** — `TestSession` konta z `article_id IS NULL` i `completed_at IS NULL`. Najwyżej jedna na konto.
- **Start** — otwarta sesja istnieje → `200` z jej stanem, bez sprawdzania puli (jej pytania są zamrożone). Inaczej pula < próg → `409` z licznikami. Inaczej selektor wybiera `QuestionCount` różnych id, zapis sesji i pytań na pozycjach 1..N w jednym `SaveChanges` → `201`.

## Critical Implementation Details

- **Kolejność sprawdzeń przy starcie.** Najpierw otwarta sesja, dopiero potem pula. Pula mogła od startu zmaleć (S-07), a przerwana sesja i tak musi dać się dokończyć.
- **Kolejność pytań to wynik selektora.** `Position` = indeks w liście zwróconej przez selektor + 1. Endpoint nie sortuje jej po artykule ani po `Position` pytania, inaczej losowa kolejność by znikała.

## Faza 1: API i baza — start, wznowienie i pula sesji

### Overview

Serwer umie założyć albo wznowić sesję przekrojową, odmawia jej z licznikami przy zbyt małej puli, a baza pilnuje jednej otwartej sesji na konto i braku flagi post-add w sesji.

### Changes Required:

#### 1. Opcje sesji

**File**: `Sessions/SessionOptions.cs` (nowy), `appsettings.json`, `Program.cs`

**Intent**: Wielkość sesji i próg wejścia (otwarte pytania 2 i 10 PRD) jako jedna wartość konfigurowalna, walidowana przy starcie jak `ArticleOptions`.

**Contract**: `SessionOptions { const SectionName = "Sessions"; [Range(1, 100)] int QuestionCount = 10 }`. Sekcja `"Sessions": { "QuestionCount": 10 }` w `appsettings.json`. Rejestracja `AddOptions<SessionOptions>().BindConfiguration(...).ValidateDataAnnotations().ValidateOnStart()`.

#### 2. Selektor pytań

**File**: `Sessions/ISessionQuestionSelector.cs`, `Sessions/RandomSessionQuestionSelector.cs` (nowe), `Program.cs`

**Intent**: Wybór pytań za interfejsem, żeby S-06 podmieniło tylko implementację. S-05 losuje jednostajnie bez zwracania, w losowej kolejności.

**Contract**: `Task<IReadOnlyList<Guid>> SelectAsync(IReadOnlyCollection<Guid> pool, int count, CancellationToken)` zwraca `count` różnych id z `pool` w kolejności sesji. `count > pool.Count` rzuca `ArgumentOutOfRangeException`, bo próg sprawdza wywołujący. Rejestracja `AddScoped` (S-06 wstrzyknie `RewiseDbContext`). Implementacja: kopia puli do tablicy, `Random.Shared.Shuffle`, pierwsze `count`.

#### 3. Model i migracja

**File**: `Data/RewiseDbContext.cs`, `Data/TestSession.cs` (komentarze), `Migrations/<ts>_AddCrossLibrarySessions.cs` (+ Designer, snapshot)

**Intent**: Baza, nie odczyt w kodzie, rozstrzyga wyścig dwóch startów sesji, a sesja bez artykułu nigdy nie niesie flagi post-add, której S-06 nie umiałoby potem odróżnić.

**Contract**:
- Częściowy indeks unikalny na `account_id`, filtr `article_id IS NULL AND completed_at IS NULL`, nazwa w modelu `"OpenSessionPerAccount"`, `HasDatabaseName("ix_test_sessions_account_id_open_session")`.
- `ToTable(t => t.HasCheckConstraint("ck_test_sessions_session_not_post_add", "article_id IS NOT NULL OR NOT is_post_add"))`.
- Migracja wygenerowana przez `dotnet ef migrations add AddCrossLibrarySessions`. `Up` tworzy indeks i ograniczenie, `Down` usuwa tylko je (bez danych). Uruchamiana wyłącznie przez `dotnet ef database update`.

#### 4. Endpointy sesji

**File**: `Api/TestSessionEndpoints.cs`

**Intent**: Start/wznowienie sesji i odczyt id otwartej sesji dla biblioteki. Wszystkie zapytania idą przez filtrowane `DbSet`-y (FR-003), bez `IgnoreQueryFilters` i bez surowego SQL.

**Contract**:
- `POST /api/sessions` → `201 Created` (`Location: /api/tests/{id}`) z `TestSessionResponse` dla nowej sesji. `200 OK` z `TestSessionResponse` otwartej sesji. `409` `ProblemDetails` z `detail` i rozszerzeniami `requiredQuestions`, `availableQuestions`, `missingQuestions`, `articlesAwaitingFirstTest` przy puli < progu.
- `GET /api/sessions/open` → `200 { "id": "<guid>" }` (`OpenSessionResponse(Guid Id)`) albo `204` bez treści.
- Nowa sesja: `ArticleId = null`, `IsPostAdd = false` (stała, nigdy z żądania), `StartedAt = UpdatedAt = now` z `TimeProvider`.
- Wyścig: `DbUpdateException` z naruszeniem `ix_test_sessions_account_id_open_session` → `ChangeTracker.Clear()`, odczyt otwartej sesji i `200` z jej stanem. Jeśli jej nie ma, `409` „reload and try again”. Wzorzec jak `:115-128`.
- Pula liczona jednym zapytaniem po pytaniach artykułów kwalifikujących się (podzapytanie `Any` po `TestSessions` z `IsPostAdd && CompletedAt != null`), a `articlesAwaitingFirstTest` osobnym `Count` po artykułach `Ready` bez takiego testu.
- `SessionOptions` przez `IOptions<SessionOptions>`, selektor wstrzyknięty do handlera.
- Komentarz nagłówkowy klasy i rekordu `TestSessionResponse` uaktualniony o sesję (dziś mówi tylko o teście artykułu).

#### 5. Testy integracyjne i jednostkowe

**File**: `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs` (nowy), `tests/rewise.Tests/TestSessionIsolationTests.cs`, `tests/rewise.Tests/MigrationTests.cs`, `tests/rewise.Tests/RandomSessionQuestionSelectorTests.cs` (nowy)

**Intent**: Każda decyzja z planu jako nazwany test. Pula i `is_post_add` to sygnał dla S-06, a ich błąd nie rzuca wyjątku, tylko po cichu psuje dane.

**Contract**: testy (nazwy orientacyjne):
- `Start_below_the_threshold_returns_409_with_the_missing_count`: 1 artykuł kwalifikujący się z 5 pytaniami, więc `available = 5`, `missing = 5`, `required = 10`, i nic nie zostaje zapisane.
- `Articles_without_a_completed_post_add_test_are_not_in_the_pool`: artykuł `Ready` bez testu i artykuł z otwartym testem post-add są liczone w `articlesAwaitingFirstTest`, nie w `availableQuestions`. Artykuł `Queued`/`Failed` nie liczy się nigdzie.
- `Start_with_exactly_the_threshold_creates_a_session_of_all_pool_questions`: 2 × 5, więc `201`, 10 pytań, `articleId = null`, `isPostAdd = false`, bez klucza odpowiedzi.
- `Start_with_a_larger_pool_picks_distinct_questions_from_the_pool`: 3 × 5, więc 10 różnych id, wszystkie z puli.
- `Second_start_resumes_the_open_session` (`200`, to samo id) i `Start_after_completion_creates_a_new_session`.
- `Open_session_is_resumed_even_when_the_pool_is_below_the_threshold`.
- `Answers_in_a_session_are_not_post_add_and_complete_it`: 10 odpowiedzi przez `/api/tests/{id}/answers`, wszystkie wiersze `answers` mają `is_post_add = false`, ostatnia zwraca `completed = true` i liczniki.
- `Concurrent_starts_return_one_session`: dwa równoległe POST, jedno id i jeden wiersz sesji.
- `Open_session_endpoint_returns_204_then_the_id`.
- `Another_accounts_questions_never_enter_the_pool_and_its_session_is_invisible`: pula konta B nie zawiera pytań A, `GET /api/tests/{sesja A}` jako B daje 404, `GET /api/sessions/open` jako B daje 204.
- `An_open_session_does_not_affect_article_tests`: `openTestId` artykułu zostaje `null`, a start testu artykułu działa.
- W `TestSessionIsolationTests`: `A_second_open_session_for_an_account_is_rejected_by_the_database`, `Two_accounts_can_each_have_an_open_session`, `A_post_add_session_without_an_article_is_rejected_by_the_database`.
- W `MigrationTests`: `Assert.Contains(..._AddCrossLibrarySessions)`.
- `RandomSessionQuestionSelectorTests`: zwraca `count` różnych id z puli; `count > pool.Count` rzuca wyjątek; `count == pool.Count` zwraca permutację puli.

#### 6. `rewise.http`

**File**: `rewise.http`

**Intent**: Ręczne przejście sesji z edytora, jak dla testu artykułu.

**Contract**: żądania `GET /api/sessions/open` i `POST /api/sessions` z tokenem, obok istniejących żądań testu.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Wszystkie testy przechodzą (w tym nowe sesji, izolacji, migracji, selektora): `dotnet test rewise.sln`
- Migracja stosuje się na lokalnej bazie: `dotnet ef database update`
- `BarrierGuardTests` przechodzi bez nowego `// barrier-exception:` (brak `IgnoreQueryFilters`/surowego SQL w nowym kodzie)

#### Manual Verification:

- Przez `rewise.http` albo Swagger: przy puli < 10 `POST /api/sessions` zwraca 409 z czterema licznikami; po dojściu do 10 zwraca 201; drugi POST zwraca 200 z tym samym id
- W pgAdmin/psql: nowa sesja ma `article_id IS NULL`, `is_post_add = false`, a jej odpowiedzi `is_post_add = false`

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 2.

---

## Faza 2: Frontend i dokumentacja — przycisk sesji, komunikat o brakach, wynik

### Overview

Biblioteka uruchamia albo wznawia sesję jednym przyciskiem i tłumaczy brak materiału. Istniejący ekran testu prowadzi sesję i pokazuje wynik. Dokumentacja opisuje nowy stan.

### Changes Required:

#### 1. Serwis `Tests`

**File**: `web/src/app/tests/tests.ts`, `web/src/app/tests/tests.spec.ts`

**Intent**: Wywołania sesji i mapowanie błędu startu na komunikat w jednym miejscu, obok `startTestFailure`.

**Contract**: `startSession(): Observable<TestSession>` (`POST /api/sessions`). `openSession(): Observable<string | null>` (`GET /api/sessions/open`, `204` → `null`). `startSessionFailure(error): { message: string }`: przy `409` z `missingQuestions` tekst „A session needs {required} questions; you have {available} ({missing} missing).”, a przy `articlesAwaitingFirstTest > 0` dopisek „Finish the first test of {n} article(s) to add their questions.”. Inny `409` daje „The session could not start right now. Reload the page and try again.”, reszta „Could not start the session. Try again.”. Wszystkie z `timeout(API_TIMEOUT_MS)`. Specy pokrywają każdą gałąź, w tym liczbę pojedynczą i mnogą artykułów.

#### 2. Blok sesji w bibliotece

**File**: `web/src/app/library/library.ts`, `library.html`, `library.css`, `library.spec.ts`

**Intent**: Jeden przycisk dla FR-009 nad listą artykułów, z informacją o otwartej sesji i komunikatem o brakach pod przyciskiem.

**Contract**:
- Przy wejściu `openSession()`. Z id: link „Continue session” na `/tests/{id}` (bez POST). Z `null` albo błędem odczytu: przycisk „Start session”. POST i tak wznawia otwartą sesję, więc błąd odczytu nie blokuje.
- Klik: przycisk wyłączony z etykietą „Starting…”, `startSession()`, potem nawigacja na `/tests/{id}`. Odrzucona nawigacja oddaje przycisk, jak `startTest`. Błąd daje komunikat z `startSessionFailure` pod przyciskiem (`role="alert"`), a przycisk wraca.
- Blok widoczny niezależnie od stanu listy (także „No articles yet”). Wtedy start daje po prostu komunikat o brakach.
- Specy: etykieta zależna od `openSession`, nawigacja po sukcesie, komunikat 409 z licznikami, generyczny komunikat, przycisk wraca po błędzie.

#### 3. Nagłówek sesji na ekranie testu

**File**: `web/src/app/test/test.html`, `web/src/app/test/test.spec.ts`

**Intent**: Sesja nazywa się sesją, a nie ogólnym „Test”. Wynik i link do biblioteki już działają dla `articleId === null`.

**Contract**: nagłówek `session.articleTitle ?? 'Cross-library session'`. Spec: sesja bez artykułu pokazuje ten nagłówek, wynik „X correct, Y incorrect”, link do biblioteki i brak notki post-add.

#### 4. Dokumentacja

**File**: `CLAUDE.md`, `context/foundation/roadmap.md`

**Intent**: Stan repozytorium i otwarte pytania odzwierciedlają S-05.

**Contract**:
- CLAUDE.md, „Repository state”: sesja przekrojowa (`POST /api/sessions`, `GET /api/sessions/open`, pula = artykuły `Ready` z ukończonym testem post-add, `Sessions:QuestionCount` = 10 = próg, `ISessionQuestionSelector` losowy do S-06), migracja `AddCrossLibrarySessions` na liście, nowe klasy testów, blok sesji w bibliotece. Usunąć „no cross-library sessions”. „Commands”: wzmianka o `Sessions:*` obok `Articles:*`.
- Roadmapa, otwarte pytania: nr 10 rozstrzygnięte (próg = wielkość sesji = 10, konfigurowalne), nr 2 częściowo (liczebność 10, proporcja zostaje dla S-06). Przy S-06 uwaga, że pula obejmuje tylko artykuły z ukończonym testem post-add, a selektor to punkt podmiany. Status S-05 zmienia `/10x-implement`/`/10x-archive`, nie ta faza.

### Success Criteria:

#### Automated Verification:

- Testy frontendu przechodzą: `npm test -- --watch=false` (w `web/`)
- Lint bez błędów: `npm run lint` (w `web/`)
- Build produkcyjny przechodzi: `npm run build` (w `web/`)
- Testy backendu nadal przechodzą: `dotnet test rewise.sln`

#### Manual Verification:

- Na generatorze `Sample`: po dodaniu jednego artykułu i ukończeniu jego testu po dodaniu „Start session” pokazuje komunikat „you have 5 (5 missing)”; po drugim artykule bez testu komunikat dopisuje „Finish the first test of 1 article”
- Po ukończeniu testu po dodaniu drugiego artykułu „Start session” otwiera sesję 10 pytań z nagłówkiem „Cross-library session”; przerwanie i powrót do biblioteki pokazuje „Continue session”, który wznawia od pierwszego pytania bez odpowiedzi
- Ekran końca sesji pokazuje „X correct, Y incorrect” i link do biblioteki; biblioteka znów pokazuje „Start session”, a podsumowania artykułów („Last test”) nie zmieniły się od sesji
- Drugie konto w innej przeglądarce/oknie prywatnym nie widzi sesji pierwszego (`/tests/{id}` pierwszego → „Test not found”)

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie.

---

## Testing Strategy

### Unit Tests:

- `RandomSessionQuestionSelector`: liczność, brak powtórzeń, podzbiór puli, wyjątek przy `count > pool`.
- `startSessionFailure`: każda gałąź komunikatu, liczba pojedyncza i mnoga artykułów.

### Integration Tests:

- Pula i próg (w tym artykuły bez ukończonego testu post-add, z otwartym post-add, `Queued`/`Failed`).
- Tworzenie, wznowienie (też przy puli poniżej progu), nowa sesja po ukończeniu, wyścig startów.
- Odpowiedzi w sesji: `is_post_add = false` w bazie, ukończenie i liczniki.
- Izolacja kont: pula, odczyt sesji, `GET /api/sessions/open`.
- Baza: indeks jednej otwartej sesji na konto, CHECK dla post-add bez artykułu, migracja w `MigrationTests`.
- Brak wpływu sesji na testy artykułów.

### Manual Testing Steps:

1. `docker compose up -d`, `dotnet ef database update`, API z VS (profil `http`), `npm start` w `web/`.
2. Nowe konto → „Start session”, gdzie komunikat mówi o 10 brakujących pytaniach.
3. Dodać artykuł, przejść jego test po dodaniu → „Start session” pokazuje „5 missing”.
4. Dodać drugi artykuł (bez testu) → komunikat dopisuje „Finish the first test of 1 article”.
5. Przejść test drugiego artykułu → „Start session” otwiera sesję, przerwać po 3 pytaniach, wrócić → „Continue session” wznawia od 4.
6. Dokończyć → wynik, potem biblioteka z „Start session”.
7. Drugie konto → brak dostępu do sesji pierwszego.

## Performance Considerations

Pula to jedno zapytanie po pytaniach z podzapytaniem `EXISTS` po `test_sessions`, a przy skali jednego użytkownika to dziesiątki do setek wierszy. Losowanie idzie w pamięci na id. Istniejące indeksy (`questions(article_id, position)`, `test_sessions(article_id)` z indeksów częściowych i `account_id`) wystarczą. Indeks `test_sessions(article_id, completed_at desc)` z uwagi impl-review S-04 nadal nie jest potrzebny, bo sesje mają `article_id = null` i nie obciążają podsumowań artykułów.

## Migration Notes

`AddCrossLibrarySessions` dodaje wyłącznie indeks częściowy i ograniczenie CHECK. Istniejące wiersze je spełniają: dziś nie ma sesji z `article_id IS NULL`, więc indeks nie wybiera żadnego wiersza, a każdy test ma artykuł, więc CHECK przechodzi. `Down` usuwa oba obiekty bez utraty danych. Migracja jako osobny krok `dotnet ef database update`, nigdy `Database.Migrate()` przy starcie (CLAUDE.md).

## References

- Roadmapa: `context/foundation/roadmap.md` — S-05, S-06 (uwaga z S-03 impl-review F3), otwarte pytania 2, 8, 10
- PRD: FR-009, FR-010, FR-008, sekcja Business Logic
- Wzorzec startu/wznowienia/wyścigu: `Api/TestSessionEndpoints.cs:50-131`
- Model testu i indeksy: `Data/RewiseDbContext.cs:91-129`, `Data/TestSession.cs`
- Poprzednie plany: `context/archive/2026-09-30-post-add-article-test/plan.md`, `context/archive/2026-09-30-article-library-list/plan.md`
- Reguła bariery: `context/foundation/lessons.md`, `tests/rewise.Tests/BarrierGuardTests.cs`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: API i baza — start, wznowienie i pula sesji

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — bb92594
- [x] 1.2 Wszystkie testy przechodzą (w tym nowe sesji, izolacji, migracji, selektora): `dotnet test rewise.sln` — bb92594
- [x] 1.3 Migracja stosuje się na lokalnej bazie: `dotnet ef database update` — bb92594
- [x] 1.4 `BarrierGuardTests` przechodzi bez nowego `// barrier-exception:` (brak `IgnoreQueryFilters`/surowego SQL w nowym kodzie) — bb92594

#### Manual

- [x] 1.5 Przez `rewise.http` albo Swagger: przy puli < 10 `POST /api/sessions` zwraca 409 z czterema licznikami; po dojściu do 10 zwraca 201; drugi POST zwraca 200 z tym samym id — b06db1d
- [x] 1.6 W pgAdmin/psql: nowa sesja ma `article_id IS NULL`, `is_post_add = false`, a jej odpowiedzi `is_post_add = false` — b06db1d

### Phase 2: Frontend i dokumentacja — przycisk sesji, komunikat o brakach, wynik

#### Automated

- [x] 2.1 Testy frontendu przechodzą: `npm test -- --watch=false` (w `web/`) — b06db1d
- [x] 2.2 Lint bez błędów: `npm run lint` (w `web/`) — b06db1d
- [x] 2.3 Build produkcyjny przechodzi: `npm run build` (w `web/`) — b06db1d
- [x] 2.4 Testy backendu nadal przechodzą: `dotnet test rewise.sln` — b06db1d

#### Manual

- [x] 2.5 Na generatorze `Sample`: po dodaniu jednego artykułu i ukończeniu jego testu po dodaniu „Start session” pokazuje komunikat „you have 5 (5 missing)”; po drugim artykule bez testu komunikat dopisuje „Finish the first test of 1 article” — b06db1d
- [x] 2.6 Po ukończeniu testu po dodaniu drugiego artykułu „Start session” otwiera sesję 10 pytań z nagłówkiem „Cross-library session”; przerwanie i powrót do biblioteki pokazuje „Continue session”, który wznawia od pierwszego pytania bez odpowiedzi — b06db1d
- [x] 2.7 Ekran końca sesji pokazuje „X correct, Y incorrect” i link do biblioteki; biblioteka znów pokazuje „Start session”, a podsumowania artykułów („Last test”) nie zmieniły się od sesji — b06db1d
- [x] 2.8 Drugie konto w innej przeglądarce/oknie prywatnym nie widzi sesji pierwszego (`/tests/{id}` pierwszego → „Test not found”) — b06db1d
