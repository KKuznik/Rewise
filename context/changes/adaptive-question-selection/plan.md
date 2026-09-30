# Dobór pytań według historii odpowiedzi — plan implementacji

## Overview

S-06 z roadmapy (FR-011): sesja przekrojowa przestaje losować pytania jednostajnie i zaczyna je dobierać z historii odpowiedzi użytkownika. 7 z 10 miejsc dostają pytania słabsze, 3 — opanowane. W obu grupach szansa rośnie z czasem od ostatniej odpowiedzi, a w grupie słabszych dodatkowo z odsetkiem błędów. Odpowiedzi z testu post-add nie wchodzą do sygnału (FR-008). Start sesji, próg, wznowienie i przebieg testu zostają bez zmian — podmieniany jest tylko sposób wyboru pytań.

## Current State Analysis

- **Punkt podmiany istnieje.** `ISessionQuestionSelector.SelectAsync(IReadOnlyCollection<Guid> pool, int count, CancellationToken)` (`Sessions/ISessionQuestionSelector.cs:9`), jedyna implementacja `RandomSessionQuestionSelector` (`Sessions/RandomSessionQuestionSelector.cs`) tasuje pulę i bierze pierwsze `count`. Rejestracja `AddScoped` w `Program.cs:77` (komentarz w `:76` zakłada, że S-06 będzie czytać bazę).
- **Selektor nie widzi historii.** Start sesji (`Api/TestSessionEndpoints.cs:163-170`) ładuje pulę jako same id: pytania artykułów `Ready` z ukończonym testem post-add. Liczność puli to próg (`:171`), a kolejność zwrócona przez selektor to kolejność pozycji w sesji (`:205-214`).
- **Dane sygnału są w `answers`.** `is_correct`, `is_post_add`, `answered_at` (`Data/Answer.cs`). Indeks `ix_answers_account_id_question_id_is_post_add` (`Migrations/RewiseDbContextModelSnapshot.cs:235`) pasuje do agregacji po pytaniu z filtrem post-add. Historię zasilają testy artykułów po pierwszym (S-04) i sesje (S-05) — oba zapisują `is_post_add = false`.
- **Każde pytanie w puli ma odpowiedź post-add**, bo pula obejmuje tylko artykuły z ukończonym pierwszym testem — więc świeżo dopuszczony artykuł ma zero liczonych odpowiedzi.
- **Zegar przez `TimeProvider`** (`Program.cs:63`), co pozwala testować składnik czasu deterministycznie.
- **Brak `InternalsVisibleTo`** w `rewise.csproj` — to, co testy mają sprawdzać bezpośrednio, musi być publiczne.

## Desired End State

`POST /api/sessions` tworzy sesję, w której przy wystarczającej liczbie pytań w obu grupach jest 7 słabszych i 3 opanowane, w losowej kolejności. Pytanie odpowiedziane błędnie w sesji lub w teście artykułu (nie post-add) wraca częściej niż pytanie z samymi poprawnymi odpowiedziami, a pytanie dawno niezadane częściej niż świeże. Błędna odpowiedź w teście post-add nie zmienia niczego. Weryfikacja: testy jednostkowe reguły, test integracyjny zapytania historii i deterministyczny test endpointu, w którym wszystkie 7 pytań słabszych trafia do sesji.

### Key Discoveries:

- Pula liczona w `Api/TestSessionEndpoints.cs:163-170` i licznik `articlesAwaitingFirstTest` (`:174-179`) muszą zostać z tym samym predykatem — zmienia się tylko projekcja puli.
- Ryzyko z roadmapy (S-06, „Risk”): pominięty filtr `is_post_add = false` nie rzuca błędu, tylko po cichu psuje sygnał — potrzebny nazwany test, nie przegląd.
- `ApiFactory.SeedTestSessionAsync` (`tests/rewise.Tests/ApiFactory.cs:179`) odpowiada na pierwsze N pytań w kolejności pozycji z jednym czasem — do historii per pytanie potrzebny jest nowy helper.
- `BarrierGuardTests` pilnuje barier FR-003: nowe zapytanie idzie wyłącznie przez filtrowane `DbSet`y, bez `IgnoreQueryFilters` i surowego SQL.

## What We're NOT Doing

- Zmian w UI, w API odpowiedzi ani w schemacie bazy — jedynym śladem reguły są pytania, które wracają (PRD, Business Logic).
- Wyłączania artykułu z losowania (S-07, FR-006).
- Liczenia „ostatniego zadania” z pojawienia się pytania w sesji bez odpowiedzi (`test_session_questions`) — liczy się wyłącznie ostatnia liczona odpowiedź; pytanie z porzuconej sesji może wrócić od razu.
- Użycia odpowiedzi post-add do czegokolwiek w regule, także do czasu.
- Konfigurowania stałych wzoru — konfigurowalny jest tylko udział słabszych.
- Równoważenia sesji po artykułach i rozwiązania problemu skali z otwartego pytania 7 PRD.
- Zmian w teście pojedynczego artykułu (zawsze wszystkie jego pytania w kolejności pozycji).

## Implementation Approach

Podział na dwie warstwy:

1. **Zapytanie pula + historia** (`Sessions/SessionPool.cs`) — jedno zapytanie EF przez filtrowane `DbSet`y, które dla każdego pytania z puli zwraca kandydata z liczbą liczonych odpowiedzi, liczbą błędnych, czasem ostatniej liczonej odpowiedzi i tym, czy była błędna. Każde podzapytanie po `Answers` ma warunek `!IsPostAdd`. Pula i historia w jednym miejscu, więc nie ma drugiego źródła, które mogłoby pominąć filtr.
2. **Reguła doboru** (`Sessions/WeightedSessionQuestionSelector.cs`) — czysta funkcja nad kandydatami: klasyfikacja, wagi, podział na miejsca, losowanie ważone bez zwracania w każdej grupie, uzupełnianie braków drugą grupą, tasowanie wyniku. Zegar z `TimeProvider`, los z wstrzykiwanego `Random` (domyślnie `Random.Shared`).

**Reguła (decyzje z planowania):**

- *Liczona odpowiedź* = wiersz `answers` z `is_post_add = false` (odpowiedzi z testów artykułu po pierwszym i z sesji).
- *Odsetek błędów* = błędne liczone / wszystkie liczone. *d* = dni (ułamkowe, ≥ 0) od `answered_at` ostatniej liczonej odpowiedzi do teraz.
- *Słabsze*, gdy: brak liczonych odpowiedzi, **albo** ostatnia liczona odpowiedź była błędna, **albo** odsetek błędów ≥ 50%. W pozostałych przypadkach *opanowane*. Przykład: 1 błąd, potem 3 poprawne → 25%, ostatnia poprawna → opanowane. 2 błędy na 4, ostatnia poprawna → 50% → słabsze.
- *Waga słabszego* = (odsetek błędów + 0,1) × (1 + min(d, 30) / 7). Pytanie bez liczonej historii: odsetek 0,5 i czynnik czasu 1 → waga 0,6.
- *Waga opanowanego* = 1 + min(d, 30) / 7.
- *Miejsca*: słabsze = round(count × `WeakQuestionShare`) (od zera w górę przy połówce), opanowane = reszta; przy 10 i 0,7 → 7 / 3.
- *Braki*: słabszych mniej niż ich miejsc → wszystkie słabsze, resztę dopełniają opanowane; opanowanych mniej → wszystkie opanowane, resztę dopełniają słabsze. Sesja zawsze ma `count` pytań, bo próg już to gwarantuje.
- *Kolejność*: wybrane pytania są tasowane, żeby słabsze nie szły zawsze na początku.

Faza 1 dostarcza regułę i nowy kontrakt, a endpoint przekazuje kandydatów bez historii — wszyscy są słabsi z jednakową wagą, więc zachowanie jest jednostajne jak dziś i build zostaje zielony. Faza 2 podłącza prawdziwą historię.

## Critical Implementation Details

- **Losowanie ważone bez zwracania**: klucz Efraimidisa–Spirakisa `ln(u) / w`, gdzie `u = 1 - random.NextDouble()` (przedział (0, 1], więc bez `ln(0)`), i wybór `k` największych kluczy. Wszystkie wagi są > 0 (minimum 0,1 dla słabszego, 1 dla opanowanego), więc żadne pytanie nie wypada z obiegu.
- **„Ostatnia” odpowiedź przy równym `answered_at`**: przy remisie wygrywa odpowiedź błędna (sortowanie po `AnsweredAt` malejąco, potem po `IsCorrect` rosnąco). W realnym przepływie remis praktycznie nie występuje, a wariant zachowawczy zostawia pytanie w słabszych.

## Faza 1: Reguła doboru

### Overview

Nowy kontrakt selektora z kandydatami niosącymi historię, ważony selektor z wagami, opcja udziału słabszych i testy jednostkowe. Endpoint przechodzi na nowy kontrakt z kandydatami bez historii (bez zmiany zachowania).

### Changes Required:

#### 1. Kandydat i kontrakt selektora

**File**: `Sessions/ISessionQuestionSelector.cs`, nowy `Sessions/SessionCandidate.cs`

**Intent**: Selektor dostaje historię pytania, a nie samo id, żeby reguła FR-011 była czystą funkcją. Brak I/O, więc wywołanie jest synchroniczne.

**Contract**: `public sealed record SessionCandidate(Guid QuestionId, int CountedAnswers, int CountedIncorrect, DateTimeOffset? LastAnsweredAt, bool LastAnswerIncorrect)` — „counted” = `is_post_add = false`; `LastAnsweredAt` jest `null` wtedy i tylko wtedy, gdy `CountedAnswers == 0`. Interfejs: `IReadOnlyList<Guid> Select(IReadOnlyList<SessionCandidate> candidates, int count)` — `count` różnych id w kolejności sesji; `count > candidates.Count` albo ujemne rzuca `ArgumentOutOfRangeException` (próg sprawdza wywołujący); lista wejściowa nie jest modyfikowana.

#### 2. Wagi i klasyfikacja

**File**: nowy `Sessions/SessionQuestionWeights.cs`

**Intent**: Klasyfikacja i wagi jako publiczne funkcje statyczne z nazwanymi stałymi (próg 0,5, odsetek dla braku historii 0,5, dodatek 0,1, limit 30 dni, skala 7 dni), testowalne bez losowania.

**Contract**: `static bool IsWeak(SessionCandidate c)`, `static double Weight(SessionCandidate c, DateTimeOffset now)` — wzory z „Implementation Approach”; `d` obcięte do ≥ 0 (odpowiedź „z przyszłości” nie daje ujemnej wagi).

#### 3. Selektor ważony

**File**: nowy `Sessions/WeightedSessionQuestionSelector.cs`; usunięty `Sessions/RandomSessionQuestionSelector.cs`

**Intent**: Podział na grupy, miejsca według `WeakQuestionShare`, losowanie ważone w każdej grupie, uzupełnianie braków, tasowanie wyniku.

**Contract**: konstruktor `(IOptions<CrossLibrarySessionOptions> options, TimeProvider time, Random? random = null)` — `null` oznacza `Random.Shared`; testy podają `new Random(seed)`. Kroki dokładnie jak w „Implementation Approach” → „Reguła”.

#### 4. Opcja udziału słabszych

**File**: `Sessions/CrossLibrarySessionOptions.cs`, `appsettings.json` (sekcja `Sessions`)

**Intent**: Proporcja z otwartego pytania 2 PRD jako konfigurowalna wartość, walidowana przy starcie jak `QuestionCount`.

**Contract**: `[Range(0.0, 1.0)] public double WeakQuestionShare { get; set; } = 0.7;` i `"WeakQuestionShare": 0.7` w `appsettings.json`.

#### 5. Rejestracja i endpoint na nowym kontrakcie

**File**: `Program.cs:76-77`, `Api/TestSessionEndpoints.cs:193`

**Intent**: Selektor nie trzyma stanu żądania, więc staje się singletonem; endpoint buduje kandydatów z id puli z zerową historią (tymczasowo, do fazy 2), co daje jednostajny dobór jak dotąd.

**Contract**: `AddSingleton<ISessionQuestionSelector, WeightedSessionQuestionSelector>()` z poprawionym komentarzem; `selector.Select(pool.Select(id => new SessionCandidate(id, 0, 0, null, false)).ToList(), required)`.

#### 6. Testy jednostkowe

**File**: nowy `tests/rewise.Tests/WeightedSessionQuestionSelectorTests.cs`, nowy `tests/rewise.Tests/SessionQuestionWeightsTests.cs`; usunięty `tests/rewise.Tests/RandomSessionQuestionSelectorTests.cs`

**Intent**: Każda decyzja reguły jako nazwany test; zegar stały (prosty `TimeProvider` z nadpisanym `GetUtcNow`), `Random` z ziarnem.

**Contract**: przypadki z „Testing Strategy → Unit Tests”.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Wszystkie testy przechodzą: `dotnet test rewise.sln`
- Testy klasyfikacji i wag przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~SessionQuestionWeightsTests`
- Testy selektora przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~WeightedSessionQuestionSelectorTests`
- W repozytorium nie ma już `RandomSessionQuestionSelector`: `grep -rn RandomSessionQuestionSelector --include=*.cs .` nic nie zwraca

#### Manual Verification:

- Sesja w aplikacji (VS F5 + `npm start`) startuje jak przed zmianą: 10 pytań, wznowienie działa, wynik na końcu

**Implementation Note**: Po zakończeniu fazy i zielonej weryfikacji automatycznej zatrzymać się na ręczne potwierdzenie przed fazą 2.

---

## Faza 2: Pula z historią i podpięcie

### Overview

Zapytanie pula + historia z filtrem `is_post_add = false` zastępuje zapytanie o same id; testy integracyjne sygnału i deterministyczny test endpointu; dokumentacja.

### Changes Required:

#### 1. Zapytanie pula + historia

**File**: nowy `Sessions/SessionPool.cs`

**Intent**: Jedno zapytanie zwracające kandydatów z historią, z tym samym predykatem puli co dziś, żeby pula i sygnał nie mogły się rozjechać, a filtr post-add był w jednym miejscu.

**Contract**: `public static Task<List<SessionCandidate>> LoadAsync(RewiseDbContext db, CancellationToken ct)` — predykat puli przeniesiony bez zmian z `Api/TestSessionEndpoints.cs:165-168`; projekcja przez skorelowane podzapytania po `db.Answers` z `a.QuestionId == q.Id && !a.IsPostAdd`: `Count`, `Count(!IsCorrect)`, `Max((DateTimeOffset?)AnsweredAt)`, oraz `OrderByDescending(AnsweredAt).ThenBy(IsCorrect).Select(!IsCorrect).FirstOrDefault()`. Tylko filtrowane `DbSet`y, `AsNoTracking`, bez `IgnoreQueryFilters` i surowego SQL.

#### 2. Endpoint startu sesji

**File**: `Api/TestSessionEndpoints.cs:161-193`

**Intent**: Pula to kandydaci z `SessionPool.LoadAsync`; próg i liczniki 409 liczone z ich liczności; selektor dostaje prawdziwą historię. Komentarz przy klasie (`:43-44`) i przy puli uzupełnić o to, że sesja dobiera z historii bez odpowiedzi post-add.

**Contract**: odpowiedzi 201/200/409 i ich pola bez zmian; `availableQuestions` = liczba kandydatów.

#### 3. Helper historii w testach

**File**: `tests/rewise.Tests/ApiFactory.cs`

**Intent**: Seed ukończonego testu artykułu z odpowiedziami na wskazane pytania o wskazanym wyniku i czasie, żeby testy mogły ustawić historię per pytanie.

**Contract**: np. `SeedAnswersAsync(Guid accountId, Guid articleId, bool isPostAdd, DateTimeOffset answeredAt, IReadOnlyDictionary<int, bool> correctByPosition)` — zamraża wszystkie pytania artykułu, odpowiada na podane pozycje, kopiuje `is_post_add` z testu; kilka nie-post-add ukończonych testów jednego artykułu jest dozwolonych przez indeksy.

#### 4. Testy integracyjne

**File**: nowy `tests/rewise.Tests/SessionPoolTests.cs`, `tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs`

**Intent**: Ryzyko z roadmapy jako nazwany test — pominięty filtr post-add musi wywrócić test, a nie po cichu zmienić sesje.

**Contract**: przypadki z „Testing Strategy → Integration Tests”; istniejące testy puli i progu w `CrossLibrarySessionEndpointsTests` przechodzą bez zmian.

#### 5. Dokumentacja

**File**: `CLAUDE.md`, `context/foundation/roadmap.md`, `context/foundation/prd.md`

**Intent**: Stan repozytorium i otwarte pytania zgodne z kodem.

**Contract**:
- `CLAUDE.md`, „Repository state”: usunąć „no history-based question selection (FR-011) yet”; w opisie sesji `ISessionQuestionSelector` → `WeightedSessionQuestionSelector` (reguła: słabsze/opanowane, 7/3, wagi, historia z `is_post_add = false` przez `SessionPool`); lista testów: `SessionPoolTests`, `SessionQuestionWeightsTests`, `WeightedSessionQuestionSelectorTests` zamiast `RandomSessionQuestionSelectorTests`. „Commands”: `Sessions:WeakQuestionShare` (0,7) obok `Sessions:QuestionCount`.
- Roadmapa, S-06 „Unknowns” i „Open Roadmap Questions” nr 2: proporcja rozstrzygnięta (7/3, konfigurowalna); uwaga z S-05 impl-review F3 rozstrzygnięta (historia w SQL, dobór w pamięci). Status S-06 zmienia `/10x-implement`/`/10x-archive`, nie ta faza.
- PRD, otwarte pytanie 2: dopisać rozstrzygnięcie (10 pytań, 7 słabszych / 3 opanowane, konfigurowalne; wzór wag w planie S-06).

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Wszystkie testy przechodzą, w tym `BarrierGuardTests`: `dotnet test rewise.sln`
- Testy zapytania historii przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~SessionPoolTests`
- Testy endpointu sesji przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~CrossLibrarySessionEndpointsTests`

#### Manual Verification:

- Po sesji z kilkoma celowo błędnymi odpowiedziami kolejna sesja zawiera większość tych pytań (przy puli większej niż 10)
- Błędne odpowiedzi w teście post-add nowego artykułu nie sprawiają, że jego pytania dominują w kolejnej sesji
- Opis w CLAUDE.md i roadmapie zgadza się z kodem

**Implementation Note**: Po zakończeniu fazy i zielonej weryfikacji automatycznej zatrzymać się na ręczne potwierdzenie.

---

## Testing Strategy

### Unit Tests:

`SessionQuestionWeightsTests`:
- Brak liczonych odpowiedzi → słabsze, waga 0,6 niezależnie od czasu.
- Ostatnia liczona odpowiedź błędna (np. 1 błąd na 5) → słabsze.
- Odsetek dokładnie 50% z ostatnią poprawną → słabsze (granica włącznie).
- 1 błąd, potem 3 poprawne (25%) → opanowane.
- Same poprawne → opanowane.
- Wyższy odsetek błędów przy tym samym `d` → większa waga słabszego.
- Starsza odpowiedź przy tym samym odsetku → większa waga (słabsze i opanowane).
- `d` = 30 i `d` = 90 dają tę samą wagę (limit 30 dni).
- Odpowiedź z przyszłości (`d` < 0) daje wagę jak `d` = 0.

`WeightedSessionQuestionSelectorTests` (stały zegar, `Random` z ziarnem):
- 10 słabszych + 10 opanowanych, count 10 → dokładnie 7 słabszych i 3 opanowane.
- 3 słabsze + 20 opanowanych → 3 słabsze i 7 opanowanych.
- 20 słabszych + 1 opanowane → 9 słabszych i 1 opanowane.
- `WeakQuestionShare` = 0 i = 1 → odpowiednio same opanowane / same słabsze, przy wystarczającej liczbie w grupie.
- Wynik: `count` różnych id, wszystkie z wejścia; count = liczba kandydatów → wszyscy; count > liczba kandydatów → `ArgumentOutOfRangeException`; lista wejściowa niezmieniona.
- Rozkład: w wielu losowaniach (np. 2000, jedno ziarno) słabsze o wyższej wadze trafia częściej niż słabsze o niższej; opanowane dawno niezadane częściej niż świeże.
- Tasowanie: w wielu losowaniach pozycja 1 bywa zajęta przez opanowane pytanie.
- Kandydaci bez historii (jak w endpoincie fazy 1) → dobór jednostajny: każdy trafia z podobną częstością.

### Integration Tests:

`SessionPoolTests` (Testcontainers, `ApiFactory`):
- Pytanie z błędną odpowiedzią wyłącznie w teście post-add → `CountedAnswers` = 0, `LastAnsweredAt` = null.
- Pytanie z odpowiedziami w teście artykułu (nie post-add) i w sesji → poprawne liczby, czas i wynik najnowszej odpowiedzi.
- Remis `answered_at` między poprawną i błędną → `LastAnswerIncorrect` = true.
- Pula ma te same pytania co przed zmianą (artykuł nie-`Ready` i artykuł bez ukończonego testu post-add poza pulą).
- Drugie konto z własną historią nie zmienia kandydatów pierwszego (bariera FR-003).

`CrossLibrarySessionEndpointsTests`:
- 15 pytań w puli: 7 z błędną odpowiedzią poza post-add, 8 z błędną odpowiedzią w post-add i poprawną poza post-add → sesja zawiera wszystkie 7 i dokładnie 3 z pozostałych 8. Przy pominiętym filtrze te 8 miałoby 50% błędów i byłoby słabsze, więc test by padł.

### Manual Testing Steps:

1. Z generatorem `Sample` dodać 3 artykuły, przejść ich testy post-add (15 pytań w puli).
2. Przejść sesję, odpowiadając celowo błędnie na 3–4 pytania; zanotować które.
3. Uruchomić kolejną sesję — zanotowane pytania powinny się w niej w większości pojawić (waga błędnego pytania 1,1 wobec 0,6 dla pytań bez historii).
4. Dodać czwarty artykuł, w teście post-add odpowiadać źle na wszystko; w kolejnej sesji jego pytania nie powinny wypierać tych z punktu 2.

## Performance Considerations

Jedno zapytanie z czterema skorelowanymi podzapytaniami na pytanie z puli; przy skali MVP (dziesiątki–setki pytań na konto) i indeksie `ix_answers_account_id_question_id_is_post_add` to pomijalny koszt. Dobór w pamięci jest O(n log n). Zapytanie o `articlesAwaitingFirstTest` wykonuje się jak dotąd tylko poniżej progu.

## Migration Notes

Brak migracji — schemat się nie zmienia. Nowa opcja ma wartość domyślną, więc stare konfiguracje działają. Istniejące odpowiedzi od razu zasilają regułę; odpowiedzi post-add są już oznaczone i nie są liczone.

## References

- Roadmapa: `context/foundation/roadmap.md` — S-06 (w tym uwagi z S-03 impl-review F3, S-05, S-05 impl-review F3), otwarte pytania PRD 2 i 7
- PRD: `context/foundation/prd.md` — FR-008, FR-011, „Business Logic”
- Poprzedni slice: `context/archive/2026-09-30-cross-library-session/plan.md` (kontrakt selektora, pula)
- Kod: `Sessions/ISessionQuestionSelector.cs:9`, `Api/TestSessionEndpoints.cs:145-237`, `Data/Answer.cs`, `Program.cs:72-77`, `tests/rewise.Tests/ApiFactory.cs:179`
- Lekcja: `context/foundation/lessons.md` — obejście bariery konta wymaga uzasadnienia

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Reguła doboru

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — d95b944
- [x] 1.2 Wszystkie testy przechodzą: `dotnet test rewise.sln` — d95b944
- [x] 1.3 Testy klasyfikacji i wag przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~SessionQuestionWeightsTests` — d95b944
- [x] 1.4 Testy selektora przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~WeightedSessionQuestionSelectorTests` — d95b944
- [x] 1.5 W repozytorium nie ma już `RandomSessionQuestionSelector`: `grep -rn RandomSessionQuestionSelector --include=*.cs .` nic nie zwraca — d95b944

#### Manual

- [x] 1.6 Sesja w aplikacji (VS F5 + `npm start`) startuje jak przed zmianą: 10 pytań, wznowienie działa, wynik na końcu — d95b944

### Phase 2: Pula z historią i podpięcie

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 1c6830c
- [x] 2.2 Wszystkie testy przechodzą, w tym `BarrierGuardTests`: `dotnet test rewise.sln` — 1c6830c
- [x] 2.3 Testy zapytania historii przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~SessionPoolTests` — 1c6830c
- [x] 2.4 Testy endpointu sesji przechodzą: `dotnet test rewise.sln --filter FullyQualifiedName~CrossLibrarySessionEndpointsTests` — 1c6830c

#### Manual

- [x] 2.5 Po sesji z kilkoma celowo błędnymi odpowiedziami kolejna sesja zawiera większość tych pytań (przy puli większej niż 10) — 1c6830c
- [x] 2.6 Błędne odpowiedzi w teście post-add nowego artykułu nie sprawiają, że jego pytania dominują w kolejnej sesji — 1c6830c
- [x] 2.7 Opis w CLAUDE.md i roadmapie zgadza się z kodem — 1c6830c
