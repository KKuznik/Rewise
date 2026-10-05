# Ścieżki awarii generowania (test-plan, faza 4) — Plan Brief

> Full plan: `context/changes/testing-generation-failure-paths/plan.md`
> Research: `context/changes/testing-generation-failure-paths/research.md`

## What & Why

Faza 4 rolloutu testów (ryzyko #4) ma udowodnić, że żadna awaria modelu ani restart nie gubi ani nie zawiesza artykułu. Po każdej awarii artykuł ma treść i kończy w `Failed` albo `Ready`, nic nie wisi po upływie lease, a ponowienie nie dubluje pytań. To guardrail PRD: „nieudane generowanie nie kasuje treści”.

## Starting Point

Research pokazał, że kod produkcyjny zamyka ryzyko:

- 201 przychodzi dopiero po commicie;
- każdy stan niekońcowy ma wyjście;
- przegrany writer jest odrzucany dzięki `xmin` i unikalnemu indeksowi pozycji.

Luki są w testach. Fałszywy generator rzuca tylko wyjątek domenowy, jest synchroniczny i ignoruje `ct`. Przez to bez testu są: inny wyjątek, timeout kontra zatrzymanie hosta i prawdziwy wyścig dwóch procesorów. `OpenAiQuestionGenerator` nie jest testowany wcale.

## Desired End State

Każde przejście z tabel mapowania wyjątków i wyścigów w researchu ma test, który robi się czerwony po celowym zepsuciu kodu (mutacje M1–M8). Mapowanie OpenAI (statusy, timeout, wyjście modelu, brak ponowień SDK, brak treści i klucza w logu) jest sprawdzane automatycznie przez fałszywy handler HTTP. Ręczny smoke z kluczem jest jawnie otwarty w Progress, dopóki klucza nie ma.

## Key Decisions Made

| Decyzja | Wybór | Dlaczego | Źródło |
|---|---|---|---|
| Pokrycie mapowania OpenAI | Konstruktor `internal` z `PipelineTransport` + fałszywy handler | 9 wierszy mapowania pod automatem; wzorzec już istnieje (`WeightedSessionQuestionSelector`), DI bez zmian | Plan |
| Generator dla wyścigów i anulowania | Rozszerzony `FakeQuestionGenerator` (wyniki asynchroniczne, bramka z `Entered`) | Jeden generator w `ApiFactory`, stare skrypty działają bez zmian | Plan |
| Spóźniony sukces po wyczerpanym przejęciu | Utrwalić obecne zachowanie (`Failed`, 0 pytań) | Guardrail spełniony; zmiana zachowania ma być świadoma | Plan |
| Ręczny smoke z kluczem | Osobna faza 6; zmiana czeka z archiwizacją | Automaty lądują od razu, brak smoke widać w Progress (jak F10 w S-02) | Plan |
| Przesuwanie czasu w wyścigach | `MutableTimeProvider`, nie zapis do bazy | Zapis do bazy zmienia `xmin` i fałszuje test przejęcia | Research + Plan |
| Kod produkcyjny poza konstruktorem | Bez zmian | Research nie znalazł defektu na żadnej sprawdzonej ścieżce | Research |

## Scope

**In scope:**
- asynchroniczna fałszywka i `MutableTimeProvider`;
- nowa klasa `GenerationFailurePathTests`: inny wyjątek, timeout, zatrzymanie hosta i odzyskanie po lease, równoległe pobranie, przejęcie lease, spóźniony sukces;
- asercje treści po 201 i po `InvalidOutput` oraz kategorii porzuconego `Generating`;
- konstruktor `internal` i `OpenAiQuestionGeneratorTests`;
- dowody mutacyjne M1–M8;
- `test-plan.md` §6.5 i §6.7, lista testów w CLAUDE.md;
- ręczny smoke 3.5, 3.6 i 4.8.

**Out of scope:**
- zmiany zachowania procesora;
- testy pętli `GenerationWorker`;
- zapis w trakcie zatrzymania hosta (niedeterministyczny);
- blokowanie kolejki przez wyjątek przed przejęciem;
- burza logów przy niedostępnej bazie (F-01);
- jakość pytań (§7);
- e2e;
- prawdziwe API OpenAI w testach automatycznych.

## Architecture / Approach

**Testy procesora** działają na granicy `GenerationProcessor.ProcessNextAsync`:

- własny kontener Postgres;
- host z `WithWebHostBuilder` i podmienionym `TimeProvider`;
- fałszywka sterowana bramkami („weszło” / „zwolnij z wynikiem”) zamiast stałych opóźnień;
- wyścigi według wzorca bramki startowej z `lessons.md` i dokładnych liczb.

**Testy OpenAI** to testy jednostkowe bez bazy: `HttpClient` z fałszywym handlerem przez `OpenAIClientOptions.Transport`.

**Wyrocznią** są reguły PRD i CLAUDE.md oraz reguła kategorii z planu S-02, nie kod procesora.

## Phases at a Glance

| Faza | Co dostarcza | Główne ryzyko |
|---|---|---|
| 1. Narzędzia testowe | Asynchroniczna fałszywka + `MutableTimeProvider`, stare testy bez zmian | Zmiana semantyki istniejących skryptów |
| 2. Wyjątki i anulowanie | Inny wyjątek / timeout → `Transient`; zatrzymanie hosta → `Generating` → po lease `Ready` (M1–M3) | Rozróżnienie OCE zależy od tokenu przekazanego w teście |
| 3. Wyścigi | Jedno wywołanie przy 8 równoległych pobraniach; przejęcie lease bez duplikatów; spóźniony sukces odrzucony (M4–M5) | Niestabilność testów współbieżnych (5 przebiegów) |
| 4. OpenAI | Konstruktor `internal`; mapowanie statusów, timeoutu i wyjścia; 1 żądanie; brak treści i klucza w logu (M6–M8) | Kształt odpowiedzi Chat Completions oczekiwany przez SDK 2.14 |
| 5. Dokumentacja | §6.5 i §6.7 test-planu, lista testów w CLAUDE.md | — |
| 6. Smoke z kluczem | Kroki S-02 3.5, 3.6, 4.8 | Brak klucza — faza czeka |

**Prerequisites:** Docker uruchomiony (Testcontainers); do fazy 6 klucz OpenAI w `dotnet user-secrets`.
**Estimated effort:** ~2–3 sesje na fazy 1–5; faza 6 to około 30 minut po otrzymaniu klucza.

## Open Risks & Assumptions

- **Typ wyjątku przy timeoucie SDK 2.14 nie jest potwierdzony.** Test sprawdza tylko kategorię (`Transient` na obu możliwych ścieżkach), a faza 4 zapisuje, która ścieżka zadziałała.
- **Test 8 równoległych pobrań nie wymusza przeplotu.** Asercja dokładnej liczby wywołań jest prawdziwa przy każdym przeplocie, a mutacja M4 pokazuje, że test łapie brak ponownego sprawdzenia.
- **Zmiana czeka z archiwizacją na klucz.** Faza 6 jest blokerem `/10x-archive`, nie implementacji.

## Success Criteria (Summary)

- Każda z mutacji M1–M8 wywraca nazwane testy, a cały zestaw `dotnet test rewise.sln` jest zielony.
- Po fazie 6: zły klucz daje `Failed` z treścią, restart w trakcie kończy się `Ready` po lease, „Try again” po poprawieniu klucza daje `Ready`.
