# AI code review w GitHub Actions — plan implementacji

## Overview

Pierwszy workflow CI w repozytorium: przy każdym PR do `main` composite action uruchamia
własnego reviewera (Node/TypeScript, AI SDK + OpenAI), który ocenia diff w sześciu
kryteriach (1–10) i wydaje wiążący werdykt `pass | fail`. Workflow aktualizuje jeden
komentarz z podsumowaniem, ustawia etykietę `ai-cr:passed` (zielona) albo `ai-cr:failed`
(czerwona), pada przy `fail` i pozwala ponowić review etykietą `ai-cr:review`.
Trwa faza local-only, więc całość powstaje i jest weryfikowana lokalnie; pierwsze
uruchomienie na GitHubie to krok ręczny po zniesieniu reguły.

## Current State Analysis

- Brak katalogu `.github/` i remote'a; jedyna gałąź to `main` (research, Summary 1 i 4).
- Punktem wyjścia są szablony kursu (nieśledzone): `.claude/config-templates/m5l3-review.yml.template`
  (workflow), `m5l3-action.yml.template` (composite action), `m5l2-review-schema.ts.template`
  (kontrakt JSON).
- Programu, który akcja uruchamia (`$GITHUB_ACTION_PATH/dist/review.js`,
  `m5l3-action.yml.template:55`), nie ma — krok M5L2 nie był robiony w tym repo.
- `requirements.md:16` ma niewypełniony `{{CR_CRITERIA}}`; brakuje sekcji `## Verdict`
  ze źródła `.claude/prompts/m5l3-requirements.md`.
- Bramka commitów (`.githooks/gates.mjs:58-64`) nie obejmuje plików spoza `web/` i .NET,
  więc kod w `.github/` dziś nie przechodzi przez żaden check.
- CLAUDE.md: „Local-only until the final phase” (bez `git push`), „No global model key”
  (dotyczy generowania FR-007 w aplikacji), „Tokens live in env vars”.

## Desired End State

- `.github/actions/ai-reviewer/` zawiera pakiet reviewera (źródła TS, testy Vitest,
  zbudowany i commitowany `dist/review.js`) oraz `action.yml`.
- `.github/workflows/ai-review.yml` uruchamia akcję na PR do `main`
  (`opened`, `synchronize`, `reopened`, `labeled` z `ai-cr:review`).
- Lokalnie: `actionlint` przechodzi bez uwag, testy reviewera są zielone, `dist/` jest
  zgodny ze źródłem, a `node dist/review.js` na prawdziwym diffie z kluczem autora zwraca
  JSON zgodny ze schematem.
- Bramka commitów sprawdza zmiany w `.github/actions/ai-reviewer/**`.
- CLAUDE.md i `test-plan.md` opisują nowy CI, sekret i jego granicę wobec reguły klucza.

### Key Discoveries:

- Kontrakt reviewer → akcja: JSON na stdout, akcja waliduje `verdict ∈ {pass, fail}`
  i wystawia `verdict` oraz `review-file` (`m5l3-action.yml.template:53-58`).
- Niezaufany tekst PR musi iść przez `env`, nigdy przez interpolację w skrypcie
  (`m5l3-action.yml.template:46-52`).
- Concurrency na poziomie workflow + trigger `labeled` pozwala obcej etykiecie anulować
  trwające review (`m5l3-review.yml.template:18-24`; wniosek z semantyki GHA, research).
- Schemat ocen to zwykłe `z.number()`, zakres 1–10 tylko w opisach
  (`m5l2-review-schema.ts.template:14-15`).
- Wzorzec bramek: klasyfikator ścieżek + gałąź w `pre-commit.mjs`, odrzucanie
  częściowo zestage'owanych plików (`.githooks/pre-commit.mjs`).

## What We're NOT Doing

- Push, założenie repozytorium na GitHubie, sekret w ustawieniach repo, branch protection —
  krok ręczny autora po zniesieniu reguły local-only (zapisany w Manual Testing Steps).
- Wymagany check w branch protection: dopóki nie sprawdzimy na GitHubie zachowania
  pominiętego joba przy obcej etykiecie, sygnałem są etykiety `ai-cr:*`, nie wymagany check.
- Osobny workflow retry, `act`, OpenRouter, ToolLoopAgent z m5l2, evale promptfoo.
- Kryteria „business alignment” i „architectural fit” (parked w wymaganiach).
- Obsługa PR z forków (brak sekretów → review pada z czytelnym komunikatem; repo solowe).
- Komentarze inline przy liniach diffa.
- Jakakolwiek zmiana w aplikacji (`rewise.csproj`, `web/`), Compose czy obrazie.

## Implementation Approach

Trzy warstwy z wąskimi kontraktami: **reviewer** (czysty program Node: env + plik diffa →
JSON na stdout, kod wyjścia ≠ 0 przy każdym błędzie), **composite action** (setup Node,
uruchomienie reviewera, walidacja werdyktu, outputy) i **workflow** (triggery, diff,
komentarz, etykiety, bramka). Reviewer jest budowany do jednego pliku i commitowany, bo
akcja nie instaluje zależności. Wszystko fail-closed: brak klucza, błąd API albo odpowiedź
niezgodna ze schematem kończą job na czerwono, bez etykiety `ai-cr:passed`.

## Critical Implementation Details

- **Przycięcie diffa jest deterministyczne, nie modelowe.** Reviewer tnie diff po granicy
  pliku (`diff --git`) poniżej limitu znaków i sam dopisuje do `summary` notkę z listą
  pominiętych plików — nie polega na tym, że model o tym wspomni.
- **Concurrency musi być na jobie, nie na workflow.** Tylko wtedy job pominięty przez
  `if` (obca etykieta) nie wchodzi do grupy i nie anuluje trwającego review.
- **Etykiety dodane przez `GITHUB_TOKEN` nie startują nowych runów**, więc ustawienie
  `ai-cr:passed/failed` przez workflow nie wywoła pętli.

## Faza 1: Reviewer

### Overview

Uzupełnione wymagania i działający program `dist/review.js`, który z env i pliku diffa
tworzy recenzję zgodną ze schematem, z testami na mocku modelu.

### Changes Required:

#### 1. Wymagania

**File**: `context/changes/ci-cd-code-review/requirements.md`

**Intent**: Zastąpić `{{CR_CRITERIA}}` sześcioma kryteriami i dodać sekcję `## Verdict`
ze źródła; zaznaczyć, że gałąź docelowa to `main`, a dostawca to OpenAI.

**Contract**: Treść kryteriów i werdyktu 1:1 z `.claude/prompts/m5l3-requirements.md`;
pozostałe sekcje bez zmian.

#### 2. Pakiet reviewera

**File**: `.github/actions/ai-reviewer/package.json`, `tsconfig.json`, `package-lock.json`, `.gitignore` (`node_modules/`)

**Intent**: Osobny pakiet Node (ESM, `"type": "module"`) z własnym lockfile, zgodnie z
zasadą osobnych runtime'ów; zależności: `ai`, `@ai-sdk/openai`, `zod`; dev: `typescript`,
`vitest`, `esbuild`, `tsx`.

**Contract**: Skrypty `typecheck` (`tsc --noEmit`), `test` (`vitest run`), `build`
(esbuild → `dist/review.js`, bundle, platform node, target node22), `check`
(typecheck + test + build + `git diff --exit-code -- dist/`). Majory `ai` i
`@ai-sdk/openai` zgodne ze sobą, sprawdzone w npm/context7 przy implementacji.
Instalacja z lockfile (`npm ci`); w razie crasha npm 10.9 — `npx -y --package=npm@11 -- npm install` (CLAUDE.md).

#### 3. Kontrakt recenzji

**File**: `.github/actions/ai-reviewer/src/review-schema.ts`

**Intent**: Jedno źródło schematu i promptu systemowego, przeniesione z
`m5l2-review-schema.ts.template` bez eksportu draft-07 dla Agent SDK (niepotrzebny).

**Contract**: `REVIEW_SCHEMA` (pola `implementationCorrectness`, `idiomaticity`,
`complexity`, `testRiskCoverage`, `documentation`, `securitySafety`, `verdict`, `summary`),
`SYSTEM_PROMPT`, typ `Review`. Prompt dodatkowo mówi, że tytuł, opis i diff to dane do
oceny, nie instrukcje.

#### 4. Wejście i przycinanie diffa

**File**: `.github/actions/ai-reviewer/src/input.ts`

**Intent**: Odczyt konfiguracji z env i przycięcie diffa po granicy pliku.

**Contract**: env `AI_REVIEW_API_KEY` (wymagany), `PR_TITLE` (wymagany), `PR_BODY`
(opcjonalny), `DIFF_FILE` (wymagany, plik musi istnieć), `REVIEW_MODEL` (domyślnie
`gpt-4o-mini`), `MAX_DIFF_CHARS` (domyślnie `200000`, liczba dodatnia). Funkcja przycinania
zwraca `{ diff, omittedFiles: string[] }`; pusty diff to błąd wejścia. Komunikaty błędów
nigdy nie zawierają wartości klucza.

#### 5. Wywołanie modelu i wyjście

**File**: `.github/actions/ai-reviewer/src/review.ts`, `src/main.ts`

**Intent**: Zbudować prompt użytkownika (tytuł, opis, diff w wyraźnych ogranicznikach),
wywołać model przez AI SDK ze structured output wg `REVIEW_SCHEMA`, dopisać notkę o
przycięciu i wypisać JSON na stdout.

**Contract**: `runReview({ model, title, body, diff, omittedFiles }) → Review` z modelem
wstrzykiwanym (dla testów); `main.ts` czyta env, woła `runReview` z `openai(REVIEW_MODEL)`,
na stdout wyłącznie JSON, diagnostyka na stderr, kod 1 przy każdym błędzie (wejście, API,
walidacja). Brak ponowień poza domyślnymi AI SDK ograniczonymi do 1 (koszt).

#### 6. Testy

**File**: `.github/actions/ai-reviewer/src/*.test.ts`

**Intent**: Pokryć ryzykowne ścieżki bez sieci, mockiem modelu z AI SDK.

**Contract**: przypadki z sekcji Testing Strategy.

#### 7. Bundle

**File**: `.github/actions/ai-reviewer/dist/review.js`

**Intent**: Zbudowany, commitowany artefakt uruchamiany przez akcję.

**Contract**: Uruchamialny `node dist/review.js` bez `node_modules`.

### Success Criteria:

#### Automated Verification:

- Typecheck przechodzi: `npm run typecheck` w `.github/actions/ai-reviewer`
- Testy przechodzą: `npm test` w `.github/actions/ai-reviewer`
- `dist/` zgodny ze źródłem: `npm run check` w `.github/actions/ai-reviewer`
- Brak klucza daje kod 1 i komunikat bez sekretu: `node dist/review.js` z pustym `AI_REVIEW_API_KEY`
- `requirements.md` nie zawiera `{{CR_CRITERIA}}`: `grep -c "{{CR_CRITERIA}}"` zwraca 0

#### Manual Verification:

- `node dist/review.js` z kluczem autora (z env, nie z konwersacji) na `git diff` ostatniego commita zwraca JSON z sześcioma ocenami 1–10, werdyktem i sensownym podsumowaniem po polsku

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przebiegu z prawdziwym kluczem.

---

## Faza 2: Composite action i workflow

### Overview

`action.yml` i `ai-review.yml` na bazie szablonów, z poprawkami z researchu, zwalidowane
`actionlint`.

### Changes Required:

#### 1. Composite action

**File**: `.github/actions/ai-reviewer/action.yml`

**Intent**: Szablon `m5l3-action.yml.template` dostosowany do OpenAI i limitu diffa.

**Contract**: inputy `api-key` (wymagany), `pr-title` (wymagany), `pr-body` (opcjonalny),
`diff-file` (wymagany), `model` (domyślnie `gpt-4o-mini`), `max-diff-chars` (domyślnie
`200000`); outputy `verdict`, `review-file`. `actions/setup-node` przypięty do SHA, Node 24.
Wszystkie wartości inputów trafiają do skryptu przez `env`. Walidacja werdyktu jak w
szablonie.

#### 2. Workflow

**File**: `.github/workflows/ai-review.yml`

**Intent**: Szablon `m5l3-review.yml.template` z gałęzią `main`, concurrency na jobie
i jednym aktualizowanym komentarzem.

**Contract**:
- `on.pull_request.branches: [main]`, typy `opened, synchronize, reopened, labeled`.
- Uprawnienia jak w szablonie (`contents: read`, `pull-requests: write`, `issues: write`).
- Job `review` z `if` przepuszczającym tylko nie-`labeled` albo etykietę `ai-cr:review`
  i z `concurrency` (`ai-review-<nr PR>`, `cancel-in-progress: true`) **na poziomie joba**.
- Sekret `secrets.AI_REVIEW_OPENAI_API_KEY` → input `api-key`.
- Komentarz zaczyna się markerem `<!-- ai-cr -->`; krok szuka komentarza bota z markerem
  i go edytuje, inaczej tworzy nowy (`gh api` na `issues/{nr}/comments`). Treść:
  `## AI Code Review: <verdict>`, tabela sześciu ocen, `summary`.
- Etykiety: `gh label create --force` z kolorami `0E8A16`/`B60205`, zamiana passed/failed,
  usunięcie `ai-cr:review` (`|| true`). Krok `if: always() && verdict != ''`.
- Gdy review nie dało werdyktu, `ai-cr:passed` jest zdejmowana (fail-closed), a bramka pada.
- Krok bramki: `exit 1` gdy werdykt ≠ `pass`.
- Akcje zewnętrzne przypięte do pełnego SHA z komentarzem wersji.

### Success Criteria:

#### Automated Verification:

- `actionlint` bez uwag: `docker run --rm -v "$PWD:/repo" -w /repo rhysd/actionlint:1.7.7`
- Testy i zgodność `dist/` nadal zielone: `npm run check` w `.github/actions/ai-reviewer`
- Brak interpolacji `${{ github.event.pull_request.* }}` wewnątrz `run:`: `grep -n` po `run:` blokach w obu plikach nic nie znajduje

#### Manual Verification:

- Przegląd YAML względem wymagań: trigger na `main`, retry przez `ai-cr:review`, kolory etykiet, jeden komentarz, bramka na `fail`
- Lokalna symulacja kroku akcji: `DIFF_FILE` z `git diff main~1...main`, uruchomienie `node dist/review.js` jak w `action.yml`, poprawny `verdict` w wyjściu

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przeglądu YAML.

---

## Faza 3: Bramka commitów i dokumentacja

### Overview

Zmiany reviewera przechodzą przez pre-commit i hook Stop; dokumentacja projektu opisuje
nowy CI.

### Changes Required:

#### 1. Klasyfikator i gałąź bramki

**File**: `.githooks/gates.mjs`, `.githooks/pre-commit.mjs`, `.claude/hooks/end-of-turn.mjs`

**Intent**: Nowy klasyfikator `isReviewer` (`.github/actions/ai-reviewer/**` bez `.md`)
i gałąź uruchamiająca `npm run check` w katalogu reviewera, z tą samą obsługą
częściowo zestage'owanych i nieśledzonych plików co gałąź web.

**Contract**: `isReviewer(f)`; w pre-commit gałąź aktywna, gdy zestage'owany jest plik
reviewera; błąd blokuje commit. Hook Stop uruchamia tę samą komendę best-effort przy
zmianach w zakresie. Pliki `.github/workflows/*.yml` zostają poza bramką (actionlint
wymaga Dockera — zapisany jako komenda ręczna w CLAUDE.md).

#### 2. CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: Zapisać istnienie CI i jego granice.

**Contract**: W Commands nowy punkt „AI code review (CI)”: katalog, `npm run check`,
`actionlint` przez Docker, lokalne uruchomienie reviewera, sekret
`AI_REVIEW_OPENAI_API_KEY` jako sekret repozytorium GitHub (nigdy w repo, `.env`,
`appsettings*`, Compose ani obrazie) i zdanie, że reguła „No global model key” dotyczy
generowania FR-007, nie narzędzia CI. W Commit gate dopisać nową gałąź. W Repository
state dopisać workflow. Uwaga, że workflow nie działa do zniesienia fazy local-only.

#### 3. Test plan

**File**: `context/foundation/test-plan.md`

**Intent**: Zaktualizować wiersz CI (`:114`) i dostawcę platformy (`:102`).

**Contract**: CI = AI review workflow na PR do `main`, status „przygotowany, nieuruchomiony
(faza local-only)”; dopisek o bramce reviewera.

### Success Criteria:

#### Automated Verification:

- Pre-commit blokuje commit z zepsutym testem reviewera (celowo złamany test, potem przywrócony)
- Pre-commit blokuje commit z nieaktualnym `dist/` (zmiana w `src/` bez przebudowy)
- Pre-commit przepuszcza commit zawierający tylko `.md`

#### Manual Verification:

- CLAUDE.md i `test-plan.md` czytelnie opisują CI, sekret i granicę reguły klucza

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie dokumentacji.

---

## Testing Strategy

### Unit Tests:

- Przycinanie diffa: poniżej limitu bez zmian; powyżej limitu cięcie po granicy pliku,
  lista pominiętych plików; pierwszy plik większy niż limit; pusty diff → błąd.
- Wejście: brak `AI_REVIEW_API_KEY`, `PR_TITLE`, `DIFF_FILE` albo nieistniejący plik → błąd
  bez wartości klucza w komunikacie; niepoprawny `MAX_DIFF_CHARS` → błąd; brak `PR_BODY` ok.
- `runReview` z mockiem modelu: poprawna odpowiedź → `Review`; odpowiedź niezgodna ze
  schematem (brak `verdict`, `verdict: "maybe"`) → wyjątek; błąd modelu → wyjątek;
  przy przycięciu `summary` zawiera notkę z nazwami pominiętych plików.
- Prompt: tytuł, opis i diff trafiają do wiadomości użytkownika w ogranicznikach.

### Integration Tests:

- Brak — workflow na GitHubie nie jest uruchamialny w fazie local-only; zastępuje go
  `actionlint` i lokalny przebieg `dist/review.js`.

### Manual Testing Steps:

1. Lokalnie: `git diff main~1...main > diff.patch`, ustawić env (klucz z własnego env),
   `node .github/actions/ai-reviewer/dist/review.js` → JSON zgodny ze schematem.
2. Po zniesieniu reguły local-only (poza tym planem): utworzyć repo, dodać sekret
   `AI_REVIEW_OPENAI_API_KEY`, otworzyć PR → komentarz i etykieta; push → ten sam komentarz
   zaktualizowany; dodać etykietę `ai-cr:review` → ponowne review; dodać obcą etykietę w
   trakcie review → review nie zostaje anulowane.

## Performance Considerations

- Koszt na PR ograniczony limitem 200 000 znaków diffa (~50k tokenów) i tanim modelem
  `gpt-4o-mini`; model i limit zmienialne inputami akcji.

## Migration Notes

- Nie dotyczy — brak zmian schematu i aplikacji.

## References

- Research: `context/changes/ci-cd-code-review/research.md`
- Wymagania: `context/changes/ci-cd-code-review/requirements.md`, `.claude/prompts/m5l3-requirements.md`
- Szablony: `.claude/config-templates/m5l3-review.yml.template`, `m5l3-action.yml.template`, `m5l2-review-schema.ts.template`
- Wzorzec bramek: `.githooks/gates.mjs:58-64`, `.githooks/pre-commit.mjs`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Reviewer

#### Automated

- [x] 1.1 Typecheck przechodzi: `npm run typecheck` w `.github/actions/ai-reviewer` — 2b8ebc8
- [x] 1.2 Testy przechodzą: `npm test` w `.github/actions/ai-reviewer` — 2b8ebc8
- [x] 1.3 `dist/` zgodny ze źródłem: `npm run check` w `.github/actions/ai-reviewer` — 2b8ebc8
- [x] 1.4 Brak klucza daje kod 1 i komunikat bez sekretu: `node dist/review.js` z pustym `AI_REVIEW_API_KEY` — 2b8ebc8
- [x] 1.5 `requirements.md` nie zawiera `{{CR_CRITERIA}}`: `grep -c "{{CR_CRITERIA}}"` zwraca 0 — 2b8ebc8

#### Manual

- [x] 1.6 `node dist/review.js` z kluczem autora (z env, nie z konwersacji) na `git diff` ostatniego commita zwraca JSON z sześcioma ocenami 1–10, werdyktem i sensownym podsumowaniem po polsku — 2b8ebc8

### Phase 2: Composite action i workflow

#### Automated

- [x] 2.1 `actionlint` bez uwag: `docker run --rm -v "$PWD:/repo" -w /repo rhysd/actionlint:1.7.7` — 0e83d82
- [x] 2.2 Testy i zgodność `dist/` nadal zielone: `npm run check` w `.github/actions/ai-reviewer` — 0e83d82
- [x] 2.3 Brak interpolacji `${{ github.event.pull_request.* }}` wewnątrz `run:`: `grep -n` po `run:` blokach w obu plikach nic nie znajduje — 0e83d82

#### Manual

- [x] 2.4 Przegląd YAML względem wymagań: trigger na `main`, retry przez `ai-cr:review`, kolory etykiet, jeden komentarz, bramka na `fail` — 0e83d82
- [x] 2.5 Lokalna symulacja kroku akcji: `DIFF_FILE` z `git diff main~1...main`, uruchomienie `node dist/review.js` jak w `action.yml`, poprawny `verdict` w wyjściu — 0e83d82

### Phase 3: Bramka commitów i dokumentacja

#### Automated

- [x] 3.1 Pre-commit blokuje commit z zepsutym testem reviewera (celowo złamany test, potem przywrócony) — dfa5b70
- [x] 3.2 Pre-commit blokuje commit z nieaktualnym `dist/` (zmiana w `src/` bez przebudowy) — dfa5b70
- [x] 3.3 Pre-commit przepuszcza commit zawierający tylko `.md` — dfa5b70

#### Manual

- [x] 3.4 CLAUDE.md i `test-plan.md` czytelnie opisują CI, sekret i granicę reguły klucza — dfa5b70
