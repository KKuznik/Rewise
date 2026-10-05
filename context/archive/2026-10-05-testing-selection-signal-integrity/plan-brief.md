# Integralność sygnału doboru (test-plan, faza 2) — Plan Brief

> Full plan: `context/changes/testing-selection-signal-integrity/plan.md`
> Research: `context/changes/testing-selection-signal-integrity/research.md`

## What & Why

Faza 2 planu testów udowadnia testami integracyjnymi dwie rzeczy. Po pierwsze, odpowiedzi z testu post-add nie zasilają doboru pytań (FR-011), a flagę post-add ustawia wyłącznie serwer: pierwszy test artykułu jest post-add, kolejny i sesja nigdy (ryzyko #2). Po drugie, żadna odpowiedź z pytaniem nie niesie poprawnej opcji przed udzieleniem odpowiedzi (ryzyko #6). Oba błędy psują po cichu ten sam sygnał, na którym stoi miesiąc używania produktu.

## Starting Point

Kod produkcyjny jest poprawny. Jedno zapytanie (`SessionPool.LoadAsync`) filtruje `!IsPostAdd`, a jedna funkcja (`LoadStateAsync`) buduje wszystkie payloady z pytaniami. Istniejące testy mają luki. Nikt nie wysyła flagi w żądaniu. Testy historii działają na wierszach seedowanych z flagą. Test end-to-end ma wyrocznię z podziału 7/3 selektora. Trzy z pięciu ścieżek z pytaniami nie mają kontroli klucza, a pozostałe sprawdzają jedną nazwę pola.

## Desired End State

Jeden helper allowlisty kształtu pilnuje wszystkich pięciu ścieżek z pytaniami. Testy przez prawdziwe HTTP pokazują dwie rzeczy:
- flaga z żądania niczego nie zmienia;
- pytanie z odpowiedziami tylko post-add jest dla selektora nieodróżnialne od pytania bez odpowiedzi.

Każdy nowy test pada pod wskazaną mutacją kodu, a `test-plan.md` ma wypełnione §6.3.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Warstwa testów | Integracja (Testcontainers, granica HTTP) | Oba ryzyka wymagają prawdziwych filtrów bazy i serializera JSON. | Research |
| Wyrocznia #2 | Niezmienniczość stanów przez selektor nagrywający | Reguła PRD jako porównanie, bez arytmetyki wag i podziału miejsc. | Research |
| Wyrocznia #6 | Allowlista kluczy całego payloadu | Łapie każdą nową nazwę, denylista nie. | Research |
| Ograniczenie w bazie dla równości flag | Nie — tylko testy, kontynuacja odnotowana | Migracja jest poza zakresem fazy testowej. | Plan |
| Test 7 + 3 | Zostaje, nowy go uzupełnia | Jedyny test filtra przez prawdziwy selektor. | Plan |
| Stare sprawdzenia po nazwie pola | Przepięte na wspólny helper | Jedna definicja „brak klucza” w testach. | Plan |
| `test-plan.md` | Korekta #6 w §2, §6.3, nota §6.7 w fazie 3 | Plan testów zgodny z kodem i z wzorcem dla kolejnych faz. | Plan |

## Scope

**In scope:**
- `AnswerKeyShape` + `AnswerKeyExposureTests` dla pięciu ścieżek: start i wznowienie testu artykułu, start i wznowienie sesji, GET testu/sesji.
- `SelectionSignalIntegrityTests`: flaga w żądaniu na 3 wejściach; niezmienniczość wejścia doboru; liczenie odpowiedzi z kolejnego testu i sesji.
- Helper `ApiFactory.CreateCallerAsync(host)`.
- Mutacje M1–M5 jako dowód skuteczności.
- Aktualizacja `test-plan.md`.

**Out of scope:** migracja i ograniczenie w bazie; fikstury kontraktu dla testu/sesji; zmiany w `ArticleEndpointsTests`; kod produkcyjny; e2e; pozycyjny wyciek klucza.

## Architecture / Approach

Dla #6 testy czytają surowy JSON (nigdy typowane DTO) i przepuszczają go przez allowlistę: korzeń, pytanie, `answer` niepuste dokładnie dla pytań z odpowiedzią. Dla #2 test podmienia `ISessionQuestionSelector` przez `ConfigureTestServices` na nagrywający i porównuje kandydatów. Pierwszy krok: post-add X w całości błędny i post-add Y w całości poprawny dają kandydatów równych sobie i równych „nigdy nie odpowiadanemu”. Drugi krok: po sesji i drugim teście liczniki równają się liczbie wysłanych odpowiedzi spoza post-add.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Kształt bez klucza (#6) | Helper allowlisty + testy pięciu ścieżek, przepięte 2 stare testy, mutacje M1–M2 | Allowlista pęka przy każdym nowym polu (celowo) |
| 2. Integralność sygnału (#2) | Testy flagi z żądania i niezmienniczości wejścia doboru, mutacje M3–M5 | Token musi pochodzić z hosta z podmienionym selektorem; wznowienie sesji omija selektor |
| 3. Aktualizacja planu testów | §2 #6, §6.3, §6.7 w `test-plan.md` | Rozjazd opisu z faktycznymi testami |

**Prerequisites:** Docker uruchomiony (Testcontainers, `postgres:18`), .NET 8 SDK.
**Estimated effort:** ~1–2 sesje w 3 fazach.

## Open Risks & Assumptions

- Zakładam domyślne zachowanie System.Text.Json (nadmiarowe pola pomijane). Gdyby ktoś włączył `UnmappedMemberHandling.Disallow`, testy flagi dostaną 400 i trzeba je będzie przepisać.
- Równość `answers.is_post_add` z flagą testu pilnuje tylko kod i test, nie baza (świadomie odłożone).

## Success Criteria (Summary)

- Pięć ścieżek z pytaniami przechodzi allowlistę przed odpowiedzią i po częściowej odpowiedzi; mutacje M1–M2 dają czerwone testy.
- Flaga z żądania nie zmienia zapisanych flag; odpowiedzi post-add nie zmieniają wejścia selektora; mutacje M3–M5 dają czerwone testy.
- `test-plan.md` §6.3 opisuje wzorzec, a §2 #6 ma poprawione źródło.
