<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Sesja przekrojowa jednym przyciskiem

- **Plan**: context/changes/cross-library-session/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2
- **Date**: 2026-09-30
- **Verdict**: APPROVED
- **Findings**: 0 critical, 1 warning, 4 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | PASS |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | WARNING |

Uwagi do werdyktów:

- **Plan Adherence:** wszystkie pozycje „Changes Required” obu faz mają status MATCH, bez DRIFT i MISSING. Wszystkie 12 nazwanych testów endpointów istnieje i sprawdza to, co mówi ich nazwa.
- **Scope Discipline:** dodatki spoza planu są drobne i nieszkodliwe: `ThrowIfNegative` w selektorze, jeden dodatkowy test selektora, dodatkowe żądania w `rewise.http` i notka o aliasie `SessionOptions` w CLAUDE.md. Granice z sekcji „What We're NOT Doing” są zachowane.
- **Safety & Quality:** wszystkie zapytania idą przez filtrowane `DbSet`-y. `IsPostAdd = false` jest stałą ustawianą przez serwer, a dodatkowo pilnuje go CHECK w bazie. Migracja jest bezpieczna dla istniejących wierszy, a wyścig startów kończy się czystym 409.
- **Success Criteria:** automatyczne kryteria obu faz przeszły: `dotnet build` z 0 ostrzeżeń, `dotnet test` 148/148, `dotnet ef database update`, `BarrierGuardTests`, `npm test` 150/150, `lint` i `build`. W obu fazach celowe zepsucie kodu zostało wyłapane przez testy. Ręczne kryteria 1.5, 1.6 i 2.5–2.8 potwierdził autor („jest ok”) i są odhaczone. Brakuje jednego testu, opisanego jako F1.

## Findings

### F1 — Brak testu, że endpoint zachowuje kolejność z selektora

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: Api/TestSessionEndpoints.cs:~203 (pętla `Position = i + 1`); tests/rewise.Tests/CrossLibrarySessionEndpointsTests.cs
- **Detail**: Sekcja planu „Critical Implementation Details” wprost wymaga, żeby `Position` była równa indeksowi w liście z selektora plus 1, bez sortowania. Kod to spełnia, ale żaden test tego nie pilnuje. Losowy selektor daje w każdym przebiegu inną kolejność, więc test oparty na nim nie może sprawdzić kolejności. Gdyby ktoś dodał sortowanie, na przykład `OrderBy` po id albo po artykule, testy dalej byłyby zielone. S-06 będzie na tym polegać, bo selektor oparty na historii odpowiedzi ustali kolejność pytań.
- **Fix**: Dodać test z deterministycznym selektorem (fake `ISessionQuestionSelector` podstawiony w `ApiFactory`, na przykład odwracający pulę) i sprawdzić, że `questions[i].questionId` odpowiada kolejności zwróconej przez selektor.
- **Decision**: FIXED — test `Question_positions_follow_the_selector_order` (selektor malejący po id przez `WithWebHostBuilder`); zepsucie kolejności w endpoincie daje czerwony test

### F2 — `SessionOptions` koliduje z `Microsoft.AspNetCore.Builder.SessionOptions`

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: Sessions/SessionOptions.cs; Program.cs:12; Api/TestSessionEndpoints.cs:8
- **Detail**: Web SDK dodaje globalny import `Microsoft.AspNetCore.Builder`, w którym jest już klasa `SessionOptions`, więc każdy plik używający naszej klasy potrzebuje aliasu `using`. Nie jest to groźne: brak aliasu daje głośny błąd kompilacji CS0104, a nie ciche złe powiązanie. To jednak koszt przy każdym nowym użyciu, a S-06 prawdopodobnie doda kolejne. Nazwa `CrossLibrarySessionOptions` pasowałaby też lepiej do sąsiednich `ArticleOptions` i `GenerationOptions`.
- **Fix**: Zmienić nazwę na `CrossLibrarySessionOptions`, usunąć oba aliasy i notkę w CLAUDE.md. Najlepiej przed S-06.
- **Decision**: FIXED — klasa przemianowana na `CrossLibrarySessionOptions` (`Sessions/CrossLibrarySessionOptions.cs`), aliasy w `Program.cs` i `Api/TestSessionEndpoints.cs` usunięte, notka w CLAUDE.md skrócona

### F3 — Pula ładuje wszystkie id pytań przy każdym starcie

- **Severity**: 💡 OBSERVATION
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Api/TestSessionEndpoints.cs:166-173
- **Detail**: Każdy start nowej sesji wczytuje do pamięci wszystkie kwalifikujące się id pytań i losuje je w C#. Plan świadomie to przyjął w „Performance Considerations”. Przy skali jednego użytkownika to dziesiątki do setek wierszy. Obciążenie rośnie liniowo z biblioteką, a S-06 będzie dodatkowo czytać historię odpowiedzi po tym samym zbiorze.
- **Fix**: Nic teraz. Przy S-06 zdecydować, czy dobór zejdzie do SQL, czy zostanie w pamięci z jednym zapytaniem agregującym historię.
  - Strength: Nie przepisujemy kodu, który S-06 i tak zmieni.
  - Tradeoff: Decyzja przechodzi na plan S-06.
  - Confidence: HIGH — skala MVP to jeden użytkownik, a dzienny limit to 20 artykułów po maks. 10 pytań.
  - Blind spot: Nie mierzyliśmy czasu przy setkach artykułów.
- **Decision**: ACCEPTED — świadomie przyjęte w planie; notka w bloku S-06 roadmapy, plan S-06 rozstrzyga dobór w SQL vs w pamięci

### F4 — Tworzenie sesji powiela blok z `StartAsync`

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: Api/TestSessionEndpoints.cs:196-237 vs 105-144
- **Detail**: Encja, pętla zamrożonych pytań, `SaveChanges`, obsługa naruszenia indeksu unikalnego i ponowny odczyt to prawie dosłowna kopia startu testu artykułu. Różnią się tylko nazwą indeksu i zapytaniem o otwarty test. Dziś to akceptowalne i zgodne z planem („wzorzec 1:1”).
- **Fix**: Wydzielić wspólny helper tworzenia testu, jeśli S-06 albo S-07 znów dotknie tego kodu. Teraz nic.
- **Decision**: ACCEPTED — bez zmian; wspólny helper tworzenia testu przy kolejnej zmianie tego kodu (S-06/S-07)

### F5 — `isSessionShortage` sprawdza tylko jedno z czterech pól

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/tests/tests.ts (`isSessionShortage`)
- **Detail**: Funkcja sprawdza tylko, czy `missingQuestions` jest liczbą. Pozostałe trzy liczniki są używane bez sprawdzenia. Gdyby kontrakt API się rozjechał, komunikat pokazałby „undefined”. Nie grozi to awarią ani wstrzyknięciem, bo Angular escapuje interpolację, a treść pochodzi z naszego własnego API.
- **Fix**: Sprawdzać w `isSessionShortage` typ wszystkich czterech pól.
- **Decision**: FIXED — `isSessionShortage` wymaga wszystkich czterech liczników; nowy spec „a 409 with only some of the counters” (czerwony na starym warunku)
