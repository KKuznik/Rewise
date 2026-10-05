# Bramki jakości lokalnie — plan w skrócie

> Full plan: `context/changes/testing-local-quality-gates/plan.md`
> Research: `context/changes/testing-local-quality-gates/research.md`

## What & Why

Faza 5 planu testów: regresja ma być zablokowana w pętli agenta i przed commitem, a każda bramka z §5 (build + lint,
`dotnet test`, `npm test`, kontrakt) ma faktycznie pękać na zepsutym pliku. Dziś hook Stop w trzech sytuacjach po cichu
nie uruchamia testów chroniących kontrakt (#1), flagę post-add (#2), barierę (#5) i klucz odpowiedzi (#6), a bramka
commitu, do której te przypadki odsyła, nie istnieje.

## Starting Point

Commit `6099282` dodał hooki agenta: ESLint po edycji i Stop (`end-of-turn.mjs`: build, `dotnet test` tylko z Dockerem,
ngc, Vitest). Brak git hooków (`.git/hooks` tylko próbki, brak `core.hooksPath`). Pełny zestaw §5 trwa ~61 s na ciepło.

## Desired End State

Każdy commit — z Basha agenta, terminala i VS 2022 — przechodzi przez `.githooks/pre-commit`, który blokuje przy
czerwonej bramce, przy braku Dockera dla zmian .NET i gdy sprawdzane bajty różnią się od commitowanych. Hook Stop bez
Dockera uruchamia testy niewymagające kontenera i mówi, co czeka na commit. Macierz 12 mutacji potwierdza, że bramki
pękają tam, gdzie powinny.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Mechanizm pre-commit | `.githooks/` + ręczne `core.hooksPath` | Jedyny wariant obejmujący commity z VS i terminala bez zmian w npm | Research |
| Docker wyłączony przy zmianie .NET | Blokada commitu | Pre-commit to jedyna bramka nie-best-effort; #2/#5/#6 nie mogą przemknąć | Plan |
| Plik zastage'owany częściowo | Odrzucenie (też nieśledzone w zakresie) | Sprawdzane bajty = commitowane bajty, bez ryzyka stash/restore | Plan |
| Zakres na commicie | Gałęzie wg plików; fikstura → obie | Commit `.md` natychmiastowy, kodu ~25–40 s | Plan |
| Hook Stop | Tylko testy `NoDocker` bez Dockera | Koniec cichego pominięcia; #5 zawsze w pętli agenta | Plan |
| Filtr klas bez Dockera | `[Trait("Category","NoDocker")]` na 5 klasach | Nowa klasa bez traitu i tak przejdzie przez pre-commit | Plan |
| Blokada `bin/` przez VS | `--artifacts-path` pod `obj/`, fallback: blokada | Bramka commitu nie może testować starego DLL | Plan |
| `UPDATE_CONTRACT_FIXTURES` | Usuwane w obu hookach | Z tą zmienną test kontraktu zapisuje i przechodzi | Research |

## Scope

**In scope:** wspólny moduł `.githooks/gates.mjs`; `.githooks/pre-commit` + `pre-commit.mjs`; `eol=lf` w
`.gitattributes`; trait `NoDocker`; hook Stop na wspólnym module; macierz mutacji Q1–Q12; CLAUDE.md i plan testów.

**Out of scope:** fikstury → .NET w hooku Stop; `docker-compose.yml` w gałęzi .NET; deny `--no-verify`; stash/`git add -p`;
husky; PreToolUse na `git commit`; pre-push i CI; nowe scenariusze testowe.

## Architecture / Approach

Jeden moduł ES z mechaniką (uruchamianie, parsowanie `dotnet build`/`dotnet test`/`ng test`, Docker, czyste
środowisko), dwa konsumenty z różną polityką: hook Stop (zakres = zmiany w working tree, best-effort, jedna próba)
i pre-commit (zakres = indeks, ściśle, pełny lint/build web). Wyjście git hooka trafia do wywołującego `git commit`,
więc agent widzi raport w wyniku Basha.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Moduł + pre-commit | Bramka commitu dla obu gałęzi | `--artifacts-path` a content root `WebApplicationFactory` |
| 2. Hook Stop bez Dockera | Testy `NoDocker`, komunikat zamiast ciszy | Regresja zachowania przy przejściu na moduł |
| 3. Włączenie i mutacje | `core.hooksPath`, wyniki Q1–Q12, commit z VS | PATH/`sh` w VS 2022 niezweryfikowane |
| 4. Dokumentacja | CLAUDE.md, test-plan §4/§5/§6 | — |

**Prerequisites:** Docker Desktop (testy integracyjne), zgoda autora na `git config core.hooksPath` (poza listą dozwolonych).
**Estimated effort:** ~2 sesje w 4 fazach.

## Open Risks & Assumptions

- VS 2022 może uruchamiać hooki bez `node` w PATH — wtedy skrypt sh blokuje z komunikatem (sprawdza faza 3).
- Commit agenta trwa ~60 s+; domyślny timeout Basha 120 s — agent podaje jawny timeout.
- Ostrzeżenie: każdy commit `.cs` wymaga uruchomionego Dockera.

## Success Criteria (Summary)

- Zepsuty build, lint, kontrakt, bariera lub filtr post-add nie trafia do commita — z żadnego narzędzia.
- Hook Stop nie pomija już testów bez komunikatu.
- Wyniki Q1–Q12 zapisane w §6.7 planu testów.
