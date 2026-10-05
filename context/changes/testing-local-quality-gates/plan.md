# Bramki jakości lokalnie — plan implementacji

## Overview

Faza 5 planu testów (`context/foundation/test-plan.md` §3, wiersz 5). Hooki agenta już istnieją (commit `6099282`), ale
brakuje bramki przed commitem, a hook Stop w trzech sytuacjach po cichu nie uruchamia testów backendu chroniących
ryzyka #1 (strona backendu), #2, #5 i #6. Plan dokłada pre-commit przez `.githooks/` + `core.hooksPath` (obejmuje też
commity autora z VS 2022 i terminala), zamyka ciche pominięcie testów w hooku Stop i dowodzi mutacjami, że każda bramka
z §5 faktycznie pęka.

## Current State Analysis

- `.claude/settings.json:3-18` — PostToolUse `Write|Edit` → `lint-edited-file.mjs` (ESLint jednego pliku `web/src`) i
  Stop → `end-of-turn.mjs` (180 s).
- `.claude/hooks/end-of-turn.mjs`: zbiór zmian z `git diff --name-only HEAD` + nieśledzone (`:40-47`); gałąź web: ESLint
  zmienionych plików, `ngc` app + spec, cały `ng test` (`:60-71`); gałąź .NET: `dotnet build` blokuje na błędach
  i ostrzeżeniach poza MSB3021/3026/3027 (`:73-84`), `dotnet test` tylko gdy `docker info` przechodzi (`:85`) — inaczej
  bez komunikatu; jedna próba ponowna (`:17`); `UPDATE_CONTRACT_FIXTURES` usuwane (`:23`).
- Brak bramki commitu: `.git/hooks` ma tylko `*.sample`, `core.hooksPath` nieustawione, brak husky i `.github/`.
  Komentarze `end-of-turn.mjs:5` i `:86` odsyłają do „the commit gate”, której nie ma.
- Ciche luki hooka Stop (research, tabela „Coverage against the phase intent”): Docker wyłączony; agent zrobił commit
  w trakcie tury (`/10x-implement` robi to po każdej fazie — `.claude/skills/10x-implement/SKILL.md:295-307`); ręczna
  edycja fikstury kontraktu uruchamia tylko gałąź web.
- Testy bez Dockera: dokładnie 5 plików w `tests/rewise.Tests` nie używa `ApiFactory`/`PostgresFixture` —
  `BarrierGuardTests`, `OpenAiQuestionGeneratorTests`, `QuestionSetValidatorTests`, `SessionQuestionWeightsTests`,
  `WeightedSessionQuestionSelectorTests` (sprawdzone grepem 2026-10-05); w projekcie nie ma żadnego `[Trait]`.
- Koszt (pomiar 2026-10-05, na ciepło, Docker włączony): `dotnet build` 6 s, `dotnet test --no-build` 19 s (252 testy),
  `ngc` app 5 s + spec 3 s, `eslint src` 8 s, `ng test` 15 s (253 testy), `ng build` 5 s — razem ~61 s.
- `core.autocrlf=true` w systemowym `gitconfig`; `.gitattributes:2` przypina LF tylko dla fikstur kontraktu.

## Desired End State

- Commit (z terminala, z Basha agenta, z VS 2022) uruchamia `.githooks/pre-commit`, który dla zastage'owanego zakresu
  odpala bramki z §5 i blokuje commit z czytelnym raportem, gdy któraś pęka — w tym, gdy w zakresie jest .NET, a Docker
  nie działa.
- Pre-commit odrzuca commit, w którym sprawdzane bajty różnią się od commitowanych: plik zastage'owany częściowo albo
  nieśledzony plik w zakresie aktywnej gałęzi.
- Hook Stop przy wyłączonym Dockerze uruchamia klasy testów bez Dockera i mówi agentowi wprost, że testy integracyjne
  czekają na commit — żadna gałąź nie jest już pomijana bez komunikatu.
- Każda mutacja z macierzy fazy 3 daje czerwoną bramkę we właściwym miejscu; wyniki zapisane w §6.7 planu testów.

Weryfikacja: macierz mutacji z fazy 3 (automatycznie) + jeden commit z VS 2022 (ręcznie).

### Key Discoveries:

- Wzorzec do powtórzenia i wspólny kod: `end-of-turn.mjs:25-37` (`run`, `tail`, wycinanie tabeli bundli), `:74-84`
  (filtr diagnostyk i pomijanie blokady `bin/`), `:89-105` (wycinanie bloków `Failed` z loggera konsoli — wymaga
  `DOTNET_CLI_UI_LANGUAGE=en`, sprawdzone: bez niej podsumowanie jest po polsku).
- Wyjście git hooka trafia do tego, kto wywołał `git commit` (wynik narzędzia Bash agenta albo okno VS/terminal) —
  protokół exit 2 z Claude Code tu nie obowiązuje; każdy niezerowy kod blokuje commit.
- Skille commitujące zabraniają `--no-verify` i każą naprawić i zrobić nowy commit (`10x-implement/SKILL.md:307`, `:408`;
  `10x-tdd/SKILL.md:266`) — bramka będzie respektowana.
- `RepositoryPaths.FindRoot` (`tests/rewise.Tests/RepositoryPaths.cs:12-22`) szuka `rewise.sln` w górę od katalogu
  wyjściowego testów, więc wyjście builda musi leżeć wewnątrz repozytorium.

## What We're NOT Doing

- Hook Stop: fikstury kontraktu nie uruchamiają gałęzi .NET (decyzja autora — łapie to pre-commit).
- `docker-compose.yml` nie jest dołączany do gałęzi .NET (rozjazd tagu `postgres:18` nadal pilnują tylko komentarze).
- Brak reguły deny dla `git commit --no-verify` — zostaje zakaz w skillach.
- Brak `git stash --keep-index` i obsługi `git add -p` — pliki mieszane są odrzucane, nie izolowane.
- Brak husky/lint-staged i zmian w `web/package.json`; brak hooka PreToolUse na `git commit`.
- Brak pre-push i CI (faza lokalna; CI to F-01).
- Brak nowych scenariuszy testowych — bramki chronią istniejące testy, jedyna zmiana w testach to atrybut `Trait`.
- `core.hooksPath` nie jest commitowane (to lokalna konfiguracja git) — tylko udokumentowane.

## Implementation Approach

Wspólne funkcje bramek (uruchamianie poleceń, raport `dotnet build`, wycinanie porażek `dotnet test` i `ng test`,
sprawdzenie Dockera, czyste środowisko bez `UPDATE_CONTRACT_FIXTURES`) trafiają do jednego modułu ES w `.githooks/`,
z którego korzystają oba konsumenty: nowy `pre-commit.mjs` i `end-of-turn.mjs`. Pre-commit różni się od hooka Stop
polityką, nie mechaniką: klasyfikuje zastage'owane pliki, nie ma trybu best-effort (brak Dockera blokuje), sprawdza
pełny zakres web z §5 (`npm run lint`, `npm run build`) zamiast zmienionych plików. Kolejność faz: najpierw bramka
commitu (moduł + pre-commit), potem hook Stop na wspólnym module, potem włączenie i dowód mutacjami, na końcu
dokumentacja.

## Critical Implementation Details

- **Blokada `bin/` przez VS (F5).** Hook Stop pomija MSB3021/3026/3027, ale bramka commitu nie może testować starego
  DLL. Pre-commit buduje i testuje z `--artifacts-path` w katalogu pod `obj/` (np. `obj/pre-commit`): `obj/` jest
  wyłączone z globbingu SDK i ze skanu `BarrierGuardTests` (`:54`), a `RepositoryPaths` nadal znajdzie `rewise.sln`.
  Faza 1 musi to zweryfikować (w tym, czy `WebApplicationFactory` znajduje content root); jeśli nie działa, fallback to
  blokada z komunikatem „zatrzymaj API w Visual Studio” — nigdy pominięcie.
- **Czas commitu agenta.** Pre-commit trwa ~60 s na ciepło, więcej na zimno, a domyślny timeout narzędzia Bash to 120 s.
  Agent commituje z jawnym `timeout` (do 600000 ms); zapis w CLAUDE.md (faza 4).
- **Końce linii.** `core.autocrlf=true` zamieni LF na CRLF przy checkoucie, a skrypt sh z CRLF nie wystartuje.
  `.gitattributes` dostaje `.githooks/* text eol=lf` w tym samym commicie co hook.
- **Brak `node`** w środowisku hooka (np. inne PATH w VS): skrypt sh kończy się kodem 1 z komunikatem — bramka zamyka
  się, nie przepuszcza.

## Faza 1: Wspólny moduł bramek i pre-commit

### Overview

Bramka commitu: skrypt sh + logika w Node, klasyfikacja ze `--cached`, reguła „sprawdzane = commitowane”, gałęzie .NET
i web z polityką ścisłą.

### Changes Required:

#### 1. Wspólny moduł bramek

**File**: `.githooks/gates.mjs` (nowy)

**Intent**: Wydzielić z `end-of-turn.mjs` mechanikę, którą oba hooki mają robić identycznie, żeby parsowanie wyjścia
i lista pomijanych diagnostyk nie rozjechały się między bramkami.

**Contract**: eksporty ES: czyste środowisko (`NO_COLOR`, `DOTNET_CLI_UI_LANGUAGE=en`, bez `UPDATE_CONTRACT_FIXTURES`),
`run(cmd, cwd, timeoutMs) → { ok, out, timedOut }`, `tail`, `dockerUp()`, raport `dotnet build` (diagnostyki blokujące
vs blokada `bin/`), wycinanie bloków `Failed` + sum z `dotnet test`, wycinanie tabeli bundli z `ng test`, klasyfikator
ścieżek (`isWeb`, `isDotnet`, `isContractFixture` dla `web/src/testing/contract/*.json`) — reguły klasyfikacji takie jak
dziś w `end-of-turn.mjs:50-56`.

#### 2. Skrypt sh hooka

**File**: `.githooks/pre-commit` (nowy, LF, bez rozszerzenia)

**Intent**: Punkt wejścia, który git (CLI, Git for Windows w VS) potrafi uruchomić; cała logika w Node, jak w istniejących
hookach.

**Contract**: `#!/bin/sh`; gdy `node` niedostępny → komunikat na stderr i `exit 1`; inaczej `exec node` na
`.githooks/pre-commit.mjs` z katalogu głównego repozytorium (`git rev-parse --show-toplevel`).

#### 3. Logika pre-commit

**File**: `.githooks/pre-commit.mjs` (nowy)

**Intent**: Uruchomić bramki §5 dla zastage'owanego zakresu i zablokować commit, gdy któraś pęka albo gdy wynik nie
dotyczyłby commitowanych bajtów.

**Contract**:
- Zakres: `git diff --cached --name-only --diff-filter=ACMRD`. Gałęzie: .NET, gdy jest plik `isDotnet` albo fikstura
  kontraktu; web, gdy jest plik `isWeb` (fikstura jest też web). Same pliki spoza gałęzi (np. `.md`) → exit 0 bez
  uruchamiania niczego.
- Odrzucenie (exit 1, lista plików i wskazówka „zastage'uj całość albo odłóż zmiany”): plik zastage'owany, który ma też
  niezastage'owane zmiany (`git diff --name-only`); nieśledzony plik (`git ls-files -o --exclude-standard`) pasujący do
  klasyfikatora aktywnej gałęzi.
- Gałąź .NET: Docker niedostępny → blokada z komunikatem „uruchom Docker Desktop”; `dotnet build rewise.sln` i
  `dotnet test rewise.sln --no-build` z tym samym `--artifacts-path` pod `obj/`; blokują błędy, ostrzeżenia
  (baseline 0) i każdy czerwony test.
- Gałąź web (w `web/`): `npm run lint`, `npx ngc -p tsconfig.app.json --noEmit`, `npx ngc -p tsconfig.spec.json --noEmit`,
  `npm test -- --watch=false`, `npm run build`.
- Wszystkie bramki aktywnych gałęzi biegną do końca, raport zbiorczy na stderr, exit 1 przy dowolnej porażce. Limity
  czasu per polecenie hojne (minuty), przekroczenie = porażka.

#### 4. Końce linii

**File**: `.gitattributes`

**Intent**: Skrypt sh musi mieć LF w working tree mimo `core.autocrlf=true`.

**Contract**: nowa linia `.githooks/* text eol=lf` z komentarzem w stylu istniejącego.

### Success Criteria:

#### Automated Verification:

- `git check-attr eol .githooks/pre-commit` zwraca `lf`, a plik nie zawiera `\r`
- Bez ustawionego `core.hooksPath`: `sh .githooks/pre-commit` przy zastage'owanym, poprawnym pliku `.cs` kończy się kodem 0, a `dotnet test` przechodzi z `--artifacts-path`
- Ten sam przebieg przy uruchomionym API z Visual Studio (zablokowany `bin/`) też kończy się kodem 0 — albo, jeśli `--artifacts-path` nie działa, blokuje z komunikatem o zatrzymaniu API (wynik zapisany w planie)
- Zastage'owany sam plik `.md` → kod 0 w czasie < 2 s
- `dotnet build rewise.sln` bez ostrzeżeń, `dotnet test rewise.sln` zielone, `npm test -- --watch=false` zielone

#### Manual Verification:

- Raport porażki jest czytelny: nazwa bramki, polecenie, wycięte błędy bez tabeli bundli i logów EF

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przed fazą 2.

---

## Faza 2: Hook Stop — testy bez Dockera i wspólny moduł

### Overview

Koniec cichego pominięcia: przy wyłączonym Dockerze hook Stop uruchamia klasy bez Dockera i mówi agentowi, co czeka
na commit.

### Changes Required:

#### 1. Oznaczenie klas bez Dockera

**File**: `tests/rewise.Tests/BarrierGuardTests.cs`, `OpenAiQuestionGeneratorTests.cs`, `QuestionSetValidatorTests.cs`,
`SessionQuestionWeightsTests.cs`, `WeightedSessionQuestionSelectorTests.cs`

**Intent**: Dać hookowi stabilny filtr klas, które nie potrzebują kontenera.

**Contract**: atrybut klasy `[Trait("Category", "NoDocker")]`; filtr `dotnet test --filter Category=NoDocker`. Nowa klasa
bez traitu nie uruchomi się w hooku Stop bez Dockera, ale uruchomi ją pre-commit (pełny `dotnet test`).

#### 2. Hook Stop na wspólnym module

**File**: `.claude/hooks/end-of-turn.mjs`

**Intent**: Przejść na `.githooks/gates.mjs` bez zmiany zachowania, a w gałęzi .NET przy braku Dockera uruchomić testy
`NoDocker`.

**Contract**:
- Import ze wspólnego modułu (ścieżka względem `CLAUDE_PROJECT_DIR`); zachowanie gałęzi web i build bez zmian.
- Docker niedostępny: `dotnet test --no-build --filter Category=NoDocker`; porażka → raport jak dziś (exit 2); sukces →
  krótka informacja na stderr, że testy integracyjne (#1 kontrakt, #2, #5 rejestr tras, #6) uruchomi pre-commit — bez
  blokady (exit 0, bo informacja nie jest błędem). Komentarze `:5`, `:86` wskazują istniejący `.githooks/pre-commit`.
- `lint-edited-file.mjs` bez zmian.

### Success Criteria:

#### Automated Verification:

- `dotnet test rewise.sln --filter Category=NoDocker` uruchamia dokładnie testy 5 oznaczonych klas i przechodzi bez Dockera
- `echo '{}' | node .claude/hooks/end-of-turn.mjs` przy zmianie `.cs` i wyłączonym Dockerze uruchamia testy `NoDocker` (widać w czasie/wyjściu) i kończy się kodem 0
- To samo przy zmianie `.cs` i włączonym Dockerze — pełny `dotnet test`, kod 0
- `echo '{"stop_hook_active":true}' | node .claude/hooks/end-of-turn.mjs` → kod 0 natychmiast
- `dotnet test rewise.sln` zielone (252 testy, bez zmiany liczby)

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przed fazą 3.

---

## Faza 3: Włączenie i dowód skuteczności

### Overview

Włączyć hook lokalnie i przepuścić przez obie bramki macierz celowo zepsutych zmian. Każda mutacja jest cofana przed
następną; żadna nie trafia do commita.

### Changes Required:

#### 1. Włączenie (lokalnie, bez zmian w repozytorium)

**Intent**: Aktywować `.githooks/` dla tego klonu.

**Contract**: `git config core.hooksPath .githooks` — `git config` nie jest na liście dozwolonych poleceń agenta, więc
wymaga zgody autora albo wykonuje go autor.

#### 2. Macierz mutacji

**Intent**: Udowodnić, że każda bramka z §5 pęka na zepsutym pliku, a reguły polityki działają. Wyniki (bramka, kod,
czerwone testy) zapisać w tabeli w planie przy fazie i w §6.7 planu testów (faza 4).

**Contract** — mutacja → oczekiwana czerwona bramka (pre-commit: `git add` + `git commit`, hook Stop: `echo '{}' | node`):

| # | Mutacja | Pre-commit | Hook Stop |
|---|---|---|---|
| Q1 | Dereferencja `string?` w pliku `Api/*.cs` (CS8602) | build | build |
| Q2 | Błąd ESLint w pliku `web/src/**/*.ts` | `npm run lint` | ESLint (też per-edit) |
| Q3 | Błąd typu w szablonie komponentu | ngc / build | ngc |
| Q4 (#1) | Zmiana nazwy pola DTO odpowiedzi listy artykułów | `ContractFixtureTests` | `ContractFixtureTests` (Docker) |
| Q5 (#1) | Ręczna zmiana wartości w fiksturze, zgodna z typem TS | `ContractFixtureTests` (gałąź .NET z fikstury) | — (świadomie, decyzja autora) |
| Q6 (#2) | Usunięty `!a.IsPostAdd` w `SessionPool.LoadAsync` | `SelectionSignalIntegrityTests` | to samo (Docker) |
| Q7 (#5) | Nieoznaczony `IgnoreQueryFilters()` w kodzie aplikacji | `BarrierGuardTests` | `BarrierGuardTests` także bez Dockera |
| Q8 | Negacja `openTestId` w szablonie biblioteki | `ng test` (macierz) | `ng test` |
| Q9 | Zmiana `.cs` przy wyłączonym Dockerze | blokada „uruchom Docker” | tylko `NoDocker`, informacja, exit 0 |
| Q10 | Plik `.cs` zastage'owany, potem dalej edytowany | odrzucenie: plik mieszany | — |
| Q11 | Nieśledzony `.cs` obok zastage'owanej zmiany `.cs` | odrzucenie: nieśledzony w zakresie | — |
| Q12 | Q4 z `UPDATE_CONTRACT_FIXTURES=1` w środowisku `git commit` | nadal czerwony `ContractFixtureTests`, fikstury bez zmian | to samo |

### Success Criteria:

#### Automated Verification:

- `git config --get core.hooksPath` zwraca `.githooks`
- Każda mutacja Q1–Q12 daje oczekiwany wynik z tabeli; po cofnięciu `git status` jest czysty względem stanu przed mutacją
- Po Q12 `git diff --stat web/src/testing/contract` jest pusty
- Commit samej zmiany planu (`.md`) przechodzi bez uruchamiania bramek
- Poprawny commit z `.cs` i `web/src` przechodzi przez obie gałęzie (czas zapisany)

#### Manual Verification:

- Commit z Visual Studio 2022 (Git Changes) zmiany `.cs` uruchamia hook: przy zepsutym pliku VS pokazuje raport i commit nie powstaje, przy poprawnym przechodzi

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie (commit z VS) przed fazą 4.

---

## Faza 4: Dokumentacja i plan testów

### Overview

Zapisać bramki tam, gdzie agent i autor ich szukają, i wyrównać stan planu testów.

### Changes Required:

#### 1. CLAUDE.md

**File**: `CLAUDE.md` (sekcja Commands)

**Intent**: Jednorazowy krok włączenia i zasady commitowania z bramką.

**Contract**: punkt: `git config core.hooksPath .githooks` po klonie; co blokuje commit (gałęzie, Docker wymagany przy
.NET, pliki mieszane i nieśledzone w zakresie); agent commituje z `timeout` do 600000 ms; nigdy `--no-verify`; trait
`NoDocker` dla nowej klasy testów bez kontenera.

#### 2. Plan testów

**File**: `context/foundation/test-plan.md`

**Intent**: Usunąć nieaktualne zapisy z researchu i dodać wzorzec.

**Contract**: §4 — wiersz „hooki agenta” (PostToolUse + Stop + pre-commit, `NoDocker`), liczba specyfikacji web
(20 plików / 253 testy wg pomiaru 2026-10-05); §5 — wiersz „hook po edycji + pre-commit” jako `required`; §6 — nowa
podsekcja „Bramki lokalne: co blokuje commit i jak dodać klasę testów” (trait, gałęzie, pułapki: `--no-verify`,
`UPDATE_CONTRACT_FIXTURES`, timeout Basha); §6.7 — notatka fazy 5 z wynikami Q1–Q12. Status w §3 aktualizuje
`/10x-test-plan`.

### Success Criteria:

#### Automated Verification:

- `grep -n "core.hooksPath" CLAUDE.md` znajduje wpis
- `grep -n "NoDocker" context/foundation/test-plan.md CLAUDE.md` znajduje wpisy w obu plikach
- Commit fazy przechodzi przez pre-commit (same `.md` → bez bramek)

#### Manual Verification:

- Autor czyta wpis w CLAUDE.md i potwierdza, że wystarcza do włączenia bramki na nowym klonie

---

## Testing Strategy

### Unit Tests:

- Brak nowych testów xUnit/Vitest — jedyna zmiana w testach to `[Trait("Category", "NoDocker")]` na 5 klasach.

### Integration Tests:

- Macierz mutacji Q1–Q12 (faza 3) jest testem bramek: każda mutacja musi dać czerwoną bramkę, każda poprawna zmiana —
  zieloną.

### Manual Testing Steps:

1. Commit zepsutego `.cs` z Visual Studio 2022 → raport w VS, brak commita.
2. Commit poprawnego `.cs` z VS → przechodzi.
3. Commit przy uruchomionym API (F5) → zachowanie zgodne z wynikiem fazy 1 (przechodzi z `--artifacts-path` albo
   blokuje z komunikatem).

## Performance Considerations

Pełny zestaw §5 to ~61 s na ciepło; commit samych `.md` nie uruchamia nic, commit tylko `.cs` pomija ~36 s gałęzi web,
tylko web — ~25 s gałęzi .NET. `--artifacts-path` oznacza osobny, początkowo zimny katalog wyjściowy: pierwszy commit
.NET po fazie 1 będzie wolniejszy (czas zapisać w fazie 3).

## Migration Notes

Brak zmian schematu i danych. Wycofanie: `git config --unset core.hooksPath` przywraca stan sprzed fazy bez cofania kodu.

## References

- Research: `context/changes/testing-local-quality-gates/research.md`
- Istniejące hooki: `.claude/hooks/end-of-turn.mjs`, `.claude/hooks/lint-edited-file.mjs`, `.claude/settings.json`
- Mapa momentów: `.claude/skills/10x-configure-hook/SKILL.md:71-79`
- Mutacje z poprzednich faz: `context/foundation/test-plan.md` §6.7

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Wspólny moduł bramek i pre-commit

#### Automated

- [x] 1.1 `git check-attr eol .githooks/pre-commit` zwraca `lf`, a plik nie zawiera `\r` — 426e412
- [x] 1.2 Bez ustawionego `core.hooksPath`: `sh .githooks/pre-commit` przy zastage'owanym, poprawnym pliku `.cs` kończy się kodem 0, a `dotnet test` przechodzi z `--artifacts-path` — 426e412
- [x] 1.3 Ten sam przebieg przy uruchomionym API z Visual Studio (zablokowany `bin/`) też kończy się kodem 0 — albo, jeśli `--artifacts-path` nie działa, blokuje z komunikatem o zatrzymaniu API (wynik zapisany w planie) — 426e412
- [x] 1.4 Zastage'owany sam plik `.md` → kod 0 w czasie < 2 s — 426e412
- [x] 1.5 `dotnet build rewise.sln` bez ostrzeżeń, `dotnet test rewise.sln` zielone, `npm test -- --watch=false` zielone — 426e412

#### Manual

- [x] 1.6 Raport porażki jest czytelny: nazwa bramki, polecenie, wycięte błędy bez tabeli bundli i logów EF — 426e412

### Phase 2: Hook Stop — testy bez Dockera i wspólny moduł

#### Automated

- [x] 2.1 `dotnet test rewise.sln --filter Category=NoDocker` uruchamia dokładnie testy 5 oznaczonych klas i przechodzi bez Dockera — 11be559
- [x] 2.2 `echo '{}' | node .claude/hooks/end-of-turn.mjs` przy zmianie `.cs` i wyłączonym Dockerze uruchamia testy `NoDocker` (widać w czasie/wyjściu) i kończy się kodem 0 — 11be559
- [x] 2.3 To samo przy zmianie `.cs` i włączonym Dockerze — pełny `dotnet test`, kod 0 — 11be559
- [x] 2.4 `echo '{"stop_hook_active":true}' | node .claude/hooks/end-of-turn.mjs` → kod 0 natychmiast — 11be559
- [x] 2.5 `dotnet test rewise.sln` zielone (252 testy, bez zmiany liczby) — 11be559

### Phase 3: Włączenie i dowód skuteczności

#### Automated

- [x] 3.1 `git config --get core.hooksPath` zwraca `.githooks` — 81bff2d
- [x] 3.2 Każda mutacja Q1–Q12 daje oczekiwany wynik z tabeli; po cofnięciu `git status` jest czysty względem stanu przed mutacją — 81bff2d
- [x] 3.3 Po Q12 `git diff --stat web/src/testing/contract` jest pusty — 81bff2d
- [x] 3.4 Commit samej zmiany planu (`.md`) przechodzi bez uruchamiania bramek — 81bff2d
- [x] 3.5 Poprawny commit z `.cs` i `web/src` przechodzi przez obie gałęzie (czas zapisany) — 81bff2d

#### Manual

- [x] 3.6 Commit z Visual Studio 2022 (Git Changes) zmiany `.cs` uruchamia hook: przy zepsutym pliku VS pokazuje raport i commit nie powstaje, przy poprawnym przechodzi — 81bff2d

### Phase 4: Dokumentacja i plan testów

#### Automated

- [x] 4.1 `grep -n "core.hooksPath" CLAUDE.md` znajduje wpis — e7b4e5a
- [x] 4.2 `grep -n "NoDocker" context/foundation/test-plan.md CLAUDE.md` znajduje wpisy w obu plikach — e7b4e5a
- [x] 4.3 Commit fazy przechodzi przez pre-commit (same `.md` → bez bramek) — e7b4e5a

#### Manual

- [x] 4.4 Autor czyta wpis w CLAUDE.md i potwierdza, że wystarcza do włączenia bramki na nowym klonie — e7b4e5a
