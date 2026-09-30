<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Dobór pytań według historii odpowiedzi

- **Plan**: context/changes/adaptive-question-selection/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2
- **Date**: 2026-09-30
- **Verdict**: APPROVED
- **Findings**: 0 critical, 0 warnings, 5 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | PASS |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Kryteria automatyczne (ponownie uruchomione): `dotnet build rewise.sln` — 0 ostrzeżeń; `dotnet test rewise.sln` — 178/178; `SessionQuestionWeightsTests` 11/11, `WeightedSessionQuestionSelectorTests` 15/15, `SessionPoolTests` 6/6, `CrossLibrarySessionEndpointsTests` 14/14; `grep RandomSessionQuestionSelector` w `*.cs` — brak. Kryteria ręczne 1.6, 2.5–2.7 potwierdzone przez autora w trakcie `/10x-implement`. Dodatki poza planem (`SeedSessionAnswersAsync`, dodatkowe testy zaokrąglenia, dokładnych wag, ujemnego `count`, najnowszej odpowiedzi post-add) są zgłoszone przy implementacji i nieszkodliwe.

## Findings

### F1 — Pytanie bez historii ma stałą wagę 0,6, niezależną od czasu

- **Severity**: 💡 OBSERVATION
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Architecture
- **Location**: Sessions/SessionQuestionWeights.cs:38-41
- **Detail**: Zgodnie z decyzją z planu pytanie bez liczonej historii (każde pytanie świeżo dopuszczonego artykułu) jest słabsze z wagą 0,6 i czynnikiem czasu 1. Waga nie rośnie z czasem, więc przy dużej liczbie słabszych pytań z historią (typowo 0,6–5,8) świeże pytania mogą długo czekać na miejsce, a do grupy opanowanych (waga ≥ 1) nie trafią nigdy. Kod jest zgodny z planem — to uwaga do strojenia, nie błąd.
- **Fix A ⭐ Recommended**: Zostawić jak jest i obserwować w użyciu; wrócić do tematu, jeśli nowe artykuły nie pojawiają się w sesjach
  - Strength: Decyzja autora z planowania („nie wypiera realnych błędów”) zostaje nienaruszona; bez danych z użycia każda zmiana wzoru to zgadywanie.
  - Tradeoff: Ryzyko głodzenia świeżego materiału zostaje do czasu obserwacji.
  - Confidence: MED — skala MVP (jeden użytkownik, dziesiątki–setki pytań) raczej nie wywoła problemu szybko.
  - Blind spot: Nie zmierzono realnego rozkładu wag w bibliotece autora.
- **Fix B**: Czynnik czasu dla pytań bez historii liczony od ukończenia testu post-add artykułu
  - Strength: Świeże pytania stopniowo zyskują szansę, jak pozostałe.
  - Tradeoff: Czas z testu post-add wchodzi do sygnału — to odejście od decyzji „post-add nie liczy się do niczego w regule” i wymaga dodatkowego podzapytania w `SessionPool`.
  - Confidence: MED — prosta zmiana, ale zmienia zapis z PRD/planu.
  - Blind spot: Nie sprawdzono, jak zmieni to proporcje przy obecnych stałych.
- **Decision**: ACCEPTED — Fix A: wzór zostaje, obserwować w użyciu (decyzja autora z planowania)

### F2 — Opcjonalny `Random` w publicznym konstruktorze singletonu

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Sessions/WeightedSessionQuestionSelector.cs:15-16
- **Detail**: DI tworzy singleton przez konstruktor z `Random? random = null`, polegając na domyślnej wartości. Gdyby ktoś kiedyś zarejestrował `Random` w DI, singleton współdzielony między żądaniami dostałby instancję nieodporną na wielowątkowość — bez żadnego ostrzeżenia. Dziś ryzyko jest niskie.
- **Fix**: Rozdzielić konstruktory: publiczny `(IOptions, TimeProvider)` dla DI z `Random.Shared` i drugi z jawnym `Random` dla testów (DI wybiera ten z rozwiązywalnymi parametrami; ewentualnie `[ActivatorUtilitiesConstructor]`).
- **Decision**: FIXED — publiczny konstruktor (IOptions, TimeProvider) z Random.Shared; konstruktor z Random jest internal, InternalsVisibleTo rewise.Tests w rewise.csproj

### F3 — `SeedAnswersAsync` tworzy ukończone testy z częścią odpowiedzi

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/ApiFactory.cs:233-270
- **Detail**: Helper oznacza test jako ukończony, choć odpowiada tylko na wskazane pozycje (czasem na żadną). Endpoint nigdy nie tworzy takiego stanu. Dla zapytania puli to bez znaczenia, ale przyszły test czytający wyniki lub liczby odpowiedzi testu może dostać mylące dane.
- **Fix**: Dopisać w komentarzu helpera, że stan „ukończony z częścią odpowiedzi” jest celowy i służy wyłącznie historii puli.
- **Decision**: FIXED — komentarz helpera opisuje celowy stan i jego ograniczenie

### F4 — Dwa nieaktualne komentarze po fazie 2

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/WeightedSessionQuestionSelectorTests.cs:169; context/foundation/roadmap.md:217
- **Detail**: Komentarz testu nazywa wejście bez historii „The phase 1 endpoint input” — endpoint od fazy 2 przekazuje prawdziwą historię. Notatka S-05 impl-review F3 w roadmapie wciąż zaczyna się od „start sesji wczytuje dziś wszystkie id…”, zanim dopisane rozstrzygnięcie.
- **Fix**: Komentarz testu → „Candidates with no counted history (e.g. a library right after its first tests)”; w roadmapie „wczytuje dziś” → „wczytywał w S-05”.
- **Decision**: FIXED — oba sformułowania poprawione

### F5 — Cztery skorelowane podzapytania na pytanie z puli

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Sessions/SessionPool.cs:24-37
- **Detail**: Każde pytanie z puli wykonuje dwa `COUNT`, `MAX` i `TOP 1` po `answers`. Wszystkie korzystają z `ix_answers_account_id_question_id_is_post_add`, więc nie ma N+1 ani pełnego skanu, ale `answered_at` nie jest w indeksie, a każdy start sesji ładuje całą pulę. Przy skali MVP bez znaczenia (zgodnie z „Performance Considerations” planu).
- **Fix**: Nic teraz; jeśli pojawi się w pomiarach (F-01), zastąpić podzapytania jednym agregatem `GROUP BY question_id` albo dodać `answered_at` do indeksu.
- **Decision**: ACCEPTED — nic teraz; wrócić, jeśli pomiary F-01 pokażą problem
