<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Ścieżki awarii generowania (test-plan, faza 4)

- **Plan**: context/changes/testing-generation-failure-paths/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3, 4, 5, 6
- **Date**: 2026-10-07
- **Verdict**: NEEDS ATTENTION
- **Findings**: 0 critical, 3 warnings, 3 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | WARNING |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | WARNING |

Kryteria automatyczne uruchomione 2026-10-07 na HEAD (7ca67c0):
- `dotnet test rewise.sln`: 330/330 zielonych, bez ostrzeżeń kompilacji.
- `dotnet list package --vulnerable --include-transitive`: brak podatnych pakietów.
- `npm test -- --watch=false` (web): 292/292 zielonych.

Kryteria ręczne fazy 6 potwierdził autor w sesji (smoke z kluczem konta). Fazy 1–5 nie mają dryfu zachowania. Jedyna zmiana produkcyjna to konstruktor `internal` z transportem; DI go nie widzi.

## Findings

### F1 — Niebudżetowane oczekiwania w teście zatrzymania hosta

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — szybka decyzja; poprawka oczywista i wąska
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/GenerationFailurePathTests.cs:124, :128
- **Detail**: `await gate.Entered;` i `Assert.ThrowsAnyAsync<OperationCanceledException>(() => call)` nie mają `.WaitAsync(WaitLimit)`. Każde inne oczekiwanie w tej klasie jest ograniczone, a komentarz przy `WaitLimit` mówi, że limit istnieje po to, żeby błąd kończył test, a nie go zawieszał. Jeśli procesor przestanie docierać do generatora (np. job zakończy się jako `ApiKeyMissing` po zmianie seedu), cały `dotnet test` zawiśnie bez końca, a razem z nim bramka pre-commit i hook Stop.
- **Fix**: `await gate.Entered.WaitAsync(WaitLimit);` oraz `() => call.WaitAsync(WaitLimit)` w `ThrowsAnyAsync`.
- **Decision**: FIXED — `.WaitAsync(WaitLimit)` w obu miejscach

### F2 — test-plan §6.5 i §6.7 nieaktualne po S-08 i fazie 6

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — szybka decyzja; poprawka oczywista i wąska
- **Dimension**: Plan Adherence
- **Location**: context/foundation/test-plan.md:230, :242, :340, :344, :354
- **Detail**: §6.5 (cookbook) podaje wyrocznię „400/401/403 → `Permanent`”, a od S-08 401/403 i `insufficient_quota` dają `ApiKeyRejected`. §6.5 wymienia też `HangUntilCancelled()` jako narzędzie, choć żaden test go nie używa. §6.7 dalej twierdzi, że smoke z kluczem „czeka”, a został wykonany w 4a7a628, i podaje liczbę testów `OpenAiQuestionGeneratorTests (19)`, która od tego czasu urosła. Cookbook czytają `/10x-tdd` i przyszłe zmiany, więc przestarzała wyrocznia może trafić do nowego testu.
- **Fix**: Poprawić wyrocznię w §6.5 (400 → `Permanent`, 401/403/`insufficient_quota` → `ApiKeyRejected`), usunąć `HangUntilCancelled()` z listy narzędzi (zob. F4), a w §6.7 zastąpić „czeka” wynikiem smoke z 2026-10-07 i usunąć sztywną liczbę testów.
- **Decision**: FIXED — wyrocznia 400 → Permanent, 401/403/insufficient_quota → ApiKeyRejected; bez HangUntilCancelled w §6.5; §6.7 z wynikiem smoke, bez liczby testów

### F3 — Progress 3.3 opisuje mutację M4, która w praktyce została zastąpiona M4′

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — szybka decyzja; poprawka oczywista i wąska
- **Dimension**: Success Criteria
- **Location**: context/changes/testing-generation-failure-paths/plan.md:233, :459
- **Detail**: Kryterium 3.3 mówi, że usunięcie ponownego sprawdzenia `IsClaimable` czerwieni `Parallel_pickups…`. W rzeczywistości M4 zostało zielone (10/10, bo bariera `xmin` sama odrzuca przegranego), więc implementacja zastąpiła je mutacją M4′ (ignorowany konflikt `xmin`). Fakt jest zapisany w wiadomości 287ab00, w §6.7 test-planu i w komentarzu testu (`GenerationFailurePathTests.cs:164-165`), ale sam plan nadal pokazuje M4 jako zaliczone. Archiwum odziedziczy fałszywy zapis.
- **Fix**: Dopisać w bloku Fazy 3 (Manual Verification) notatkę „Aktualizacja: M4 zostało zielone, zastąpione M4′ — zob. 287ab00, test-plan §6.7”. Tytułu wiersza w Progress nie zmieniać.
- **Decision**: FIXED — notatka „Aktualizacja” w bloku Fazy 3 planu (M4 → M4′)

### F4 — `HangUntilCancelled()` bez wywołań

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — szybka decyzja; poprawka oczywista i wąska
- **Dimension**: Plan Adherence
- **Location**: tests/rewise.Tests/FakeQuestionGenerator.cs:65
- **Detail**: Plan przewidział fabrykę dla testu zatrzymania hosta. Test słusznie używa `Gate()`, bo `HangUntilCancelled` nie daje sygnału `Entered` (komentarz w `GenerationFailurePathTests.cs:117`). Fabryka została jako martwy kod, a §6.5 nadal ją zaleca.
- **Fix**: Usunąć `HangUntilCancelled()` i zmienić komentarz w `:117` na samo uzasadnienie bramki.
- **Decision**: FIXED — fabryka usunięta, komentarz w teście uproszczony

### F5 — Kontrakt Fazy 4 w planie nieaktualny po S-08

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — szybka decyzja; poprawka oczywista i wąska
- **Dimension**: Plan Adherence
- **Location**: context/changes/testing-generation-failure-paths/plan.md:254-280
- **Detail**: Faza 4 opisuje 400/401/403 → `Permanent`, konstruktor z loggerem i sprawdzanie logu zbierającym loggerem. Po S-08 i generation-failure-logging 401/403 dają `ApiKeyRejected`, generator nie ma loggera ani klucza w konstruktorze, a sprawdzanie wycieku obejmuje `ex.Message` (log sprawdza `GenerationLoggingTests`). Testy zachowują intencję, ale plan idzie do archiwum z innym kontraktem niż kod.
- **Fix**: Dopisać w Fazie 4 notatkę o aktualizacji po S-08 (jak w Fazie 6), bez przepisywania kontraktu.
- **Decision**: FIXED — notatki „Aktualizacja” w Fazie 2 (Gate zamiast HangUntilCancelled) i Fazie 4 (kontrakt po S-08)

### F6 — Kaskada porażek w testach przejęcia lease

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — szybka decyzja; poprawka oczywista i wąska
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/GenerationFailurePathTests.cs:35-39, :223, :258
- **Detail**: `DrainAsync` opróżnia tylko zadania `Queued`. Gdy jeden test padnie i zostawi artykuł w `Generating`, `Advance(lease + 1)` w następnym teście przejęcia czyni ten wiersz dostępnym, a wywołanie B może wziąć cudzy artykuł. Jedna prawdziwa porażka pokaże się wtedy jako kilka. Przy zielonym zestawie nic się nie dzieje.
- **Fix**: Przyjąć i odnotować; ewentualnie opróżniać na starcie także porzucone `Generating`.
- **Decision**: ACCEPTED — kaskada dotyczy tylko czerwonego zestawu; pierwsza porażka w kolejności i tak wskazuje przyczynę
