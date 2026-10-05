# Smoke e2e minimalnego przepływu — plan implementacji

## Overview

Faza 6 planu testów (ryzyko #8): jeden test Playwright (Chromium) przechodzi w prawdziwej przeglądarce, na
prawdziwym API i bazie (generator `Sample`), bez mocków HTTP, cały minimalny przepływ — rejestracja nowego konta →
wklejenie artykułu → `Ready` z liczbą pytań → odpowiedź na każde pytanie testu post-add → wynik z dopiskiem post-add →
wiersz w bibliotece. Test łapie zerwane połączenia między warstwami (proxy `ng serve`, `authInterceptor`, strażnik
tras, odpytywanie do `Ready`, worker), których testy kontraktu i komponentu nie widzą, bo mockują HTTP.

## Current State Analysis

- Brak Playwrighta: `web/package.json` bez `@playwright/test`, brak przeglądarek w `%LOCALAPPDATA%\ms-playwright`,
  brak `context/foundation/test-stack.md` (research §5).
- Stos lokalny to trzy procesy: Postgres z Compose (healthcheck, `docker-compose.yml:16-22`), API w Development na
  `:5084` (`Properties/launchSettings.json:3-12`, `Sample` z `appsettings.Development.json:8-10`), `ng serve` na
  `:4200` — jedyny serwer stosujący `web/proxy.conf.json` (`web/angular.json:57`).
- `/health` zwraca 200 bez dotykania bazy (`Program.cs:189`); migracje tylko przez `dotnet ef database update`
  (CLAUDE.md, brak `Database.Migrate()`).
- Frontend loguje automatycznie po rejestracji i przechodzi na `/` (`web/src/app/auth/auth.ts:78-89`,
  `register/register.ts:69`); hasło ≥ 12 znaków, bez potwierdzenia e-maila (`Program.cs:125-148`).
- Selektory: same etykiety, role i tekst wystarczają; brak `data-testid`; stabilne haki `data-status`,
  `data-correct`, `.question-count`, `.progress`, `.feedback`, `.result`, `.last-test` (research §3).
- Bramka commitu: każdy plik `web/` (poza `.md`) uruchamia gałąź web (`.githooks/gates.mjs:58`), a nieśledzony plik
  w zakresie blokuje commit (`.githooks/pre-commit.mjs:45-55`); katalogi wyjściowe Playwrighta nie są ignorowane.
  Vitest, `ng lint` i oba `tsconfig` obejmują tylko `web/src/**`, więc pliki e2e poza `src/` ich nie dotyczą.

## Desired End State

`npm run e2e` w `web/` (przy działającym Dockerze, `.env` i user-secrets z connection stringiem) z zimnego startu
podnosi Postgresa, nakłada migracje, uruchamia API i `ng serve` (albo używa już działających, np. API z VS F5)
i przechodzi jeden test `web/tests/e2e/smoke.spec.ts` na zielono. Dwa celowe złamania (token nie dochodzi do `/api`,
odpytywanie kończy się przed `Ready`) dają czerwony test w oczekiwanym kroku. Plan testów i CLAUDE.md opisują komendę;
test nie jest bramką.

### Key Discoveries:

- Opcje odpowiedzi to zwykłe przyciski, jedno kliknięcie wysyła odpowiedź, a po odpowiedzi ich nazwa dostępna
  zmienia się o „(correct answer)” / „(your answer)” (`web/src/app/test/test.html:12-32`) — klikać po pozycji.
- Kilka `role="status"` naraz: nagłówek `.api-status` (`web/src/app/app.html:4-16`) i statusy strony
  (`article/article.html:8`, `test/test.html:39,45`) — `getByRole('status')` łamie tryb strict; zawężać klasą.
- „Add article” występuje trzy razy (link, nagłówek, przycisk) — zawsze przez rolę.
- `Articles.watch` kończy się po `isFinalStatus` (`web/src/app/articles/articles.ts:73,155`) — miejsce złamania nr 2.
- `withToken` w `web/src/app/auth/auth.interceptor.ts:19-21` — miejsce złamania nr 1.
- Strona artykułu po teście post-add pokazuje „Post-add test: …” i „Completed tests: 1”, ale nie „Last test”
  (`article/article.html:40-54`); wiersz biblioteki pokazuje „Last test: … (post-add)” (`library/article-row.html:22-29`).

## What We're NOT Doing

- Drugiego testu e2e, macierzy stanów wiersza (#3 zostaje w `library.matrix.spec.ts`), ścieżek błędów (#4 zostaje
  w integracji) ani testów wizualnych.
- Projektu `setup` z `storageState`, `E2E_USERNAME`/`E2E_PASSWORD` i `playwright/.auth/` — ryzyko #8 to właśnie
  ścieżka niezalogowana z rejestracją.
- Build + preview — gubi proxy; zostaje `ng serve`.
- Osobnej bazy `rewise_e2e` — test idzie na bazę dev z unikalnym kontem na przebieg (decyzja autora).
- Sprzątania kont po teście — w MVP nie ma usuwania konta; izolację daje unikalne konto i bariera kont.
- Wpięcia e2e do pre-commit, hooka Stop ani CI — §5 planu testów: „recommended”, lokalnie.
- Typecheckingu plików e2e (`tsconfig.e2e.json`, `@types/node`) — Playwright transpiluje sam, zepsuty test pada przy
  uruchomieniu.
- Przeglądarek innych niż Chromium.
- Zmian w kodzie aplikacji poza tymczasowymi złamaniami w fazie 3 (cofane przed commitem).

## Implementation Approach

Faza 1 uruchamia `/10x-e2e-setup` z jawnymi odstępstwami od jego domyślnych ustawień (lista w fazie 1) i zostawia
zielony seed — pierwszy odcinek smoke'a (rejestracja → biblioteka). Faza 2 przez `/10x-e2e testing-e2e-smoke`
rozbudowuje ten sam test do pełnego przepływu (dalej jeden test). Faza 3 dowodzi skuteczności dwoma złamaniami.
Faza 4 aktualizuje dokumentację. Wyrocznia pochodzi z UI i z ocen serwera, nigdy z generatora `Sample`.

## Critical Implementation Details

- **Kolejność przygotowania i serwerów.** Postgres musi być zdrowy, a migracje nałożone, zanim test wyśle
  rejestrację. Jeżeli zainstalowana wersja Playwrighta uruchamia `webServer` przed `globalSetup`, przygotowanie
  (`docker compose up -d --wait postgres` + `dotnet ef database update` z katalogu głównego repo) idzie do skryptu
  `npm run e2e` przed `playwright test` zamiast do `globalSetup` — nadal jedna komenda. Implementujący sprawdza
  kolejność w dokumentacji zainstalowanej wersji i zapisuje wybór w `test-stack.md`. Przygotowanie biegnie także wtedy,
  gdy API jest już uruchomione (VS F5) — migracje są idempotentne.
- **Timeout oczekiwania na `Ready`.** `Sample` czeka 3 s, worker i strona odpytują co 2 s, ponowienie po awarii
  czeka 30 s (`appsettings.json:22-27`). Asercja na `data-status="Ready"` z limitem ok. 30 s; status `Failed` ma
  przerwać test od razu z czytelnym komunikatem, a nie po limicie.
- **Pierwszy start API.** `dotnet run` buduje projekt (do ~60 s na zimno); `webServer.timeout` musi to pokryć.
  Gdy VS trzyma `bin/`, równoległy build może paść — wtedy `reuseExistingServer` używa API z VS.

## Phase 1: Infrastruktura Playwright (`/10x-e2e-setup` z odstępstwami)

### Overview

Zainstalować Playwrighta w `web/`, skonfigurować uruchamianie całego stosu jedną komendą i zostawić zielony seed:
nowe konto → biblioteka. Zapisać ustalenia w `context/foundation/test-stack.md`.

### Changes Required:

#### 1. Instalacja

**File**: `web/package.json`, `web/package-lock.json`

**Intent**: Dodać `@playwright/test` jako devDependency i pobrać Chromium.

**Contract**: `npm i -D @playwright/test` na istniejącym locku (fallback z CLAUDE.md: `npx -y --package=npm@11 -- npm install`);
`npx playwright install chromium`. Skrypt `"e2e"` w `scripts` (patrz punkt 3 — z przygotowaniem albo bez).

#### 2. Konfiguracja

**File**: `web/playwright.config.ts`

**Intent**: Konfiguracja pod ryzyko #8 zamiast domyślnej konfiguracji skilla.

**Contract** — odstępstwa od `/10x-e2e-setup`, każde jawne:
- `testDir: './tests/e2e'`, jeden projekt `chromium`, **bez** projektu `setup` i bez `storageState` (`auth: none`).
- `webServer` jako tablica dwóch wpisów, obu z `reuseExistingServer: true`:
  - API: `dotnet run --project rewise.csproj --launch-profile http` z `cwd` = katalog główny repo, `url`
    `http://localhost:5084/health`, `timeout` pokrywający zimny build.
  - Web: `npm start` (`ng serve`, z proxy), `url` `http://localhost:4200`; **nie** build + preview.
- `baseURL` `http://localhost:4200`; `trace: 'retain-on-failure'`, `screenshot: 'only-on-failure'`; `retries: 0`
  (smoke ma pękać, nie maskować); `workers: 1`.
- Brak pliku env i zmiennych `E2E_*` — test nie potrzebuje danych logowania; connection string API bierze z
  user-secrets jak przy F5.

#### 3. Przygotowanie bazy

**File**: `web/tests/e2e/global-setup.ts` (albo skrypt `e2e` w `web/package.json` — patrz Critical Implementation Details)

**Intent**: Postgres zdrowy i schemat aktualny przed pierwszym żądaniem testu.

**Contract**: `docker compose up -d --wait postgres` i `dotnet ef database update` z katalogu głównego repo; porażka
któregokolwiek kończy przebieg komunikatem nazywającym brakujący warunek (Docker wyłączony, brak `.env`, brak
connection stringa).

#### 4. Ignorowanie artefaktów

**File**: `web/.gitignore`

**Intent**: Bez tego pierwszy przebieg zostawia nieśledzone katalogi w zakresie bramki i blokuje każdy commit web.

**Contract**: `/test-results/`, `/playwright-report/`, `/blob-report/`, `/playwright/.cache/`, `/.playwright-cli/`.

#### 5. Seed

**File**: `web/tests/e2e/smoke.spec.ts`

**Intent**: Pierwszy odcinek jedynego testu: unikalne konto → biblioteka zalogowanego.

**Contract**: e-mail `e2e-<znacznik czasu>-<losowy sufiks>@example.test`, hasło ≥ 12 znaków; `getByLabel('Email')`,
`getByLabel('Password')`, `getByRole('button', { name: 'Create account' })`; asercje: URL `/`, nagłówek „Your library”,
„Logged in as <e-mail>”, przycisk „Log out”. Bez `waitForTimeout`.

#### 6. Wiring agenta i zapis

**File**: `context/foundation/test-stack.md` (nowy, sekcja `## E2E`), ewentualnie `.claude/skills/playwright-cli/`

**Intent**: Zapis tego, co skill ustalił, wraz z odstępstwami i ich powodami.

**Contract**: schemat sekcji `## E2E` ze skilla; pozycje: komenda `npm run e2e`, warunki wstępne (Docker, `.env`,
user-secrets), `ng serve` zamiast preview, `auth: none`, baza dev + unikalne konto, brak sprzątania i dlaczego,
miejsce przygotowania (globalSetup albo skrypt). Wiring `playwright-cli` przez fallback `npx -y @playwright/cli`, jeśli
instalacja globalna na komputerze firmowym jest niedostępna.

### Success Criteria:

#### Automated Verification:

- `npm run e2e` w `web/` z zatrzymanym API i `ng serve` (Docker włączony) — seed zielony, oba serwery wstały same
- `npm run e2e` drugi raz przy działającym API z VS F5 — seed zielony (reuse), nowe konto
- `git status --porcelain web/` po przebiegu nie pokazuje `test-results/` ani `playwright-report/`
- `npm test -- --watch=false`, `npm run lint`, `npm run build` w `web/` zielone (Vitest nie zbiera `tests/e2e`)

#### Manual Verification:

- `context/foundation/test-stack.md` zawiera sekcję `## E2E` z każdym odstępstwem i powodem
- Przebieg z wyłączonym Dockerem kończy się czytelnym komunikatem o Dockerze, nie timeoutem rejestracji

**Implementation Note**: Po zielonych automatach zatrzymać się na potwierdzenie ręcznych punktów. Commit fazy przez
bramkę (`git config core.hooksPath .githooks` aktywne), bez `--no-verify`.

---

## Phase 2: Pełny przepływ smoke (`/10x-e2e testing-e2e-smoke`)

### Overview

Rozbudować seed do pełnego minimalnego przepływu — dalej jeden test, bez stałych opóźnień i bez wyroczni z `Sample`.

### Changes Required:

#### 1. Test przepływu

**File**: `web/tests/e2e/smoke.spec.ts`

**Intent**: Udowodnić, że złożona aplikacja przechodzi rejestrację → artykuł → test post-add → wynik → bibliotekę.

**Contract** — kroki i asercje:
- Biblioteka → `getByRole('link', { name: 'Add article' })` → tytuł unikalny dla przebiegu
  (`getByLabel('Title (optional)')`) i treść ≥ 500 znaków po trim (`getByLabel('Article text')`) →
  `getByRole('button', { name: 'Add article' })` → `waitForURL` na `/articles/<id>`.
- `.article-status` osiąga `data-status="Ready"` (web-first, limit ok. 30 s); `Failed` przerywa test od razu.
- N z `.question-count` („{n} questions” / „1 question”), N ≥ 1.
- `getByRole('button', { name: 'Start test' })` → `/tests/<id>`; dla każdego pytania: `.progress` = „Question i of N”
  (to samo N), kliknięcie pierwszej `.options button.option`, oczekiwanie na `.feedback[data-correct]`, zliczenie
  `true`/`false`, „Next” albo na ostatnim „See result” (`exact: true`). Liczba pytań w pętli = N.
- `.result` = „{c} correct, {i} incorrect”, gdzie c i i równe zliczeniu z informacji zwrotnej i c + i = N;
  `.hint` zawiera „test right after adding the article”.
- Biblioteka (`goto('/')` albo przez linki „Back to …”): wiersz `ul.articles > li` z tytułem przebiegu ma
  `data-status="Ready"`, „N questions” i „Last test: c correct, i incorrect … (post-add)”.
- Lokatory zawężone (klasa/wiersz), nigdy goły `getByRole('status')`; zero `waitForTimeout`; zero stałych „5” i
  znanych poprawnych opcji.

### Success Criteria:

#### Automated Verification:

- `npm run e2e` zielony z zimnego startu
- `npm run e2e` zielony trzy razy z rzędu (bez danych z poprzednich przebiegów — każdy na nowym koncie)
- `grep -n "waitForTimeout\|toHaveCount(5)\|'5 questions'" web/tests/e2e/smoke.spec.ts` nic nie zwraca

#### Manual Verification:

- Przegląd testu: każda oczekiwana wartość pochodzi z UI (N, informacja zwrotna serwera), żadna z `Sample`
- Trace z jednego przebiegu (`--trace on`) pokazuje rejestrację, odpytywanie do `Ready` i odpowiedzi bez mocków

**Implementation Note**: Po zielonych automatach zatrzymać się na potwierdzenie ręcznych punktów.

---

## Phase 3: Dowód skuteczności

### Overview

Pokazać, że test pęka na zerwanym połączeniu między warstwami, w oczekiwanym kroku. Złamania tymczasowe, cofane
przed commitem; wyniki trafiają do Progress i do §6.7 planu testów.

### Changes Required:

#### 1. Złamanie 1 — token nie dochodzi do `/api`

**File**: `web/src/app/auth/auth.interceptor.ts` (tymczasowo)

**Intent**: `withToken` zwraca żądanie bez nagłówka `Authorization`.

**Contract**: oczekiwane: test czerwony po rejestracji (biblioteka nie ładuje się dla zalogowanego / powrót na
`/login`), przed krokiem artykułu. Cofnięcie → zielony.

#### 2. Złamanie 2 — odpytywanie kończy się przed `Ready`

**File**: `web/src/app/articles/articles.ts` (tymczasowo)

**Intent**: `isFinalStatus` uznaje też `Generating` za stan końcowy, więc strona artykułu zatrzymuje się na
„Generating questions…”.

**Contract**: oczekiwane: test czerwony na asercji `data-status="Ready"` (po limicie, z komunikatem pokazującym
`Generating`). Cofnięcie → zielony.

### Success Criteria:

#### Automated Verification:

- Złamanie 1: `npm run e2e` czerwony w kroku po rejestracji
- Złamanie 2: `npm run e2e` czerwony na oczekiwaniu na `Ready`
- Po cofnięciu obu: `git diff --quiet web/src` i `npm run e2e` zielony

#### Manual Verification:

- Komunikaty błędów z obu czerwonych przebiegów wskazują krok, a nie tylko timeout ogólny

**Wyniki (2026-10-05, `E2E_PORT=4210`, oba serwery z zimnego startu):**

- Złamanie 1 (`withToken` bez nagłówka) → czerwony w kroku 1, `smoke.spec.ts:49`: brak „Logged in as <e-mail>”;
  strona pokazuje „Could not load your account.” (401 z `/api/me`). Nagłówek „Your library” i „Log out” są widoczne
  mimo złamania — połączenie łapie dopiero asercja na e-mailu z `/api/me`.
- Złamanie 2 (`isFinalStatus` z `Generating`) → czerwony w kroku 3, `smoke.spec.ts:63`: oczekiwano `Ready|Generation failed`,
  otrzymano „Generating questions… (0 s)” — asercja statusu, nie limit testu (90 s).
- Po cofnięciu obu: `git diff --quiet web/src`, zielony w 21,9 s.

---

## Phase 4: Dokumentacja i plan testów

### Overview

Zapisać, jak uruchamiać i rozszerzać smoke, oraz zamknąć fazę 6 w planie testów.

### Changes Required:

#### 1. Plan testów

**File**: `context/foundation/test-plan.md`

**Intent**: Odzwierciedlić stan po fazie 6.

**Contract**: §3 wiersz 6 → status `complete`; §4 wiersz e2e → Playwright + wersja, `npm run e2e`, jeden test;
§5 wiersz smoke e2e → komenda i warunki wstępne, dalej „recommended”; §6.6 → wzorzec (kiedy, gdzie, wyrocznia z UI
i ocen serwera, pułapki: `role="status"`, nazwy opcji po odpowiedzi, „Add article” × 3, brak sprzątania, `ng serve`
zamiast preview); §6.7 → notka fazy 6 z wynikami obu złamań.

#### 2. CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: Jedna pozycja w `### Commands` — `npm run e2e` w `web/`: co uruchamia, warunki wstępne (Docker, `.env`,
user-secrets), baza dev z kontem na przebieg, nie jest bramką; `test-results/` i `playwright-report/` ignorowane.

**Contract**: nowy punkt listy w `### Commands`; reszta pliku bez zmian.

### Success Criteria:

#### Automated Verification:

- `grep -n "npm run e2e" CLAUDE.md context/foundation/test-plan.md context/foundation/test-stack.md` trafia we wszystkich trzech

#### Manual Verification:

- §6.6 planu testów pozwala dodać kolejny krok do smoke'a bez czytania tego planu

---

## Testing Strategy

### Unit Tests:

- Bez zmian — Vitest dalej pokrywa stany komponentów (#3) na fiksturach kontraktu (#1).

### Integration Tests:

- Bez zmian — ścieżki błędów (#4), bariera (#5) i sygnał doboru (#2) zostają w xUnit + Testcontainers.

### Manual Testing Steps:

1. `npm run e2e` z zimnego startu (API i `ng serve` zatrzymane, Docker włączony).
2. To samo przy API uruchomionym z VS F5.
3. Przebieg z wyłączonym Dockerem — czytelny komunikat.
4. Oba złamania z fazy 3 i ich cofnięcie.

## Performance Considerations

Przebieg z zimnego startu: build API (do ~60 s) + `ng serve` + generowanie `Sample` (~3–7 s) + kilkanaście kliknięć;
na ciepło kilkanaście sekund. Poza bramkami, więc nie wydłuża commitów.

## Migration Notes

Brak zmian schematu. `dotnet ef database update` w przygotowaniu tylko nakłada istniejące migracje na lokalną bazę.

## References

- Research: `context/changes/testing-e2e-smoke/research.md`
- Plan testów: `context/foundation/test-plan.md` §2 #8 (linia 66), §3 Phase 6, §5, §6.6
- Skille: `.claude/skills/10x-e2e-setup/SKILL.md`, `.claude/skills/10x-e2e/SKILL.md`
- Wzorzec dowodu skuteczności: `context/changes/testing-local-quality-gates/plan.md` (faza 3)

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Infrastruktura Playwright (`/10x-e2e-setup` z odstępstwami)

#### Automated

- [x] 1.1 `npm run e2e` w `web/` z zatrzymanym API i `ng serve` (Docker włączony) — seed zielony, oba serwery wstały same — 1756fd2
- [x] 1.2 `npm run e2e` drugi raz przy działającym API z VS F5 — seed zielony (reuse), nowe konto
- [x] 1.3 `git status --porcelain web/` po przebiegu nie pokazuje `test-results/` ani `playwright-report/` — 1756fd2
- [x] 1.4 `npm test -- --watch=false`, `npm run lint`, `npm run build` w `web/` zielone (Vitest nie zbiera `tests/e2e`) — 1756fd2

#### Manual

- [x] 1.5 `context/foundation/test-stack.md` zawiera sekcję `## E2E` z każdym odstępstwem i powodem
- [x] 1.6 Przebieg z wyłączonym Dockerem kończy się czytelnym komunikatem o Dockerze, nie timeoutem rejestracji

### Phase 2: Pełny przepływ smoke (`/10x-e2e testing-e2e-smoke`)

#### Automated

- [x] 2.1 `npm run e2e` zielony z zimnego startu — 9071b4c
- [x] 2.2 `npm run e2e` zielony trzy razy z rzędu (bez danych z poprzednich przebiegów — każdy na nowym koncie) — 9071b4c
- [x] 2.3 `grep -n "waitForTimeout\|toHaveCount(5)\|'5 questions'" web/tests/e2e/smoke.spec.ts` nic nie zwraca — 9071b4c

#### Manual

- [x] 2.4 Przegląd testu: każda oczekiwana wartość pochodzi z UI (N, informacja zwrotna serwera), żadna z `Sample`
- [x] 2.5 Trace z jednego przebiegu (`--trace on`) pokazuje rejestrację, odpytywanie do `Ready` i odpowiedzi bez mocków

### Phase 3: Dowód skuteczności

#### Automated

- [x] 3.1 Złamanie 1: `npm run e2e` czerwony w kroku po rejestracji — 929b160
- [x] 3.2 Złamanie 2: `npm run e2e` czerwony na oczekiwaniu na `Ready` — 929b160
- [x] 3.3 Po cofnięciu obu: `git diff --quiet web/src` i `npm run e2e` zielony — 929b160

#### Manual

- [x] 3.4 Komunikaty błędów z obu czerwonych przebiegów wskazują krok, a nie tylko timeout ogólny

### Phase 4: Dokumentacja i plan testów

#### Automated

- [x] 4.1 `grep -n "npm run e2e" CLAUDE.md context/foundation/test-plan.md context/foundation/test-stack.md` trafia we wszystkich trzech — eb65e67

#### Manual

- [x] 4.2 §6.6 planu testów pozwala dodać kolejny krok do smoke'a bez czytania tego planu
