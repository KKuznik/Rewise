# Bariera kont i nadużycia — plan implementacji

## Overview

Faza 3 planu testów (`context/foundation/test-plan.md`, ryzyka #5 i #7). Dwie rzeczy:

- **#5:** testy integracyjne dowodzą, że żaden endpoint `/api` nie oddaje ani nie zmienia cudzych danych. Każda nowa trasa bez sklasyfikowanego testu dwóch kont wywraca build.
- **#7:** dzienny limit generowania przestaje przeciekać przy równoległych żądaniach. Test równoległy jest najpierw czerwony, potem przychodzi poprawka: transakcja z blokadą advisory na konto w `CreateAsync` i `RetryAsync`.

## Current State Analysis

Z `research.md` (ta sama zmiana):

- **Bariera trzyma** na 7 wejściach z identyfikatorem: 6 tras z `{id}` w ścieżce i `questionId` w ciele odpowiedzi. Każde id jest rozwiązywane przez filtrowany DbSet przed zapisem. Zapisy chronią dodatkowo `EnforceAccountBarrier` (`Data/RewiseDbContext.cs:200-233`) i `AccountId` jako token współbieżności.
- **Luka strukturalna, nie błąd:** zwykłe FK (`GenerationRequest.ArticleId`, `TestSession.ArticleId`, `TestSessionQuestion.QuestionId`) sprawdzają tylko istnienie wiersza, nie właściciela. Nowy handler, który zbuduje wiersz z surowego cudzego id, przejdzie i FK, i barierę. Złapie to tylko test HTTP dwóch kont z ponownym odczytem bazy.
- **Luki w testach:**
  - **G1:** brak testu HTTP z własnym testem i cudzym `questionId`.
  - **G2:** nic nie wylicza zarejestrowanych tras. Listy 401 są ręczne (`ArticleEndpointsTests.cs:689-695`).
  - **G3:** sesja przekrojowa nie jest sprawdzona od strony konta bez danych.
  - **G4:** 404 przy `GET /api/articles/{id}` jest sprawdzane tylko po statusie.
- **Limit:** `CountRecentRequestsAsync` (`Api/ArticleEndpoints.cs:378-382`) liczy `Add` i `Retry` w oknie `now − 24h`.
  - Przy wywołaniach sekwencyjnych 429 nie zapisuje niczego (testy `ArticleEndpointsTests.cs:136-157`, `:506-518`).
  - Przy równoległych: COUNT (`:101`, `:278`) i INSERT (`:125`, `:298`) to osobne instrukcje w Read Committed, bez transakcji i blokady. N żądań przy c = L−1 daje do L+N−1 wierszy.
  - Nie istnieje żaden test równoległy.

## Desired End State

- `dotnet test rewise.sln` zawiera klasę `ApiRouteRegistryTests`. Pada, gdy:
  - zbiór tras `/api` z `EndpointDataSource` różni się od rejestru (nowa albo usunięta trasa);
  - dowolna trasa z `{id}` w ścieżce, wywołana jako konto B z id zasobu konta A, nie zwraca 404 albo zmienia którykolwiek wiersz konta A.
- Jawne testy G1, G3 i G4 są zielone.
- Testy `DailyLimitConcurrencyTests` są zielone, a odpowiedzi są deterministyczne:
  - przy L−1 zapisanych żądaniach i N równoległych dodaniach przechodzi dokładnie 1 żądanie, a N−1 dostaje 429;
  - tak samo dla ponowień różnych artykułów i dla ruchu mieszanego;
  - przy c = 0 i L+5 równoległych dodaniach przechodzi dokładnie L.
- `BarrierGuardTests` jest zielony; nowy surowy SQL blokady ma znacznik `// barrier-exception:`.
- `test-plan.md` §3 ma fazę 3 w stanie `complete` po implementacji (przesuwa to `/10x-implement`), w §6 jest wzorzec testu dwóch kont i testu równoległego, a `CLAUDE.md` mówi o rejestrze tras.

### Key Discoveries:

- Grupa `/api`: `Program.cs:193`. Trasy: `Api/ArticleEndpoints.cs:63-67`, `Api/TestSessionEndpoints.cs:50-57`, `Api/AuthEndpoints.cs:30-33`, `Api/MeEndpoints.cs:14`. Łącznie 13 tras plus `/health` poza grupą.
- Cudzy `questionId` przy własnym teście daje **400** „The question is not part of this test.” (`Api/TestSessionEndpoints.cs:288-299`), a nie 404. Ta sama odpowiedź pada dla nieistniejącego pytania, więc nic nie wycieka. Ta korekta zastępuje zdanie „każdy cudzy id → 404” z §2 planu testów.
- `ApiFactory` (`tests/rewise.Tests/ApiFactory.cs`) ma `CreateCallerAsync`, `SeedArticleAsync`, `SeedQualifyingArticleAsync`, `SeedTestSessionAsync`, `SeedOpenSessionAsync`, `SeedAnswersAsync` i `CreateContext(accountId)`. Klasy testów używają `IClassFixture<ApiFactory>`, czyli jednego Postgresa na klasę.
- `BarrierGuardTests.cs:11-17` łapie `ExecuteSql*|FromSql*|SqlQuery*` bez znacznika na tej samej albo poprzedniej linii (`:44-46`).
- W kodzie nie ma `EnableRetryOnFailure`, więc jawna transakcja nie koliduje ze strategią wykonania.
- `ApiFactory` nie nadpisuje `Articles:DailyGenerationLimit`. Testy używają domyślnych 20 i dosiewają wiersze przez prywatny `SeedRequestsAsync` (`ArticleEndpointsTests.cs:804-817`).

## What We're NOT Doing

- **Limit wielu kont / limit per IP** na `/api/auth/*`: zostaje w F-01 (`context/deployment/deploy-plan.md`, baner „Utwardzenie auth”).
- **Testy dwóch kont dla `/api/auth/*`.** W rejestrze te trasy są klasyfikowane jako `Anonymous` albo `CallerOnly`, bez sondy. Nie przyjmują identyfikatora zasobu, a skradziony refresh token to inne ryzyko niż IDOR.
- **Granica dokładnie 24 h** ani sztuczny `TimeProvider` dla API: nie są potrzebne dla #7.
- **Zmiany schematu i migracje.** Blokada advisory nie dotyka DDL.
- **Wiersz `GenerationRequest` dla automatycznych ponowień workera.** Te ponowienia są ograniczone `MaxAttempts` i świadomie nie wliczają się do limitu (research, „Daily limit”).
- **Przepisywanie istniejących testów izolacji.** Zostają; rejestr i sonda dochodzą obok nich.

## Implementation Approach

Kolejność: najpierw sieć wykrywająca (#5), potem czerwony test równoległy (#7), potem poprawka, na końcu dokumentacja. Rejestr tras jest danymi, a sonda jest generyczna po rodzaju zasobu. Wpis dla nowej trasy wymaga więc wskazania rodzaju oczekiwania i, dla tras z `{id}`, przygotowania zasobu. Bez tego test pada.

Blokada limitu działa per konto i na czas transakcji:

- `pg_advisory_xact_lock` z dwuargumentową wersją (stała przestrzeni nazw, `hashtext(account_id)`) jest brany przed COUNT i zwalniany przy commit albo rollback.
- Drugie żądanie tego samego konta czeka na pierwsze, widzi już zatwierdzony wiersz i dostaje 429.
- Inne konta nie czekają (inny klucz; kolizja hasha oznacza tylko dodatkowe czekanie, nie błąd).

## Critical Implementation Details

- **Kolejność w transakcji:** BEGIN → blokada → COUNT → zapis → `SaveChanges` → COMMIT. Blokada wzięta po COUNT nie naprawia wyścigu. Transakcja bez blokady w Read Committed też go nie naprawia, bo COUNT nie widzi niezatwierdzonych wstawień.
- **`RetryAsync`:** odczyt artykułu, 404 i 409 dla stanu innego niż `Failed` mogą zostać przed blokadą. Blokada musi poprzedzać COUNT, a `SaveChanges` z obsługą `DbUpdateConcurrencyException` (`:296-306`) musi zostać wewnątrz transakcji. Konflikt `xmin` daje 409 i rollback.
- **Czerwony stan fazy 2 nie jest gwarantowany:** wyścig zależy od przeplotu. Test bierze N = 10 żądań i startuje je razem. Jeśli na obecnym kodzie przejdzie, zwiększ N albo powtórz próbę. Czerwony przebieg trzeba zaobserwować i odnotować, zanim wejdzie poprawka.

## Faza 1: Rejestr tras i sonda dwóch kont (#5)

### Overview

Jedna nowa klasa testów wylicza trasy `/api`, porównuje je z rejestrem i uruchamia sondę dla każdej trasy z `{id}` w ścieżce. Do tego jawne przypadki G1, G3 i G4.

### Changes Required:

#### 1. Rejestr i detektor tras

**File**: `tests/rewise.Tests/ApiRouteRegistryTests.cs` (nowy)

**Intent**: Pobrać z hosta `ApiFactory` `EndpointDataSource`, wziąć każdy `RouteEndpoint` ze wzorcem zaczynającym się od `/api` (metoda HTTP z `HttpMethodMetadata` + `RoutePattern.RawText`) i porównać ten zbiór z commitowanym rejestrem w tej samej klasie. Komunikat błędu wymienia trasy brakujące i nadmiarowe oraz mówi, co dopisać.

**Contract**: Wpis rejestru to `(metoda, wzorzec, rodzaj)`. Rodzaje:

- `ForeignIdNotFound`: 6 tras z `{id}`, z rodzajem zasobu `Article`, `ArticleTest`, `CrossLibrarySession` dla wariantów sondy;
- `CallerScoped`: `GET|POST /api/articles`, `POST /api/sessions`, `GET /api/sessions/open`, `GET /api/me`;
- `Anonymous`: `register`, `login`, `refresh`;
- `CallerOnly`: `logout`.

Detektor porównuje zbiory dokładnie, więc rejestr musi mieć wszystkie 13 tras. Wzorce zapisz tak, jak zwraca je `RawText`; dokładny kształt, np. `/api/articles` i `/api/articles/{id:guid}`, potwierdź pierwszym uruchomieniem.

#### 2. Sonda dla tras `ForeignIdNotFound`

**File**: `tests/rewise.Tests/ApiRouteRegistryTests.cs`

**Intent**: Dla każdego wpisu `ForeignIdNotFound` (teoria xUnit po rejestrze):

1. przygotuj zasób konta A w stanie, w którym trasa wywołana przez właściciela coś by zmieniła: artykuł `Failed` dla retry, `Ready` dla exclusion i startu testu, otwarty test z pytaniami dla odpowiedzi;
2. zrób migawkę wierszy A;
3. wywołaj trasę jako konto B z id zasobu A i poprawnym ciałem: `{ excluded: true }`, `{ questionId: <pytanie A>, selectedOptionIndex: 0 }`, a dla tras bez ciała nic;
4. sprawdź 404 i migawkę bez zmian, a do tego brak jakichkolwiek wierszy własnych B.

Każdą trasę `/api/tests/{id}` sprawdź dla testu artykułu i dla sesji przekrojowej (`article_id` null).

**Contract**: Migawka to pełna lista wierszy konta A z `articles`, `generation_requests`, `test_sessions`, `test_session_questions` i `answers`, czytana przez `api.CreateContext(A)`. Porównanie obejmuje znaczące kolumny: status, `excluded_from_draw_at`, `updated_at`, `completed_at` i liczby wierszy, nie samą liczebność. Brak wierszy B sprawdzany przez `api.CreateContext(B)`. Przygotowanie zasobu korzysta z istniejących helperów `ApiFactory`; brakujący helper (np. artykuł `Failed`) dodaj w `ApiFactory`, nie w klasie testów.

#### 3. Jawne przypadki G1, G3, G4

**File**: `tests/rewise.Tests/ApiRouteRegistryTests.cs`

**Intent**:

- **G1:** B ma własny otwarty test i wysyła odpowiedź z `questionId` pytania A. Oczekiwane: 400 z błędem `questionId`, brak odpowiedzi u A i u B, test B bez zmian (`updated_at`).
- **G3:** A ma otwartą sesję przekrojową i pulę ≥ progu, B nie ma żadnych danych. Oczekiwane: `GET /api/sessions/open` jako B daje 204; `POST /api/sessions` jako B daje 409 z `availableQuestions = 0` i `articlesAwaitingFirstTest = 0`; sesja A (id, `completed_at`, lista pytań) bez zmian; B nie ma żadnej sesji.
- **G4:** `GET /api/articles/{id}` jako B dla artykułu A zwraca 404, a treść odpowiedzi nie zawiera tytułu ani treści artykułu A.

**Contract**: Kształty błędów takie jak w istniejących testach (`ValidationProblemDetails`, rozszerzenia 409 sesji z `CrossLibrarySessionEndpointsTests`).

### Success Criteria:

#### Automated Verification:

- Nowe testy przechodzą: `dotnet test rewise.sln --filter ApiRouteRegistryTests`
- Detektor pada po dodaniu próbnej trasy: tymczasowe `api.MapGet("/probe-unregistered", …)` w `Program.cs` daje czerwony test z nazwą trasy w komunikacie; zmianę cofnąć
- Sonda pada po zepsuciu bariery: tymczasowe usunięcie warunku `article is null → NotFound` w `SetExclusionAsync` albo zamiana odczytu na `IgnoreQueryFilters()` z markerem daje czerwony wpis `PUT /api/articles/{id}/exclusion`; zmianę cofnąć
- Cały zestaw zielony: `dotnet test rewise.sln`

#### Manual Verification:

- Przegląd rejestru: każda z 13 tras ma rodzaj zgodny z tabelą endpointów w `research.md`

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przeglądu rejestru.

---

## Faza 2: Testy równoległe limitu (#7), najpierw czerwone

### Overview

Testy, które startują wiele żądań tego samego konta jednocześnie i sprawdzają dokładną liczbę przyjętych. Na obecnym kodzie mają się wywrócić.

### Changes Required:

#### 1. Klasa testów równoległych

**File**: `tests/rewise.Tests/DailyLimitConcurrencyTests.cs` (nowy)

**Intent**: Trzy scenariusze. Żądania startują razem (bramka `TaskCompletionSource` albo `Barrier`, a potem `Task.WhenAll`), każde przez `HttpClient` tego samego wołającego.

- **Dodania przy L−1:** dosiej L−1 żądań w oknie, wyślij N = 10 równoległych `POST /api/articles`. Oczekiwane: dokładnie 1 × 201 i 9 × 429; w bazie dokładnie L wierszy `generation_requests` w oknie i dokładnie 1 nowy artykuł.
- **Ponowienia różnych artykułów przy L−1:** dosiej N artykułów `Failed` i L−1 żądań, wyślij N równoległych `POST /api/articles/{id}/retry`. Oczekiwane: dokładnie 1 × 202 i 9 × 429; dokładnie 1 artykuł `Queued`, reszta `Failed`; L wierszy w oknie.
- **Seria od zera:** brak żądań, L + 5 równoległych dodań. Oczekiwane: dokładnie L × 201 i 5 × 429; L artykułów, L wierszy.

Wariant mieszany (dodania + ponowienia przy L−1) jako czwarty przypadek: dokładnie 1 przyjęte łącznie.

**Contract**: L czytane z `IOptions<ArticleOptions>` jak w `ArticleEndpointsTests.cs:19`, bez nadpisywania. Seeding żądań: przenieś `SeedRequestsAsync` z `ArticleEndpointsTests` do `ApiFactory` (publiczny helper), żeby obie klasy go używały. Asercje porównują dokładne liczby: po poprawce zachowanie jest deterministyczne, a przed nią dokładność czyni test czerwonym.

### Success Criteria:

#### Automated Verification:

- Na obecnym kodzie testy padają: `dotnet test rewise.sln --filter DailyLimitConcurrencyTests` kończy się błędem z liczbą przyjętych > oczekiwanej (wynik odnotowany w commicie fazy)
- Pozostałe testy bez zmian zielone: `dotnet test rewise.sln --filter "FullyQualifiedName!~DailyLimitConcurrencyTests"`

#### Manual Verification:

- Odczyt komunikatu czerwonego testu potwierdza, że przyczyną jest nadwyżka przyjętych żądań, a nie np. wyczerpanie puli połączeń albo timeout

**Implementation Note**: Faza świadomie zostawia czerwony test. Commit fazy opisuje to wprost; faza 3 przychodzi zaraz po niej.

---

## Faza 3: Serializacja limitu per konto

### Overview

`CreateAsync` i `RetryAsync` sprawdzają limit i zapisują w jednej transakcji z blokadą advisory na konto.

### Changes Required:

#### 1. Blokada i transakcja na ścieżce limitu

**File**: `Api/ArticleEndpoints.cs`

**Intent**: Wspólna metoda prywatna otwiera transakcję i bierze blokadę konta. `CreateAsync` wywołuje ją po walidacji (400 nie potrzebuje blokady), a `RetryAsync` po 404 i 409. Potem następuje COUNT, zapis i `SaveChanges` w tej transakcji, a na końcu commit. Gałęzie 429 i 409 kończą się bez commitu (dispose = rollback, co też zwalnia blokadę). Komentarz przy `CountRecentRequestsAsync` mówi, że wywołujący musi trzymać blokadę.

**Contract**: Id konta pochodzi z `db.CurrentAccountId` albo `ICurrentAccount`; brak konta to błąd programisty (filtr grupy już go wymaga). Blokada:

```csharp
// barrier-exception: per-account advisory lock for the daily generation limit; reads or writes no owned rows
await db.Database.ExecuteSqlInterpolatedAsync(
    $"SELECT pg_advisory_xact_lock({GenerationLimitLockClass}, hashtext({accountId.ToString()}))", ct);
```

`GenerationLimitLockClass` to stała `int` w `ArticleEndpoints`, jedyna przestrzeń advisory w projekcie. Odpowiedzi HTTP się nie zmieniają (201, 202, 400, 404, 409, 429 jak dziś), więc fikstury kontraktu zostają.

### Success Criteria:

#### Automated Verification:

- Testy równoległe zielone: `dotnet test rewise.sln --filter DailyLimitConcurrencyTests`
- Testy równoległe stabilne: 5 kolejnych przebiegów filtra bez błędu
- Istniejące testy limitu i strażnik zielone: `dotnet test rewise.sln --filter "ArticleEndpointsTests|BarrierGuardTests|ContractFixtureTests"`
- Cały zestaw zielony: `dotnet test rewise.sln`
- Build bez ostrzeżeń: `dotnet build rewise.sln`

#### Manual Verification:

- Ręczne dodanie artykułu w aplikacji (VS F5, `http`, `Sample`) daje `Ready` jak wcześniej, bez zauważalnej zwłoki

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymaj się na ręczny smoke dodania artykułu.

---

## Faza 4: Dokumentacja i plan testów

### Overview

Zapisać nowe reguły tam, gdzie przeczyta je następna zmiana.

### Changes Required:

#### 1. Plan testów

**File**: `context/foundation/test-plan.md`

**Intent**:

- §2 Risk Response Guidance #5: doprecyzować, że cudzy id w ścieżce daje 404, a cudzy id w ciele daje odpowiedź jak dla nieistniejącego (400 dla `questionId`).
- §2 #7: dopisać, że wyścig był realny i jest zamknięty blokadą.
- §6 Cookbook: dodać dwa wzorce — „Nowy endpoint `/api`: wpis w `ApiRouteRegistryTests`” oraz „Test równoległy: bramka startowa + dokładne liczby”.
- Status fazy w §3 zostawić `/10x-implement` (przesuwa go leniwie).

**Contract**: Sekcje §2 (tabela Risk Response Guidance, wiersze #5 i #7) i §6.

#### 2. Reguły projektu

**File**: `CLAUDE.md`

**Intent**:

- W bullecie „Endpoints register in the `/api` group” dopisać, że każda nowa trasa wymaga wpisu w rejestrze `tests/rewise.Tests/ApiRouteRegistryTests.cs` (rodzaj oczekiwania i, dla `{id}`, przygotowanie zasobu dla sondy).
- W „Question generation (FR-007)” przy `Articles:*` dopisać, że limit jest sprawdzany pod blokadą advisory na konto.

**Contract**: Dwa istniejące bullety; bez nowych sekcji.

#### 3. Lekcja

**File**: `context/foundation/lessons.md`

**Intent**: Nowy wpis: niezmiennik liczony odczytem po stronie aplikacji (COUNT, potem INSERT) wyścigowo przecieka w Read Committed. Takie niezmienniki rozstrzyga baza (unikalny indeks, jak przy sesjach) albo blokada brana przed odczytem w tej samej transakcji. Test musi być równoległy.

**Contract**: Format istniejących wpisów (Context / Problem / Rule / Applies to), dopisany na końcu.

### Success Criteria:

#### Automated Verification:

- Pliki zmienione: `git diff --stat` pokazuje `context/foundation/test-plan.md`, `CLAUDE.md`, `context/foundation/lessons.md`

#### Manual Verification:

- Przegląd: nowe zdania w `CLAUDE.md` wskazują istniejące ścieżki i nazwy (`ApiRouteRegistryTests`, `pg_advisory_xact_lock`)

---

## Testing Strategy

### Integration Tests:

- `ApiRouteRegistryTests`: zgodność rejestru z trasami, sonda 404 + migawka dla 6 tras z `{id}` (z wariantem sesji przekrojowej dla `/api/tests/{id}`), G1, G3, G4.
- `DailyLimitConcurrencyTests`: dodania przy L−1, ponowienia przy L−1, ruch mieszany, seria od zera.
- Istniejące `ArticleEndpointsTests`, `ArticleIsolationTests`, `TestSessionEndpointsTests`, `CrossLibrarySessionEndpointsTests`, `BarrierGuardTests` i `ContractFixtureTests` zostają zielone bez zmian asercji. Jedyna zmiana to przeniesienie `SeedRequestsAsync` do `ApiFactory`.

### Manual Testing Steps:

1. Przejrzeć rejestr tras względem tabeli w `research.md`.
2. Odczytać czerwony wynik fazy 2 i potwierdzić przyczynę.
3. Smoke dodania artykułu w aplikacji po fazie 3.

## Performance Considerations

Blokada serializuje wyłącznie żądania generowania jednego konta. Dodanie artykułu trwa jeden krótki COUNT i jeden INSERT, więc czekanie jest rzędu milisekund. Inne konta i wszystkie pozostałe endpointy nie są dotknięte.

## Migration Notes

Brak migracji i zmian schematu. Wycofanie to cofnięcie kodu; dane nie zależą od blokady.

## Odstępstwa przy implementacji

Dopisane po przeglądzie (`reviews/impl-review.md`, F2). Bloki faz i tytuły w Progress zostają w brzmieniu z planowania.

- **15 tras, nie 13.** Research liczył `register|login|refresh` jako jeden wiersz. Rejestr ma wszystkie 15, a kryterium 1.5 sprawdzono dla 15. Trasy grupy zmapowane pod `""` mają w `RawText` końcowy ukośnik (`/api/articles/`).
- **Dodatki w `ApiRouteRegistryTests` ponad plan:**
  - jedyna trasa spoza `/api` to `GET /health`;
  - test spójności: `{id}` w ścieżce ⇔ `ForeignIdNotFound` z co najmniej jednym `ProbeResource`;
  - tabela `questions` w migawce;
  - po przeglądzie (F1) zgodność `IAllowAnonymous` z `RouteKind.Anonymous`.
- **Faza 2 → 3 bez przerwy.** Hook końca tury (`.claude/hooks/end-of-turn.mjs`) wymaga zielonego `dotnet test rewise.sln`. Po commicie czerwonej fazy 2 (`9e99152`) poprawkę z fazy 3 zrobiono od razu w głównym kontekście, nie przez subagenta (decyzja autora).
- **`CLAUDE.md` poza dwoma planowanymi bulletami:**
  - bullet „`CurrentAccount.Id` has exactly two writers” mówi teraz o jedynym wyjątku *po stronie odczytu*, bo blokada advisory to drugie miejsce z `// barrier-exception:` (nie czyta ani nie zapisuje danych konta);
  - do listy testów w „Repository state” dopisano obie nowe klasy.
- **`test-plan.md`:**
  - wzorzec testu równoległego jest w nowej sekcji §6.4a zamiast przenumerowania §6, bo zarchiwizowana faza 2 odwołuje się do „§6.7”;
  - §6.7 dostała notatkę o fazie 3.

## References

- Research: `context/changes/testing-account-barrier-abuse/research.md`
- Plan testów: `context/foundation/test-plan.md` §2 (#5, #7), §3 (Phase 3)
- Lekcja o barierze: `context/foundation/lessons.md`
- Wzorzec rozstrzygania wyścigu w bazie: `Api/TestSessionEndpoints.cs:123-141`, `:219-237`
- Poprzednia faza: `context/archive/2026-10-05-testing-selection-signal-integrity/`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Rejestr tras i sonda dwóch kont (#5)

#### Automated

- [x] 1.1 Nowe testy przechodzą: `dotnet test rewise.sln --filter ApiRouteRegistryTests` — 55dc781
- [x] 1.2 Detektor pada po dodaniu próbnej trasy (zmiana cofnięta) — 55dc781
- [x] 1.3 Sonda pada po zepsuciu bariery w `SetExclusionAsync` (zmiana cofnięta) — 55dc781
- [x] 1.4 Cały zestaw zielony: `dotnet test rewise.sln` — 55dc781

#### Manual

- [x] 1.5 Przegląd rejestru: każda z 13 tras ma rodzaj zgodny z tabelą w `research.md` — 55dc781

### Phase 2: Testy równoległe limitu (#7), najpierw czerwone

#### Automated

- [x] 2.1 Na obecnym kodzie `DailyLimitConcurrencyTests` padają z nadwyżką przyjętych (odnotowane w commicie) — 9e99152
- [x] 2.2 Pozostałe testy bez zmian zielone — 9e99152

#### Manual

- [x] 2.3 Komunikat czerwonego testu potwierdza nadwyżkę przyjętych jako przyczynę — 9e99152

### Phase 3: Serializacja limitu per konto

#### Automated

- [x] 3.1 Testy równoległe zielone: `dotnet test rewise.sln --filter DailyLimitConcurrencyTests` — a71c7de
- [x] 3.2 Testy równoległe stabilne: 5 kolejnych przebiegów bez błędu — a71c7de
- [x] 3.3 Istniejące testy limitu, `BarrierGuardTests` i `ContractFixtureTests` zielone — a71c7de
- [x] 3.4 Cały zestaw zielony: `dotnet test rewise.sln` — a71c7de
- [x] 3.5 Build bez ostrzeżeń: `dotnet build rewise.sln` — a71c7de

#### Manual

- [x] 3.6 Ręczne dodanie artykułu w aplikacji daje `Ready` bez zauważalnej zwłoki — a71c7de

### Phase 4: Dokumentacja i plan testów

#### Automated

- [x] 4.1 `git diff --stat` pokazuje `test-plan.md`, `CLAUDE.md`, `lessons.md` — dea3be5

#### Manual

- [x] 4.2 Nowe zdania w `CLAUDE.md` wskazują istniejące ścieżki i nazwy — dea3be5
