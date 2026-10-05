<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Integralność sygnału doboru (test-plan, faza 2)

- **Plan**: context/changes/testing-selection-signal-integrity/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3
- **Date**: 2026-10-05
- **Verdict**: APPROVED
- **Findings**: 0 critical, 1 warning, 3 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | PASS |
| Architecture | PASS |
| Pattern Consistency | WARNING |
| Success Criteria | PASS |

Kryteria automatyczne uruchomione ponownie w przeglądzie: `dotnet build rewise.sln` (0 ostrzeżeń, 0 błędów), `dotnet test rewise.sln` (208/208), `grep "TBD — see §3 Phase 2"` (brak, exit 1). Wszystkie pozycje ręczne w Progress są `[x]`. Mutacje M1–M5 nie zostawiają śladu w diffie; ich wyniki są zapisane w Progress i w §6.7 `test-plan.md`, a przegląd ich nie powtarzał. Dodatki ponad plan (GET przed odpowiedzią, niepusta lista pytań, `is_post_add` w starcie sesji, `NotNull(LastAnsweredAt)`) są surowsze od kontraktu i nieszkodliwe. Przepięte testy nie straciły żadnej asercji.

## Findings

### F1 — Nieużywane `using` po przeniesieniu logowania

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:2, :5
- **Detail**: Logowanie z `Question_positions_follow_the_selector_order` przeszło do `ApiFactory.CreateCallerAsync(host)`. Po tym `using System.Net.Http.Headers;` i `using Microsoft.AspNetCore.Authentication.BearerToken;` są nieużywane: w pliku nie ma już `AuthenticationHeaderValue` ani `AccessTokenResponse`. Build tego nie zgłasza, bo styl kodu nie jest wymuszany.
- **Fix**: Usunąć obie dyrektywy.
- **Decision**: FIXED — usunięte obie dyrektywy

### F2 — `CreateCallerAsync(host)` powtarza ciało `CreateCallerAsync()`

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/ApiFactory.cs:122-169
- **Detail**: Obie metody rejestrują, logują, czytają `accountId` i budują `Caller`. Różnią się tylko hostem, przez który idą żądania. Każda zmiana logowania musiałaby trafić w dwa miejsca.
- **Fix**: Bezparametrowa wersja deleguje: `=> CreateCallerAsync(this)`.
- **Decision**: FIXED — `CreateCallerAsync()` deleguje do `CreateCallerAsync(this)`

### F3 — `SeedQualifyingArticleAsync` skopiowany w trzech klasach

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs:522, AnswerKeyExposureTests.cs:162, SelectionSignalIntegrityTests.cs:194
- **Detail**: Ten sam seed artykułu z puli (Ready, 5 pytań, ukończony post-add) żyje w trzech kopiach; to samo dotyczy `ReadJsonAsync`. Prywatne helpery per klasa to istniejąca praktyka, ale trzecia kopia to sygnał do wyciągnięcia.
- **Fix**: Przenieść `SeedQualifyingArticleAsync` do `ApiFactory` obok `SeedArticleAsync`, zwracając `Guid`.
- **Decision**: FIXED — `ApiFactory.SeedQualifyingArticleAsync(Guid accountId)`; trzy klasy z tej zmiany przeszły na niego. Czwarta kopia w `ArticleEndpointsTests` (własne wrappery seedów) zostaje — plik poza zakresem planu

### F4 — Remis znaczników czasu przy „ostatniej odpowiedzi” (teoretyczny)

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/SelectionSignalIntegrityTests.cs:113-145 (z Sessions/SessionPool.cs:34-39)
- **Detail**: `LastAnswerIncorrect` bierze odpowiedź o najpóźniejszym `AnsweredAt` z `TimeProvider.System`; przy remisie wygrywa błędna. Test oczekuje, że poprawna odpowiedź z drugiego testu X jest późniejsza niż odpowiedź z sesji. Remis wymagałby dwóch kolejnych żądań HTTP z identycznym znacznikiem z dokładnością do mikrosekundy, więc ryzyko flakiness jest praktycznie zerowe.
- **Fix**: Bez zmian teraz. Gdyby test kiedyś mrugnął, wstrzyknąć `FakeTimeProvider` do hosta pochodnego.
- **Decision**: ACCEPTED — ryzyko remisu praktycznie zerowe; w razie mrugania FakeTimeProvider w hoście pochodnym
