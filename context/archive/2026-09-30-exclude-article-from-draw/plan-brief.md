# Wyłączenie artykułu z losowania — Plan Brief

> Full plan: `context/changes/exclude-article-from-draw/plan.md`

## What & Why

Użytkownik wyłącza artykuł z losowania pytań do sesji przekrojowej i może go przywrócić (FR-006, roadmap S-07). PRD zastąpiło tym trwałe usuwanie: wyłączenie jest tańsze, odwracalne i nie kasuje historii odpowiedzi, która zasila dobór pytań (FR-011).

## Starting Point

Pula sesji to jedno zapytanie w `SessionPool.LoadAsync`: pytania artykułów `Ready` z ukończonym testem post-add. Licznik `articlesAwaitingFirstTest` w 409 ma ten sam predykat. Artykuł nie ma pola wyłączenia, a frontend nie ma żadnego przełącznika. Otwarta sesja ma pytania zamrożone i wznawia się przed sprawdzeniem puli (decyzja z S-05).

## Desired End State

Na liście i na `/articles/:id` artykuł `Ready` ma przycisk „Exclude from sessions” / „Include in sessions”. Wyłączony wiersz zostaje na swoim miejscu z etykietą „Excluded from sessions”. Nowa sesja nie losuje jego pytań. Gdy puli brakuje pytań, komunikat podpowiada przywrócenie wyłączonych artykułów. Po przywróceniu pytania wracają z całą historią, a sesja rozpoczęta przed wyłączeniem daje się dokończyć.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Dozwolone stany | Tylko `Ready`; inne → 409 | Zapis do artykułu w `Generating` sprawia przez `xmin`, że worker porzuca zadanie, a `Ready` jest stanem końcowym. | Plan |
| Test pojedynczego wyłączonego artykułu | Dozwolony; odpowiedzi liczą się do historii | Wyłączenie dotyczy tylko losowania, a historia po przywróceniu jest aktualna. | Plan |
| Komunikat 409 | `articlesAwaitingFirstTest` pomija wyłączone; nowe pole `excludedArticles` i podpowiedź | Użytkownik widzi, dlaczego puli brakuje pytań, i może to cofnąć. | Plan |
| Miejsce przełącznika | Lista i szczegóły artykułu | FR-005 wiąże listę z wyłączaniem, a szczegóły pokazują stan wprost. | Plan |
| Wygląd na liście | Na miejscu, z etykietą | Bez zmian kolejności i zapytania listy (S-04 wykluczyło sortowanie i filtry). | Plan |
| Otwarta sesja | Dokańczana bez zmian | Pytania są zamrożone, a wznowienie wyprzedza sprawdzenie puli. | Archiwum S-05 |
| Model danych | `excluded_from_draw_at timestamptz null`; w API `excluded: boolean` | Data kosztuje tyle co bool i zostawia ślad; klient potrzebuje tylko stanu. | Plan |
| API | Idempotentny `PUT /api/articles/{id}/exclusion` `{ excluded }` → 204/400/404/409 | Pożądany stan zamiast przełączania; powtórzenie nie przesuwa daty. | Plan |

## Scope

**In scope:**
- kolumna i migracja `AddArticleDrawExclusion`, warunek w puli, liczniki 409;
- endpoint przełącznika, pole `excluded` w liście i szczegółach, `rewise.http`;
- przełącznik i etykieta w UI (lista, szczegóły), podpowiedź w komunikacie niedoboru;
- testy integracyjne (pula, sesja, endpoint, izolacja, migracja) i specy Vitest;
- aktualizacja „Repository state” w CLAUDE.md.

**Out of scope:**
- trwałe usuwanie;
- wyłączanie w stanach innych niż `Ready`;
- wyłączanie pojedynczych pytań;
- blokada testu pojedynczego artykułu i osobny znacznik odpowiedzi z okresu wyłączenia;
- usuwanie pytań z otwartej sesji;
- sortowanie, filtry i osobna sekcja wyłączonych;
- data wyłączenia w UI.

## Architecture / Approach

Wyłączenie to nullowalna data na `Article`. `SessionPool` dokłada warunek `ExcludedFromDrawAt == null`, więc próg, losowanie i `availableQuestions` zmieniają się same. Zapytania historii odpowiedzi zostają nietknięte. `PUT …/exclusion` idzie wzorcem `RetryAsync`: filtrowany `DbSet`, śledzony zapis przez `SaveChanges` (bariera kont, bez `ExecuteUpdate`), konflikt `xmin` → 409. Frontend dokłada metodę `Articles.setExcluded` i czystą funkcję `exclusionFailure`. Akcja w wierszu działa jak „Start test”, a na ekranie artykułu jak „Try again”.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Model wyłączenia i pula | Kolumna, warunek puli, `excludedArticles` w 409; testy przez seed | Rozjazd predykatu puli i licznika `articlesAwaitingFirstTest` |
| 2. Endpoint i pola odpowiedzi | `PUT …/exclusion`, `excluded` w liście/szczegółach, `rewise.http` | Zapis z pominięciem bariery kont (pilnuje `BarrierGuardTests`) |
| 3. Frontend i dokumentacja | Przełącznik na liście i ekranie artykułu, podpowiedź pod „Start session”, CLAUDE.md | Rozszerzenie wymaganych pól `isSessionShortage` |

**Prerequisites:** Docker (Postgres z Compose i Testcontainers), `dotnet ef` przez `dotnet tool restore`, `npm install` w `web/`. Zależności S-04 i S-05 są zrobione.
**Estimated effort:** ~2–3 sesje w 3 fazach.

## Open Risks & Assumptions

- Zakładamy, że `Ready` pozostaje stanem końcowym. Gdyby kiedyś doszło ponowne generowanie z `Ready`, przełącznik zderzy się z workerem przez `xmin` i trzeba będzie wrócić do tej decyzji.
- Historia testów pojedynczego wyłączonego artykułu dalej rośnie. Po przywróceniu dobór widzi ją jak każdą inną (przyjęte świadomie).

## Success Criteria (Summary)

- Wyłączony artykuł nie dostarcza pytań do nowej sesji, a po przywróceniu wraca z pełną historią.
- Komunikat o niedoborze puli wskazuje wyłączone artykuły jako przyczynę, którą można cofnąć.
- Żaden wiersz nie jest kasowany, a cudzy artykuł jest dla przełącznika nieosiągalny (404).
