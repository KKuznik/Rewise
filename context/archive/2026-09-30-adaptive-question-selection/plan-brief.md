# Dobór pytań według historii odpowiedzi — Plan Brief

> Full plan: `context/changes/adaptive-question-selection/plan.md`

## What & Why

S-06 z roadmapy (FR-011): sesja przekrojowa przestaje losować jednostajnie i dobiera pytania z historii odpowiedzi — częściej te, na które użytkownik odpowiadał błędnie i które dawno nie padły, uzupełnione próbką opanowanych, żeby nic nie wypadło z obiegu. To rdzeń logiki biznesowej PRD i warunek kryterium głównego (malejący odsetek błędów na powtarzanych pytaniach).

## Starting Point

S-05 zostawiło punkt podmiany: `ISessionQuestionSelector` z losową implementacją, wołany przez `POST /api/sessions` z pulą jako samymi id (pytania artykułów `Ready` z ukończonym testem post-add). Tabela `answers` ma już `is_correct`, `is_post_add`, `answered_at` i pasujący indeks; brak zmian schematu.

## Desired End State

Przy wystarczającej puli sesja ma 7 pytań słabszych i 3 opanowane, w losowej kolejności. Błędna odpowiedź w sesji lub w teście artykułu (nie post-add) sprawia, że pytanie wraca częściej; dawno niezadane wraca częściej niż świeże; błędy w teście post-add niczego nie zmieniają. UI i API bez zmian.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Słabsze vs opanowane | Słabsze, gdy ostatnia liczona odpowiedź błędna **albo** ≥ 50% błędów (albo brak historii) | Pytanie wychodzi z grupy po poprawnej odpowiedzi, chyba że historia jest przeważnie zła — grupa nie rośnie bez końca. |
| Pytanie bez liczonej historii | Słabsze, odsetek 0,5, czynnik czasu 1 (waga 0,6) | Nowy materiał szybko zbiera sygnał, ale nie wypiera realnych błędów; wynik post-add pominięty. |
| Proporcja | 7 słabszych / 3 opanowane, `Sessions:WeakQuestionShare` = 0,7 | Wyraźny nacisk na błędy, a 3 opanowane w każdej sesji trzymają obietnicę „całości”. |
| „Ostatnie zadanie” | `answered_at` ostatniej odpowiedzi z `is_post_add = false` | Jedno źródło z tym samym filtrem co odsetek błędów; pojawienie się bez odpowiedzi się nie liczy. |
| Wagi słabszych | Losowanie ważone bez zwracania, (odsetek + 0,1) × (1 + min(d, 30) / 7) | „Większa szansa” dosłownie z PRD; oba sygnały się wzmacniają, każda waga > 0. |
| Wagi opanowanych | 1 + min(d, 30) / 7 | Najdłużej niezadane wracają pierwsze — „nigdy nie znika z puli”. |
| Braki w grupie | Druga grupa dopełnia; wynik tasowany | Sesja zawsze ma 10 pytań (próg), a słabsze nie idą zawsze na początku. |
| SQL vs pamięć | Historia jednym zapytaniem EF (`SessionPool`), dobór w pamięci jako czysta funkcja | Filtr post-add w jednym miejscu, reguła testowalna z ziarnem `Random` i stałym zegarem. |

## Scope

**In scope:** nowy kontrakt selektora z kandydatami (`SessionCandidate`), `SessionQuestionWeights`, `WeightedSessionQuestionSelector`, opcja `WeakQuestionShare`, `SessionPool.LoadAsync` w miejsce zapytania o pulę, helper historii w testach, testy jednostkowe i integracyjne, CLAUDE.md, roadmapa, otwarte pytanie 2 w PRD.

**Out of scope:** zmiany UI/API/schematu, wyłączanie artykułu z losowania (S-07), liczenie pojawień bez odpowiedzi, konfigurowanie stałych wzoru, równoważenie po artykułach, problem skali (otwarte pytanie 7), testy pojedynczego artykułu.

## Architecture / Approach

`POST /api/sessions` → `SessionPool.LoadAsync(db)` (ten sam predykat puli; skorelowane podzapytania po `Answers` z `!IsPostAdd`: liczba, błędne, ostatni czas, czy ostatnia błędna) → próg z liczności → `WeightedSessionQuestionSelector.Select(candidates, 10)` (klasyfikacja → miejsca 7/3 → klucze Efraimidisa–Spirakisa `ln(u)/w` w każdej grupie → dopełnienie → tasowanie) → zapis pozycji jak dotąd. Wszystko przez filtrowane `DbSet`y, bez obejść bariery FR-003.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Reguła doboru | Kontrakt, wagi, selektor ważony, opcja, testy jednostkowe; endpoint na nowym kontrakcie z zerową historią (zachowanie jednostajne jak dziś) | Testy rozkładu zbyt kruche — ziarno `Random` i duża liczba prób |
| 2. Pula z historią i podpięcie | `SessionPool` z filtrem post-add, podpięcie w endpoincie, testy integracyjne, dokumentacja | Pominięty filtr post-add nie rzuca błędu — pilnuje go deterministyczny test 7 słabszych |

**Prerequisites:** S-05 zakończone (jest); Docker dla testów (Testcontainers).
**Estimated effort:** ~1–2 sesje w 2 fazach.

## Open Risks & Assumptions

- Stałe wzoru (0,1, 30 dni, 7 dni, próg 50%) są wyborem wstępnym, bez danych z użycia; zmiana wymaga kodu, nie konfiguracji.
- Na starcie (wszystko bez historii) sesja jest praktycznie losowa — okres rozgrzewania przyjęty w PRD.
- Pytanie z porzuconej sesji może wrócić od razu, bo liczy się tylko odpowiedź.

## Success Criteria (Summary)

- Pytania, na które użytkownik odpowiedział błędnie, wracają w kolejnych sesjach częściej niż opanowane, a opanowane nadal się pojawiają.
- Błędy w teście tuż po dodaniu artykułu nie wpływają na dobór.
- Start, wznowienie i wynik sesji działają jak przed zmianą.
