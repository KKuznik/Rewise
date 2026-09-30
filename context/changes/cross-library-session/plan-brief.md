# Sesja przekrojowa jednym przyciskiem — Plan Brief

> Full plan: `context/changes/cross-library-session/plan.md`

## What & Why

S-05 z roadmapy: użytkownik jednym przyciskiem uruchamia sesję 10 pytań z całej biblioteki (FR-009), a po jej zakończeniu widzi liczbę odpowiedzi poprawnych i błędnych (FR-010). To kroki 5 i 7 minimalnego przepływu z PRD i podstawa kryterium głównego (regularne powroty). Dobór jest na razie losowy, a regułę z historii odpowiedzi dołoży S-06.

## Starting Point

Model testu z S-03 już przewiduje sesję: `TestSession.ArticleId` może być `null`, odpowiedzi kopiują `is_post_add` z testu, a przebieg i ocena (`/api/tests/{id}`) nie zakładają artykułu. Brakuje startu sesji, ochrony przed drugą otwartą sesją konta (indeksy unikalne stoją na `article_id`) i przycisku w bibliotece.

## Desired End State

W bibliotece jest „Start session” albo, gdy sesja jest przerwana, „Continue session”. Przy puli ≥ 10 pytań powstaje sesja 10 różnych pytań w losowej kolejności. Przy mniejszej puli zostaje komunikat „you have 4 (6 missing)”, z podpowiedzią, ile artykułów czeka na pierwszy test. Sesja przebiega jak test artykułu, a ekran końca pokazuje „X correct, Y incorrect”. Wszystkie odpowiedzi sesji mają `is_post_add = false`.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Wielkość sesji i próg | 10 pytań, próg = 10, `Sessions:QuestionCount` | „Stała liczba pytań” z PRD dosłownie; 10 to ok. 2 artykuły, więc sesja nie jest przetasowanym testem jednego artykułu. |
| Pula pytań | Artykuły `Ready` z **ukończonym** testem po dodaniu | Świeżo wklejony artykuł nie wnosi do historii S-06 odpowiedzi z pamięci krótkotrwałej oznaczonych jako `is_post_add = false`. |
| Otwarta sesja | Najwyżej jedna na konto, klik wznawia; indeks częściowy w bazie | Ten sam model co test artykułu; wyścig dwóch kart rozstrzyga baza, a porzucone sesje się nie mnożą. |
| Losowanie | Jednostajnie z całej puli, bez zwracania, za `ISessionQuestionSelector` | Roadmapa zakłada losowość w S-05; S-06 podmienia tylko implementację. |
| Komunikat o brakach | Po kliknięciu, z 409 startu (`required/available/missing/articlesAwaitingFirstTest`) | Jedno źródło prawdy o puli, bez endpointu liczącego pulę. |
| Zakres UI | „Start/Continue session”; wynik tylko na ekranie końca | Minimum dla FR-009/FR-010; historia sesji to temat po S-06. |
| Flaga post-add sesji | Zawsze `false`, dodatkowo CHECK w bazie | Sesja bez artykułu nie może udawać testu po dodaniu. |

## Scope

**In scope:**
- `POST /api/sessions` (201/200/409) i `GET /api/sessions/open` (200/204)
- `SessionOptions`, `ISessionQuestionSelector` + implementacja losowa
- Migracja `AddCrossLibrarySessions`: indeks jednej otwartej sesji na konto i CHECK `article_id IS NOT NULL OR NOT is_post_add`
- Testy integracyjne (pula, próg, wznowienie, wyścig, izolacja, `is_post_add`) i jednostkowe selektora
- Biblioteka: przycisk i komunikat; nagłówek „Cross-library session” na `/tests/:id`
- `rewise.http`, CLAUDE.md, otwarte pytania w roadmapie

**Out of scope:** dobór z historii (S-06), wyłączanie artykułu z losowania (S-07), porzucanie i przelosowanie sesji, wynik ostatniej sesji i historia sesji w bibliotece, lista błędnych pytań, równy rozkład po artykułach, zmiany w testach artykułów.

## Architecture / Approach

Sesja to zwykły `TestSession` z `ArticleId = null` i `IsPostAdd = false`. Endpoint startu najpierw zwraca otwartą sesję konta. Jeśli jej nie ma, liczy pulę przez filtrowane `DbSet`-y, przy braku zwraca 409 z licznikami, a w przeciwnym razie prosi selektor o 10 id i zapisuje sesję z pytaniami na pozycjach 1..10 w jednym `SaveChanges`. Wyścig rozstrzyga indeks częściowy. Odpowiedzi, ocena, wznowienie i wynik idą istniejącymi `/api/tests/{id}` i istniejącym ekranem `/tests/:id`.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. API i baza | Start/wznowienie sesji, 409 z licznikami, migracja z indeksem i CHECK, testy | Pomyłka w regule puli nie rzuca błędu, tylko po cichu psuje sygnał dla S-06, więc potrzebne są nazwane testy |
| 2. Frontend i dokumentacja | Przycisk „Start/Continue session”, komunikat o brakach, nagłówek sesji, dokumentacja | Komunikat musi czytać rozszerzenia `ProblemDetails`, a nie tylko status |

**Prerequisites:** S-03 i S-04 zamknięte (są), Docker dla Testcontainers, lokalna baza po `dotnet ef database update`.
**Estimated effort:** ~2 sesje, po jednej na fazę.

## Open Risks & Assumptions

- Test po dodaniu staje się bramą do sesji. Artykuł, którego użytkownik nigdy nie przetestuje, nigdy nie trafi do sesji. Komunikat 409 mówi o tym wprost.
- Generator `Sample` zwraca te same 5 treści pytań dla każdego artykułu, więc w ręcznym teście sesja pokaże powtarzające się treści. To osobne wiersze pytań, a nie błąd losowania.
- Brak historyjki Given/When/Then dla sesji (otwarte pytanie 8) — ten plan przyjmuje kryteria z FR-009/FR-010 i nie uzupełnia PRD.

## Success Criteria (Summary)

- Użytkownik z co najmniej 2 przetestowanymi artykułami jednym kliknięciem przechodzi sesję 10 pytań i widzi wynik.
- Przy za małej bibliotece dostaje konkretną liczbę brakujących pytań i wskazówkę, co zrobić.
- Odpowiedzi z sesji są w bazie z `is_post_add = false`, a żadne konto nie dotyka sesji ani pytań innego.
