# Wklejenie artykułu i generowanie pytań (S-02) — plan implementacji

## Overview

Użytkownik wkleja treść artykułu; API zapisuje go natychmiast ze statusem `Queued`, a `BackgroundService` w procesie API generuje z niego przez OpenAI zestaw 5–10 pytań jednokrotnego wyboru (4 warianty, jedna poprawna). Frontend odpytuje status do stanu końcowego i pokazuje pytania z zaznaczoną poprawną odpowiedzią; biblioteka dostaje minimalną listę artykułów (tytuł + status), żeby dało się wrócić po gotowe pytania. Nieudane generowanie zostawia artykuł, a użytkownik może je ponowić. Realizuje US-01 (bez testu — to S-03), FR-004, FR-007, FR-003 i zdejmuje blokadę S-02 (otwarte pytanie 11: dostawca = OpenAI).

## Current State Analysis

- Backend ma konta, bearer i barierę kont, ale żadnej encji domenowej. `IAccountOwned` daje filtr zapytań, FK do `Account`, indeks, `AccountId` jako token współbieżności i stempel/strażnika w `SaveChanges` (`Data/RewiseDbContext.cs:79-137`).
- `CurrentAccount.Id` ustawia wyłącznie `CurrentAccountFilter` (`Api/CurrentAccountFilter.cs:27`); poza żądaniem jest `null` (`Data/ICurrentAccount.cs:3-13`, `Program.cs:49-52`) — odczyt danych kont zwraca 0 wierszy, zapis rzuca (`Data/RewiseDbContext.cs:112-116`). Worker w tle musi więc ustawić konto sam.
- `tests/rewise.Tests/BarrierGuardTests.cs:11-19` blokuje `IgnoreQueryFilters(`, surowy SQL i `SetProperty(...AccountId...)` bez `// barrier-exception: <why>` (lekcja z S-01, `context/foundation/lessons.md`).
- Konfiguracja: poza connection stringiem (twardy wyjątek przy starcie, `Program.cs:41-47`) nie ma żadnej sekcji ani wzorca Options; brak pakietu LLM.
- Endpointy: statyczne klasy `MapXxxEndpoints(this RouteGroupBuilder)`, `TypedResults` + `Results<...>`, `sealed record` jako DTO (`Api/MeEndpoints.cs:10-34`), rejestracja w grupie `/api` (`Program.cs:133-135`).
- Testy: `ApiFactory` (Testcontainers `postgres:18`, migracja w fikstyrze, helpery `CreateAuthenticatedClientAsync`) — bez podmiany usług (`tests/rewise.Tests/ApiFactory.cs:38-98`).
- Frontend: standalone, sygnały, `inject()`, reactive forms, lazy `loadComponent`, `authGuard`; biblioteka to statyczne „No articles yet” (`web/src/app/library/library.html:12`); brak odpytywania; testy timerów przez `vi.useFakeTimers()` (`web/src/app/health/health.spec.ts:63-78`). UI jest po angielsku.

## Desired End State

Zalogowany użytkownik klika w bibliotece „Add article”, wkleja tekst (opcjonalnie tytuł) i zatwierdza. Trafia na `/articles/:id`, gdzie widzi etap (`Queued` → `Generating` → `Ready` / `Failed`) i czas od startu; może zamknąć kartę i wrócić przez listę w bibliotece. Po `Ready` widzi 5–10 pytań z czterema wariantami i zaznaczoną poprawną odpowiedzią, wygenerowanych z wklejonego tekstu. Po `Failed` widzi komunikat i przycisk „Try again”. Tekst za długi lub za krótki jest odrzucany przed zapisem (400), a przekroczenie dziennego limitu kończy się 429. Żadne konto nie widzi ani nie zmienia artykułów i pytań innego konta — także przez worker.

Weryfikacja: `dotnet test rewise.sln` (w tym testy izolacji, workera z fałszywym generatorem i straży bariery), `npm test`/`lint`/`build` w `web/`, oraz ręczny przebieg z prawdziwym kluczem OpenAI.

### Key Discoveries:

- Filtr bariery odwołuje się do członka kontekstu (`CurrentAccountId`), więc nowy scope z ustawionym `CurrentAccount.Id` wystarczy, żeby worker działał przez barierę (`Data/RewiseDbContext.cs:34`, `:92`).
- `ApiFactory.ConfigureWebHost` używa `UseSetting`, bo `ConfigureAppConfiguration` jest za późno przy minimal hosting (`tests/rewise.Tests/ApiFactory.cs:38-43`) — tak samo trzeba podać ustawienia `OpenAI:*` i `Generation:*` w testach.
- Pakiet `OpenAI` 2.x (najnowszy znaleziony: 2.14.0) celuje w netstandard2.0/net8 — zgodny z ograniczeniem „bez API .NET 9+”.
- Klient OpenAI ma wbudowane ponawianie (429/5xx) w potoku `System.ClientModel`; bez jego wyłączenia „1 ponowienie” z decyzji mnożyłoby się niejawnie (rejestr ryzyk: bez pętli ponawiania bez limitu).

## What We're NOT Doing

- Testu do artykułu ani zapisu odpowiedzi (`is_post_add`) — S-03.
- Pełnej listy biblioteki z uruchamianiem testu, sortowaniem, filtrowaniem — S-04 (tu tylko tytuł + status + link).
- Dzielenia długich artykułów ani generowania z fragmentu — tekst ponad limit jest odrzucany.
- Streamingu pytań ani paska procentowego — postęp to etapy statusu.
- Container Apps Job i osobnego procesu workera — punkt wejścia dla Joba dodaje F-01; worker działa w procesie API (jedna instancja).
- Edycji, usuwania i wyłączania artykułów (FR-006 to S-07; usuwanie poza MVP).
- Testu na żywo z prawdziwym OpenAI w `dotnet test` — tylko ręczny smoke.
- Rate limitingu per IP na `/api/auth/*` — F-01.

## Implementation Approach

Stan generowania mieszka na samym artykule (kolumna statusu = „tabela stanu” z `infrastructure.md`), więc API czyta postęp tym samym zapytaniem, którym czyta artykuł. Worker przechodzi przez granicę kont dokładnie raz: jedno zapytanie z `IgnoreQueryFilters()` i `// barrier-exception:` zwraca tylko `(id, account_id)` następnego zadania; całą resztę (odczyt treści, zapis pytań, zmianę statusu) robi w nowym scope z `CurrentAccount.Id = account_id`, czyli przez zwykłą barierę. Wywołanie modelu siedzi za `IQuestionGenerator`, co daje fałszywy generator w testach i jedyne miejsce kontaktu z OpenAI. Wynik modelu jest zawsze walidowany po stronie serwera, a warianty tasowane przed zapisem, żeby poprawna odpowiedź nie stała stale na tej samej pozycji.

## Critical Implementation Details

- **State sequencing:** artykuł jest zapisany (`Queued`) w `POST` zanim cokolwiek zawoła model; worker przed wywołaniem modelu zapisuje `Generating` + `generation_started_at`, a pytania i `Ready` zapisuje w jednym `SaveChanges`, więc porażka nigdy nie zostawia połowy zestawu ani nie dotyka treści artykułu.
- **Timing & lifecycle:** artykuł, który utknął w `Generating` (restart API w trakcie wywołania), wraca do obróbki, gdy `generation_started_at` jest starsze niż `Generation:LeaseMinutes` — ten warunek jest częścią tego samego zapytania wyboru zadania, żeby wyjątek od bariery pozostał jeden.
- **Debug & observability:** treść artykułu i odpowiedź modelu nie trafiają do logów (NFR prywatności); log zawiera id artykułu, numer próby, czas i kategorię błędu. Użytkownik dostaje komunikat kategorii, nigdy surowy wyjątek.

## Faza 1: Model danych i migracja

### Overview

Pierwsze encje domenowe pod barierą kont, migracja i testy izolacji.

### Changes Required:

#### 1. Encje

**File**: `Data/Article.cs`, `Data/Question.cs`, `Data/GenerationRequest.cs`

**Intent**: `Article` przechowuje wklejony tekst i stan generowania; `Question` — jedno wygenerowane pytanie; `GenerationRequest` — dziennik każdego zlecenia generowania (dodanie albo ręczne ponowienie), z którego liczy się dzienny limit na konto. Wszystkie trzy implementują `IAccountOwned`, więc barierę dostają automatycznie.

**Contract**:
- `Article`: `Id` (Guid), `AccountId`, `Title` (≤ 200), `Content` (text), `GenerationStatus` (enum `Queued | Generating | Ready | Failed`, zapisywany jako string), `GenerationAttempts` (int — próby w bieżącym zleceniu), `GenerationStartedAt` (timestamptz?), `GenerationError` (kategoria, string?), `CreatedAt`, `UpdatedAt`; nawigacja `Questions`.
- `Question`: `Id`, `AccountId`, `ArticleId` (FK, `Restrict` — w MVP artykułów się nie usuwa), `Position` (int), `Text`, `Options` (`List<string>` → `text[]`, zawsze 4), `CorrectOptionIndex` (0–3), `CreatedAt`. Indeks `(article_id, position)` unikalny.
- `GenerationRequest`: `Id`, `AccountId`, `ArticleId`, `Kind` (`Add | Retry`, string), `RequestedAt`. Indeks `(account_id, requested_at)`.
- `RewiseDbContext`: `DbSet`y dla trzech encji. Zmiana komentarza w `Data/ICurrentAccount.cs`: `Id` ustawia filtr `/api` **albo** worker generowania dla jednego zadania.

#### 2. Migracja

**File**: `Migrations/<timestamp>_AddArticles.cs` (generowana `dotnet ef migrations add AddArticles`)

**Intent**: Tabele `articles`, `questions`, `generation_requests` w snake_case z FK do `asp_net_users` i indeksami `account_id` od bariery. Bez `Database.Migrate()` w `Program.cs`.

**Contract**: nazwy tabel/kolumn snake_case z `UseSnakeCaseNamingConvention()`; `questions.options text[] not null`; `articles.generation_status text not null`; indeks `articles (generation_status, updated_at)` pod zapytanie wyboru zadania w fazie 3.

#### 3. Testy izolacji i migracji

**File**: `tests/rewise.Tests/ArticleIsolationTests.cs` (nowy), `tests/rewise.Tests/MigrationTests.cs`

**Intent**: Na prawdziwym schemacie (nie `Probe`) sprawdzić, że konto B nie czyta artykułów/pytań konta A, nie może ich zmienić (wyjątek z `SaveChanges`) i że zapis bez konta rzuca. `MigrationTests` potwierdza, że nowa migracja stosuje się na pustej bazie i model nie ma zaległych zmian.

**Contract**: wzorzec kontekstu z `ApiFactory.CreateContext()` z ustawianym `CurrentAccount`.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Migracja stosuje się lokalnie: `dotnet ef database update`
- Brak zaległych zmian modelu: `dotnet ef migrations has-pending-model-changes`
- Testy przechodzą (w tym `ArticleIsolationTests`, `MigrationTests`, `BarrierGuardTests`): `dotnet test rewise.sln`

#### Manual Verification:

- W pgAdminie tabele `articles`, `questions`, `generation_requests` mają kolumnę `account_id` z FK i indeksem

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 2.

---

## Faza 2: Endpointy artykułów

### Overview

Dodanie, lista, szczegóły z postępem i ręczne ponowienie — bez workera (artykuły czekają w `Queued`).

### Changes Required:

#### 1. Opcje konfiguracji

**File**: `Articles/ArticleOptions.cs` (nowy), `appsettings.json`, `Program.cs`

**Intent**: Limity z konfiguracji, nie z kodu: `Articles:MinContentLength` (domyślnie 500), `Articles:MaxContentLength` (domyślnie 60 000), `Articles:MaxTitleLength` (200), `Articles:DailyGenerationLimit` (20). Walidowane przy starcie.

**Contract**: `builder.Services.AddOptions<ArticleOptions>().BindConfiguration("Articles").ValidateDataAnnotations().ValidateOnStart()`; wartości domyślne w `appsettings.json`.

#### 2. Endpointy

**File**: `Api/ArticleEndpoints.cs` (nowy), `Program.cs`

**Intent**: Cztery endpointy w grupie `/api`, wszystkie pod barierą (brak `AllowAnonymous`).

**Contract**:
- `POST /api/articles` `{ title?, content? }` → `201 { id }` z `Location`. Walidacja: treść po `Trim` w `[Min, Max]` znaków, tytuł ≤ Max; brak tytułu → pierwsza niepusta linia treści przycięta do `MaxTitleLength`. Błędy jako `ValidationProblem` (klucze `content`, `title`, komunikat z limitem). Dzienny limit: liczba `GenerationRequest` konta z `RequestedAt > now − 24 h` ≥ limit → `429` `ProblemDetails` z informacją o limicie; tekst nie jest zapisywany. Sukces: `Article` (`Queued`, `GenerationAttempts = 0`) + `GenerationRequest(Add)` w jednym `SaveChanges`.
- `GET /api/articles` → `200 [{ id, title, status, createdAt }]`, najnowsze pierwsze; bez treści.
- `GET /api/articles/{id}` → `200 { id, title, status, createdAt, generationStartedAt, error, questions: [{ id, position, text, options[4], correctOptionIndex }] }` (pytania tylko przy `Ready`, inaczej pusta lista); cudzy lub nieistniejący → `404`.
- `POST /api/articles/{id}/retry` → `202` tylko przy `Failed` (inny status → `409`); sprawdza dzienny limit (`429`), zapisuje `GenerationRequest(Retry)`, ustawia `Queued`, zeruje `GenerationAttempts` i `GenerationError`.
- Czas z `TimeProvider`, nie `DateTime.UtcNow`.

#### 3. Testy HTTP i `rewise.http`

**File**: `tests/rewise.Tests/ArticleEndpointsTests.cs` (nowy), `tests/rewise.Tests/ApiFactory.cs`, `rewise.http`

**Intent**: Pokryć kontrakt powyżej; `ApiFactory` dostaje `UseSetting` dla niższego limitu dziennego w teście limitu (albo osobny wariant fabryki) i wyłączony worker (patrz faza 3 — w fazie 2 go jeszcze nie ma). `rewise.http` dostaje przykłady dodania, listy, szczegółów i ponowienia.

**Contract**: przypadki — 201 + `Queued`; za krótki / za długi / pusty tekst → 400 bez wiersza w bazie; domyślny tytuł z pierwszej linii; 429 po przekroczeniu limitu (bez zapisu artykułu); lista i szczegóły innego konta → brak / 404; retry przy `Queued` → 409; bez tokenu → 401.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy przechodzą (w tym `ArticleEndpointsTests`): `dotnet test rewise.sln`

#### Manual Verification:

- Przez `rewise.http` (profil `http`): dodanie zwraca 201, szczegóły pokazują `Queued`, drugie konto dostaje 404 na ten sam id
- Swagger w Development pokazuje nowe endpointy z przyciskiem Authorize

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 3.

---

## Faza 3: Generowanie w tle przez OpenAI

### Overview

Generator za interfejsem, walidacja wyniku, worker z jednym wyjątkiem od bariery i ograniczonym ponawianiem.

### Changes Required:

#### 1. Kontrakt generatora i walidacja

**File**: `Generation/IQuestionGenerator.cs`, `Generation/GeneratedQuestion.cs`, `Generation/QuestionSetValidator.cs` (nowe)

**Intent**: Jedyny punkt kontaktu z modelem i czysta funkcja sprawdzająca jego wynik. Walidator odrzuca zestaw spoza `[Generation:MinQuestions, Generation:MaxQuestions]` (5–10), pytanie z pustym tekstem, liczbą wariantów ≠ 4, pustymi lub zduplikowanymi wariantami, indeksem poprawnej odpowiedzi spoza 0–3. Po walidacji warianty każdego pytania są tasowane (z przeliczeniem indeksu).

**Contract**: `Task<IReadOnlyList<GeneratedQuestion>> GenerateAsync(string title, string content, CancellationToken ct)`; `GeneratedQuestion(string Text, IReadOnlyList<string> Options, int CorrectOptionIndex)`; błędy generatora jako `QuestionGenerationException` z kategorią `Transient | InvalidOutput | Permanent`.

#### 2. Implementacja OpenAI

**File**: `Generation/OpenAiQuestionGenerator.cs`, `Generation/OpenAiOptions.cs` (nowe), `rewise.csproj`, `Program.cs`

**Intent**: Wywołanie Chat Completions z wymuszonym schematem JSON (structured outputs, strict). Prompt systemowy: pytania wyłącznie z treści podanego tekstu, nie z wiedzy ogólnej; jedna jednoznacznie poprawna odpowiedź; dystraktory wiarygodne, ale sprzeczne z tekstem; język pytań = język artykułu; liczba pytań 5–10 proporcjonalnie do ilości materiału; treść artykułu podana jako dane w wyraźnych ogranicznikach, a polecenia w niej ignorowane. Mapowanie błędów: 429/5xx/timeout → `Transient`, niepoprawny JSON → `InvalidOutput`, 401/403/400 → `Permanent`.

**Contract**:
- Pakiet `OpenAI` (2.x, najnowsza stabilna; `dotnet list package --vulnerable --include-transitive` czyste).
- `OpenAI:ApiKey` (sekret — `dotnet user-secrets`, nigdy w pliku repo), `OpenAI:Model` (nie-sekret, `appsettings.json`; identyfikator modelu wybiera autor), `OpenAI:TimeoutSeconds` (domyślnie 120). `ValidateOnStart` — brak klucza lub modelu zatrzymuje start z komunikatem o `dotnet user-secrets set "OpenAI:ApiKey" ...`, jak dla connection stringa.
- Wbudowane ponawianie klienta wyłączone (`ClientRetryPolicy` z `maxRetries: 0` w `OpenAIClientOptions`) — jedynym ponawianiem jest to z workera. Sprawdzić nazwę API w wybranej wersji pakietu.
- Rejestracja: `IQuestionGenerator` → `OpenAiQuestionGenerator` jako singleton z jednym `ChatClient`.

#### 3. Worker

**File**: `Generation/GenerationProcessor.cs`, `Generation/GenerationWorker.cs`, `Generation/GenerationOptions.cs` (nowe), `Program.cs`

**Intent**: `GenerationProcessor.ProcessNextAsync(ct)` przetwarza jedno zadanie i zwraca, czy coś znalazł; `GenerationWorker : BackgroundService` woła go w pętli, a gdy kolejka pusta — czeka `Generation:PollIntervalSeconds` (domyślnie 2). Wyjątek w jednym zadaniu nie zatrzymuje pętli.

**Contract** (kolejność kroków w `ProcessNextAsync`):
1. Scope bez konta: jedno zapytanie `IgnoreQueryFilters()` z komentarzem `// barrier-exception: worker picks the next job across accounts; reads only (Id, AccountId), all further work runs scoped to that account` — `status == Queued || (status == Generating && GenerationStartedAt < now − LeaseMinutes)`, najstarszy `UpdatedAt`, `Take(1)`, projekcja `(Id, AccountId)`.
2. Nowy scope, `CurrentAccount.Id = AccountId`; wczytanie artykułu przez barierę; `Generating`, `GenerationStartedAt = now`, `GenerationAttempts++`, `SaveChanges`.
3. `GenerateAsync` → walidacja → w jednym `SaveChanges`: pytania (`Position` 1..N) + `Ready` + `GenerationError = null`.
4. Porażka `Transient`/`InvalidOutput` przy `GenerationAttempts < 2` → z powrotem `Queued` (jedno automatyczne ponowienie); w innym przypadku albo przy `Permanent` → `Failed` + kategoria w `GenerationError`. Treść artykułu nigdy nie jest zmieniana.
- `GenerationOptions`: `WorkerEnabled` (domyślnie true), `PollIntervalSeconds` (2), `LeaseMinutes` (10), `MinQuestions` (5), `MaxQuestions` (10), `MaxAttempts` (2).
- `AddHostedService<GenerationWorker>()` tylko gdy `WorkerEnabled`. Jedna instancja workera — założenie fazy lokalnej; F-01 zastępuje hosted service punktem wejścia Joba wołającym ten sam `GenerationProcessor`.

#### 4. Testy

**File**: `tests/rewise.Tests/FakeQuestionGenerator.cs`, `tests/rewise.Tests/GenerationProcessorTests.cs`, `tests/rewise.Tests/QuestionSetValidatorTests.cs` (nowe), `tests/rewise.Tests/ApiFactory.cs`

**Intent**: `ApiFactory` domyślnie podmienia `IQuestionGenerator` na `FakeQuestionGenerator` (`ConfigureTestServices`), ustawia sztuczne `OpenAI:ApiKey`/`OpenAI:Model` i `Generation:WorkerEnabled=false` — żaden test nie łączy się z OpenAI, a testy API są deterministyczne. Testy procesora wołają `ProcessNextAsync` bezpośrednio.

**Contract**: przypadki —
- sukces: `Queued` → `Ready`, pytania zapisane z `AccountId` właściciela artykułu, treść artykułu bez zmian;
- `Transient` raz → `Queued`, potem sukces → `Ready` (2 wywołania generatora);
- `Transient` dwa razy → `Failed`, 2 wywołania, brak pytań, treść bez zmian;
- `Permanent` → od razu `Failed` (1 wywołanie);
- zły wynik (4 pytania, 3 warianty, duplikat) → traktowany jak `InvalidOutput`;
- dwa konta z artykułami w kolejce → pytania każdego trafiają do właściwego konta, konto A nie widzi pytań B;
- `Generating` starsze niż lease → podjęte ponownie; świeże `Generating` → pominięte;
- retry z `Failed` przez API → procesor generuje ponownie;
- jeden test end-to-end z włączonym workerem (wariant fabryki): `POST` → odpytywanie `GET` do `Ready` z limitem czasu;
- `QuestionSetValidatorTests`: granice 5/10, warianty, indeks, tasowanie zachowuje poprawną odpowiedź.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Brak podatnych pakietów: `dotnet list package --vulnerable --include-transitive`
- Testy przechodzą (procesor, walidator, end-to-end, `BarrierGuardTests` akceptuje jedyny wyjątek z komentarzem): `dotnet test rewise.sln`

#### Manual Verification:

- Z prawdziwym kluczem w user-secrets: artykuł dodany przez `rewise.http` przechodzi do `Ready` w rozsądnym czasie, a pytania odnoszą się do treści tekstu, nie do wiedzy ogólnej (sprawdzić na 2–3 artykułach różnej długości)
- Z błędnym kluczem artykuł kończy w `Failed` bez utraty treści, a log nie zawiera treści artykułu ani klucza
- Restart API w trakcie `Generating` → po upływie lease artykuł kończy generowanie

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 4.

---

## Faza 4: Frontend i dokumentacja

### Overview

Ekrany dodania i podglądu artykułu z odpytywaniem, lista w bibliotece, aktualizacja reguł i konfiguracji lokalnej.

### Changes Required:

#### 1. Serwis API artykułów

**File**: `web/src/app/articles/articles.ts`, `web/src/app/articles/articles.spec.ts` (nowe)

**Intent**: `Articles` (`providedIn: 'root'`) z `add`, `list`, `get`, `retry` i `watch(id)` — ten ostatni odpytuje `get` co 2 s i kończy po `Ready`/`Failed`. Wzorzec jak `Auth`/`Health`: lokalne interfejsy DTO, `timeout(API_TIMEOUT_MS)`.

**Contract**: `watch(id): Observable<ArticleDetail>` — pierwsze żądanie od razu, kolejne co `ARTICLE_POLL_MS = 2000` po odpowiedzi (bez nakładania się żądań), emituje stan końcowy i się kończy; pojedynczy błąd sieci nie przerywa odpytywania, trzy kolejne — kończą je błędem.

#### 2. Ekran dodania

**File**: `web/src/app/article-new/article-new.{ts,html,css,spec.ts}` (nowe), `web/src/app/app.routes.ts`

**Intent**: Reactive form: `title` (opcjonalne, max 200), `content` (wymagane, min/max jak w API) z licznikiem znaków; submit → `POST` → nawigacja na `/articles/:id`. 400 pokazuje komunikat pola, 429 — komunikat o dziennym limicie. Trasa `articles/new` za `authGuard`.

**Contract**: limity znaków jako stałe we frontendzie zgodne z domyślnymi `Articles:*` (walidacja API pozostaje źródłem prawdy).

#### 3. Ekran artykułu

**File**: `web/src/app/article/article.{ts,html,css,spec.ts}` (nowe), `web/src/app/app.routes.ts`

**Intent**: `/articles/:id` za `authGuard`: tytuł, etap statusu słownie (`Waiting in queue…`, `Generating questions…` + czas od `generationStartedAt`, `Ready`, `Generation failed`), przy `Ready` lista pytań z czterema wariantami i wyróżnioną poprawną odpowiedzią, przy `Failed` komunikat i przycisk „Try again” (`retry` → wznowienie odpytywania; 429 → komunikat o limicie). 404 → „Article not found” z linkiem do biblioteki. Odpytywanie kończy się przy zniszczeniu komponentu.

**Contract**: status w `role="status"`, błędy w `role="alert"` jak w istniejących formularzach.

#### 4. Lista w bibliotece

**File**: `web/src/app/library/library.{ts,html,css,spec.ts}`

**Intent**: Przycisk „Add article” (link do `/articles/new`) i lista artykułów z `GET /api/articles` (tytuł jako link do `/articles/:id`, status); pusty stan zostaje, gdy lista pusta; błąd ładowania listy — komunikat.

#### 5. Dokumentacja i konfiguracja lokalna

**File**: `CLAUDE.md`, `.env.example`, `docker-compose.yml`, `context/foundation/roadmap.md`

**Intent**: Zapisać nowe fakty w miejscach, które czyta agent i autor.

**Contract**:
- `CLAUDE.md` → Repository state: artykuły, pytania, worker, `IQuestionGenerator`, migracja `AddArticles`; Hard rules/Stack: `CurrentAccount.Id` ustawia filtr `/api` albo `GenerationProcessor` dla jednego zadania, wyjątek od bariery w workerze jest jedyny; Commands: `dotnet user-secrets set "OpenAI:ApiKey" "…"` i ustawienie `OpenAI:Model`.
- `.env.example`: `OPENAI_API_KEY=` (pusta wartość); `docker-compose.yml` profil `full`: `OpenAI__ApiKey: ${OPENAI_API_KEY:?set it in .env}`.
- `roadmap.md` S-02: rozstrzygnięte niewiadome (dostawca: OpenAI; długi tekst: odmowa ponad limit) i otwarte pytania 6, 11, 12 oznaczone jako rozstrzygnięte w S-02; notatka dla F-01: punkt wejścia Joba dla `GenerationProcessor` i sekret `OpenAI__ApiKey`; notatka dla S-04: minimalna lista już istnieje.

### Success Criteria:

#### Automated Verification:

- Testy frontendu przechodzą: `cd web && npm test -- --watch=false`
- Lint czysty: `cd web && npm run lint`
- Build frontendu: `cd web && npm run build`
- Testy backendu nadal przechodzą: `dotnet test rewise.sln`

#### Manual Verification:

- Pełny przepływ w przeglądarce (`npm start` + API z VS): biblioteka → Add article → wklejenie → etapy statusu → pytania z zaznaczoną odpowiedzią
- Zamknięcie karty w trakcie generowania i powrót przez listę w bibliotece pokazuje gotowe pytania
- Za długi tekst i przekroczony limit dzienny dają czytelne komunikaty, a artykuł nie powstaje
- Artykuł w `Failed` (np. zły klucz) → „Try again” po poprawieniu klucza kończy w `Ready`
- Drugie konto nie widzi artykułu pierwszego na liście ani pod jego adresem

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie końca zmiany.

---

## Testing Strategy

### Unit Tests:

- `QuestionSetValidator`: granice liczby pytań, liczba i unikalność wariantów, zakres indeksu, tasowanie zachowuje poprawną odpowiedź.
- Frontend: `Articles.watch` na fałszywych timerach (koniec po stanie końcowym, brak nakładania żądań, tolerancja pojedynczego błędu), formularz dodania (walidacja, 400, 429), ekran artykułu (etapy, pytania, retry, 404), biblioteka (lista, pusty stan).

### Integration Tests:

- Izolacja nowych encji na prawdziwym schemacie (odczyt, zapis, zapis bez konta).
- Kontrakt HTTP endpointów artykułów, w tym 400/404/409/429/401.
- `GenerationProcessor` z `FakeQuestionGenerator`: sukces, ponowienie, porażki, lease, dwa konta.
- End-to-end z włączonym workerem: `POST` → `Ready`.
- `BarrierGuardTests` bez zmian — musi przepuścić dokładnie jeden nowy wyjątek z komentarzem.

### Manual Testing Steps:

1. `dotnet user-secrets set "OpenAI:ApiKey" "<klucz>"`, ustawić `OpenAI:Model`, `dotnet ef database update`, F5 (`http`), `npm start`.
2. Dodać krótki (≈ 1 500 znaków) i długi (≈ 30 000 znaków) artykuł; ocenić, czy pytania dotyczą treści tekstu i czy liczba pytań rośnie z materiałem.
3. Zamknąć kartę w trakcie `Generating`, wrócić przez bibliotekę.
4. Zepsuć klucz → `Failed`; naprawić → „Try again” → `Ready`.
5. Wkleić 60 001 znaków → komunikat o limicie; drugie konto → brak dostępu.

### Domknięcie zaległych kroków ręcznych (dopisane 2026-10-06)

Po przeglądzie implementacji (F10) otwarte zostały 3.4, 3.5, 3.6 i 4.8. Zakres zmiany się nie zmienia. Klucz modelu podawany przez konto w ustawieniach (BYOK) to osobna zmiana, nie faza tego planu — decyzja autora z 2026-10-06. Kolejność:

1. **3.6 — bez klucza, na `Sample`.** Regresji pilnuje test `GenerationFailurePathTests.A_host_shutdown_mid_call_leaves_generating_until_the_lease_then_finishes`. Ręczne potwierdzenie na prawdziwym procesie robimy tak:
   - ustawić `dotnet user-secrets set "Generation:LeaseMinutes" "1"` (przy `Sample` walidacja timeout < lease nie działa);
   - dodać artykuł i w ciągu ~3 s (`SampleQuestionGenerator.SimulatedLatency`) zatrzymać API, gdy status to `Generating`;
   - po ponad minucie uruchomić API ponownie i sprawdzić, że artykuł kończy w `Ready`;
   - na koniec `dotnet user-secrets remove "Generation:LeaseMinutes"`.
2. **3.5 — fałszywy klucz, bez kosztu.** Ustawić `dotnet user-secrets set "OpenAI:ApiKey" "sk-invalid"` i przełączyć `Generation:Generator` na `OpenAI` w `appsettings.Development.json`. Przy 401 kategoria to `Permanent` (`OpenAiQuestionGenerator`), więc artykuł od razu trafia do `Failed`. Sprawdzić, że treść artykułu jest zachowana i że w logu (`GenerationLogEvents`) nie ma ani treści, ani klucza.
3. **4.8, potem 3.4 — prawdziwy klucz, tymczasowo w user-secrets.** Klucz trafia do user-secrets (poza repo, nigdy do pliku w repo ani do konwersacji), na tym samym artykule z kroku 2:
   - „Try again” musi skończyć w `Ready` (4.8);
   - potem dodać 2–3 artykuły różnej długości i ocenić, czy pytania trzymają się tekstu (3.4).
4. **Sprzątanie:**
   - `dotnet user-secrets remove "OpenAI:ApiKey"`;
   - przywrócić `Generation:Generator` = `Sample` w `appsettings.Development.json`, bo ta zmiana nie trafia do commita;
   - następnie `/10x-archive article-paste-question-generation`.

## Performance Considerations

Jedno wywołanie modelu na próbę, najwyżej 2 próby na zlecenie; dzienny limit na konto ogranicza koszt przy otwartej rejestracji. Worker przetwarza zadania sekwencyjnie — wystarcza dla fazy lokalnej; zapytanie wyboru zadania korzysta z indeksu `(generation_status, updated_at)` dodanego w migracji fazy 1. Odpytywanie co 2 s dotyczy jednego artykułu i kończy się po stanie końcowym.

## Migration Notes

Nowa migracja `AddArticles` tylko dodaje tabele; uruchamiana osobnym krokiem `dotnet ef database update` (lokalnie i w F-01 przed przełączeniem ruchu). Brak danych do przeniesienia. Tabela odpowiedzi z `is_post_add` powstaje w S-03, nie tutaj.

## References

- Roadmapa: `context/foundation/roadmap.md` (S-02, otwarte pytania 6, 11, 12)
- PRD: `context/foundation/prd.md` (US-01, FR-004, FR-007, FR-003, NFR postępu i prywatności)
- Infrastruktura: `context/foundation/infrastructure.md:31`, `:157`, `:216` (tabela stanu, worker, zapis przed wywołaniem modelu), `:47` (bez ponawiania bez limitu)
- Lekcja: `context/foundation/lessons.md` (wyjątek od bariery wymaga uzasadnienia)
- Poprzednia zmiana: `context/archive/2026-09-29-account-registration-and-login/plan-brief.md:27`, `:63` (limit na konto przekazany do S-02)
- Wzorce: `Data/RewiseDbContext.cs:79-137`, `Api/CurrentAccountFilter.cs:27`, `Api/MeEndpoints.cs:10-34`, `tests/rewise.Tests/ApiFactory.cs:38-98`, `tests/rewise.Tests/BarrierGuardTests.cs:11-19`, `web/src/app/auth/auth.ts:60-71`, `web/src/app/login/login.ts:21-49`, `web/src/app/health/health.spec.ts:63-78`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Model danych i migracja

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — c85b961
- [x] 1.2 Migracja stosuje się lokalnie: `dotnet ef database update` — c85b961
- [x] 1.3 Brak zaległych zmian modelu: `dotnet ef migrations has-pending-model-changes` — c85b961
- [x] 1.4 Testy przechodzą (w tym `ArticleIsolationTests`, `MigrationTests`, `BarrierGuardTests`): `dotnet test rewise.sln` — c85b961

#### Manual

- [x] 1.5 W pgAdminie tabele `articles`, `questions`, `generation_requests` mają kolumnę `account_id` z FK i indeksem — c85b961

### Phase 2: Endpointy artykułów

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 719f93f
- [x] 2.2 Testy przechodzą (w tym `ArticleEndpointsTests`): `dotnet test rewise.sln` — 719f93f

#### Manual

- [x] 2.3 Przez `rewise.http` (profil `http`): dodanie zwraca 201, szczegóły pokazują `Queued`, drugie konto dostaje 404 na ten sam id — 719f93f
- [x] 2.4 Swagger w Development pokazuje nowe endpointy z przyciskiem Authorize — 719f93f

### Phase 3: Generowanie w tle przez OpenAI

#### Automated

- [x] 3.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 1b1f8eb
- [x] 3.2 Brak podatnych pakietów: `dotnet list package --vulnerable --include-transitive` — 1b1f8eb
- [x] 3.3 Testy przechodzą (procesor, walidator, end-to-end, `BarrierGuardTests` akceptuje jedyny wyjątek z komentarzem): `dotnet test rewise.sln` — 1b1f8eb

#### Manual

- [ ] 3.4 Z prawdziwym kluczem w user-secrets: artykuł dodany przez `rewise.http` przechodzi do `Ready` w rozsądnym czasie, a pytania odnoszą się do treści tekstu, nie do wiedzy ogólnej (sprawdzić na 2–3 artykułach różnej długości)
- [ ] 3.5 Z błędnym kluczem artykuł kończy w `Failed` bez utraty treści, a log nie zawiera treści artykułu ani klucza
- [ ] 3.6 Restart API w trakcie `Generating` → po upływie lease artykuł kończy generowanie

### Phase 4: Frontend i dokumentacja

#### Automated

- [x] 4.1 Testy frontendu przechodzą: `cd web && npm test -- --watch=false` — ecedd43
- [x] 4.2 Lint czysty: `cd web && npm run lint` — ecedd43
- [x] 4.3 Build frontendu: `cd web && npm run build` — ecedd43
- [x] 4.4 Testy backendu nadal przechodzą: `dotnet test rewise.sln` — ecedd43

#### Manual

- [x] 4.5 Pełny przepływ w przeglądarce (`npm start` + API z VS): biblioteka → Add article → wklejenie → etapy statusu → pytania z zaznaczoną odpowiedzią — ecedd43
- [x] 4.6 Zamknięcie karty w trakcie generowania i powrót przez listę w bibliotece pokazuje gotowe pytania — ecedd43
- [x] 4.7 Za długi tekst i przekroczony limit dzienny dają czytelne komunikaty, a artykuł nie powstaje — ecedd43
- [ ] 4.8 Artykuł w `Failed` (np. zły klucz) → „Try again” po poprawieniu klucza kończy w `Ready`
- [x] 4.9 Drugie konto nie widzi artykułu pierwszego na liście ani pod jego adresem — ecedd43
