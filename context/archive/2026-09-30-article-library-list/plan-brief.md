# Lista artykułów i test do wybranego — Plan Brief

> Full plan: `context/changes/article-library-list/plan.md`

## What & Why

S-04 z roadmapy: użytkownik przegląda listę swoich artykułów (FR-005) i uruchamia test do wybranego artykułu (FR-008) — z listy albo z ekranu artykułu. To pierwszy test, którego odpowiedzi (`is_post_add = false`) zasilają historię dla przyszłego doboru pytań (S-06); bez niego po teście post-add nie da się już ćwiczyć artykułu z UI.

## Starting Point

Backend testu jest gotowy od S-03: `POST /api/articles/{id}/tests` wznawia otwarty test albo tworzy nowy, a tylko pierwszy test artykułu jest post-add. Lista w bibliotece pokazuje tylko tytuł i status; ekran artykułu po ukończonym teście post-add pokazuje sam wynik, bez żadnej akcji, a API szczegółów nie wie o testach innych niż post-add.

## Desired End State

Każdy gotowy artykuł na liście ma liczbę pytań, ostatni wynik (albo „Not tested yet”) i akcję „Start test” / „Continue test”. Ekran artykułu pokazuje wynik post-add, ostatni test powtórkowy, licznik ukończonych testów i zawsze pozwala uruchomić albo wznowić test. Odpowiedzi z testów po post-add trafiają do bazy z `is_post_add = false`.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Gdzie start testu | Lista **i** ekran artykułu | Outcome S-04 mówi „z listy”, a ekran artykułu nie może zostać ślepą uliczką po teście post-add. |
| Co pokazuje lista | Liczba pytań + ostatni wynik | Pozwala wybrać artykuł do powtórki bez wchodzenia w każdy. |
| „Ostatni wynik” na liście | Najpóźniej ukończony test dowolnego rodzaju, z dopiskiem „post-add”; remis → większe `id` | Po samym teście post-add lista i tak ma coś do pokazania, a dopisek nie myli go z powtórką. |
| Ekran artykułu | Wynik post-add + „Last test” (tylko nie-post-add) + „Completed tests: N” (łącznie z post-add) | Widać postęp względem pamięci krótkotrwałej bez nowego widoku historii. |
| Niedokończony test | „Continue test” — link do otwartego testu, bez POST | Zgodne z backendem (jeden otwarty test na artykuł, zawsze wznawiany); bez stanu „porzucony” i migracji. |
| Model danych | Bez migracji, bez nowych endpointów; tylko pola dopisane do dwóch DTO odczytu | Reguły `is_post_add` i bariera już działają; nie ma czego zmieniać w zapisie. |

## Scope

**In scope:**
- Nowe pola `GET /api/articles` (`questionCount`, `openTestId`, `lastCompletedTest`) i `GET /api/articles/{id}` (`openTestId`, `lastTest`, `completedTestCount`) z testami integracyjnymi i izolacji
- Wiersz biblioteki z podsumowaniem i akcją testu; ekran artykułu z akcją po teście post-add
- Wspólna obsługa błędów startu testu, specy Vitest, `rewise.http`, CLAUDE.md

**Out of scope:**
- Wyłączanie z losowania (S-07), sesja przekrojowa i dobór (S-05/S-06)
- Pełna historia testów, porzucanie otwartego testu, sortowanie/filtrowanie listy
- `paramMap` na ekranie artykułu (F9) — brak nawigacji artykuł → artykuł
- Nowe indeksy i migracje

## Architecture / Approach

Liczniki i „ostatni test” liczone w projekcji EF przez przefiltrowane `DbSet`-y (bariera FR-003 bez wyjątków), wg jednej definicji: ukończony = `completed_at IS NOT NULL`, ostatni = max `completed_at`, remis → `id`. Frontend: typy w `Articles`, funkcja mapująca błędy startu w `tests.ts`, używana przez `Library` i `Article`; otwarty test → link, brak → przycisk wołający istniejący POST.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. API — podsumowanie testów | Nowe pola listy i szczegółów + testy (kolejność, remis, post-add, izolacja) | Pomylenie zakresu post-add między listą (wliczony) a „Last test” w szczegółach (wykluczony) |
| 2. Frontend i dokumentacja | Akcja testu i podsumowanie w bibliotece i na ekranie artykułu, specy, docs | Stan przycisku per wiersz na liście (blokada i błąd tylko w swoim wierszu) |

**Prerequisites:** S-03 zarchiwizowane (jest); Docker dla Testcontainers; generator `Sample` do testu ręcznego.
**Estimated effort:** ~1–2 sesje w 2 fazach.

## Open Risks & Assumptions

- Podzapytania per wiersz listy wystarczą przy skali jednego użytkownika; przy spowolnieniu pierwszy krok to indeks `test_sessions(article_id, completed_at)`.
- Zakładamy, że artykuł `Ready` nie wraca do innego statusu (retry tylko z `Failed`); kontrakt i tak liczy `questionCount` tylko przy `Ready`.

## Success Criteria (Summary)

- Z biblioteki jednym kliknięciem uruchamiam albo wznawiam test gotowego artykułu i widzę, kiedy i jak poszedł ostatni.
- Po teście post-add mogę ćwiczyć artykuł dalej, a te odpowiedzi zapisują się jako zasilające dobór (`is_post_add = false`).
- Żadne konto nie widzi liczników ani testów innego konta.
