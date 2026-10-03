# Kontrakt frontend↔API i macierz stanów biblioteki — Plan Brief

> Full plan: `context/changes/testing-api-contract-library/plan.md`
> Research: `context/changes/testing-api-contract-library/research.md`

## What & Why

Faza 1 planu testów obejmuje dwa ryzyka:

- **#1:** frontend i API rozjeżdżają się w kształcie odpowiedzi, a ekran po cichu przestaje pokazywać stan;
- **#3:** wiersz biblioteki pokazuje złą akcję albo komunikat w złym miejscu.

Dziś każda strona granicy testuje się wobec własnego obrazu drugiej. Zmiana nazwy pola w C# nie wywraca żadnego testu frontendu.

## Starting Point

- **Frontend.** Ręczne interfejsy TS w `articles.ts` i `tests.ts`. Spece z literałami z lokalnych fabryk (`HttpTestingController.flush`). Brak fikstur.
- **Backend.** Testy czytają JSON przez `GetProperty` albo prywatne rekordy, nie przez produkcyjne DTO.
- **Biblioteka.** Macierz jest w dużej mierze pokryta, ale research wylicza 14 luk.
- **Typy w testach.** `npm test` sprawdza typy specu (potwierdzone celowym zepsuciem), ale JSON importowany do TS ma szerokie typy.

## Desired End State

- `dotnet test` pobiera z prawdziwego API 5 odpowiedzi na stałym seedzie i pada, gdy różnią się od commitowanych plików w `web/src/testing/contract/`.
- `npm test` czyta te same pliki przez strażnika kształtu i na nich sprawdza ekran `Library` i szczegóły artykułu.
- Zmiana nazwy `Excluded` w DTO daje najpierw czerwony backend, a po regeneracji czerwony frontend z nazwą pola.

## Key Decisions Made

| Decyzja | Wybór | Dlaczego | Źródło |
| --- | --- | --- | --- |
| Źródło kontraktu | Fikstury z prawdziwych odpowiedzi, nie OpenAPI | Schemat nie opisuje liczników 409 ani wartości unii | Research |
| Normalizacja | Stałe Id, tytuły i daty w seedach, bez zastępników po fakcie | Fikstura jest prawdziwym JSON-em; normalizator nie maskuje rozjazdu typu | Plan |
| Regeneracja | Domyślnie porównanie i porażka; `UPDATE_CONTRACT_FIXTURES=1` nadpisuje | Zmiana kontraktu nigdy nie przechodzi po cichu | Plan |
| Zakres fikstur | Lista, szczegóły (Ready, Failed), 409 sesji, otwarta sesja | Wszystko, co niesie stan biblioteki, plus `ArticleDetail` dzielący typ z wierszem | Plan |
| Zawężenie JSON w TS | Strażnik z mapą walidatorów `keyof T` i dokładnym zbiorem kluczy | Łapie też pole dodane po stronie API, czego kompilator przy JSON nie zrobi | Plan |
| Jednostka testu #3 | Ekran `Library` przez `HttpTestingController` | Stan „w toku” i błędy żyją w rodzicu, nie w `ArticleRow` | Research |
| Błąd innego wiersza po przeładowaniu | Zostaje; test to przypina | Użytkownik nie traci nieprzeczytanego komunikatu; bez zmiany kodu | Plan |
| Plakietka wykluczenia przy statusie ≠ Ready | Pominięta, stan nieosiągalny z API | Macierz stoi na fiksturach z prawdziwego API | Plan |
| Miejsce fikstur | `web/src/testing/contract/` | Pod `include` specu i lintem, poza obrazem i buildem .NET | Research |

## Scope

**In scope:**

- opcjonalne `id`/`title` w seedach i nowy seed otwartej sesji;
- wspólny `RepositoryPaths`;
- `ContractFixture` + `ContractFixtureTests` i 5 fikstur;
- eksport `SessionShortage`/`OpenSession`;
- `contract.ts` i `contract.spec.ts`;
- `article.contract.spec.ts`;
- `library.matrix.spec.ts`;
- wpis w CLAUDE.md.

**Out of scope:**

- zmiany zachowania produkcyjnego;
- stany nieosiągalne z API (luki 8, 9, 12);
- timeout na poziomie ekranu (pokryty w helperach);
- `TestSession` i auth (ryzyko #6, faza 2 planu testów);
- macierz ekranu szczegółów;
- zastępowanie istniejących fabryk;
- hooki i CI;
- edycja `test-plan.md`, co robi `/10x-test-plan`.

## Architecture / Approach

```
seed (stałe Id/daty) ─► prawdziwe API (Testcontainers) ─► ContractFixture
                                                           │ porównaj (DeepEquals) / zapisz (flaga)
                                                           ▼
                                        web/src/testing/contract/*.json
                                                           │ import + strażnik (keyof T, dokładne klucze)
                                                           ▼
                         library.matrix.spec.ts · article.contract.spec.ts · contract.spec.ts
```

## Phases at a Glance

| Faza | Co dostarcza | Główne ryzyko |
| --- | --- | --- |
| 1. Fikstury z prawdziwego API | Seedy, comparer z flagą, test na 2 kontach, 5 fikstur | Niedeterminizm (np. `traceId` w 409, CRLF) |
| 2. Strażnik i test kontraktu | `contract.ts`, spec strażnika, render szczegółów, dowód rozjazdu | Strażnik zbyt luźny dla pól ProblemDetails |
| 3. Macierz biblioteki + dokumentacja | 10 grup przypadków na fiksturach, wpis w CLAUDE.md | Oczekiwania wyliczane z fikstury zamiast z reguł |

**Prerequisites:** Docker uruchomiony (Testcontainers), `npm install` w `web/`.
**Estimated effort:** ~2–3 sesje, 3 fazy.

## Open Risks & Assumptions

- **`traceId` w 409.** Zakładamy, że może się pojawić. Comparer usuwa wyłącznie to pole, a pierwszy przebieg fazy 1 rozstrzygnie, czy jest potrzebne.
- **`JsonNode.DeepEquals` na .NET 8.** Zakładamy, że API jest dostępne (wprowadzone w .NET 8). Jeśli nie, zastępuje je porównanie znormalizowanego, sformatowanego zapisu.
- **Kolejność listy** zależy od `createdAt` w seedach; zmiana sortowania w API wywróci fiksturę, co jest zamierzone.

## Success Criteria (Summary)

- Zmiana nazwy, typu albo obecności pola w odpowiedzi API daje czerwony test: najpierw backendu, po regeneracji frontendu.
- Każdy wiersz biblioteki z prawdziwego API pokazuje właściwą plakietkę, etykietę i akcję, a każdy błąd zostaje pod swoim wierszem.
- Dwa kolejne przebiegi testów nie zmieniają żadnego pliku fikstury.
