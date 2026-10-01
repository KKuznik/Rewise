# Wyłączenie artykułu z losowania — plan implementacji

## Overview

Użytkownik wyłącza artykuł z losowania pytań do sesji przekrojowej i może go przywrócić (FR-006, roadmap S-07). Wyłączenie zastępuje trwałe usuwanie, więc nie kasuje żadnego wiersza: historia odpowiedzi do pytań artykułu zostaje i po przywróceniu znów zasila dobór (FR-011). Wyłączenie zapisujemy jako nullowalną datę na artykule. Pula sesji ją pomija, komunikat o niedoborze pytań ją pokazuje, a lista i ekran artykułu dostają przełącznik.

## Current State Analysis

- Pula sesji to jedno zapytanie w `SessionPool.LoadAsync` (`Sessions/SessionPool.cs:17-22`): pytania artykułu `Ready` z ukończonym testem post-add. Plan S-05 zapowiedział, że S-07 doda tu jeden warunek (`context/archive/2026-09-30-cross-library-session/plan.md:40`).
- Licznik `articlesAwaitingFirstTest` w odpowiedzi 409 startu sesji (`Api/TestSessionEndpoints.cs:167-184`) ma ten sam predykat co pula (`context/archive/2026-09-30-adaptive-question-selection/plan.md:21`). Dziś liczyłby także artykuł wyłączony, czyli podpowiadałby test, który i tak nie powiększy puli.
- Start sesji najpierw wznawia otwartą sesję, a dopiero potem sprawdza pulę (`Api/TestSessionEndpoints.cs:154-158`), bo pytania sesji są zamrożone w `test_session_questions`. Sesję rozpoczętą przed wyłączeniem da się więc dokończyć. Ta decyzja zapadła w S-05 (`cross-library-session/plan.md:64`).
- `Article` (`Data/Article.cs`) nie ma pola wyłączenia. `Article.Version` to `xmin`. Worker generowania, który przegra wyścig o zapis, porzuca zadanie (`Generation/GenerationProcessor.cs:142-146`). Zapis do artykułu w stanie `Generating` zawiesiłby go więc do wygaśnięcia lease'a. Stan `Ready` jest końcowy: retry działa tylko z `Failed` (`Api/ArticleEndpoints.cs:226-231`).
- Odpowiedzi listy i szczegółów (`ArticleSummaryResponse`, `ArticleDetailsResponse` w `Api/ArticleEndpoints.cs:20-52`) nie mówią nic o wyłączeniu.
- Frontend nie ma pola, metody ani tekstu dla wyłączenia. Wiersz `Ready` na liście (`web/src/app/library/library.html:38-66`) ma wzorzec akcji w wierszu: zbiór id w toku (`starting`) i błąd pod wierszem (`startErrors`, `library.ts:45-47,130-150`). Ekran artykułu (`web/src/app/article/article.html:38-64`) ma wzorzec akcji z ponownym `watch()` po sukcesie (`retry()`, `article.ts:68-90`). `startSessionFailure` (`web/src/app/tests/tests.ts:69-109`) wymaga czterech liczników 409.

## Desired End State

- Artykuł `Ready` ma na liście i na `/articles/:id` przycisk „Exclude from sessions”. Po wyłączeniu artykuł zostaje na liście na swoim miejscu (od najnowszych) z etykietą „Excluded from sessions” i przyciskiem „Include in sessions”.
- Pytania wyłączonego artykułu nie trafiają do nowej sesji przekrojowej i nie liczą się do progu. Po przywróceniu wracają razem z całą wcześniejszą historią odpowiedzi.
- Otwarta sesja z pytaniami artykułu wyłączonego w jej trakcie daje się dokończyć bez zmian.
- Test pojedynczego artykułu działa także dla wyłączonego artykułu, a jego odpowiedzi (`is_post_add = false`, poza pierwszym testem) trafiają do historii.
- Gdy puli brakuje pytań, 409 niesie dodatkowo `excludedArticles`. `articlesAwaitingFirstTest` nie liczy wyłączonych artykułów. Komunikat pod „Start session” podpowiada przywrócenie, gdy `excludedArticles > 0`.
- Żaden wiersz nie jest kasowany ani przenoszony; operacja jest odwracalna i ograniczona do konta właściciela (FR-003).

Weryfikacja: `dotnet test rewise.sln` (nowe testy integracyjne puli, startu sesji, przełącznika i izolacji), `npm test -- --watch=false` i `npm run lint` w `web/`, ręczny przebieg w przeglądarce.

### Key Discoveries:

- `Sessions/SessionPool.cs:20-22` — jedyne miejsce predykatu puli; warunek wyłączenia wchodzi do `db.Articles.Any(...)`.
- `Api/TestSessionEndpoints.cs:167-184` — licznik `articlesAwaitingFirstTest` i słownik rozszerzeń 409; tu dochodzi `excludedArticles`.
- `Generation/GenerationProcessor.cs:142-146` — konflikt `xmin` porzuca zadanie generowania; dlatego przełącznik działa tylko dla `Ready`.
- `Api/ArticleEndpoints.cs:216-262` (`RetryAsync`) — wzorzec akcji na artykule: odczyt przez filtrowany `DbSet`, 404 dla cudzego, 409 dla złego stanu, `DbUpdateConcurrencyException` → 409.
- `context/foundation/lessons.md` — zapis właścicielski przez śledzoną encję i `SaveChanges`, bez `ExecuteUpdate`; `tests/rewise.Tests/BarrierGuardTests.cs` pilnuje tego automatycznie.
- `tests/rewise.Tests/ApiFactory.cs:144-174` — `SeedArticleAsync` zapisuje artykuł jako właściciel; faza 1 potrzebuje w nim parametru wyłączenia, bo endpoint powstaje dopiero w fazie 2.

## What We're NOT Doing

- Trwałego usuwania artykułu ani jego pytań (poza MVP, PRD Non-Goals).
- Wyłączania artykułu w stanach `Queued`, `Generating` i `Failed` (409). Wyłączenie z góry, zanim pytania powstaną, jest poza zakresem.
- Wyłączania pojedynczych pytań — jednostką jest artykuł.
- Blokowania testu pojedynczego artykułu dla wyłączonego artykułu ani osobnego znacznika „odpowiedź z okresu wyłączenia”. Odpowiedzi takiego testu liczą się jak każda odpowiedź spoza testu post-add.
- Usuwania pytań wyłączonego artykułu z otwartej sesji przekrojowej.
- Sortowania, filtrowania ani osobnej sekcji wyłączonych na liście (S-04 też tego nie robiło).
- Pokazywania wyłączenia w historii testów ani daty wyłączenia w UI — API zwraca tylko `excluded: boolean`.
- Wydzielania wspólnego helpera tworzenia testu z `TestSessionEndpoints` (odłożona uwaga z impl-review S-05) — ta zmiana nie dotyka tworzenia testów.

## Implementation Approach

Najpierw dane i pula (faza 1): nullowalna kolumna `excluded_from_draw_at`, jeden warunek w `SessionPool`, licznik 409. Testy seedują wyłączenie bezpośrednio, więc reguła jest sprawdzona, zanim powstanie endpoint. Potem endpoint i pola odpowiedzi (faza 2): idempotentny `PUT` z pożądanym stanem, wzorowany na `RetryAsync`. Na końcu frontend i dokumentacja (faza 3). Data zamiast flagi bool, bo kosztuje tyle samo, a zostawia ślad, kiedy artykuł wypadł z obiegu. Pole w API to bool, bo klient nie potrzebuje daty.

## Critical Implementation Details

- **Tylko `Ready`, zapis śledzony.** Przełącznik ładuje artykuł przez filtrowany `db.Articles` (tracked), zmienia `ExcludedFromDrawAt` i `UpdatedAt`, zapisuje przez `SaveChanges`. Nie używać `ExecuteUpdate`: omija bramkę `SaveChanges` (lessons.md). `xmin` zmienia się przy każdym zapisie, ale artykuł `Ready` nie ma innego pisarza poza drugim przełącznikiem, więc konflikt kończy się 409 „reload”, bez pętli ponawiania.
- **Idempotencja nie przesuwa daty.** `PUT` z `excluded: true` na już wyłączonym artykule zwraca 204 bez zapisu, więc `excluded_from_draw_at` zachowuje datę pierwszego wyłączenia.

## Faza 1: Model wyłączenia i pula

### Overview

Kolumna wyłączenia na artykule, warunek w puli sesji i liczniki odpowiedzi 409. Po tej fazie wyłączony artykuł (zapisany seedem) nie wchodzi do nowej sesji, a historia zostaje.

### Changes Required:

#### 1. Encja artykułu

**File**: `Data/Article.cs`

**Intent**: Dodać datę wyłączenia z losowania, z komentarzem w stylu pliku, że `null` oznacza artykuł w obiegu, a wyłączenie niczego nie kasuje (FR-006).

**Contract**: `public DateTimeOffset? ExcludedFromDrawAt { get; set; }` → kolumna `excluded_from_draw_at timestamp with time zone null` (snake_case z konwencji). Bez domyślnej wartości; istniejące wiersze dostają `null`, czyli zostają w obiegu.

#### 2. Migracja

**File**: `Migrations/<timestamp>_AddArticleDrawExclusion.cs` (+ `.Designer.cs`, `RewiseDbContextModelSnapshot.cs`)

**Intent**: Wygenerować migrację `dotnet ef migrations add AddArticleDrawExclusion` dodającą jedną nullowalną kolumnę. Bez indeksu — pula filtruje artykuły jednego konta, które ma już indeks po `account_id`.

**Contract**: `Up` = `AddColumn excluded_from_draw_at` na `articles`; `Down` = `DropColumn`. `Down` traci tylko informację o wyłączeniu, nie historię odpowiedzi.

#### 3. Warunek puli

**File**: `Sessions/SessionPool.cs`

**Intent**: Do predykatu artykułu dodać „nie jest wyłączony” i dopisać to do komentarza opisującego pulę. Licznik progu (`availableQuestions`) to liczba kandydatów, więc zmienia się sam.

**Contract**: w `db.Articles.Any(a => …)` dochodzi `a.ExcludedFromDrawAt == null`. Zapytania historii odpowiedzi bez zmian: historia wyłączonego artykułu nie jest ani czytana, ani kasowana, więc po przywróceniu wraca w całości.

#### 4. Liczniki odpowiedzi 409 startu sesji

**File**: `Api/TestSessionEndpoints.cs`

**Intent**: `articlesAwaitingFirstTest` liczy tylko artykuły w obiegu (ten sam predykat co pula, poza warunkiem post-add). Nowy licznik `excludedArticles` mówi, ile artykułów `Ready` jest wyłączonych, żeby komunikat mógł podpowiedzieć przywrócenie. Zaktualizować komentarze przy obu licznikach.

**Contract**: rozszerzenia ProblemDetails 409: `requiredQuestions`, `availableQuestions`, `missingQuestions`, `articlesAwaitingFirstTest` (z warunkiem `ExcludedFromDrawAt == null`), `excludedArticles` (= liczba artykułów `Ready` z `ExcludedFromDrawAt != null`, niezależnie od testu post-add). `detail` bez zmian. 409 z przegranego wyścigu (bez liczników) bez zmian.

#### 5. Seed w testach

**File**: `tests/rewise.Tests/ApiFactory.cs`

**Intent**: `SeedArticleAsync` przyjmuje opcjonalną datę wyłączenia, żeby testy fazy 1 mogły zapisać wyłączony artykuł jako właściciel.

**Contract**: nowy opcjonalny parametr `DateTimeOffset? excludedFromDrawAt = null` przypisywany do `ExcludedFromDrawAt`; istniejące wywołania bez zmian.

#### 6. Testy

**File**: `tests/rewise.Tests/SessionPoolTests.cs`, `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs`, `tests/rewise.Tests/TestSessionEndpointsTests.cs`, `tests/rewise.Tests/MigrationTests.cs`

**Intent**: Pokryć regułę i przypadki brzegowe.

**Contract**:
- `SessionPoolTests`: pytania wyłączonego artykułu nie są kandydatami; po wyczyszczeniu `ExcludedFromDrawAt` (zapis jako właściciel) wracają z tą samą historią (liczba odpowiedzi, błędnych, data ostatniej, ostatnia błędna).
- `CrossLibrarySessionEndpointsTests`:
  - Gdy puli brakuje pytań przez wyłączenie, 409 ma `excludedArticles` = liczba wyłączonych artykułów `Ready`, a `availableQuestions` ich nie liczy.
  - Wyłączony artykuł `Ready` bez ukończonego testu post-add nie wchodzi do `articlesAwaitingFirstTest`, ale wchodzi do `excludedArticles`.
  - Otwarta sesja z pytaniami artykułu wyłączonego po starcie wraca jako 200 i daje się dokończyć (odpowiedź na każde pytanie, wynik).
  - Przy wystarczającej puli nowa sesja nie zawiera żadnego pytania wyłączonego artykułu.
- `TestSessionEndpointsTests`: test pojedynczego wyłączonego artykułu startuje (po teście post-add jako `is_post_add = false`), a jego odpowiedzi trafiają do historii z `is_post_add = false`.
- `MigrationTests`: istniejące `Migrations_apply_to_an_empty_database` i `Model_has_no_changes_missing_a_migration` przechodzą z nową migracją. Dodać sprawdzenie, że `articles.excluded_from_draw_at` jest nullowalne i bez domyślnej wartości (wzór: `Answers_is_post_add_is_a_non_null_boolean_without_a_default`).

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Migracja stosuje się na lokalnej bazie: `dotnet ef database update`
- Testy przechodzą (Docker uruchomiony): `dotnet test rewise.sln`
- `BarrierGuardTests` przechodzi bez nowego znacznika `barrier-exception`

#### Manual Verification:

- W pgAdmin (albo `psql`) kolumna `articles.excluded_from_draw_at` istnieje, jest nullowalna, a istniejące artykuły mają `null`

**Implementation Note**: Po przejściu weryfikacji automatycznej zatrzymaj się i poczekaj na potwierdzenie weryfikacji ręcznej, zanim zaczniesz fazę 2.

---

## Faza 2: Endpoint przełącznika i pole w odpowiedziach

### Overview

`PUT /api/articles/{id}/exclusion` ustawia pożądany stan. Lista i szczegóły artykułu pokazują `excluded`.

### Changes Required:

#### 1. Endpoint przełącznika

**File**: `Api/ArticleEndpoints.cs`

**Intent**: Nowa akcja w grupie `/articles`, wzorowana na `RetryAsync`. Najpierw sprawdza istnienie i stan, potem ustawia lub czyści datę; zapis tylko przy faktycznej zmianie. Komentarz klasy uzupełnić o wyłączenie (FR-006).

**Contract**:
- `articles.MapPut("/{id:guid}/exclusion", SetExclusionAsync)`; `public sealed record SetExclusionRequest(bool? Excluded)` (nullowalne, jak `CreateArticleRequest`, żeby brak pola dał 400).
- Kody odpowiedzi:
  - 400 `ValidationProblem` (`excluded` wymagane), gdy brak `excluded`.
  - 404, gdy artykuł nie istnieje albo jest cudzy (filtrowany `DbSet`).
  - 409 Problem `"Only an article with ready questions can be excluded or included; the article is {status}."`, gdy artykuł nie jest `Ready`.
  - 204 bez zapisu, gdy stan już jest taki jak żądany.
  - Przy zmianie: `ExcludedFromDrawAt = excluded ? now : null`, `UpdatedAt = now`, `SaveChanges` i 204.
  - 409 Problem `"The article changed while updating; reload it and try again."` przy `DbUpdateConcurrencyException`.
- Sygnatura zwraca `Results<NoContent, ValidationProblem, NotFound, ProblemHttpResult>`. Brak ciała odpowiedzi: klient zna pożądany stan.

#### 2. Pole `excluded` w liście i szczegółach

**File**: `Api/ArticleEndpoints.cs`

**Intent**: Wiersz listy i szczegóły mówią, czy artykuł jest wyłączony, niezależnie od statusu (dla nie-`Ready` zawsze `false`, bo przełącznik działa tylko na `Ready`).

**Contract**: `ArticleSummaryResponse` i `ArticleDetailsResponse` dostają `bool Excluded` (JSON `excluded`) = `ExcludedFromDrawAt != null`, w projekcji obu zapytań. Kolejność listy bez zmian.

#### 3. `rewise.http`

**File**: `rewise.http`

**Intent**: Dodać żądania wyłączenia i przywrócenia (`PUT …/exclusion` z `{ "excluded": true }` / `false`) z komentarzem kodów odpowiedzi. Komentarze listy i startu sesji uzupełnić o `excluded` i `excludedArticles`.

**Contract**: dwa nowe bloki po `retry`; komentarz `startSession` wymienia pięć liczników.

#### 4. Testy

**File**: `tests/rewise.Tests/ArticleEndpointsTests.cs`, `tests/rewise.Tests/ArticleIsolationTests.cs`

**Intent**: Pokryć kontrakt endpointu i barierę kont.

**Contract**:
- `ArticleEndpointsTests`:
  - `Ready` → `excluded: true` daje 204, a lista i szczegóły pokazują `excluded: true`.
  - `excluded: false` daje 204 i przywraca `excluded: false`.
  - Powtórne `true` daje 204 i nie zmienia `excluded_from_draw_at` (odczyt z bazy).
  - Brak pola daje 400.
  - `Queued`, `Generating` i `Failed` dają 409 bez zmian w wierszu.
  - Nieistniejące id daje 404.
  - Wyłączenie nie zmienia liczby pytań, testów ani odpowiedzi artykułu.
  - Ścieżka end-to-end przez API: wyłączenie przez `PUT` sprawia, że `POST /api/sessions` przy granicznej puli zwraca 409 z `excludedArticles: 1`; po przywróceniu zwraca 201.
- `ArticleIsolationTests`: `PUT` na artykuł innego konta daje 404, a jego `excluded_from_draw_at` się nie zmienia; lista drugiego konta nie zdradza stanu cudzego artykułu.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy przechodzą (Docker uruchomiony): `dotnet test rewise.sln`

#### Manual Verification:

- W Swaggerze albo przez `rewise.http`: `PUT …/exclusion` z `true` i `false` zmienia `excluded`, a dla artykułu nie-`Ready` zwraca 409

**Implementation Note**: Po przejściu weryfikacji automatycznej zatrzymaj się i poczekaj na potwierdzenie weryfikacji ręcznej, zanim zaczniesz fazę 3.

---

## Faza 3: Frontend i dokumentacja

### Overview

Przełącznik i etykieta na liście i na ekranie artykułu, podpowiedź o wyłączonych artykułach pod „Start session”, aktualizacja CLAUDE.md.

### Changes Required:

#### 1. Serwis i typy

**File**: `web/src/app/articles/articles.ts`

**Intent**: `ArticleSummary` dostaje `excluded: boolean` (`ArticleDetail` dziedziczy je przez `Omit<ArticleSummary, 'lastCompletedTest'>`). Nowa metoda ustawia stan, wzorowana na `retry(id)`. Obok czysta funkcja mapująca błędy przełącznika, wzorowana na `startTestFailure`.

**Contract**:
- `setExcluded(id: string, excluded: boolean): Observable<void>` — `PUT /api/articles/{id}/exclusion` z `{ excluded }`, `timeout(API_TIMEOUT_MS)`.
- `exclusionFailure(error): 'not-found' | 'conflict' | { message: string }`. Mapowanie:
  - 404 → `'not-found'`.
  - 409 → `'conflict'`; wywołujący przeładowuje dane.
  - Inne błędy → `{ message: 'Could not update the article. Try again.' }`.

#### 2. Lista

**File**: `web/src/app/library/library.ts`, `web/src/app/library/library.html`, `web/src/app/library/library.css`

**Intent**: W `div.article-practice` wiersza `Ready` dochodzi etykieta `span.excluded` „Excluded from sessions” (tylko gdy `excluded`) i przycisk `button.toggle-exclusion`: „Exclude from sessions” albo „Include in sessions”. W trakcie żądania przycisk ma tekst „Saving…” i jest wyłączony tylko w swoim wierszu, z osobnym zbiorem id w toku (wzorzec `starting`/`setStarting`). Zachowanie po odpowiedzi:
- 204 → podmiana wiersza w `articleList` z nowym `excluded`, bez przeładowania listy.
- `'not-found'` i `'conflict'` → `loadArticles()`.
- Inny błąd → komunikat pod wierszem w tym samym `p.form-error`, co błąd startu testu (ostatni błąd wiersza wygrywa).

Wiersz zostaje na swoim miejscu, a „Start test”/„Continue test” działają jak dotąd.

**Contract**: nowy sygnał `toggling: signal<ReadonlySet<string>>` i metoda `toggleExclusion(article: ArticleSummary)`; błąd przez istniejące `setStartError`. Etykieta wyłączonego wiersza jest wyraźna, ale nie ukrywa reszty wiersza.

#### 3. Ekran artykułu

**File**: `web/src/app/article/article.ts`, `web/src/app/article/article.html`

**Intent**: W sekcji `Ready`: tekst „Excluded from sessions — its questions are not drawn into cross-library sessions.” (gdy `excluded`) oraz ten sam przycisk co na liście. Po odpowiedzi, tak jak w `retry()`:
- 204 → `watch()`, żeby odświeżyć stan.
- `'not-found'` → `notFound`.
- `'conflict'` → `watch()`.
- Inny błąd → `exclusionError` pod przyciskiem.

**Contract**: sygnały `togglingExclusion: signal<boolean>`, `exclusionError: signal<string | null>`; metoda `toggleExclusion()`.

#### 4. Komunikat o niedoborze puli

**File**: `web/src/app/tests/tests.ts`

**Intent**: `SessionShortage` i `SHORTAGE_FIELDS` dostają `excludedArticles` (wymagane, jak pozostałe cztery — backend i frontend wchodzą razem). `startSessionFailure` dokleja do komunikatu zdanie o wyłączonych artykułach, gdy `excludedArticles > 0`, po zdaniu o pierwszym teście.

**Contract**: zdanie `${n} article(s) excluded from sessions — include them to use their questions.` (liczba pojedyncza/mnoga jak w istniejącym zdaniu o pierwszym teście).

#### 5. Testy frontendu

**File**: `web/src/app/articles/articles.spec.ts`, `web/src/app/library/library.spec.ts`, `web/src/app/article/article.spec.ts`, `web/src/app/tests/tests.spec.ts`

**Intent**: Pokryć nowe zachowania wzorcami istniejących speców (`HttpTestingController`, fabryka `articleSummary`, asercje per wiersz).

**Contract**:
- `articles.spec`: `setExcluded` wysyła `PUT` z ciałem; `exclusionFailure` mapuje 404, 409 i inne błędy.
- `library.spec`:
  - Wyłączony wiersz ma etykietę i „Include in sessions”.
  - Kliknięcie wysyła `PUT` i podmienia wiersz bez `GET /api/articles`.
  - Przycisk jest wyłączony tylko w swoim wierszu.
  - 409 i 404 przeładowują listę.
  - 500 pokazuje błąd pod własnym wierszem.
  - Wiersz nie-`Ready` nie ma przycisku.
- `article.spec`:
  - Wyłączony artykuł ma tekst i przycisk przywrócenia.
  - Sukces wywołuje ponowny odczyt.
  - 404 daje widok „not found”.
  - 500 pokazuje `exclusionError`.
- `tests.spec`:
  - Niedobór z `excludedArticles > 0` dokleja zdanie o wyłączonych.
  - `excludedArticles = 0` nie dokleja go.
  - 409 bez `excludedArticles` jest traktowany jak 409 bez liczników.

#### 6. Dokumentacja

**File**: `CLAUDE.md`, `context/foundation/prd.md`

**Intent**: Uzupełnić „Repository state” w CLAUDE.md o S-07:
- kolumna `excluded_from_draw_at` i migracja `AddArticleDrawExclusion` na liście migracji,
- endpoint `PUT /api/articles/{id}/exclusion`,
- pole `excluded` w liście i szczegółach,
- warunek puli i licznik `excludedArticles`,
- przełącznik w UI.

W PRD nic nie zmieniać poza ewentualną notą przy FR-006, jeśli implementacja odejdzie od planu.

**Contract**: zdania w istniejącym akapicie „Repository state”; bez nowych sekcji.

### Success Criteria:

#### Automated Verification:

- Testy frontendu przechodzą: `npm test -- --watch=false` (w `web/`)
- Lint bez błędów: `npm run lint` (w `web/`)
- Build frontendu: `npm run build` (w `web/`)
- Testy backendu nadal przechodzą: `dotnet test rewise.sln`

#### Manual Verification:

- W przeglądarce wyłączenie z listy pokazuje etykietę, wiersz zostaje na miejscu, „Include in sessions” przywraca stan
- Na `/articles/:id` przełącznik działa w obie strony, a stan zgadza się z listą
- Przy bibliotece tuż powyżej progu wyłączenie daje komunikat z podpowiedzią, a po przywróceniu sesja startuje
- Sesja rozpoczęta przed wyłączeniem artykułu daje się dokończyć

**Implementation Note**: Po przejściu weryfikacji automatycznej zatrzymaj się i poczekaj na potwierdzenie weryfikacji ręcznej.

---

## Testing Strategy

### Unit Tests:

- `exclusionFailure` i rozszerzone `startSessionFailure` jako czyste funkcje w `articles.spec.ts` / `tests.spec.ts`.
- Selektor (`WeightedSessionQuestionSelector`) bez zmian — wyłączenie działa przed nim, na poziomie puli.

### Integration Tests:

- Pula bez wyłączonych i z pełną historią po przywróceniu (`SessionPoolTests`).
- Liczniki 409 i wznowienie otwartej sesji z pytaniami wyłączonego artykułu (`CrossLibrarySessionEndpointsTests`).
- Test pojedynczego wyłączonego artykułu i `is_post_add` jego odpowiedzi (`TestSessionEndpointsTests`).
- Kontrakt `PUT …/exclusion`: 204/400/404/409, idempotencja, pola `excluded` (`ArticleEndpointsTests`).
- Bariera kont dla przełącznika (`ArticleIsolationTests`); `BarrierGuardTests` bez nowych wyjątków.
- Kształt kolumny i spójność migracji z modelem (`MigrationTests`).

### Manual Testing Steps:

1. Dodać kilka artykułów (generator `Sample`), przejść ich testy post-add, aż pula przekroczy 10 pytań.
2. Wyłączyć jeden artykuł z listy — etykieta, wiersz na miejscu.
3. Uruchomić sesję i sprawdzić, że nie ma w niej pytań wyłączonego artykułu. `Sample` daje każdemu artykułowi te same 5 pytań, więc po treści tego nie widać — sprawdzić w pgAdmin złączeniem `test_session_questions` ↔ `questions.article_id`.
4. Wyłączyć artykuły tak, by pula spadła poniżej 10 — komunikat z podpowiedzią o wyłączonych.
5. Przywrócić z ekranu artykułu, uruchomić sesję — startuje.
6. Rozpocząć sesję, wyłączyć artykuł z jej pytaniami, wrócić „Continue session” i dokończyć.

## Performance Considerations

Jeden dodatkowy warunek na kolumnie artykułu w istniejącym zapytaniu puli i jedno `COUNT` przy odpowiedzi 409. Bez indeksu: pula czyta artykuły jednego konta (indeks po `account_id` już jest).

## Migration Notes

Migracja addytywna (nullowalna kolumna, bez domyślnej wartości), zgodna z regułą „migracje przed przełączeniem ruchu”: stary obraz ignoruje nową kolumnę, więc rollback obrazu po migracji jest bezpieczny. `Down` usuwa tylko informację o wyłączeniu — historia odpowiedzi i `is_post_add` zostają nietknięte. Lokalnie: `dotnet ef database update`.

## References

- Roadmap: `context/foundation/roadmap.md` (S-07), PRD: `context/foundation/prd.md` (FR-006)
- Pula i licznik: `Sessions/SessionPool.cs:17-22`, `Api/TestSessionEndpoints.cs:147-232`
- Wzorzec akcji na artykule: `Api/ArticleEndpoints.cs:216-262` (`RetryAsync`)
- Konflikt `xmin` w workerze: `Generation/GenerationProcessor.cs:142-146`
- Wcześniejsze decyzje: `context/archive/2026-09-30-cross-library-session/plan.md:40,64`, `context/archive/2026-09-30-adaptive-question-selection/plan.md:21`
- Bariera kont: `context/foundation/lessons.md`, `tests/rewise.Tests/BarrierGuardTests.cs`
- Frontend: `web/src/app/library/library.html:38-66`, `web/src/app/article/article.ts:68-90`, `web/src/app/tests/tests.ts:69-109`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Model wyłączenia i pula

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — ff829cb
- [x] 1.2 Migracja stosuje się na lokalnej bazie: `dotnet ef database update` — ff829cb
- [x] 1.3 Testy przechodzą (Docker uruchomiony): `dotnet test rewise.sln` — ff829cb
- [x] 1.4 `BarrierGuardTests` przechodzi bez nowego znacznika `barrier-exception` — ff829cb

#### Manual

- [x] 1.5 W pgAdmin (albo `psql`) kolumna `articles.excluded_from_draw_at` istnieje, jest nullowalna, a istniejące artykuły mają `null` — ff829cb

### Phase 2: Endpoint przełącznika i pole w odpowiedziach

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — f04e35e
- [x] 2.2 Testy przechodzą (Docker uruchomiony): `dotnet test rewise.sln` — f04e35e

#### Manual

- [x] 2.3 W Swaggerze albo przez `rewise.http`: `PUT …/exclusion` z `true` i `false` zmienia `excluded`, a dla artykułu nie-`Ready` zwraca 409 — f04e35e

### Phase 3: Frontend i dokumentacja

#### Automated

- [x] 3.1 Testy frontendu przechodzą: `npm test -- --watch=false` (w `web/`) — b729982
- [x] 3.2 Lint bez błędów: `npm run lint` (w `web/`) — b729982
- [x] 3.3 Build frontendu: `npm run build` (w `web/`) — b729982
- [x] 3.4 Testy backendu nadal przechodzą: `dotnet test rewise.sln` — b729982

#### Manual

- [x] 3.5 W przeglądarce wyłączenie z listy pokazuje etykietę, wiersz zostaje na miejscu, „Include in sessions” przywraca stan — b729982
- [x] 3.6 Na `/articles/:id` przełącznik działa w obie strony, a stan zgadza się z listą — b729982
- [x] 3.7 Przy bibliotece tuż powyżej progu wyłączenie daje komunikat z podpowiedzią, a po przywróceniu sesja startuje — b729982
- [x] 3.8 Sesja rozpoczęta przed wyłączeniem artykułu daje się dokończyć — b729982
