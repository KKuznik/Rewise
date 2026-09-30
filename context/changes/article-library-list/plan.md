# Lista artykułów i test do wybranego — plan implementacji

## Overview

S-04 z roadmapy: użytkownik przegląda listę swoich artykułów (FR-005) i uruchamia test złożony z pytań do wybranego artykułu (FR-008) — z listy albo z ekranu artykułu, także po zakończonym teście post-add. Odpowiedzi z każdego testu poza pierwszym mają `is_post_add = false`, więc — w odróżnieniu od S-03 — zasilają historię, z której skorzysta dobór pytań (S-06). Lista i ekran artykułu dostają podsumowanie przećwiczenia, żeby dało się wybrać, co powtórzyć.

## Current State Analysis

- **Backend testu jest gotowy.** `POST /api/articles/{id}/tests` (`Api/TestSessionEndpoints.cs:49`) wznawia otwarty test albo tworzy nowy; `isPostAdd` to „artykuł nie ma jeszcze żadnego testu” (`:76`), każdy kolejny test i jego odpowiedzi dostają `false` (`:218`). Częściowe unikalne indeksy `ix_test_sessions_article_id_post_add` / `ix_test_sessions_article_id_open` (`Data/RewiseDbContext.cs:99-105`) pilnują jednego testu post-add i jednego otwartego na artykuł; wyścig dwóch startów kończy się wznowieniem zwycięzcy (`:115-128`). S-03 świadomie zostawił UI kolejnego testu dla S-04 (`context/archive/2026-09-30-post-add-article-test/plan.md:34`).
- **Lista istnieje, ale jest uboga.** `GET /api/articles` (`Api/ArticleEndpoints.cs:105`) zwraca `ArticleSummaryResponse(Id, Title, Status, CreatedAt)`, od najnowszych. `web/src/app/library/library.html` pokazuje tytuł jako link i status — bez liczby pytań, bez wyniku, bez akcji testu.
- **Ekran artykułu jest ślepą uliczką po teście post-add.** `web/src/app/article/article.html` przy `Ready`: bez `postAddTest` → „Start test”; z otwartym post-add → „Continue test”; z ukończonym post-add → sam wynik, żadnej akcji. `ArticleDetailsResponse` (`Api/ArticleEndpoints.cs:20`) zna tylko test post-add (`PostAddTestSummary`), więc otwarty test powtórkowy jest dla UI niewidoczny.
- Logika startu (POST → nawigacja na `/tests/{id}`, 404 → „not found”, 409 → komunikat, odrzucona nawigacja oddaje przycisk) żyje dziś tylko w `web/src/app/article/article.ts:103-131`.

## Desired End State

- Lista w bibliotece: przy każdym artykule tytuł (link), status, a dla `Ready` — liczba pytań, ostatni wynik („Last test: 4 correct, 1 incorrect · <data>”, z dopiskiem „post-add”, jeśli to był test post-add) albo „Not tested yet”, oraz akcja: „Continue test” (link do otwartego testu) albo „Start test” (przycisk).
- Ekran artykułu przy `Ready`: liczba pytań, wynik post-add jak dziś, „Last test” (najpóźniej ukończony test nie-post-add, jeśli jest), „Completed tests: N” oraz zawsze akcja „Continue test” albo „Start test” — także po ukończonym teście post-add.
- Test uruchomiony po teście post-add zapisuje odpowiedzi z `is_post_add = false` (zachowanie istniejącego API, teraz osiągalne z UI); ekran wyniku takiego testu nie pokazuje notki post-add.
- Żadne konto nie widzi w liście ani w szczegółach liczników, wyników ani id testów innego konta.

Weryfikacja: `dotnet test rewise.sln`, w `web/`: `npm test -- --watch=false`, `npm run lint`, `npm run build`, ręczny przebieg w przeglądarce na generatorze `Sample`.

### Key Discoveries:

- `Api/TestSessionEndpoints.cs:70-73` — otwarty test (dowolnego rodzaju) jest zawsze wznawiany; UI nie musi niczego decydować, wystarczy, że wie o `openTestId`.
- `Api/ArticleEndpoints.cs:141-149` — wzorzec agregatu testu w projekcji EF (`db.Answers.Count(...)` w podzapytaniu) do powtórzenia dla nowych pól.
- `Api/ArticleEndpoints.cs:136-139` — pytania artykułu innego niż `Ready` nie są liczone; ta sama zasada obowiązuje `questionCount` na liście.
- `tests/rewise.Tests/ApiFactory.cs:144` — `SeedArticleAsync` pisze jako właściciel; testy kolejności ukończonych testów potrzebują analogicznego seedera testu z zadanym `CompletedAt`.
- `web/src/app/test/test.html:48-53` — notka post-add na ekranie wyniku zależy od `session.isPostAdd`; test powtórkowy jej nie pokaże bez zmian.

## What We're NOT Doing

- Wyłączania artykułu z losowania (FR-006) — S-07.
- Sesji przekrojowej i doboru pytań — S-05/S-06.
- Pełnej historii testów artykułu (tabeli wszystkich prób) — ekran artykułu pokazuje tylko post-add, ostatni test i licznik.
- Porzucania otwartego testu ani „zacznij od nowa” — otwarty test zawsze się wznawia (bez nowego stanu i bez migracji).
- Sortowania, filtrowania, wyszukiwania i paginacji listy — kolejność zostaje „od najnowszych”.
- Nawigacji z artykułu do artykułu, a więc przejścia `Article` na `paramMap` jako observable (uwaga F9 z roadmapy) — nic w tej zmianie nie przełącza artykułu bez zmiany komponentu.
- Nowych indeksów i migracji — liczniki liczone podzapytaniami przy skali jednego użytkownika; zob. Performance Considerations.
- Względnych dat („2 dni temu”) — data ukończenia w formacie `DatePipe`.

## Implementation Approach

Najpierw API: rozszerzyć dwa istniejące DTO odczytu o podsumowanie testów, liczone przez przefiltrowane `DbSet`-y (bariera FR-003 działa bez wyjątków), z testami integracyjnymi. Potem frontend: typy, wspólna obsługa startu testu używana przez bibliotekę i ekran artykułu, nowe elementy obu widoków, specy, dokumentacja. Zero migracji, zero nowych endpointów, zero zmian w reguły `is_post_add`.

Definicje, które obie fazy stosują dosłownie:

- **Ukończony test** — `test_sessions.completed_at IS NOT NULL`. Wynik testu = liczba jego odpowiedzi z `is_correct` / bez.
- **Ostatni ukończony test** — maksymalne `completed_at`; przy remisie większe `id` (ta sama konwencja co `ThenByDescending(a => a.Id)` na liście).
- **Lista → `lastCompletedTest`** — ostatni ukończony test **dowolnego** rodzaju (post-add też), z flagą `isPostAdd`.
- **Szczegóły → `lastTest`** — ostatni ukończony test z `is_post_add = false`; `postAddTest` bez zmian.
- **`completedTestCount`** — liczba ukończonych testów artykułu, **łącznie z post-add**.
- **`openTestId`** — id jedynego testu artykułu z `completed_at IS NULL` (post-add albo nie), inaczej `null`.
- **Akcja testu** — tylko przy `Ready`: `openTestId` → link „Continue test” na `/tests/{openTestId}` bez POST; bez niego → przycisk „Start test” wołający istniejący POST.

## Critical Implementation Details

- **Status a pola testów.** Artykuł, który po udanym generowaniu przeszedł w `Failed`/`Queued` (ponowienie), nie istnieje w dzisiejszym przepływie (retry tylko z `Failed`), ale kontrakt ma być jednoznaczny: `questionCount` = 0 poza `Ready` (jak w szczegółach), a pola testów liczone są niezależnie od statusu — to fakty historyczne. UI i tak pokazuje akcję i podsumowanie wyłącznie przy `Ready`.

## Faza 1: API — podsumowanie testów w liście i szczegółach

### Overview

`GET /api/articles` i `GET /api/articles/{id}` zwracają to, czego UI potrzebuje do wyboru artykułu i akcji testu. Nic nie zmienia się w zapisie ani w endpointach testu.

### Changes Required:

#### 1. DTO i zapytania artykułów

**File**: `Api/ArticleEndpoints.cs`

**Intent**: Lista dostaje liczbę pytań, otwarty test i ostatni ukończony test; szczegóły — otwarty test, ostatni ukończony test nie-post-add i licznik ukończonych testów. Wszystko liczone w projekcji przez przefiltrowane zbiory (`db.TestSessions`, `db.Answers`, `db.Questions`), bez `IgnoreQueryFilters` i bez surowego SQL.

**Contract**:
- Nowy rekord `CompletedTestSummary(Guid Id, DateTimeOffset CompletedAt, bool IsPostAdd, int CorrectCount, int IncorrectCount)`.
- `ArticleSummaryResponse(Guid Id, string Title, string Status, DateTimeOffset CreatedAt, int QuestionCount, Guid? OpenTestId, CompletedTestSummary? LastCompletedTest)` — pola dopisane na końcu; lista nadal bez treści artykułu i bez pytań.
- `ArticleDetailsResponse` dostaje na końcu `Guid? OpenTestId, CompletedTestSummary? LastTest, int CompletedTestCount`; `PostAddTest` bez zmian.
- Definicje „ostatni”, „ukończony”, remis i zakres post-add — jak w Implementation Approach.

#### 2. Seeder testu do testów integracyjnych

**File**: `tests/rewise.Tests/ApiFactory.cs`

**Intent**: Testy kolejności i remisów potrzebują testu o zadanym `CompletedAt` i wyniku, bez przechodzenia przez endpointy z realnym zegarem.

**Contract**: `SeedTestSessionAsync(Guid accountId, Guid articleId, bool isPostAdd, DateTimeOffset startedAt, DateTimeOffset? completedAt, int correct, int incorrect)` → `Guid`; pisze jako właściciel (jak `SeedArticleAsync`) test, jego zamrożone pytania z pytań artykułu i `correct + incorrect` odpowiedzi z `is_post_add` skopiowanym z testu.

#### 3. Testy integracyjne

**File**: `tests/rewise.Tests/ArticleEndpointsTests.cs` (lista i szczegóły), `tests/rewise.Tests/ArticleIsolationTests.cs` (bariera)

**Intent**: Przypiąć kontrakt i definicje.

**Contract** — przypadki:
- Lista: artykuł `Ready` bez testów → `questionCount` = liczba pytań, `openTestId` i `lastCompletedTest` = null; artykuł nie-`Ready` → `questionCount` = 0.
- Lista: tylko ukończony post-add → `lastCompletedTest.isPostAdd = true` z jego wynikiem; post-add + późniejszy powtórkowy → ostatni to powtórkowy; dwa testy z tym samym `completedAt` → wygrywa większe `id`.
- Lista i szczegóły: otwarty test (post-add i osobno powtórkowy) → `openTestId` równy jego id.
- Szczegóły: tylko post-add ukończony → `lastTest` = null, `completedTestCount` = 1; post-add + dwa powtórkowe → `lastTest` = późniejszy powtórkowy, `completedTestCount` = 3.
- Przepływ przez API: ukończyć post-add, `POST …/tests` → 201 z `isPostAdd = false`, szczegóły pokazują `openTestId`; po odpowiedzi na wszystkie pytania — `lastTest` z wynikiem, `openTestId` = null.
- Izolacja: konta A i B mają artykuły z ukończonymi i otwartymi testami — lista konta A zawiera wyłącznie jego artykuły z jego licznikami, a szczegóły artykułu B wołane przez A zwracają 404.
- Żadna odpowiedź listy ani szczegółów nie zawiera `correctOptionIndex` ani treści pytań.

### Success Criteria:

#### Automated Verification:

- `dotnet build rewise.sln` bez ostrzeżeń
- `dotnet test rewise.sln` przechodzi, w tym nowe przypadki listy, szczegółów i izolacji
- `BarrierGuardTests` przechodzi bez nowych wyjątków `// barrier-exception:`

#### Manual Verification:

- Swagger (`/swagger`, Development): `GET /api/articles` i `GET /api/articles/{id}` pokazują nowe pola dla artykułu z ukończonym testem post-add i otwartym testem powtórkowym

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Faza 2: Frontend i dokumentacja

### Overview

Biblioteka i ekran artykułu korzystają z nowych pól: pokazują podsumowanie i uruchamiają albo wznawiają test.

### Changes Required:

#### 1. Typy i wspólny start testu

**File**: `web/src/app/articles/articles.ts`, `web/src/app/tests/tests.ts`

**Intent**: Odzwierciedlić kontrakt API i wydzielić mapowanie błędów startu testu, żeby biblioteka i ekran artykułu reagowały tak samo.

**Contract**:
- `CompletedTestSummary { id; completedAt: string; isPostAdd; correctCount; incorrectCount }`; `ArticleSummary` + `questionCount`, `openTestId: string | null`, `lastCompletedTest: CompletedTestSummary | null`; `ArticleDetail` + `lastTest: CompletedTestSummary | null`, `completedTestCount` (`openTestId` dziedziczy z `ArticleSummary`; `lastCompletedTest` w szczegółach nie istnieje — `ArticleDetail` nie może go dziedziczyć, więc typy trzeba rozdzielić albo zawęzić).
- W `tests.ts` eksportowana funkcja mapująca błąd `start` na wynik: `'not-found'` (404) albo komunikat (409 — „The test could not start right now. Reload the page and try again.”, inne — „Could not start the test. Try again.”), używana przez oba komponenty.

#### 2. Wiersz biblioteki

**File**: `web/src/app/library/library.ts`, `library.html`, `library.css`

**Intent**: Przy artykule `Ready` pokazać liczbę pytań, ostatni wynik albo „Not tested yet” i akcję testu.

**Contract**:
- Tekst wyniku: `Last test: {correct} correct, {incorrect} incorrect · {completedAt | date}` + ` (post-add)` dla `isPostAdd`.
- `openTestId` → `<a routerLink="/tests/{id}">Continue test</a>`; inaczej przycisk „Start test”: blokowany na czas startu **tylko w swoim wierszu**, po sukcesie nawigacja na `/tests/{id}`, odrzucona nawigacja oddaje przycisk.
- Błąd startu: 404 (artykuł zniknął albo cudzy) → przeładować listę; komunikat 409/inny → pod tym wierszem, nie globalnie.

#### 3. Ekran artykułu

**File**: `web/src/app/article/article.ts`, `article.html`

**Intent**: Po teście post-add ekran nie jest już ślepą uliczką i pokazuje postęp powtórek.

**Contract**:
- Przy `Ready`: liczba pytań; wynik post-add jak dziś (tylko gdy ukończony); `Last test: …` gdy `lastTest`; `Completed tests: N` gdy N > 0.
- Akcja: `openTestId` → link „Continue test”; inaczej przycisk „Start test” (niezależnie od `postAddTest`). Dotychczasowy link „Continue test” oparty na `postAddTest.id` zastępuje `openTestId`.
- Obsługa błędów startu przez wspólną funkcję z pkt 1; zachowanie 404 bez zmian (`notFound`).

#### 4. Specy

**File**: `web/src/app/library/library.spec.ts`, `article/article.spec.ts`, `tests/tests.spec.ts`, `articles/articles.spec.ts`

**Intent**: Pokryć nowe stany i zachowania.

**Contract** — przypadki: wiersz nie-`Ready` bez akcji i podsumowania; „Not tested yet”; wynik z dopiskiem post-add i bez; „Continue test” prowadzi na otwarty test bez POST; „Start test” → POST i nawigacja; 409 → komunikat w wierszu, przycisk odblokowany; 404 → przeładowanie listy. Ekran artykułu: po ukończonym post-add widać wynik post-add **i** „Start test”; otwarty test powtórkowy → „Continue test”; `Last test` i `Completed tests`. Funkcja mapowania błędów: 404 / 409 / inne.

#### 5. Dokumentacja i żądania

**File**: `rewise.http`, `CLAUDE.md`, `context/foundation/roadmap.md`

**Intent**: Utrzymać opis stanu repozytorium i ręczne żądania w zgodzie z kodem.

**Contract**:
- `rewise.http`: przy `GET /api/articles` i szczegółach opis nowych pól; przy starcie testu — że kolejny test po post-add ma `isPostAdd = false`.
- `CLAUDE.md` → „Repository state”: usunąć „starting a test from the library” z listy braków; dopisać nowe pola listy/szczegółów i akcję testu w bibliotece i na ekranie artykułu.
- Roadmapa: nic ponad automatyczną zmianę statusu przez skille (`planning` → `in-progress` → `done`).

### Success Criteria:

#### Automated Verification:

- `npm test -- --watch=false` (w `web/`) przechodzi
- `npm run lint` (w `web/`) bez błędów
- `npm run build` (w `web/`) przechodzi
- `dotnet test rewise.sln` nadal przechodzi

#### Manual Verification:

- Przeglądarka, generator `Sample`: dodać artykuł, przejść test post-add; w bibliotece wiersz pokazuje liczbę pytań i „Last test … (post-add)”
- Z listy „Start test” → nowy test; przerwać w połowie, wrócić do biblioteki → „Continue test” wznawia od pierwszego pytania bez odpowiedzi
- Po ukończeniu testu powtórkowego: ekran wyniku bez notki post-add; ekran artykułu pokazuje wynik post-add, „Last test” i „Completed tests: 2” oraz przycisk „Start test”
- Artykuł w trakcie generowania na liście nie ma akcji testu ani podsumowania

**Implementation Note**: After completing this phase and all automated verification passes, pause here for manual confirmation from the human that the manual testing was successful before proceeding to the next phase.

---

## Testing Strategy

### Unit Tests:

- Vitest: stany wiersza biblioteki i ekranu artykułu, obsługa startu i błędów, funkcja mapowania błędów startu.

### Integration Tests:

- Testcontainers: nowe pola listy i szczegółów wg definicji (ostatni, remis, zakres post-add, licznik, otwarty test), przepływ post-add → test powtórkowy przez API, izolacja kont, brak klucza odpowiedzi.

### Manual Testing Steps:

1. Nowy artykuł → test post-add → biblioteka: „Last test … (post-add)”.
2. „Start test” z listy → przerwanie → „Continue test” z listy i z ekranu artykułu.
3. Ukończenie testu powtórkowego → ekran wyniku bez notki post-add → ekran artykułu z „Last test” i „Completed tests: 2”.

## Performance Considerations

Lista liczy dla każdego artykułu kilka skorelowanych podzapytań (pytania, otwarty test, ostatni ukończony test z dwoma licznikami odpowiedzi). Przy bibliotece jednego użytkownika (dziesiątki artykułów) to pomijalne; `test_sessions` ma indeksy tylko częściowe po `article_id`, `answers` ma unikalny indeks `(test_session_id, question_id)`. Jeśli lista kiedyś zwolni, pierwszym krokiem jest indeks `test_sessions(article_id, completed_at)` — nie w tej zmianie.

## Migration Notes

Brak migracji. DTO rozszerzone wyłącznie o pola dopisane na końcu; frontend i API zmieniają się razem.

## References

- Roadmapa: `context/foundation/roadmap.md` → S-04
- Poprzedni plasterek: `context/archive/2026-09-30-post-add-article-test/plan.md`
- Start testu: `Api/TestSessionEndpoints.cs:49`
- Wzorzec agregatu: `Api/ArticleEndpoints.cs:141`
- Logika startu w UI: `web/src/app/article/article.ts:103`
- Reguła bariery: `context/foundation/lessons.md`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: API — podsumowanie testów w liście i szczegółach

#### Automated

- [x] 1.1 `dotnet build rewise.sln` bez ostrzeżeń — 324c09c
- [x] 1.2 `dotnet test rewise.sln` przechodzi, w tym nowe przypadki listy, szczegółów i izolacji — 324c09c
- [x] 1.3 `BarrierGuardTests` przechodzi bez nowych wyjątków `// barrier-exception:` — 324c09c

#### Manual

- [x] 1.4 Swagger (`/swagger`, Development): `GET /api/articles` i `GET /api/articles/{id}` pokazują nowe pola dla artykułu z ukończonym testem post-add i otwartym testem powtórkowym — 324c09c

### Phase 2: Frontend i dokumentacja

#### Automated

- [x] 2.1 `npm test -- --watch=false` (w `web/`) przechodzi — 8e66bdd
- [x] 2.2 `npm run lint` (w `web/`) bez błędów — 8e66bdd
- [x] 2.3 `npm run build` (w `web/`) przechodzi — 8e66bdd
- [x] 2.4 `dotnet test rewise.sln` nadal przechodzi — 8e66bdd

#### Manual

- [x] 2.5 Przeglądarka, generator `Sample`: dodać artykuł, przejść test post-add; w bibliotece wiersz pokazuje liczbę pytań i „Last test … (post-add)” — 8e66bdd
- [x] 2.6 Z listy „Start test” → nowy test; przerwać w połowie, wrócić do biblioteki → „Continue test” wznawia od pierwszego pytania bez odpowiedzi — 8e66bdd
- [x] 2.7 Po ukończeniu testu powtórkowego: ekran wyniku bez notki post-add; ekran artykułu pokazuje wynik post-add, „Last test” i „Completed tests: 2” oraz przycisk „Start test” — 8e66bdd
- [x] 2.8 Artykuł w trakcie generowania na liście nie ma akcji testu ani podsumowania — 8e66bdd
