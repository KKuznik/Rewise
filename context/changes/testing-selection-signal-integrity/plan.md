# Integralność sygnału doboru (test-plan, faza 2) — plan wdrożenia

## Overview

Testy integracyjne (xUnit + Testcontainers + `WebApplicationFactory`) dla dwóch ryzyk z `context/foundation/test-plan.md`:

- **#2:** odpowiedzi z testu post-add po cichu zasilają dobór FR-011 albo flaga post-add jest ustawiana źle (z żądania, przy niepierwszym teście, w sesji);
- **#6:** poprawna opcja trafia do przeglądarki przed udzieleniem odpowiedzi.

Zmiana dotyczy tylko testów i dokumentacji testów. Kod produkcyjny zostaje bez zmian. Wyrocznie biorę z reguły PRD/CLAUDE.md („odpowiedzi post-add się nie liczą”, „klucz wychodzi z serwera dopiero z odpowiedzią”), a nie z logiki selektora.

## Current State Analysis

Pełne ustalenia: `context/changes/testing-selection-signal-integrity/research.md`.

- **Flaga post-add** jest ustalana w dwóch miejscach:
  - pierwszy test artykułu: `Api/TestSessionEndpoints.cs:89`;
  - sesja ma stałe `false`: `:203`.

  Odpowiedź kopiuje ją z testu (`:333`). Żaden DTO żądania nie ma pola flagi (`:11`; oba starty nie wiążą ciała). Żaden test nie wysyła jednak `isPostAdd`/`is_post_add` w żądaniu.
- **Sygnał FR-011** powstaje w jednym zapytaniu, `Sessions/SessionPool.cs:12-41`, z `!a.IsPostAdd` w czterech podzapytaniach (`:28-35`). Selektor widzi wyłącznie `SessionCandidate` (`Sessions/SessionCandidate.cs:48-53`).
- **Istniejący test end-to-end** `Session_takes_every_weak_question_and_ignores_post_add_errors` (`tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:245`) ma wyrocznię „7 + dokładnie 3 z 8”, zależną od `WeakQuestionShare = 0.7`.
- **`SessionPoolTests`** działają na wierszach z helperów `ApiFactory`, które same ustawiają `IsPostAdd` (`tests/rewise.Tests/ApiFactory.cs:226, 253, 294, 354`).
- **Wszystkie odpowiedzi z pytaniami przed odpowiedzią** buduje jedna funkcja, `LoadStateAsync` (`Api/TestSessionEndpoints.cs:386-443`). Korzysta z niej pięć ścieżek:
  - start testu artykułu (201),
  - wznowienie testu artykułu (200),
  - start sesji (201),
  - wznowienie sesji (200),
  - `GET /api/tests/{id}`.

  Sprawdzenie klucza mają tylko GET testu artykułu (`TestSessionEndpointsTests.cs:197`) i start sesji 201 (`CrossLibrarySessionEndpointsTests.cs:164`), i to wyłącznie po nazwie `correctOptionIndex`.
- **Szczegóły i lista artykułów** nie mają pytań. Ich kształt przypinają już fikstury kontraktu (`ContractFixtureTests.cs:28-70`).
- **Seam selektora istnieje:** `ConfigureTestServices` + `RemoveAll<ISessionQuestionSelector>()` (`CrossLibrarySessionEndpointsTests.cs:204-207`). Token bearer musi pochodzić z tego samego hosta, dlatego ten test loguje się inline (`:208-225`).

## Desired End State

- Jeden helper testowy definiuje dozwolony kształt payloadu testu/sesji jako allowlistę kluczy. Wszystkie pięć ścieżek jest nim sprawdzane przed odpowiedzią i po częściowej odpowiedzi.
- Testy wysyłają flagę post-add w każdym żądaniu, które mogłoby ją nieść. Zapisane flagi testu i odpowiedzi i tak są zgodne z regułą: pierwszy test `true`, kolejny `false`, sesja `false`.
- **Test z selektorem nagrywającym** dowodzi przez prawdziwe HTTP (bez seedowania flagi) dwóch rzeczy:
  - pytanie z odpowiedziami wyłącznie post-add jest dla doboru nieodróżnialne od pytania bez odpowiedzi, niezależnie od tego, czy te odpowiedzi były poprawne;
  - odpowiedzi z kolejnego testu i z sesji się liczą.
- Każdy nowy test pada pod wskazaną mutacją kodu produkcyjnego (dowód skuteczności, faza 1 i 2).
- `test-plan.md` ma poprawione źródło ryzyka #6, wypełnione §6.3 i notę fazy w §6.7.

### Key Discoveries:

- `Api/TestSessionEndpoints.cs:439-441` — klucz trafia do odpowiedzi jedynie przez ten ternary (`Answer` dla pytań z odpowiedzią).
- `Api/TestSessionEndpoints.cs:62-63, 147-152` — starty nie wiążą ciała, więc wysłany JSON jest pomijany. Test ma to przypiąć, a nie tylko zakładać.
- `tests/rewise.Tests/ApiFactory.cs:145-176` — seedowane pytanie na pozycji `p` ma `CorrectOptionIndex = p % 4` i opcje `["A","B","C","D"]`, więc poprawną i błędną odpowiedź da się wysłać deterministycznie.
- `Program.cs:78` — selektor jest singletonem. W hoście testowym podmiana na instancję nagrywającą jest bezpieczna, bo host jest per test.

## What We're NOT Doing

- **Bez ograniczenia w bazie** wiążącego `answers.is_post_add` z `test_sessions.is_post_add` (np. złożony FK). To migracja poza zakresem fazy testowej. Możliwa kontynuacja: dziś równość flag pilnuje kod `Api/TestSessionEndpoints.cs:333` i test z fazy 2.
- **Bez usuwania testu 7 + 3** (`CrossLibrarySessionEndpointsTests.cs:245`). Zostaje, bo to jedyny test filtra przez prawdziwy selektor. Nowy test go uzupełnia.
- **Bez fikstur kontraktu dla payloadu testu/sesji.** Losowe id, czasy i kolejność wymagałyby normalizacji, a allowlista jest tańsza.
- **Bez zmian w `ArticleEndpointsTests`** (szczegóły i lista). Ich kształt przypinają fikstury.
- **Bez kodu produkcyjnego.** Bez testów pozycyjnego wycieku klucza (kolejność opcji), które należą do `QuestionSetValidatorTests`. Bez e2e.
- **Bez zmiany statusu fazy w §3 `test-plan.md`.** Robią to `/10x-implement` i `/10x-test-plan`.

## Implementation Approach

Dwa nowe pliki testów, po jednym na ryzyko, oraz wspólny helper kształtu. Oba ryzyka testuję na granicy HTTP, żeby złapać także przyszłą drugą ścieżkę: nowy DTO, drugi builder, drugie zapytanie zasilające dobór. Dla #2 wyrocznią jest niezmienniczość, czyli wynik porównania dwóch stanów, bez wartości wag ani podziału miejsc. Dla #6 wyrocznią jest allowlista kluczy całego drzewa JSON, a nie denylista nazw. Na końcu każdej fazy idzie ręczny dowód skuteczności: chwilowa mutacja kodu, czerwony test, cofnięcie.

## Critical Implementation Details

- **Token i host:** przy podmienionym selektorze konto trzeba zarejestrować i zalogować przez *ten sam* host (`WithWebHostBuilder`). Token z bazowego `ApiFactory` może nie przejść w hoście pochodnym. Dlatego faza 2 wyciąga istniejący inline-login (`CrossLibrarySessionEndpointsTests.cs:208-225`) do helpera w `ApiFactory` i używa go w obu miejscach.
- **Wznowienie omija selektor:** otwarta sesja jest wznawiana przed załadowaniem puli (`Api/TestSessionEndpoints.cs:155-158`). Żeby selektor nagrał nowy stan, poprzednią sesję trzeba najpierw ukończyć.

## Faza 1: Kształt odpowiedzi bez klucza (#6)

### Overview

Wspólna asercja kształtu payloadu testu/sesji i jej użycie na wszystkich pięciu ścieżkach. Dwa istniejące sprawdzenia po nazwie pola przepinam na nią.

### Changes Required:

#### 1. Helper kształtu

**File**: `tests/rewise.Tests/AnswerKeyShape.cs` (nowy)

**Intent**: Jedna definicja kształtu, w jakim test/sesja może opuścić serwer, sprawdzana na całym drzewie JSON. Komentarz w pliku mówi wprost, że allowlista jest celowa: nowe pole w payloadzie wymaga świadomej zmiany helpera.

**Contract**: statyczna metoda `AssertHidesUnansweredKeys(JsonElement test, IReadOnlySet<Guid> answeredQuestionIds)`:
- korzeń ma dokładnie klucze `id, articleId, articleTitle, isPostAdd, startedAt, completedAt, correctCount, incorrectCount, questions`;
- każde pytanie ma dokładnie `questionId, position, text, options, answer`, a `options` to tablica samych stringów;
- `answer` jest `null` wtedy i tylko wtedy, gdy `questionId` nie należy do `answeredQuestionIds`; w przeciwnym razie ma dokładnie `selectedOptionIndex, isCorrect, correctOptionIndex`;
- `correctCount + incorrectCount` równa się liczbie pytań z odpowiedzią.

#### 2. Testy wszystkich ścieżek

**File**: `tests/rewise.Tests/AnswerKeyExposureTests.cs` (nowy, `IClassFixture<ApiFactory>`)

**Intent**: Każda ścieżka zwracająca pytania przed odpowiedzią przechodzi przez helper, przed odpowiedzią i po odpowiedzi na jedno pytanie.

**Contract**: przypadki:
- **Test artykułu:** `POST /api/articles/{id}/tests` 201 (zbiór pusty) → odpowiedź na jedno pytanie → ponowny `POST` 200 (wznowienie) i `GET /api/tests/{id}` (zbiór = to pytanie).
- **Sesja:** pula ≥ `Sessions:QuestionCount` z helperów `SeedArticleAsync` + `SeedTestSessionAsync(isPostAdd: true, completed)`. Seedowanie jest tu dozwolone, bo #6 nie dotyczy flagi. Dalej `POST /api/sessions` 201 → odpowiedź na jedno pytanie → `POST /api/sessions` 200 (wznowienie) i `GET /api/tests/{id}` sesji.
- Ciała czytane jako `JsonDocument` z surowej odpowiedzi, nigdy przez typowane DTO, które gubi nadmiarowe pola.

#### 3. Przepięcie istniejących sprawdzeń

**File**: `tests/rewise.Tests/TestSessionEndpointsTests.cs` (`Test_state_reveals_the_correct_option_only_for_answered_questions`, `:197`), `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs` (test startu sesji, `:164`, sprawdzenie `:184-188`)

**Intent**: Sprawdzenia `TryGetProperty("correctOptionIndex")` zastępuje wywołanie helpera, więc reguła „brak klucza” jest w testach zdefiniowana raz. Asercje wartości (np. `correctOptionIndex == 2` po odpowiedzi, liczniki) zostają.

**Contract**: nazwy testów bez zmian. Zmieniają się tylko asercje kształtu.

### Success Criteria:

#### Automated Verification:

- Nowe testy przechodzą: `dotnet test rewise.sln --filter "FullyQualifiedName~AnswerKeyExposureTests"`
- Cały zestaw przechodzi (z Dockerem): `dotnet test rewise.sln`
- Build bez ostrzeżeń: `dotnet build rewise.sln`

#### Manual Verification:

- Mutacja M1: w `LoadStateAsync` (`Api/TestSessionEndpoints.cs:439-441`) `Answer` budowany dla każdego pytania → `AnswerKeyExposureTests` czerwone na każdej ścieżce; cofnięte
- Mutacja M2: dodatkowe pole `CorrectOptionIndex` w `TestQuestionResponse` → `AnswerKeyExposureTests` i oba przepięte testy czerwone; cofnięte

**Implementation Note**: Po zielonych testach automatycznych zatrzymaj się na ręczne potwierdzenie mutacji przed fazą 2.

---

## Faza 2: Integralność sygnału doboru (#2)

### Overview

Testy przez prawdziwe HTTP, w których flagę ustawia wyłącznie serwer. Dowodzą, że flaga z żądania niczego nie zmienia i że odpowiedzi post-add nie wpływają na wejście selektora.

### Changes Required:

#### 1. Logowanie przez host pochodny

**File**: `tests/rewise.Tests/ApiFactory.cs`, `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs` (`Question_positions_follow_the_selector_order`)

**Intent**: Wyciągnąć istniejący inline-login (`:208-225`) do helpera, żeby nowe testy z podmienionym selektorem go nie powielały. Istniejący test przechodzi na helper bez zmiany zachowania.

**Contract**: `Task<Caller> CreateCallerAsync(WebApplicationFactory<Program> host)` w `ApiFactory`. Rejestruje i loguje przez `host`, `accountId` czyta z bazy fabryki, zwraca `Caller` z klientem `host`.

#### 2. Flaga z żądania jest ignorowana

**File**: `tests/rewise.Tests/SelectionSignalIntegrityTests.cs` (nowy, `IClassFixture<ApiFactory>`)

**Intent**: Przypiąć regułę „serwer ustawia, nigdy żądanie” na każdym wejściu, które mogłoby nieść flagę. Oczekiwane wartości wynikają z FR-008/CLAUDE.md.

**Contract**: przypadki, każdy sprawdza odpowiedź (`isPostAdd`) i wiersze w bazie (`TestSession.IsPostAdd`, `Answer.IsPostAdd`):
- pierwszy start testu z ciałem `{ "isPostAdd": false, "is_post_add": false }` → test i jego odpowiedzi (wysłane z `"isPostAdd": false`) mają `true`;
- drugi start (po ukończeniu pierwszego) z `{ "isPostAdd": true, "is_post_add": true }` → test i odpowiedzi (wysłane z `"isPostAdd": true`) mają `false`;
- start sesji z `{ "isPostAdd": true }` → 201 (nie 500 z `ck_test_sessions_session_not_post_add`), sesja i odpowiedzi (z `"isPostAdd": true`) mają `false`.

#### 3. Odpowiedzi post-add nie zmieniają wejścia doboru

**File**: `tests/rewise.Tests/SelectionSignalIntegrityTests.cs`

**Intent**: Zamiast liczyć wagi, porównać stany. Wyrocznią jest reguła PRD: odpowiedź post-add nie jest sygnałem. Selektor nagrywający (zapisuje otrzymanych kandydatów i zwraca pierwsze `count` id w stałej kolejności) jest podpięty przez `ConfigureTestServices`, więc test widzi dokładnie to, co `POST /api/sessions` podaje FR-011.

**Contract**: scenariusz na jednym koncie w hoście z selektorem nagrywającym. Dwa artykuły X i Y `Ready`, razem dokładnie `Sessions:QuestionCount` pytań.
- **Krok 1:** test post-add X przez HTTP, wszystkie odpowiedzi błędne; test post-add Y przez HTTP, wszystkie poprawne. `POST /api/sessions` → nagrani kandydaci:
  - każdy kandydat ma `CountedAnswers = 0`, `CountedIncorrect = 0`, `LastAnsweredAt = null`, `LastAnswerIncorrect = false` (jak pytanie nigdy nie zadane);
  - kandydaci X i Y są równi pole w pole poza `QuestionId` (poprawność odpowiedzi post-add nie ma znaczenia).
- **Krok 2:** ukończenie sesji przez HTTP ze znanym zestawem poprawnych i błędnych odpowiedzi; drugi test X (nie post-add) z odpowiedziami; nowa sesja → nagrani kandydaci:
  - `CountedAnswers` i `CountedIncorrect` każdego pytania są równe liczbie odpowiedzi wysłanych przez test w sesji i drugim teście (odpowiedzi post-add z kroku 1 nie wchodzą);
  - `LastAnswerIncorrect` zgadza się z ostatnią wysłaną odpowiedzią spoza post-add.

### Success Criteria:

#### Automated Verification:

- Nowe testy przechodzą: `dotnet test rewise.sln --filter "FullyQualifiedName~SelectionSignalIntegrityTests"`
- Przepięty `Question_positions_follow_the_selector_order` dalej przechodzi: `dotnet test rewise.sln --filter "FullyQualifiedName~CrossLibrarySessionEndpointsTests"`
- Cały zestaw przechodzi (z Dockerem): `dotnet test rewise.sln`

#### Manual Verification:

- Mutacja M3: usunięty `!a.IsPostAdd` w jednym podzapytaniu `SessionPool.LoadAsync` (`Sessions/SessionPool.cs:28`) → test „odpowiedzi post-add nie zmieniają wejścia doboru” czerwony; cofnięte
- Mutacja M4: `IsPostAdd = false` zamiast `session.IsPostAdd` przy zapisie odpowiedzi (`Api/TestSessionEndpoints.cs:333`) → testy flagi i wejścia doboru czerwone; cofnięte
- Mutacja M5: `isPostAdd = false` w `StartAsync` (`Api/TestSessionEndpoints.cs:89`) → test pierwszego startu czerwony; cofnięte

**Implementation Note**: Po zielonych testach automatycznych zatrzymaj się na ręczne potwierdzenie mutacji przed fazą 3.

---

## Faza 3: Aktualizacja planu testów

### Overview

Przenieść korekty z researchu i wzorzec z tej fazy do `context/foundation/test-plan.md`.

### Changes Required:

#### 1. Mapa ryzyk

**File**: `context/foundation/test-plan.md` (§2, wiersz #6)

**Intent**: Źródło ryzyka #6 mówi prawdę o historii: S-02 F5 to otarcie (podgląd szczegółów artykułu z kluczem, usunięty w S-03), a nie wyciek w teście. Hot-spot wskazuje miejsce budowy kształtu.

**Contract**: kolumna Source wiersza #6: zamiast „zdarzyło się raz” — otarcie z S-02 F5 i hot-spot `Api/TestSessionEndpoints.cs` (`LoadStateAsync`). Impact i Likelihood bez zmian.

#### 2. Cookbook i nota fazy

**File**: `context/foundation/test-plan.md` (§6.3, §6.7)

**Intent**: §6.3 opisuje, jak dodać test reguły doboru lub flagi albo ścieżki z pytaniami. §6.7 dostaje notę fazy 2 w stylu noty fazy 1.

**Contract**:
- **§6.3:** Kiedy / Gdzie (`SelectionSignalIntegrityTests`, `AnswerKeyExposureTests`, `AnswerKeyShape`) / Asercja / Wyrocznia (niezmienniczość stanów przez selektor nagrywający; allowlista kształtu) / Dowód skuteczności (mutacje M1–M5) / Pułapki (seedowanie flagi helperami zamiast HTTP; typowane DTO gubią nadmiarowe pola; wznowienie sesji omija selektor; wyrocznia z podziału 7/3).
- **§6.7:** wpis „Phase 2 (`testing-selection-signal-integrity`)” z listą testów i wynikami mutacji. Nota, że korekta #6 przeszła do §2, a ograniczenie bazy dla równości flag jest możliwą kontynuacją.

### Success Criteria:

#### Automated Verification:

- §6.3 nie zawiera już „TBD”: `grep -n "TBD — see §3 Phase 2" context/foundation/test-plan.md` nic nie zwraca

#### Manual Verification:

- Wiersz #6 w §2, §6.3 i nota w §6.7 czytają się spójnie z `research.md` i wynikami mutacji z faz 1–2

---

## Testing Strategy

### Unit Tests:

- Brak nowych. Selektor i wagi mają już testy jednostkowe (`WeightedSessionQuestionSelectorTests`, `SessionQuestionWeightsTests`), a ta faza celowo testuje granicę HTTP.

### Integration Tests:

- `AnswerKeyExposureTests` — 5 ścieżek × (przed odpowiedzią, po częściowej odpowiedzi).
- `SelectionSignalIntegrityTests` — flaga z żądania na 3 wejściach; niezmienniczość wejścia doboru wobec odpowiedzi post-add; liczenie odpowiedzi z kolejnego testu i sesji.

### Manual Testing Steps:

1. Mutacje M1–M2 po fazie 1, każda daje czerwony test i jest cofana.
2. Mutacje M3–M5 po fazie 2, j.w.
3. `git diff` po każdej mutacji pusty dla kodu produkcyjnego.

## Performance Considerations

Każdy test sesji z podmienionym selektorem tworzy własny host (`WithWebHostBuilder`), co kosztuje start aplikacji. Ograniczam to do scenariuszy z kroku 3 fazy 2, łącząc kroki w jednym teście.

## Migration Notes

Brak. Bez zmian schematu.

## References

- Research: `context/changes/testing-selection-signal-integrity/research.md`
- Plan testów: `context/foundation/test-plan.md` (§2 #2, #6; §3 Phase 2; §6)
- Seam selektora: `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:199-240`
- Istniejące sprawdzenie klucza: `tests/rewise.Tests/TestSessionEndpointsTests.cs:197-227`
- Builder kształtu: `Api/TestSessionEndpoints.cs:386-443`
- Zapytanie sygnału: `Sessions/SessionPool.cs:12-41`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Kształt odpowiedzi bez klucza (#6)

#### Automated

- [x] 1.1 Nowe testy przechodzą: `dotnet test rewise.sln --filter "FullyQualifiedName~AnswerKeyExposureTests"` — 7f231f4
- [x] 1.2 Cały zestaw przechodzi (z Dockerem): `dotnet test rewise.sln` — 7f231f4
- [x] 1.3 Build bez ostrzeżeń: `dotnet build rewise.sln` — 7f231f4

#### Manual

- [x] 1.4 Mutacja M1: w `LoadStateAsync` (`Api/TestSessionEndpoints.cs:439-441`) `Answer` budowany dla każdego pytania → `AnswerKeyExposureTests` czerwone na każdej ścieżce; cofnięte — 7f231f4
- [x] 1.5 Mutacja M2: dodatkowe pole `CorrectOptionIndex` w `TestQuestionResponse` → `AnswerKeyExposureTests` i oba przepięte testy czerwone; cofnięte — 7f231f4

### Phase 2: Integralność sygnału doboru (#2)

#### Automated

- [x] 2.1 Nowe testy przechodzą: `dotnet test rewise.sln --filter "FullyQualifiedName~SelectionSignalIntegrityTests"` — 891379e
- [x] 2.2 Przepięty `Question_positions_follow_the_selector_order` dalej przechodzi: `dotnet test rewise.sln --filter "FullyQualifiedName~CrossLibrarySessionEndpointsTests"` — 891379e
- [x] 2.3 Cały zestaw przechodzi (z Dockerem): `dotnet test rewise.sln` — 891379e

#### Manual

- [x] 2.4 Mutacja M3: usunięty `!a.IsPostAdd` w jednym podzapytaniu `SessionPool.LoadAsync` (`Sessions/SessionPool.cs:28`) → test „odpowiedzi post-add nie zmieniają wejścia doboru” czerwony; cofnięte — 891379e
- [x] 2.5 Mutacja M4: `IsPostAdd = false` zamiast `session.IsPostAdd` przy zapisie odpowiedzi (`Api/TestSessionEndpoints.cs:333`) → testy flagi i wejścia doboru czerwone; cofnięte — 891379e
- [x] 2.6 Mutacja M5: `isPostAdd = false` w `StartAsync` (`Api/TestSessionEndpoints.cs:89`) → test pierwszego startu czerwony; cofnięte — 891379e

### Phase 3: Aktualizacja planu testów

#### Automated

- [x] 3.1 §6.3 nie zawiera już „TBD”: `grep -n "TBD — see §3 Phase 2" context/foundation/test-plan.md` nic nie zwraca — 4ec2e3e

#### Manual

- [x] 3.2 Wiersz #6 w §2, §6.3 i nota w §6.7 czytają się spójnie z `research.md` i wynikami mutacji z faz 1–2 — 4ec2e3e
