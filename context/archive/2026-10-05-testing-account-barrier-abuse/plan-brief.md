# Bariera kont i nadużycia — brief planu

> Full plan: `context/changes/testing-account-barrier-abuse/plan.md`
> Research: `context/changes/testing-account-barrier-abuse/research.md`

## What & Why

Faza 3 planu testów ma udowodnić dwie rzeczy:

- żadne konto nie czyta ani nie zmienia cudzych danych przez znane id (#5, guardrail PRD i FR-003 przy otwartej rejestracji);
- dziennego limitu 20 generowań nie da się obejść ponowieniami ani równoległymi żądaniami (#7, koszt u dostawcy modelu).

Research pokazał, że bariera trzyma, ale nowa trasa nie byłaby wykryta. Limit natomiast przecieka przy równoległych żądaniach.

## Starting Point

- Istniejące testy dwóch kont pokrywają 6 z 7 wejść z id, z ponownym odczytem bazy przy zapisach. Nic nie wylicza zarejestrowanych tras.
- Limit to COUNT, a potem INSERT, bez transakcji ani blokady (`Api/ArticleEndpoints.cs:101,125`, `:278,298`). N równoległych żądań przy L−1 daje do L+N−1 przyjętych. Testy limitu są wyłącznie sekwencyjne.

## Desired End State

- Dodanie trasy `/api` bez wpisu w rejestrze wywraca `dotnet test`.
- Każda trasa z `{id}` jest sondowana: konto B z id konta A dostaje 404, a wiersze A się nie zmieniają.
- Równoległe żądania jednego konta przy L−1 dają dokładnie 1 przyjęte, a resztę 429. Seria od zera daje dokładnie L.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Wyścig limitu | Naprawić w tej zmianie | Cel fazy to szczelny limit, a test równoległy bez poprawki byłby tylko znaną luką | Plan |
| Mechanizm | `pg_advisory_xact_lock` na konto w transakcji, przed COUNT | Deterministyczne (przegrany czeka i dostaje 429), bez ponawiania i bez dotykania tabel | Plan |
| Surowy SQL blokady | Znacznik `// barrier-exception:` | `BarrierGuardTests` wymaga uzasadnienia; blokada nie czyta ani nie zapisuje danych konta | Research |
| Wykrywanie nowej trasy | Rejestr z `EndpointDataSource` + generyczna sonda dla tras z `{id}` | Wpis musi coś dowodzić, nie tylko deklarować | Plan |
| Cudzy `questionId` w ciele | Oczekiwane 400, nie 404 | Ta sama odpowiedź co dla nieistniejącego pytania, więc nic nie wycieka | Research |
| Trasy auth | Rodzaje `Anonymous`/`CallerOnly`, bez sondy | Nie przyjmują id zasobu; limit per IP to F-01 | Research |
| Asercje testu równoległego | Dokładne liczby | Po poprawce zachowanie jest deterministyczne, przed nią dokładność daje czerwień | Plan |

## Scope

**In scope:**

- `ApiRouteRegistryTests` (rejestr, sonda, G1, G3, G4);
- `DailyLimitConcurrencyTests` (dodania, ponowienia, ruch mieszany, seria od zera);
- blokada w `CreateAsync`/`RetryAsync`;
- przeniesienie `SeedRequestsAsync` do `ApiFactory`;
- `test-plan.md`, `CLAUDE.md`, `lessons.md`.

**Out of scope:**

- limit wielu kont i per IP (F-01);
- testy dwóch kont dla auth;
- granica 24 h i sztuczny `TimeProvider`;
- migracje;
- liczenie automatycznych ponowień workera.

## Architecture / Approach

**#5:** test pobiera z hosta `ApiFactory` trasy `/api` i porównuje je z rejestrem `(metoda, wzorzec, rodzaj)`. Dla rodzaju `ForeignIdNotFound` teoria xUnit:

1. przygotowuje zasób A w stanie, w którym właściciel coś by zmienił;
2. robi migawkę wierszy A;
3. woła trasę jako B;
4. sprawdza 404, migawkę bez zmian i brak wierszy B.

**#7:** ścieżka limitu to BEGIN → blokada advisory (klucz: stała klasa + `hashtext(account_id)`) → COUNT → zapis → COMMIT. Gałęzie 429 i 409 kończą się rollbackiem, który zwalnia blokadę.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Rejestr tras i sonda | Detektor nowej trasy + sonda 404/migawka + G1, G3, G4 | Przygotowanie zasobu per rodzaj trasy może się rozrosnąć |
| 2. Testy równoległe (czerwone) | 4 scenariusze z dokładnymi liczbami, czerwone na obecnym kodzie | Wyścig może się nie odtworzyć w danym przebiegu (wtedy większe N) |
| 3. Serializacja limitu | Transakcja + `pg_advisory_xact_lock` w `CreateAsync`/`RetryAsync` | Blokada wzięta w złym miejscu (po COUNT) nie naprawia niczego |
| 4. Dokumentacja | Wzorce w §6, reguły w `CLAUDE.md`, lekcja | — |

**Prerequisites:** Docker uruchomiony (Testcontainers, `postgres:18`).
**Estimated effort:** ~2 sesje, 4 fazy.

## Open Risks & Assumptions

- Czerwony stan fazy 2 zależy od przeplotu: N = 10 ze wspólną bramką startową powinno go dać, ale trzeba go zaobserwować przed poprawką.
- Zakładam, że `RoutePattern.RawText` grupy z `MapPost("")` to `/api/articles`; rejestr potwierdza to pierwszym uruchomieniem.
- Limit per konto nie chroni przed wieloma kontami. To świadomie zostaje w F-01.

## Success Criteria (Summary)

- Nowy endpoint bez sklasyfikowanego testu dwóch kont nie przejdzie `dotnet test`.
- Żadne cudze id w ścieżce nie daje innego wyniku niż 404 i nie zmienia wierszy właściciela.
- Równoległe żądania nie dają więcej niż L generowań w oknie 24 h.
