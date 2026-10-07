<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Wklejenie artykułu i generowanie pytań (S-02)

- **Plan**: context/changes/article-paste-question-generation/plan.md
- **Scope**: Full plan (fazy 1–4; w fazach 3 i 4 zaległe są wyłącznie kroki ręczne wymagające klucza OpenAI: 3.4, 3.5, 3.6, 4.8)
- **Reviewed phases**: 1, 2, 3, 4
- **Date**: 2026-09-30
- **Verdict**: NEEDS ATTENTION
- **Findings**: 0 critical, 2 warnings, 8 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | WARNING |

Kryteria automatyczne uruchomione ponownie 2026-09-30: `dotnet build rewise.sln` (0 ostrzeżeń), `dotnet ef migrations has-pending-model-changes` (brak zmian), `dotnet list package --vulnerable --include-transitive` (czysto), `dotnet test rewise.sln` (93/93), `npm test -- --watch=false` (101/101), `npm run lint` (czysto), `npm run build` (OK). `dotnet ef database update` zastosowane w fazie 1.

Odstępstwa zatwierdzone przez autora (sprawdzone, udokumentowane w CLAUDE.md, nie są uwagami): `Generation:Generator` = `Sample` tylko w Development (brak klucza), osłona porzuconego `Generating` po wyczerpaniu prób, `${OPENAI_API_KEY:-}` w docker-compose, `OpenAI:Model` = `gpt-4o-mini`.

## Findings

### F1 — Przejęcie zadania przez worker nie jest atomowe

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Generation/GenerationProcessor.cs:54-72, :113, :139
- **Detail**: Procesor czyta artykuł, sprawdza `IsClaimable` w C# i zapisuje `Generating`; `Article` nie ma tokenu współbieżności poza `AccountId`. Dwa workery (dziś: VS F5 + `docker compose --profile full` na tej samej bazie; w F-01: Job z równoległymi wykonaniami; także wywołanie dłuższe niż lease, bo `OpenAI:TimeoutSeconds` do 3600 nie jest sprawdzane względem `LeaseMinutes`) mogą przejąć ten sam artykuł. Scenariusz: A zapisuje pytania + `Ready`, B po błędzie `Transient` bezwarunkowo nadpisuje status na `Queued`; kolejne podejście wstawia pozycje 1..N i łamie unikalny indeks `(article_id, position)` → artykuł wisi w `Generating` do lease, kończy `Failed`, a zapisane pytania są niewidoczne. Każde ręczne „Try again” powtarza cykl i płatne wywołanie. Plan zakłada jedną instancję workera, więc to ryzyko środowiskowe, ale ścieżka F-01 go nie usuwa.
- **Fix A ⭐ Recommended**: Postgres `xmin` jako row version na `Article` (`Property<uint>("xmin").IsRowVersion()` w Npgsql 8) + `DbUpdateConcurrencyException` przy przejęciu, sukcesie i porażce traktowane jako „zadanie przejął ktoś inny, return true”; do tego walidacja startowa `LeaseMinutes * 60 > OpenAI:TimeoutSeconds`.
  - Strength: Zostaje w modelu śledzonych encji i `SaveChanges` (lekcja o barierze), chroni wszystkie trzy zapisy naraz, bez nowej kolumny.
  - Tradeoff: Migracja modelu (xmin to kolumna systemowa — migracja bez DDL, ale snapshot się zmienia) i dodatkowe testy współbieżności.
  - Confidence: HIGH — standardowy wzorzec Npgsql dla optymistycznej współbieżności.
  - Blind spot: Endpoint retry też zapisuje `Article`; tam konflikt powinien dawać 409 — nie sprawdzone.
- **Fix B**: Warunkowy `ExecuteUpdate` tylko na polach statusu (`where id = … and status/started_at = odczytane`) i sprawdzenie liczby zmienionych wierszy przy przejęciu.
  - Strength: Bez zmiany modelu; przejęcie staje się atomowym compare-and-set.
  - Tradeoff: Chroni tylko przejęcie; zapisy sukcesu/porażki nadal mogą się nadpisać; `ExecuteUpdate` omija `SaveChanges` (dozwolone, bo nie rusza `AccountId`, ale odchodzi od preferencji z lekcji).
  - Confidence: MED — rozwiązuje najczęstszy przypadek, nie wszystkie.
  - Blind spot: Zachowanie filtra zapytań przy `ExecuteUpdate` w scope konta — do potwierdzenia testem.
- **Decision**: FIXED (Fix A) — `Article.Version` → xmin row version (migracja `AddArticleRowVersion` bez DDL); zapisy procesora (przejęcie, sukces, porażka) traktują `DbUpdateConcurrencyException` oraz naruszenie `ix_questions_article_id_position` jako „zadanie przejął inny writer” i nie nadpisują jego stanu; retry → 409 przy konflikcie; walidacja startowa `OpenAI:TimeoutSeconds < Generation:LeaseMinutes*60`; testy: dwa wyścigi + walidacja.

### F2 — Automatyczne ponowienie po błędzie Transient startuje natychmiast

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Generation/GenerationProcessor.cs:130-139, Generation/GenerationWorker.cs:33-37
- **Detail**: Po `Transient` z zapasem prób artykuł wraca do `Queued`, a `ProcessNextAsync` zwraca `true`; worker czeka tylko przy `found == false`, więc ten sam artykuł jest podejmowany ponownie w ciągu milisekund. Przy 429 albo chwilowej awarii OpenAI druga próba niemal na pewno padnie tak samo — dwa płatne/limitowane wywołania zamiast realnej drugiej szansy, artykuł kończy `Failed`.
- **Fix**: Odstęp przed ponowieniem bez nowej kolumny — w zapytaniu wyboru zadania `Queued` z `GenerationAttempts > 0` bierzemy dopiero, gdy `UpdatedAt <= now − Generation:RetryDelaySeconds` (np. 30 s, nowa opcja z walidacją); indeks `(generation_status, updated_at)` to obsłuży.
  - Strength: Mała zmiana w jednym zapytaniu i opcjach; nie rusza wyjątku od bariery poza jego warunkiem WHERE.
  - Tradeoff: Druga próba przychodzi później (użytkownik dłużej widzi „Waiting in queue…”).
  - Confidence: HIGH — warunek czasu jest już w tym samym zapytaniu (lease).
  - Blind spot: Endpoint retry zeruje `GenerationAttempts`, więc ręczne ponowienie nie będzie opóźnione — tak ma być, ale warto potwierdzić testem.
- **Decision**: FIXED — `Generation:RetryDelaySeconds` (domyślnie 30, `appsettings.json`) w zapytaniu wyboru zadania i `IsClaimable`: `Queued` z `GenerationAttempts > 0` czeka od `UpdatedAt`; ręczny retry zeruje próby, więc startuje od razu; `ApiFactory` ustawia 0; test `A_requeued_article_waits_for_the_retry_delay`.

### F3 — Zapis sukcesu nie przeżywa zatrzymania hosta

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Generation/GenerationProcessor.cs:113
- **Detail**: Porażka zapisuje się z `CancellationToken.None` (celowo), sukces z `ct`. Zatrzymanie API po zwróceniu płatnej odpowiedzi odrzuca pytania; artykuł czeka 10 min w `Generating` i jest generowany drugi raz.
- **Fix**: Zapis pytań + `Ready` z `CancellationToken.None`, jak w `RecordFailureAsync`.
- **Decision**: FIXED — zapis pytań + `Ready` z `CancellationToken.None` (bez testu: zatrzymanie hosta w trakcie zapisu nie jest deterministyczne w teście).

### F4 — Tytuł artykułu poza ogranicznikami w prompcie

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Generation/OpenAiQuestionGenerator.cs:74
- **Detail**: Treść siedzi między losowymi znacznikami, ale tytuł (do 200 znaków od użytkownika, z nowymi liniami) stoi przed nimi jako `Title: {title}`, a reguła „ignoruj polecenia” obejmuje tylko blok. Skutek ogranicza się do własnego konta (schemat strict, walidacja, escaping w UI).
- **Fix**: Przenieść tytuł do wnętrza bloku z ogranicznikami (albo objąć go regułą w prompcie systemowym).
- **Decision**: FIXED — tytuł jako pierwsza linia wewnątrz bloku z ogranicznikami; prompt systemowy mówi, że tytuł i tekst to dane.

### F5 — Poprawna odpowiedź w DTO szczegółów — pułapka dla S-03/S-05

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Architecture
- **Location**: Api/ArticleEndpoints.cs:16, :140
- **Detail**: `GET /api/articles/{id}` zwraca `CorrectOptionIndex` — właściwe dla podglądu w S-02. Testy (FR-008) i sesja przekrojowa (FR-009) nie mogą użyć tego DTO/endpointu do serwowania pytań, bo odpowiedź trafi do klienta przed udzieleniem odpowiedzi.
- **Fix**: Dopisać to ograniczenie do roadmapy przy S-03 (i S-05), żeby plan tych slice'ów przewidział osobny DTO bez poprawnej odpowiedzi.
- **Decision**: FIXED — notatki „Uwaga z S-02 (impl-review F5)” w roadmapie przy S-03 i S-05.

### F6 — Brak limitu listy i zalew logów przy awarii bazy (przed F-01)

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/ArticleEndpoints.cs:102-116, Generation/GenerationWorker.cs:29
- **Detail**: `GET /api/articles` nie ma paginacji ani limitu (wiersze małe, akceptowalne w MVP, ale rejestracja jest otwarta). Przy niedostępnej bazie worker loguje `LogError` z pełnym stosem co 2 s — lokalnie bez znaczenia, po F-01 zjada darmowe 5 GB/mc Log Analytics.
- **Fix**: Dopisać oba punkty do notatki F-01 w roadmapie (limit/kursor listy, backoff lub dławienie powtarzanych błędów workera).
- **Decision**: FIXED — oba punkty dopisane do F-01 w roadmapie („Z S-02 impl-review (F6…)”).

### F7 — `error` zostaje ustawiony, gdy artykuł wraca do kolejki

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: Generation/GenerationProcessor.cs:130-135
- **Detail**: Po `Transient` z zapasem prób `GenerationError` trzyma kategorię, więc `GET /api/articles/{id}` zwraca `error: "Transient"` przy statusie `Queued`/`Generating`. UI pokazuje błąd tylko przy `Failed`, więc dziś nieszkodliwe; kolejni konsumenci (S-03/S-04) mogą się na tym potknąć.
- **Fix**: Zerować `GenerationError` przy powrocie do `Queued` (kategorię i tak zapisuje log).
- **Decision**: FIXED — `GenerationError` zerowany przy powrocie do `Queued`, kategoria tylko przy `Failed`; asercje stanu „requeued” w `GenerationProcessorTests` zmienione na `null` (break-check: stare zachowanie → testy czerwone).

### F8 — CLAUDE.md: `rewise.http` opisany tylko jako przepływ auth

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: CLAUDE.md:44
- **Detail**: Repository state mówi „`rewise.http` drives the auth flow”, a plik ma już przykłady endpointów artykułów.
- **Fix**: „`rewise.http` drives the auth and article flows”.
- **Decision**: FIXED — „drives the auth and article flows”; CLAUDE.md opisuje też `RetryDelaySeconds`, relację timeout/lease, row version `xmin` i migrację `AddArticleRowVersion`.

### F9 — Ekran artykułu czyta id z migawki trasy

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/src/app/article/article.ts:140
- **Detail**: Id jest czytane raz z `snapshot`; Angular używa ponownie komponentu przy nawigacji `/articles/a` → `/articles/b`, więc pokazałby stary artykuł. Dziś nic nie linkuje artykułu do artykułu — ryzyko uśpione.
- **Fix**: Zostawić do czasu pierwszego linku artykuł→artykuł (S-04), wtedy czytać `paramMap` jako observable.
- **Decision**: ACCEPTED — ryzyko uśpione; notatka „Uwaga z S-02 (impl-review F9)” przy S-04 w roadmapie, kod bez zmian.

### F10 — Zaległe kroki ręczne wymagające klucza OpenAI

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: context/changes/article-paste-question-generation/plan.md (Progress 3.4, 3.5, 3.6, 4.8)
- **Detail**: Jakość pytań z prawdziwego modelu (najryzykowniejsze miejsce produktu wg roadmapy), `Failed` przy złym kluczu bez wycieku do logów, restart w trakcie `Generating` i „Try again” → `Ready` są niesprawdzone; lokalny przepływ działa na generatorze `Sample`. Pozostałe kroki ręczne mają pokrycie w testach lub potwierdzenie autora — brak oznak odhaczania na ślepo.
- **Fix**: Wykonać 3.4–3.6 i 4.8 po otrzymaniu klucza, przed `/10x-archive`.
- **Decision**: ACCEPTED — autor wykona 3.4–3.6 i 4.8 po otrzymaniu klucza OpenAI, przed `/10x-archive`.
