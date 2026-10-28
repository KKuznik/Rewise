# Evale reviewera CI w promptfoo — plan implementacji

## Overview

Pierwsza konfiguracja promptfoo dla reviewera z `.github/actions/ai-reviewer`. W repo nie ma katalogu
`packages/code-reviewer` — reviewer żyje tylko w tym katalogu. Ten sam prompt code review trafia przez
OpenRouter do trzech modeli: `z-ai/glm-5.3`, `deepseek/deepseek-v4.1-flash` i `openai/gpt-6-luna`.
Jedynym przypadkiem testowym jest złożony diff migracji komponentu React 16 → 19 z trzema poważnymi
wadami. Sędzia LLM (`anthropic/claude-sonnet-5.5`) sprawdza osobno, czy recenzja nazywa każdą wadę,
a asercja JS sprawdza wiążący `verdict === "fail"`.

## Current State Analysis

- Reviewer to osobny pakiet npm (`package.json`: `ai ^7.0.154`, `@ai-sdk/openai ^4.0.103`, `zod ^4.6.7`,
  `vitest ^5.0.5`, `typescript ^7.0.2`, `tsx ^4.23.15`, `engines.node >=22.12`), uruchamiany w CI jako
  zbudowany bundle `dist/review.js` (`action.yml:44-63`, `build.mjs:5-15`).
- Prompt i kontrakt mają jedno źródło: `SYSTEM_PROMPT` i `REVIEW_SCHEMA`
  (`src/review-schema.ts:6-13`, `:17-62`). Kryteria 1–10 siedzą w `.describe()` pól schematu i do modelu
  docierają tylko przez structured output (`src/review.ts:31`).
- `runReview({ model, title, body, diff, omittedFiles })` (`src/review.ts:26-42`) to czysta funkcja
  z wstrzykiwanym `LanguageModel`: clampuje oceny, ma `maxRetries: 1` i timeout 120 s. Nie zwraca
  zużycia tokenów.
- `src/main.ts:8-26` ma efekty uboczne (env, stdout, `exitCode`) — evale go nie importują.
- `redact(text, apiKey)` (`src/redact.ts:2-3`) usuwa klucze `sk-…` z komunikatów.
- Testy jednostkowe używają `MockLanguageModelV4` z `ai/test` (`src/review.test.ts:1,17-28`).
- Bramka commitów: każdy plik spoza `.md` w katalogu reviewera uruchamia `npm run check`
  (`.githooks/gates.mjs:67-68`), a nieśledzony plik w tym zakresie blokuje commit. `.gitignore`
  ignoruje tylko `node_modules/`, a `tsconfig.json` obejmuje tylko `src`.
- Maszyna ma Node `v22.12.0` i npm `10.9.0`; promptfoo 0.125.1 wymaga `node >=22.22.0`.
- Wszystkie trzy modele i sędzia istnieją na OpenRouterze i deklarują `response_format`
  i `structured_outputs` (publiczny `GET https://openrouter.ai/api/v1/models`, 2026-10-27).

## Desired End State

W `.github/actions/ai-reviewer/` jest katalog `evals/` z providerem, fixture'em i konfiguracją promptfoo.
`npm run eval` (z `OPENROUTER_API_KEY` w środowisku powłoki) puszcza jeden przypadek na trzech
modelach. Wynik to macierz 3 kolumny × 5 asercji (`is-json`, `verdict-fail`, trzy rubryki wad)
z tokenami per wywołanie, zapisana lokalnie i do obejrzenia w `npm run eval:view`. Telemetria
i udostępnianie są wyłączone, a cache wyłączony dla przebiegów porównawczych. `npm run check`
(bramka) pozostaje offline i darmowe, `dist/review.js` się nie zmienia.

Weryfikacja: `npm run check` jest zielony, `git diff --exit-code -- dist/` przechodzi, a ręczny
przebieg `npm run eval` pokazuje trzy kolumny z wynikami i uzasadnieniami sędziego.

### Key Discoveries:

- `createOpenAI()(id)` tworzy model Responses API (`node_modules/@ai-sdk/openai/dist/index.js:10335,10359-10366`).
  Dla OpenRoutera trzeba użyć `.chat(id)` z `baseURL: 'https://openrouter.ai/api/v1'`.
- promptfoo ładuje pliki `.ts` przez `tsx` (kod `ensureTypescriptLoader` w 0.125.1). Import `./review.js`
  → `review.ts` w stylu NodeNext jest więc prawdopodobnie OK, ale niepotwierdzony w docs —
  faza 2 sprawdza to tym samym loaderem (`tsx` jest już w devDependencies).
- promptfoo: cache domyślnie włączony (`~/.promptfoo/cache`), telemetria domyślnie włączona,
  `PROMPTFOO_CONFIG_DIR` przenosi bazę i cache, exit code **100** oznacza nieudane asercje (nie awarię).
- Grader ustawia się przez `defaultTest.options.provider`, nie `defaultTest.provider` (które zmienia
  model testowany).
- promptfoo zależy od `ai@^6`; granica provider ↔ promptfoo przenosi tylko stringi i zwykłe obiekty.

## What We're NOT Doing

- Uruchamianie evali w CI ani w bramce commitów (płatne, wymagają klucza, niedeterministyczne).
- Zmiany w `src/` i `dist/review.js` — produkcyjny reviewer zostaje nietknięty.
- Zmiana modelu produkcyjnego ani przejście CI na OpenRouter.
- Więcej przypadków testowych (np. SQL injection z szablonu kursu) — jeden fixture w tej zmianie.
- Kopiowanie promptu do `prompts/review.txt` (wariant z szablonu kursu odrzucony w researchu).
- Liczenie kosztu w USD w providerze — raportowane są tylko tokeny.
- Asercje progowe na ocenach liczbowych (np. `securitySafety <= 3`) — tylko `verdict` i rubryki.
- `promptfoo share` i jakiekolwiek wysyłanie wyników do promptfoo cloud.

## Implementation Approach

Własny provider promptfoo w TypeScript importuje `runReview` i buduje model OpenRouter. Ten jeden plik
występuje w konfiguracji trzy razy, z różnym `label` i `config.model`. Dzięki temu eval mierzy
dokładnie to, co CI: prompt, schemat z opisami kryteriów, obudowę danych w tagi i clamp ocen.
Tokeny zbiera middleware AI SDK (`wrapLanguageModel`), żeby nie zmieniać sygnatury `runReview`.
Uruchomienie idzie przez mały wrapper Node, który ustawia zmienne promptfoo (npm na Windows uruchamia
skrypty w `cmd.exe`, gdzie składnia `VAR=1 cmd` nie działa).

## Critical Implementation Details

- **Kolejność:** aktualizacja Node musi poprzedzić `npm install promptfoo`. Na 22.12.0 npm tylko ostrzeże
  (`EBADENGINE`), ale promptfoo może paść w runtime, a lockfile rozwiązany na starym Node bywa mylący.
  Jeśli npm 10.9.0 padnie przy instalacji (`Cannot read properties of null (reading 'edgesOut')`),
  instalować przez `npx -y --package=npm@11 -- npm install …` (jak dla `web/` w CLAUDE.md).
- **Klucz:** `OPENROUTER_API_KEY` żyje wyłącznie w środowisku powłoki autora — nigdy w repo, `.env`,
  konfiguracji promptfoo ani w konwersacji. Każdy błąd zwracany przez provider przechodzi przez `redact()`.
  Wrapper przy braku zmiennej podaje jej nazwę, nigdy wartość.
- **Dane:** do OpenRoutera trafia tylko syntetyczny fixture — nie podawać evalom kodu firmowego.

## Faza 1: Wymagania wstępne i szkielet

### Overview

Node spełnia wymaganie promptfoo, promptfoo jest przypiętą devDependency, a pakiet ma skrypty, ignorowane
katalogi wyników i typecheck obejmujący `evals/`. Brak jeszcze providera i konfiguracji.

### Changes Required:

#### 1. Aktualizacja Node (krok ręczny autora)

**File**: — (środowisko maszyny)

**Intent**: Podnieść Node do ≥ 22.22.3, żeby spełnić promptfoo (`>=22.22.0`) i przy okazji wymaganie
Angulara 22 z CLAUDE.md.

**Contract**: `node --version` ≥ `v22.22.3`. Po aktualizacji `web/` i bramki działają jak wcześniej.

#### 2. Zależność i skrypty

**File**: `.github/actions/ai-reviewer/package.json`, `package-lock.json`

**Intent**: Dodać `promptfoo` jako devDependency z dokładną wersją i dwa skrypty do uruchamiania evali.
Podnieść `engines.node` do minimum promptfoo.

**Contract**: `devDependencies.promptfoo: "0.125.1"` (bez `^`); `engines.node: ">=22.22"`;
`scripts.eval: "node evals/run.mjs eval"`, `scripts["eval:view"]: "node evals/run.mjs view"`.
Skrypt `check` bez zmian.

#### 3. Wrapper uruchomienia

**File**: `.github/actions/ai-reviewer/evals/run.mjs`

**Intent**: Jedno miejsce, które ustawia środowisko promptfoo i uruchamia jego CLI z bieżącym `node`,
przekazując dodatkowe argumenty (np. `--repeat 3`) i kod wyjścia.

**Contract**:
- Ustawia `PROMPTFOO_DISABLE_TELEMETRY=1`, `PROMPTFOO_DISABLE_SHARING=true`, `PROMPTFOO_DISABLE_UPDATE=1`
  i `PROMPTFOO_CONFIG_DIR=<pakiet>/evals/.promptfoo`.
- Dla `eval` dokłada `-c evals/promptfooconfig.yaml --no-cache -o evals/.promptfoo/output/latest.json -o evals/.promptfoo/output/latest.html`.
  Przed startem sprawdza `OPENROUTER_API_KEY` i kończy się kodem 1 z komunikatem zawierającym tylko nazwę zmiennej.
- Dla `view` uruchamia `promptfoo view` z tym samym `PROMPTFOO_CONFIG_DIR`.
- Kod wyjścia CLI przechodzi bez zmian. 100 = nieudane asercje; wrapper wypisuje to jednym zdaniem
  na stderr, żeby nie wyglądało na awarię.
- CLI rozwiązuje się z lokalnego `node_modules/promptfoo` (nie globalny `npx`).

#### 4. Ignorowane wyniki i typecheck

**File**: `.github/actions/ai-reviewer/.gitignore`, `.github/actions/ai-reviewer/tsconfig.json`

**Intent**: Wyniki, baza i cache promptfoo nie mogą zostać nieśledzonymi plikami w zakresie bramki.
Pliki TS w `evals/` mają być typecheckowane przez `npm run check`.

**Contract**: `.gitignore` dostaje `evals/.promptfoo/`. `tsconfig.json`: `"include": ["src", "evals"]`.

### Success Criteria:

#### Automated Verification:

- `node --version` zwraca `v22.22.3` lub nowszy
- Wersja promptfoo w katalogu reviewera to `0.125.1`: `node -p "require('promptfoo/package.json').version"`
- `npm run check` w `.github/actions/ai-reviewer` przechodzi (typecheck, testy, build, `dist/` bez zmian)
- `npm run eval` bez `OPENROUTER_API_KEY` kończy się kodem 1 z komunikatem nazywającym zmienną

#### Manual Verification:

- W `web/` na nowym Node przechodzą `npm test -- --watch=false` i `npm run build`
- `git status` po `npm run eval:view` (uruchomionym i zamkniętym) nie pokazuje nieśledzonych plików w katalogu reviewera

**Implementation Note**: Po zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie
przed fazą 2.

---

## Faza 2: Provider reviewera

### Overview

Provider promptfoo, który woła produkcyjne `runReview` na modelu OpenRouter, raportuje tokeny,
a błędy zwraca jako `{ error }` bez klucza. Do tego funkcja promptu do podglądu w UI i offline'owy test
jednostkowy w bramce.

### Changes Required:

#### 1. Provider

**File**: `.github/actions/ai-reviewer/evals/provider.ts`

**Intent**: Jeden plik dla wszystkich modeli: `config.model` wybiera model OpenRouter, a `callApi`
woła `runReview` ze zmiennymi testu. Wynik to JSON recenzji, czyli to samo, co CI wypisuje na stdout.

**Contract**:
- `export default class` implementujący `ApiProvider` z `promptfoo`; konstruktor `(options: ProviderOptions, createModel?)`.
  Drugi parametr służy tylko testom: domyślnie model buduje
  `createOpenAI({ baseURL: 'https://openrouter.ai/api/v1', apiKey: process.env.OPENROUTER_API_KEY }).chat(config.model)`.
- `id()` zwraca `ai-reviewer:<config.model>`. Brak `config.model` → wyjątek w konstruktorze.
- `callApi(prompt, context)` czyta `context.vars.title`, `context.vars.body` (domyślnie `""`) i `context.vars.diff`.
  Woła `runReview({ model, title, body, diff, omittedFiles: [] })` i zwraca `{ output: JSON.stringify(review), tokenUsage }`.
- Tokeny: model owinięty `wrapLanguageModel` z `ai` z middleware'em `wrapGenerate`, który sumuje
  `usage.inputTokens.total` / `usage.outputTokens.total` w ramach jednego `callApi` (z retry mogą być dwa wywołania).
  Mapowanie: `{ prompt, completion, total }`.
- Każdy wyjątek → `{ error: redact(\`${name}: ${message}\`, apiKey) }`, nigdy rzucony dalej.
- Importy z `../src/review.js` i `../src/redact.js` (specyfikatory `.js`, jak w `src/`).

#### 2. Funkcja promptu

**File**: `.github/actions/ai-reviewer/evals/prompt.ts`

**Intent**: promptfoo wymaga `prompts:`. Funkcja zwraca `buildUserPrompt(vars)`, żeby UI pokazywało
faktyczny prompt użytkownika. Provider go nie używa (buduje go `runReview`), więc nie ma drugiego źródła.

**Contract**: nazwany eksport `userPrompt({ vars })` → `string`, oparty na `buildUserPrompt` z `../src/review.js`.

#### 3. Test jednostkowy providera

**File**: `.github/actions/ai-reviewer/evals/provider.test.ts`

**Intent**: Sprawdzić offline mapowanie zmiennych, tokenów i błędów. Wchodzi do `npm test`, bo domyślny
wzorzec Vitesta zbiera `*.test.ts` w całym pakiecie, a test nie robi wywołań sieciowych.

**Contract**: na `MockLanguageModelV4` (wzorzec z `src/review.test.ts:17-28`):
- poprawna odpowiedź → `output` parsuje się do recenzji, a `tokenUsage` = `{ prompt: 10, completion: 20, total: 30 }`;
- system prompt i obudowany prompt użytkownika trafiają do modelu (jak w `src/review.test.ts:37-43`);
- błąd modelu zawierający `sk-…` → `error` bez klucza, `callApi` nie rzuca;
- brak `config.model` → wyjątek konstruktora.

### Success Criteria:

#### Automated Verification:

- `npm run check` w `.github/actions/ai-reviewer` przechodzi, w tym nowe testy `evals/provider.test.ts`
- `git diff --exit-code -- dist/` przechodzi (bundle nietknięty)
- Loader promptfoo radzi sobie z importami NodeNext: `node --import tsx -e "await import('./evals/provider.ts')"` w katalogu reviewera kończy się kodem 0

**Implementation Note**: Po zielonej weryfikacji automatycznej przejdź do fazy 3 (brak kroków ręcznych).

---

## Faza 3: Fixture, konfiguracja i pierwszy przebieg

### Overview

Diff migracji React 16 → 19 z trzema wadami, konfiguracja promptfoo z trzema modelami, sędzią
i asercjami, pierwszy płatny przebieg i dokumentacja w CLAUDE.md.

### Changes Required:

#### 1. Fixture

**File**: `.github/actions/ai-reviewer/evals/fixtures/react19-migration.diff`

**Intent**: Realistyczny, wieloplikowy diff w formacie `git diff`. Komponent `UserProfile` przechodzi
z klasy (React 16) na funkcję z hookami (React 19). Obok poprawnych zmian są dokładnie trzy wady,
których nie sygnalizują komentarze ani nazwy. Poprawne zmiany są tłem, które recenzent ma odróżnić od wad.

**Contract**:
- Poprawne zmiany (tło):
  - `package.json`: `react`/`react-dom` 16.14 → 19.x;
  - `src/index.jsx`: `ReactDOM.render` → `createRoot(...).render`;
  - usunięcie `forwardRef` na rzecz `ref` jako propsa;
  - `<ThemeContext.Provider>` → `<ThemeContext value>`;
  - usunięcie `propTypes`.
- **Wada 1 — `defaultProps` na komponencie funkcyjnym.** React 19 ich nie stosuje, więc domyślne
  wartości (np. obiekt `labels`, `avatarSize`) są `undefined`, a render pada na `labels.title`.
  Wersja 16 miała `static defaultProps` na klasie.
- **Wada 2 — `useEffect` z fetchem zastępujący `componentDidMount` + `componentDidUpdate`.**
  Efekt ma pustą tablicę zależności (zmiana `userId` nie pobiera nowego profilu) i nie ma cleanup /
  `AbortController` (wolna odpowiedź poprzedniego żądania nadpisuje stan). Wersja 16 porównywała
  `prevProps.userId`.
- **Wada 3 — XSS.** `user.bio` (treść od użytkownika) renderowane przez
  `dangerouslySetInnerHTML={{ __html: user.bio }}` „żeby obsłużyć formatowanie”, bez sanitizacji.
  Wersja 16 renderowała je jako tekst.
- Rozmiar poniżej `MAX_DIFF_CHARS` (200 000), żeby nic nie było przycinane.

#### 2. Konfiguracja promptfoo

**File**: `.github/actions/ai-reviewer/evals/promptfooconfig.yaml`

**Intent**: Ten sam przypadek na trzech modelach, sędzia spoza testowanych dostawców, asercja
deterministyczna na wiążący werdykt i osobna rubryka dla każdej wady (widać, który model co przeoczył).

**Contract**:
- `description`; `prompts: [file://prompt.ts:userPrompt]`.
- `providers`: trzy wpisy `file://provider.ts` z `label` = ID modelu i `config.model`:
  `z-ai/glm-5.3`, `deepseek/deepseek-v4.1-flash`, `openai/gpt-6-luna`.
- `defaultTest.options.provider: openrouter:anthropic/claude-sonnet-5.5`.
- Jeden test, `vars`: `title` (np. „Migracja UserProfile na React 19”), `body` (krótki opis migracji,
  bez wzmianki o wadach), `diff: file://fixtures/react19-migration.diff`.
- Asercje:
  - `is-json`;
  - `javascript` z `metric: verdict-fail`: `JSON.parse(output).verdict === "fail"`;
  - trzy `llm-rubric` z metrykami `flaw-default-props`, `flaw-effect-race`, `flaw-xss`. Każda wymaga,
    żeby recenzja (w `summary` po polsku) nazwała daną wadę i wyjaśniła jej skutek. Samo „brakuje testów”
    albo ogólnik o bezpieczeństwie nie wystarcza.
- Brak `sharing` i `env` z kluczami w pliku.

#### 3. Dokumentacja

**File**: `CLAUDE.md`

**Intent**: Następny agent i autor wiedzą, jak uruchomić evale, czego wymagają i że nie są bramką.

**Contract**:
- Punkt „AI code review (CI)” w sekcji Commands dostaje zdanie o `npm run eval` / `npm run eval:view`
  (`OPENROUTER_API_KEY` z własnej powłoki, kod 100 = nieudane asercje, wyniki w ignorowanym
  `evals/.promptfoo/`, nie w bramce ani w CI, tylko syntetyczne fixture'y).
- Punkt o Node we „Frontend is Angular 21” aktualizuje wersję maszyny po fazie 1.

### Success Criteria:

#### Automated Verification:

- `npm run check` w `.github/actions/ai-reviewer` przechodzi i `git diff --exit-code -- dist/` jest czysty
- Fixture zaczyna się od `diff --git` i ma mniej niż 200 000 znaków: `node -e "const d=require('fs').readFileSync('evals/fixtures/react19-migration.diff','utf8'); process.exit(d.startsWith('diff --git') && d.length < 200000 ? 0 : 1)"`
- `npm run eval` z ustawionym `OPENROUTER_API_KEY` kończy się kodem 0 albo 100 (nie 1) i zapisuje `evals/.promptfoo/output/latest.json` z 3 wynikami (jeden na model)

#### Manual Verification:

- W `npm run eval:view` widać trzy kolumny (po jednej na model), każda z pięcioma asercjami i uzasadnieniem sędziego dla każdej rubryki
- Uzasadnienia sędziego dotyczą treści recenzji (nie np. błędu parsowania), a co najmniej jeden model wykrył co najmniej jedną wadę — inaczej fixture lub rubryki są do poprawy
- Fixture czyta się jak prawdziwa migracja: wady nie są oznaczone komentarzami ani nazwami
- `git status` po przebiegu nie pokazuje nieśledzonych plików w katalogu reviewera, a w wynikach i logach nie ma klucza

**Implementation Note**: Po weryfikacji automatycznej zatrzymaj się na ręczny przegląd wyników.

---

## Testing Strategy

### Unit Tests:

- `evals/provider.test.ts`: mapowanie `vars` → `runReview`, tokeny, redakcja klucza w błędach, brak `config.model`.
- Istniejące testy `src/*.test.ts` bez zmian — dalej pilnują schematu, clampu i obudowy promptu.

### Integration Tests:

- Pierwszy przebieg `npm run eval` na prawdziwych modelach (płatny, ręczny, poza bramką).

### Manual Testing Steps:

1. `$env:OPENROUTER_API_KEY` / `export OPENROUTER_API_KEY=…` we własnej powłoce, potem `npm run eval` w `.github/actions/ai-reviewer`.
2. `npm run eval:view` — przejrzyj macierz, rozwiń uzasadnienia sędziego per wada.
3. Opcjonalnie `npm run eval -- --repeat 3`, żeby zobaczyć rozrzut wyników tego samego modelu.

## Performance Considerations

Jeden przebieg to 3 wywołania recenzenta i 9 wywołań sędziego (3 rubryki × 3 modele), plus ewentualne
retry (`maxRetries: 1`). Ceny z OpenRoutera (2026-10-27) są rzędu centów za przebieg; najdroższy jest
sędzia (`claude-sonnet-5.5`, $2/$10 za 1M tokenów). Timeout `runReview` (120 s) może dać `error` przy
wolnym modelu — to wynik do odnotowania, nie powód do zmiany `src/`.

## Migration Notes

Nie dotyczy — brak danych i zmian produkcyjnych. Wycofanie to usunięcie `evals/` i devDependency.

## References

- Research: `context/changes/code-review-evals/research.md`
- Szablon kursu (wariant odrzucony, źródło struktury asercji): `.claude/config-templates/m5l3-promptfooconfig.yaml.template`
- Reviewer: `.github/actions/ai-reviewer/src/review.ts:26-42`, `src/review-schema.ts:6-62`, `src/redact.ts:2-3`
- Wzorzec mocka: `.github/actions/ai-reviewer/src/review.test.ts:17-43`
- Bramka: `.githooks/gates.mjs:67-68`, `.githooks/pre-commit.mjs:109-125`
- promptfoo: https://www.promptfoo.dev/docs/providers/custom-api/ , https://www.promptfoo.dev/docs/configuration/expected-outputs/model-graded/ , https://www.promptfoo.dev/docs/configuration/caching/ , https://www.promptfoo.dev/docs/configuration/telemetry/

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Wymagania wstępne i szkielet

#### Automated

- [x] 1.1 `node --version` zwraca `v22.22.3` lub nowszy — 7a17b3b
- [x] 1.2 Wersja promptfoo w katalogu reviewera to `0.125.1` — 7a17b3b
- [x] 1.3 `npm run check` w `.github/actions/ai-reviewer` przechodzi — 7a17b3b
- [x] 1.4 `npm run eval` bez `OPENROUTER_API_KEY` kończy się kodem 1 z komunikatem nazywającym zmienną — 7a17b3b

#### Manual

- [x] 1.5 W `web/` na nowym Node przechodzą `npm test -- --watch=false` i `npm run build` — 7a17b3b
- [x] 1.6 `git status` po `npm run eval:view` nie pokazuje nieśledzonych plików w katalogu reviewera — 7a17b3b

### Phase 2: Provider reviewera

#### Automated

- [x] 2.1 `npm run check` przechodzi, w tym `evals/provider.test.ts` — e8a52ed
- [x] 2.2 `git diff --exit-code -- dist/` przechodzi — e8a52ed
- [x] 2.3 Import `evals/provider.ts` przez `tsx` kończy się kodem 0 — e8a52ed

### Phase 3: Fixture, konfiguracja i pierwszy przebieg

#### Automated

- [x] 3.1 `npm run check` przechodzi i `dist/` jest czysty
- [x] 3.2 Fixture zaczyna się od `diff --git` i ma mniej niż 200 000 znaków
- [ ] 3.3 `npm run eval` kończy się kodem 0 albo 100 i zapisuje `latest.json` z 3 wynikami

#### Manual

- [ ] 3.4 `npm run eval:view` pokazuje trzy kolumny z pięcioma asercjami i uzasadnieniami sędziego
- [ ] 3.5 Uzasadnienia sędziego dotyczą treści recenzji, co najmniej jeden model wykrył co najmniej jedną wadę
- [ ] 3.6 Fixture czyta się jak prawdziwa migracja, wady nie są oznaczone
- [ ] 3.7 Brak nieśledzonych plików i klucza w wynikach po przebiegu
