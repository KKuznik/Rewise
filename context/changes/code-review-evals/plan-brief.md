# Evale reviewera CI w promptfoo — Plan Brief

> Full plan: `context/changes/code-review-evals/plan.md`
> Research: `context/changes/code-review-evals/research.md`

## What & Why

Pierwsza konfiguracja promptfoo pozwala porównać, jak ten sam prompt code review z CI radzi sobie
na trzech modelach przez OpenRouter: `z-ai/glm-5.3`, `deepseek/deepseek-v4.1-flash` i `openai/gpt-6-luna`.
Bez evali nie wiadomo, czy reviewer łapie poważne błędy, ani który model robi to najlepiej.

## Starting Point

Reviewer w `.github/actions/ai-reviewer` (katalogu `packages/code-reviewer` w repo nie ma) ma jedno
źródło promptu i schematu (`src/review-schema.ts`) oraz czystą funkcję `runReview` z wstrzykiwanym
modelem (`src/review.ts:26`). Evali nie ma — były świadomie poza zakresem `ci-cd-code-review`.
Maszyna ma Node 22.12.0, a promptfoo 0.125.1 wymaga ≥ 22.22.

## Desired End State

`npm run eval` w katalogu reviewera puszcza jeden złożony diff migracji React 16 → 19 na trzech modelach.
Wynik to macierz z asercją `verdict === "fail"`, oceną sędziego dla każdej z trzech wad i tokenami.
Wyniki zostają lokalnie (`npm run eval:view`), bez telemetrii. Bramka commitów i bundle CI się nie zmieniają.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Narzędzie | promptfoo 0.125.1 (MIT) | Jedyne zgodne dziś z `ai@7` + Vitest 5, z macierzą modeli i LLM-as-judge, lokalnie bez konta | Research |
| Sposób wołania reviewera | Własny provider TS importujący `runReview` | Eval mierzy dokładnie prompt, schemat (z opisami kryteriów) i clamp z CI, bez kopii promptu | Plan |
| Node | Aktualizacja do ≥ 22.22.3 (krok autora) | Jedna aktualizacja odblokowuje też Angulara 22 z CLAUDE.md | Plan |
| Instalacja | devDependency `0.125.1` (dokładna) + `npm run eval` | Powtarzalna wersja i typy `ApiProvider` w providerze | Plan |
| Wady w fixture | `defaultProps` na funkcji, `useEffect` bez deps/cleanup, XSS przez `dangerouslySetInnerHTML` | Trzy różne klasy: API React 19, hooki, bezpieczeństwo | Plan |
| Sędzia | `openrouter:anthropic/claude-sonnet-5.5` | Niezależny od testowanych dostawców, dobrze czyta polskie podsumowania | Plan |
| Rubryki | Osobna `llm-rubric` per wada (3 metryki) | Widać, którą wadę który model przeoczył | Plan |
| Model w providerze | `createOpenAI({ baseURL: openrouter }).chat(id)` | Domyślne wywołanie daje Responses API; bez nowej zależności | Research |
| Tokeny | Middleware `wrapLanguageModel` w providerze | Bez zmian w `src/` i `dist/review.js` | Plan |
| Prywatność | Wrapper ustawia `PROMPTFOO_DISABLE_TELEMETRY`/`SHARING`/`UPDATE`, `--no-cache`, `PROMPTFOO_CONFIG_DIR` w pakiecie | Faza lokalna na komputerze firmowym, porównania bez cache | Research |

## Scope

**In scope:**
- Aktualizacja Node, `promptfoo` jako devDependency, skrypty `eval` / `eval:view`, wrapper `evals/run.mjs`
- `evals/provider.ts`, `evals/prompt.ts`, offline'owy `evals/provider.test.ts` w bramce
- Fixture `react19-migration.diff`, `promptfooconfig.yaml` (3 modele, sędzia, `is-json`, `verdict-fail`, 3 rubryki)
- `.gitignore`, `tsconfig.json`, wpis w CLAUDE.md

**Out of scope:**
- Evale w CI i w bramce commitów; zmiany w `src/` i `dist/`; zmiana modelu produkcyjnego
- Kolejne przypadki testowe (np. SQL injection), koszt w USD, progi na ocenach liczbowych
- `promptfoo share` / cloud; kopia promptu w `prompts/review.txt`

## Architecture / Approach

`promptfooconfig.yaml` wpisuje trzy razy ten sam `file://provider.ts` z innym `config.model`. Provider
buduje model OpenRouter (Chat Completions), owija go middleware'em zliczającym tokeny i woła produkcyjne
`runReview` z `vars` testu. Zwraca JSON recenzji albo `{ error }` po `redact()`. Asercje: `is-json`,
`JSON.parse(output).verdict === "fail"` i trzy `llm-rubric` oceniane przez `claude-sonnet-5.5`.
`npm run eval` → `evals/run.mjs` ustawia zmienne promptfoo i uruchamia lokalne CLI.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Wymagania wstępne i szkielet | Node ≥ 22.22.3, promptfoo, skrypty, wrapper, `.gitignore`, `tsconfig` | Crash npm 10.9.0 przy instalacji (fallback `npm@11`); regresje `web/` na nowym Node |
| 2. Provider reviewera | Provider na `runReview` + test offline w bramce | Ładowanie `.ts` z importami `.js` przez tsx (sprawdzane w fazie) |
| 3. Fixture, konfiguracja i pierwszy przebieg | Diff z 3 wadami, config, pierwszy płatny przebieg, CLAUDE.md | Fixture zbyt łatwy lub zbyt trudny — eval nic nie różnicuje |

**Prerequisites:** aktualizacja Node przez autora; `OPENROUTER_API_KEY` z własnej powłoki (nigdy w repo ani w konwersacji).
**Estimated effort:** ~1–2 sesje w 3 fazach.

## Open Risks & Assumptions

- Sędzia oceniający polskie `summary` może być łagodny dla ogólników — rubryki wymagają nazwania wady i skutku.
- Jeden przypadek i jeden przebieg to anegdota, nie statystyka; `--repeat 3` pokazuje rozrzut.
- Modele i ceny OpenRoutera sprawdzone 2026-10-27; ID mogą się zmienić.

## Success Criteria (Summary)

- `npm run eval` pokazuje trzy kolumny modeli z wynikiem `verdict-fail` i trzema ocenami wad z uzasadnieniem.
- `npm run check` jest zielony, `dist/review.js` niezmieniony, brak nieśledzonych plików i klucza w wynikach.
