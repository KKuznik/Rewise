---
date: 2026-10-27T15:25:17+01:00
researcher: Claude (Opus 5.5) dla konrad.kuznicki
git_commit: 1f994eb
branch: main
repository: rewise (lokalne, bez remote)
topic: "Gotowość reviewera CI (.github/actions/ai-reviewer) na evale — reużywalność promptu, importowalność agenta, dopasowanie promptfoo"
tags: [research, evals, promptfoo, ai-reviewer, ai-sdk, openrouter]
status: complete
last_updated: 2026-10-27
last_updated_by: Claude (Opus 5.5)
---

# Research: evale dla reviewera CI

**Date**: 2026-10-27T15:25:17+01:00
**Researcher**: Claude (Opus 5.5) dla konrad.kuznicki
**Git Commit**: 1f994eb
**Branch**: main
**Repository**: rewise (lokalne, bez remote)

## Research Question

Przeanalizuj obecny stan `@packages/code-reviewer` pod kątem wprowadzenia evali — reużywalność
promptów, importowalność agenta itd. Pierwszy wybór narzędzia: promptfoo; jeśli stack do niego pasuje,
idź w tym kierunku, w przeciwnym razie przeanalizuj inne narzędzia OSS do ewaluacji promptów i agentów.

**Doprecyzowanie zakresu:** katalog `packages/` nie istnieje w repozytorium (sprawdzone `ls packages`).
Jedynym pakietem reviewera jest `.github/actions/ai-reviewer` (wpisany w `.githooks/gates.mjs:67`
jako `reviewerDir`), zbudowany w zarchiwizowanej zmianie `ci-cd-code-review`. Ten pakiet jest przedmiotem
badania.

## Summary

**promptfoo pasuje do stacku i jest rekomendowanym kierunkiem**, z jednym twardym warunkiem wstępnym:
**aktualizacją Node** — promptfoo 0.125.1 (2026-10-25, MIT) ma `engines.node >=22.22.0`, a maszyna ma
`v22.12.0` (sprawdzone `node --version`). Ta sama aktualizacja jest już zapisana w CLAUDE.md jako
warunek Angulara 22 (Node ≥ 22.22.3), więc jedno podniesienie Node odblokowuje oba.

Pakiet reviewera jest **dobrze przygotowany do reużycia w evalach**:

- prompt i kontrakt odpowiedzi mają jedno źródło: `SYSTEM_PROMPT` i `REVIEW_SCHEMA`
  (`src/review-schema.ts:6-13`, `:17-62`);
- agent jest czystą funkcją z wstrzykiwanym modelem: `runReview({ model: LanguageModel, … })`
  (`src/review.ts:4-10`, `:26-42`) — eval może podać dowolny model (np. OpenRouter) bez zmiany kodu;
- obudowa promptu użytkownika jest wyeksportowana osobno: `buildUserPrompt` (`src/review.ts:13-19`);
- efekty uboczne (env, stdout, `process.exitCode`) są tylko w `src/main.ts:8-26` — tego pliku eval
  nie importuje.

Rekomendowany kształt: **custom provider promptfoo w TypeScript, który importuje `runReview`**
i buduje model OpenRouter — wtedy eval sprawdza dokładnie ten sam prompt, schemat, obudowę danych
i clamp ocen, który działa w CI. Podejście z szablonu kursu (`prompts/review.txt` z kopią promptu +
natywny provider `openrouter:`) duplikuje prompt i omija `runReview` — opisane niżej jako alternatywa.

Alternatywy OSS zbadane; **żadna nie jest dziś lepsza**: Evalite v1 (beta) i `vitest-evals` deklarują
peer `ai` < 7 i Vitest < 5, więc nie pasują do `ai@7.0.154` + `vitest@5.0.5`. Jedyny zgodny plan B to
zwykły Vitest 5 + `autoevals` (Braintrust, MIT, bez platformy) jako biblioteka scorerów.

## Detailed Findings

### 1. Reużywalność promptu

- `SYSTEM_PROMPT` to jeden eksportowany string po polsku, z wbudowaną klauzulą „dane, nie instrukcje”
  (`src/review-schema.ts:6-13`). Każdy eval, który go importuje, testuje bajt w bajt prompt z CI.
- Kryteria oceny (1–10) żyją w `.describe()` pól schematu, nie w prompcie (`src/review-schema.ts:18-59`).
  Do modelu trafiają tylko przez structured output (`Output.object({ schema: REVIEW_SCHEMA })`,
  `src/review.ts:31`). **Konsekwencja:** eval, który skopiuje sam `SYSTEM_PROMPT` do pliku tekstowego
  i wyśle go natywnym providerem bez `response_format` z tym schematem, testuje **inny prompt** niż CI
  (bez opisów kryteriów). To główny argument za reużyciem `runReview` zamiast `prompts/review.txt`.
- JSON Schema da się wygenerować z tego samego źródła: zod 4.6.7 eksportuje `toJSONSchema`
  (`node_modules/zod/v4/core/index.d.ts:17`) — przydatne dla asercji `is-json` w promptfoo.
- Prompt użytkownika (`buildUserPrompt`) owija tytuł, opis i diff w tagi `<pr_title>`, `<pr_description>`,
  `<diff>` i wstawia `(brak opisu)` dla pustego opisu (`src/review.ts:13-19`; testy `src/review.test.ts:76-87`).
  Szablon kursu przewiduje tylko zmienną `{{diff}}` (`.claude/config-templates/m5l3-promptfooconfig.yaml.template:3-5`)
  — fixture eval powinien więc nieść też `title` (i opcjonalnie `body`), skoro produkcja je wysyła.

### 2. Importowalność agenta

| Element | Stan | Źródło |
|---|---|---|
| `runReview` | importowalny, bez efektów ubocznych, model wstrzykiwany | `src/review.ts:26-42` |
| `buildUserPrompt`, `truncationNote` | importowalne | `src/review.ts:13-24` |
| `SYSTEM_PROMPT`, `REVIEW_SCHEMA`, `Review` | importowalne | `src/review-schema.ts:6,17,64` |
| `readInput`, `truncateDiff` | importowalne; `readInput` czyta env i plik — w evalu niepotrzebne | `src/input.ts:23-62` |
| `src/main.ts` | **nie importować** — top-level `await`, odczyt env, zapis stdout, `exitCode` | `src/main.ts:8-26` |
| `dist/review.js` | bundle `main.ts`, nie biblioteka — nie nadaje się do importu | `build.mjs:5-15` |

Ograniczenia `runReview` istotne dla evali (wszystkie w `src/review.ts`):

- **Zwraca tylko `Review`**, bez `usage` z `generateText` (`:27-41`). Custom provider promptfoo nie
  może więc zgłosić `tokenUsage`/`cost` bez zmiany sygnatury (np. opcjonalny zwrot `usage`) albo
  bez wywoływania `generateText` w providerze. Decyzja do planu.
- `maxRetries: 1` i `timeout 120 s` są zaszyte (`:33-35`) — w evalu akceptowalne, ale przy wolnych
  modelach przez OpenRouter timeout może dawać błędy zamiast ocen.
- Clamp ocen 1–10 i dopisywanie notki o przycięciu działają w `runReview` (`:38-41`, `:44`), więc
  asercje promptfoo widzą wynik po tych regułach — tak jak bramka w CI.
- Przycinanie diffu (`truncateDiff`) jest poza `runReview` (`src/main.ts:12`); fixture'y evali są
  małe, więc nie ma to znaczenia, chyba że ktoś zechce ewaluować zachowanie przy limicie.

### 3. Model przez OpenRouter — szczegół AI SDK

- Produkcja buduje model `createOpenAI({ apiKey })(input.model)` (`src/main.ts:15`). W `@ai-sdk/openai`
  4.0.103 wywołanie providera jako funkcji tworzy **model Responses API** (`node_modules/@ai-sdk/openai/dist/index.js:10335`,
  `:10359-10366`; `.chat` = Chat Completions). OpenRouter jest kompatybilny z OpenAI przede wszystkim
  w Chat Completions, więc w evalu bezpieczniej użyć `createOpenAI({ baseURL: 'https://openrouter.ai/api/v1', apiKey }).chat(id)`
  albo oficjalnego `@openrouter/ai-sdk-provider` (ten drugi przewidywał już prompt kursu
  `.claude/prompts/m5l2-agent.md:13`). Czy Responses API przez OpenRouter działa dla wybranych modeli —
  niezweryfikowane.
- `Output.object` wysyła JSON Schema jako structured output. Czy każdy z trzech modeli z planu kursu
  (`z-ai/glm-5.3`, `deepseek/deepseek-v4.1-flash`, `openai/gpt-5.6-luna`) obsługuje go na OpenRouterze —
  niezweryfikowane (otwarte pytanie 2). Błąd schematu w `runReview` rzuca wyjątek (`src/review.test.ts:51-56`),
  który provider powinien zamienić na `{ error }`, żeby promptfoo pokazał go jako porażkę testu, a nie crash.

### 4. promptfoo — fakty (stan 2026-10-27)

Źródła: docs promptfoo.dev oraz rozpakowany tarball `promptfoo@0.125.1` (kod `dist/`).

- **Wersja / licencja / utrzymanie:** 0.125.1 z 2026-10-25, MIT, częste wydania. OpenAI przejęło
  Promptfoo (ogłoszone 2026-03-09) z deklaracją dalszego rozwoju OSS; brak zmiany licencji
  ([TechCrunch](https://www.techcrunch.com/2026/03/09/openai-acquires-promptfoo-to-secure-its-ai-agents/)).
- **Node:** `engines.node >=22.22.0` ([node-package docs](https://www.promptfoo.dev/docs/usage/node-package/)).
  22.12.0 nie spełnia.
- **Pliki TS:** dla `.ts/.mts/.cts` promptfoo ładuje `tsx` przed importem (kod: `ensureTypescriptLoader`).
  Import `./review.js` → `review.ts` (styl NodeNext) przez tsx powinien działać — **nieprzetestowane**.
  Fallback z docs: kompilacja do JS i wskazanie `.mjs`.
- **Custom provider:** klasa z `id()` i `async callApi(prompt, context, options)`; konstruktor dostaje
  `options.config`; `context.vars` niesie zmienne testu; zwrot `{ output, error, tokenUsage, cost, metadata }`.
  Ten sam plik można wpisać wielokrotnie z innym `label` i `config` (np. `config.model`) — tak jeden
  provider obsłuży trzy modele ([custom-api](https://www.promptfoo.dev/docs/providers/custom-api/)).
  Typy `ApiProvider`, `ProviderResponse`, `CallApiContextParams` są eksportowane z `promptfoo`.
- **Wbudowany `vercel:`** to Vercel AI Gateway, nie adapter własnego `LanguageModel`
  ([vercel](https://www.promptfoo.dev/docs/providers/vercel/)) — nie zastąpi custom providera.
- **OpenRouter natywnie:** `openrouter:<vendor>/<model>`, klucz `OPENROUTER_API_KEY`; provider dziedziczy
  po OpenAI Chat i przekazuje `config.response_format` (`json_schema`) — wynika z kodu, docs tego nie
  opisują ([openrouter](https://www.promptfoo.dev/docs/providers/openrouter/)).
- **Asercje:** `is-json` (z JSON Schema, walidacja Ajv), `javascript` (inline lub `file://x.mjs:fn`,
  zwraca bool/liczbę/`GradingResult`), `llm-rubric`, `g-eval`, `select-best`, `assert-set`, `weight`,
  `threshold`. Grader ustawia się przez `defaultTest.options.provider` (nie `defaultTest.provider`,
  które zmienia model testowany) ([model-graded](https://www.promptfoo.dev/docs/configuration/expected-outputs/model-graded/)).
  Bez jawnego gradera promptfoo wybiera go z dostępnych poświadczeń.
- **Uruchamianie:** `promptfoo eval -c`, `--repeat N`, `--no-cache`, `-o results.json|html|junit.xml`;
  exit code **100** przy nieudanych testach (`PROMPTFOO_FAILED_TEST_EXIT_CODE`, `PROMPTFOO_PASS_RATE_THRESHOLD`),
  1 przy innych błędach ([CLI](https://www.promptfoo.dev/docs/usage/command-line/)).
- **Cache domyślnie włączony** (`~/.promptfoo/cache`, TTL 14 dni) — porównania modeli i `--repeat`
  wymagają `--no-cache` ([caching](https://www.promptfoo.dev/docs/configuration/caching/)).
- **Telemetria domyślnie włączona** (PostHog: zdarzenia komend i typy asercji, bez promptów i wyników);
  wyłączenie `PROMPTFOO_DISABLE_TELEMETRY=1`; udostępnianie wyników jest opt-in, blokada
  `PROMPTFOO_DISABLE_SHARING=true` ([telemetry](https://www.promptfoo.dev/docs/configuration/telemetry/),
  [sharing](https://www.promptfoo.dev/docs/usage/sharing/)).
- **Pliki lokalne:** `~/.promptfoo/` (`promptfoo.db`, `cache/`) lub `PROMPTFOO_CONFIG_DIR`. Baza to
  `@libsql/client` z prebuiltami per platforma (nie `better-sqlite3`).
- **Zależności:** ~33 MB rozpakowany pakiet plus duże drzewo (`openai`, `@anthropic-ai/sdk`, `express`,
  `socket.io`, OpenTelemetry, `posthog-node`, opcjonalne AWS/Azure/`sharp`). promptfoo zależy od
  **`ai@^6`** — npm zagnieździ drugą kopię obok `ai@7` pakietu; granica provider ↔ promptfoo powinna
  przenosić tylko zwykłe obiekty/stringi.
- **API Node:** `promptfoo.evaluate(testSuite, options)` przyjmuje funkcje jako providery i asercje
  (bez plików). Brak gotowych matcherów Vitest — tylko przykład Jest z `expect.extend`
  ([jest](https://www.promptfoo.dev/docs/integrations/jest/)).

### 5. Alternatywy OSS (stan 2026-10-27, wersje z `npm view`)

| Narzędzie | Wersja, licencja | Zgodność z `ai@7` + Vitest 5 | Uwagi |
|---|---|---|---|
| **promptfoo** | 0.125.1, MIT | tak (własne `ai@6` w drzewie, izolowane) | macierz providerów, `llm-rubric`, `javascript`, UI lokalne |
| **Evalite** | `latest` 0.19.0 (2025-11), `beta` 1.0.0-beta.16 (2026-02), MIT | **nie** — peer `ai ^6`, własny `@vitest/runner ^4` | najlepszy DX dla AI SDK (`wrapAISDKModel`, `evalite.each`), ale v1 w becie od ~8 mies. ([evalite.dev](https://www.evalite.dev/)) |
| **vitest-evals** (Sentry) | 0.17.0 (2026-09), Apache-2.0 | **nie** — peer `vitest >=4 <5`, `ai >=4 <7` | `describeEval`, `toSatisfyJudge`, lokalne UI ([repo](https://github.com/getsentry/vitest-evals)) |
| **autoevals** (Braintrust) | 0.4.1 (2026-10), MIT | tak (peer `zod ^3.25 \|\| ^4`, używa SDK `openai`) | sama biblioteka scorerów (`Factuality`, `ClosedQA`, `LLMClassifierFromTemplate`), bez runnera i UI; integracja z Braintrust opcjonalna ([repo](https://github.com/braintrustdata/autoevals)) |
| `ai/test` | część `ai@7` | tak | mocki (`MockLanguageModelV4`) — już używane w `src/review.test.ts:1`; to testy jednostkowe, nie evale ([docs](https://ai-sdk.dev/docs/ai-sdk-core/testing)) |
| Langfuse / Arize Phoenix | `@langfuse/client` 6.0.2 MIT; `@arizeai/phoenix-client` 7.16.2 Apache-2.0 | tak | wymagają serwera (cloud lub self-host w Dockerze) — ciężkie dla małego pakietu |
| DeepEval, Inspect AI, OpenAI evals | Python / hosted | n/d | nie zaimportują kodu TS; dokładają drugi toolchain (wersji z PyPI nie sprawdzono — blokada TLS sieci firmowej) |

Wniosek: promptfoo jest jedynym narzędziem, które dziś jednocześnie (a) ma natywną macierz modeli i
LLM-as-judge, (b) działa lokalnie bez konta, (c) nie koliduje z wersjami `ai`/Vitest pakietu.
Plan B: Vitest 5 + `autoevals` + `describe.each` po ID modeli.

### 6. Dwa warianty integracji promptfoo

**A. Custom provider importujący `runReview` (rekomendowany)**

- `evals/provider.ts`: klasa, której `config.model` wskazuje model OpenRouter; `callApi` buduje model
  (`.chat(id)` lub `@openrouter/ai-sdk-provider`), woła `runReview({ model, title, body, diff, omittedFiles: [] })`
  z `context.vars`, zwraca `{ output: JSON.stringify(review) }` albo `{ error }`.
- `prompts:` może być prostym placeholderem (provider ignoruje `prompt`, korzysta z `vars`) albo funkcją
  JS zwracającą `buildUserPrompt(vars)` — wtedy UI promptfoo pokaże faktyczny prompt użytkownika.
- Zalety: zero duplikacji promptu i schematu; test obejmuje structured output, clamp i notkę o przycięciu;
  zmiana `SYSTEM_PROMPT` automatycznie trafia do evali.
- Koszt: brak `tokenUsage`/`cost` bez rozszerzenia `runReview` (sekcja 2); zależność od ładowania TS
  przez tsx (nieprzetestowane).

**B. Szablon kursu: `prompts/review.txt` + natywne `openrouter:`**
(`.claude/config-templates/m5l3-promptfooconfig.yaml.template:8-14`)

- Zalety: najprostsza konfiguracja, natywne liczenie tokenów i kosztu.
- Wady: kopia `SYSTEM_PROMPT` w pliku tekstowym rozjedzie się z `src/review-schema.ts`; bez
  `response_format` z `z.toJSONSchema(REVIEW_SCHEMA)` model nie dostaje opisów kryteriów; brak clampu
  i obudowy w tagi. Złagodzenie: prompt jako funkcja JS importująca `SYSTEM_PROMPT` + `buildUserPrompt`,
  a `response_format` jako `file://` z wygenerowanym schematem — wtedy zostaje tylko brak clampu.

### 7. Integracja z repozytorium (bramki, reguły)

- **Bramka commitów:** każdy plik spoza `.md` w `.github/actions/ai-reviewer/` aktywuje `npm run check`
  (`.githooks/gates.mjs:67-68`, `.githooks/pre-commit.mjs:42,109-125`), a nieśledzony plik w zakresie
  aktywnej gałęzi blokuje commit (CLAUDE.md, „Commit gate”). Wyniki promptfoo (`-o`, `.promptfoo/`)
  zapisywane w tym katalogu muszą trafić do `.gitignore` (dziś tylko `node_modules/`, `.gitignore:1`).
- **Typecheck i testy:** `tsconfig.json` obejmuje tylko `src` (`"include": ["src"]`), więc pliki
  `evals/*.ts` nie będą typecheckowane przez `npm run check`, dopóki nie dopisze się ich do `include`.
  Vitest nie ma pliku konfiguracyjnego (brak `vitest.config.*`); domyślny wzorzec `*.test.ts` nie zbierze
  plików nazwanych np. `provider.ts` — evale nie wejdą przypadkiem do `npm test` (płatne wywołania w bramce).
- **Bundle:** `build.mjs:5-15` bundluje tylko `src/main.ts`, więc kod evali nie zmieni `dist/review.js`
  (o ile `src/` się nie zmieni) — `git diff --exit-code -- dist/` pozostaje stabilny.
- **Instalacja:** dodanie `promptfoo` do `devDependencies` przerysuje `package-lock.json`; CLAUDE.md
  notuje crash npm 10.9.0 przy rozwiązywaniu drzewa od zera (dla `web/`, `npx -y --package=npm@11 -- npm install`).
  Alternatywa bez zmiany lockfile: `npx -y promptfoo@0.125.1 eval` (przypięta wersja). Akcja CI nie
  instaluje zależności (uruchamia bundle, `action.yml:44-63`), więc devDependency nie wpływa na CI.
- **Klucz:** eval przez OpenRouter potrzebuje `OPENROUTER_API_KEY` w środowisku powłoki autora — nigdy
  w repo ani w konwersacji. Reguła „No global model key” dotyczy generowania FR-007, nie narzędzi CI/dev
  (CLAUDE.md, „AI code review (CI)”).
- **Faza lokalna:** eval wysyła diffy fixture'ów do OpenRoutera i (domyślnie) telemetrię do promptfoo.
  Fixture'y powinny być syntetyczne (nie kod firmowy); w skrypcie ustawić `PROMPTFOO_DISABLE_TELEMETRY=1`,
  `PROMPTFOO_DISABLE_SHARING=true`, `PROMPTFOO_DISABLE_UPDATE=1`, opcjonalnie `PROMPTFOO_CONFIG_DIR`
  w katalogu tymczasowym.
- **Język:** prompt i `summary` są po polsku (`src/review-schema.ts:6-13`, `:61`); rubryka `llm-rubric`
  może być po angielsku, ale grader musi czytać polski podsumowanie — wybrać model gradera z dobrą
  obsługą polskiego.

## Code References

- `.github/actions/ai-reviewer/src/review-schema.ts:6-13` — `SYSTEM_PROMPT` (jedno źródło promptu)
- `.github/actions/ai-reviewer/src/review-schema.ts:17-62` — `REVIEW_SCHEMA`, kryteria w `.describe()`
- `.github/actions/ai-reviewer/src/review.ts:13-19` — `buildUserPrompt` (tagi, `(brak opisu)`)
- `.github/actions/ai-reviewer/src/review.ts:26-44` — `runReview`: `generateText` + `Output.object`, retry, timeout, clamp
- `.github/actions/ai-reviewer/src/main.ts:8-26` — punkt wejścia z efektami ubocznymi; `createOpenAI(...)(model)`
- `.github/actions/ai-reviewer/src/review.test.ts:17-28` — wzorzec `MockLanguageModelV4` (testy jednostkowe)
- `.github/actions/ai-reviewer/package.json` — `ai ^7.0.154`, `@ai-sdk/openai ^4.0.103`, `zod ^4.6.7`, `vitest ^5.0.5`, `engines.node >=22.12`
- `.github/actions/ai-reviewer/tsconfig.json` — `include: ["src"]`
- `.github/actions/ai-reviewer/build.mjs:5-15` — bundle tylko z `src/main.ts`
- `node_modules/@ai-sdk/openai/dist/index.js:10335,10359-10366` — domyślnie Responses API, `.chat` osobno
- `.githooks/gates.mjs:67-68` — zakres bramki reviewera
- `.claude/config-templates/m5l3-promptfooconfig.yaml.template` — szablon kursu (wariant B)

## Architecture Insights

- Pakiet ma już rozdział „kontrakt (prompt+schemat) / agent (czysta funkcja z wstrzykiwanym modelem) /
  I/O (main)”. To dokładnie granica, której potrzebuje eval: wymiana modelu bez dotykania promptu.
- Testy jednostkowe (`ai/test` mocki) sprawdzają mechanikę (schemat, clamp, błędy); evale mają sprawdzać
  jakość ocen na prawdziwych modelach. Te dwie warstwy nie powinny się mieszać w `npm test` (koszt,
  niedeterminizm, brak klucza w bramce).
- Wiążący jest tylko `verdict` (`src/review-schema.ts:60`, `action.yml:62`) — asercja deterministyczna
  na `verdict === "fail"` testuje dokładnie to, co czyta bramka CI.

## Historical Context (from prior changes)

- `context/archive/2026-10-27-ci-cd-code-review/plan-brief.md:45` — „Out of scope: … OpenRouter/ToolLoopAgent/promptfoo”: evale świadomie odłożone, nie odrzucone.
- `context/archive/2026-10-27-ci-cd-code-review/plan.md:59` — to samo wykluczenie („evale promptfoo”).
- `context/archive/2026-10-27-ci-cd-code-review/requirements.md` — sześć kryteriów 1–10, wiążący `verdict`, bramka czyta tylko `verdict`; nadal zgodne z kodem.
- `.claude/prompts/m5l2-agent.md:13` — pierwotny zamiar kursu: OpenRouter przez `@openrouter/ai-sdk-provider@3`; implementacja wybrała OpenAI bezpośrednio (`action.yml:1-2`).
- `.claude/prompts/m5l3-promptfoo.md` — kolejny krok kursu: plan dla trzech modeli przez OpenRouter, jeden diff React 16 → 19 z trzema wadami, `llm-rubric` + asercja JS `verdict === "fail"`.

## Related Research

- `context/archive/2026-10-27-ci-cd-code-review/research.md` — research workflow i akcji reviewera (bez evali).

## Open Questions

1. **Aktualizacja Node do ≥ 22.22 (najlepiej ≥ 22.22.3, wspólnie z Angularem 22)** — decyzja i krok autora; blokuje uruchomienie promptfoo.
2. **Czy trzy modele z planu kursu istnieją na OpenRouterze i obsługują structured output (`json_schema`)** — niezweryfikowane; sprawdzić w katalogu OpenRouter przed planem.
3. **Wariant A czy B** (sekcja 6) — rekomendacja: A; B tylko jeśli priorytetem jest wierne odtworzenie szablonu kursu.
4. **Czy rozszerzyć `runReview` o zwrot `usage`**, żeby promptfoo raportował tokeny i koszt w wariancie A.
5. **Model gradera `llm-rubric`** (szablon: `openrouter:anthropic/claude-sonnet-5.5`) — musi rozumieć polskie podsumowania; ID niezweryfikowane.
6. **`promptfoo` jako devDependency vs `npx promptfoo@0.125.1`** — wpływ na lockfile i znany crash npm 10.9.0.
7. **Ładowanie `.ts` z importami `.js` (NodeNext) przez tsx w promptfoo** — nieprzetestowane; pierwszy krok implementacji powinien to potwierdzić.
