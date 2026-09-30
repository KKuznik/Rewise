<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Test do artykułu zaraz po dodaniu (S-03)

- **Plan**: context/changes/post-add-article-test/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-09-30
- **Verdict**: APPROVED
- **Findings**: 0 critical, 2 warnings, 5 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | WARNING |

Weryfikacja automatyczna (2026-09-30, pełny build): `dotnet build rewise.sln` 0 ostrzeżeń; `dotnet ef migrations has-pending-model-changes` czysto; `dotnet test rewise.sln` 120/120; `npm test -- --watch=false` 116/116; `npm run lint` czysto; `npm run build` OK. Kroki ręczne 1.5, 2.3, 3.5–3.8 potwierdzone przez autora.

Poza planem (nieszkodliwe, wymuszone nowym DTO): wspólne helpery testów przeniesione do `tests/rewise.Tests/ApiFactory.cs`, poprawka `GenerationProcessorTests.cs:363` i fikstury w `web/src/app/articles/articles.spec.ts`.

## Findings

### F1 — Test z zerową liczbą pytań blokuje artykuł na zawsze

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/TestSessionEndpoints.cs:77-101
- **Detail**: Start tworzy test z listą pytań artykułu bez sprawdzenia, że lista jest niepusta. Test bez pytań nigdy się nie ukończy, a indeks `ix_test_sessions_article_id_open` zablokuje każdy kolejny test tego artykułu. Dziś `QuestionSetValidator` gwarantuje 5–10 pytań przy `Ready`, więc to ryzyko tylko przy złamaniu tego niezmiennika (np. ręczna zmiana danych, przyszły generator).
- **Fix**: Zwracać 409, gdy artykuł `Ready` nie ma żadnego pytania, i dodać test tego przypadku.
- **Decision**: FIXED — 409 „The article has no questions to test.” przy pustej liście pytań (`Api/TestSessionEndpoints.cs`); test `Start_of_a_ready_article_without_questions_returns_409_and_blocks_nothing`.

### F2 — Brak testu konfliktu dwóch równoczesnych odpowiedzi (xmin → 409)

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Success Criteria
- **Location**: tests/rewise.Tests/TestSessionEndpointsTests.cs (brak); kod: Api/TestSessionEndpoints.cs:203-221
- **Detail**: Plan (Critical Implementation Details, „wyścigi” w Desired End State) opiera poprawność ukończenia na tym, że każda odpowiedź dotyka wiersza testu z `xmin`, a przegrana dostaje `DbUpdateConcurrencyException` → 409. Kod to robi, ale żaden test tego nie sprawdza — to jedyna krytyczna ścieżka bez testu. Do tego test dwóch równoległych startów (`:273`) sprawdza tylko wynik i nie wymusza nałożenia się żądań, więc gałąź 23505 może nie wykonywać się przy każdym uruchomieniu.
- **Fix**: Dodać deterministyczny test na poziomie kontekstów: dwa `RewiseDbContext` tego samego konta ładują ten sam `TestSession`, oba dodają odpowiedź i zmieniają `UpdatedAt`; drugi `SaveChanges` musi rzucić `DbUpdateConcurrencyException`. Analogicznie dla startu: dwa konteksty zapisują test tego samego artykułu → drugi dostaje 23505 na indeksie częściowym.
  - Strength: Pewne pokrycie obu mechanizmów, na których stoi reguła post_add i ukończenie, bez zależności od szczęśliwego przeplotu żądań HTTP.
  - Tradeoff: Test sprawdza mechanizm bazy, nie mapowanie na 409 w endpoincie (to zostaje pokryte kodem, nie testem).
  - Confidence: HIGH — ten sam wzorzec (`xmin` + dwa konteksty) pasuje do `Article.Version` z S-02.
  - Blind spot: Nie sprawdzone, czy istniejące testy `Article.Version` używają już takiego helpera do skopiowania.
- **Decision**: FIXED — test `TestSessionIsolationTests.Two_concurrent_answers_to_one_test_conflict_on_its_row_version` (dwa konteksty, drugi `SaveChanges` → `DbUpdateConcurrencyException`, test nieukończony). Wyścig startów był już pokryty deterministycznie na poziomie bazy (`A_second_post_add_test…`, `A_second_unfinished_test…`).

### F3 — „Pierwszy test” zamiast „tuż po dodaniu” (FR-008)

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: Api/TestSessionEndpoints.cs:76
- **Detail**: `IsPostAdd` = „artykuł nie ma jeszcze testu”, zgodnie z decyzją autora w planie. Pierwszy test zrobiony tydzień po dodaniu też wypada z doboru (FR-011), choć mierzy już pamięć długotrwałą — luźniej niż brzmienie PRD („bezpośrednio po dodaniu”). Świadomy wybór, ale S-05/S-06 będą na nim budować.
- **Fix**: Dopisać tę definicję jako znane ograniczenie przy S-06 w `context/foundation/roadmap.md` (Unknowns/Risk), żeby planowanie doboru jej nie przeoczyło.
- **Decision**: FIXED — notatka „Uwaga z S-03 (impl-review F3)” przy S-06 w `context/foundation/roadmap.md`.

### F4 — Subskrypcje frontendu bez DestroyRef; „Starting…” nie wraca po nieudanej nawigacji

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/src/app/test/test.ts:70, :97; web/src/app/article/article.ts (startTest)
- **Detail**: W odróżnieniu od `article.ts` (odpina przez `DestroyRef.onDestroy`) nowe wywołania HTTP nie są związane z cyklem życia komponentu — spóźniona odpowiedź po wyjściu z ekranu może ustawić sygnały albo nawigować w `startTest`. Dodatkowo `starting` nie jest resetowane, gdy `navigateByUrl` zwróci `false`.
- **Fix**: `takeUntilDestroyed(destroyRef)` na tych subskrypcjach i reset `starting`, gdy nawigacja się nie powiedzie.
- **Decision**: FIXED — `takeUntilDestroyed(destroyRef)` w `test.ts` (answer, get) i `article.ts` (startTest); `starting` wraca do `false`, gdy nawigacja się nie powiedzie.

### F5 — Nieaktualne zdanie o rewise.http w CLAUDE.md

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: CLAUDE.md (Repository state)
- **Detail**: Wciąż „`rewise.http` drives the auth and article flows”, a plik obsługuje już start, odczyt i odpowiedź testu (`rewise.http:97-128`).
- **Fix**: Zmienić na „drives the auth, article and test flows”.
- **Decision**: FIXED — CLAUDE.md: „`rewise.http` drives the auth, article and test flows”.

### F6 — FK testów bez account_id; Down migracji kasuje historię is_post_add

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Data/RewiseDbContext.cs:109-128; Migrations/20260930075734_AddTestSessions.cs (Down)
- **Detail**: FK `test_sessions.article_id`, `test_session_questions.question_id` i złożony FK `answers` nie obejmują `account_id`, więc baza przyjęłaby powiązanie z wierszem innego konta — chroni przed tym wyłącznie odczyt przez filtrowane zbiory (ten sam wzorzec co Question → Article; akceptowalne). `Down` usuwa `answers`, czyli historię, której nie da się odtworzyć — nie wolno go uruchomić na Neonie bez kopii.
- **Fix**: Jedna linia w `context/deployment/deploy-plan.md` (sekcja Rollback): nigdy `dotnet ef database update <wcześniejsza>` poniżej `AddTestSessions` na bazie produkcyjnej bez backupu; złożone FK z `account_id` — bez zmian teraz.
- **Decision**: FIXED — akapit o niecofaniu schematu poniżej `AddTestSessions` bez kopii w `context/deployment/deploy-plan.md` (Rollback); złożone FK z `account_id` świadomie bez zmian.

### F7 — Zakres 0–3 na sztywno zamiast liczby wariantów pytania

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/TestSessionEndpoints.cs:142
- **Detail**: Walidacja indeksu porównuje z 0–3, nie z `question.Options.Count`; spójne z „zawsze 4 warianty” z walidatora, ale wiąże dwa miejsca.
- **Fix**: Sprawdzać `SelectedOptionIndex < options.Count` po wczytaniu pytania (albo zostawić — niezmiennik pilnuje `QuestionSetValidator`).
- **Decision**: FIXED — górna granica indeksu z `question.Options.Count` po wczytaniu pytania; przed wczytaniem sprawdzany tylko brak wartości ujemnej.
