# AI code review w GitHub Actions — Plan Brief

> Full plan: `context/changes/ci-cd-code-review/plan.md`
> Research: `context/changes/ci-cd-code-review/research.md`

## What & Why

Pierwszy workflow CI w repo: każdy PR do `main` przechodzi przez AI code review, które
ocenia diff w sześciu kryteriach (1–10) i wydaje wiążący werdykt `pass | fail`. Wynik
trafia do jednego komentarza na PR i do etykiety `ai-cr:passed` / `ai-cr:failed`; review
można ponowić etykietą `ai-cr:review`.

## Starting Point

Są tylko szablony kursu (`.claude/config-templates/m5l3-*.template`, `m5l2-review-schema.ts.template`).
Nie ma `.github/`, remote'a ani reviewera (`dist/review.js`), który akcja uruchamia.
Repo jest w fazie local-only (bez `git push`), jedyna gałąź to `main`.

## Desired End State

W repo leżą: pakiet reviewera z testami i zbudowanym `dist/review.js`, composite action
i workflow `ai-review.yml`. Lokalnie przechodzą `actionlint`, testy i kontrola zgodności
`dist/`; reviewer na prawdziwym diffie zwraca poprawny JSON. Bramka commitów pilnuje kodu
reviewera, a CLAUDE.md opisuje CI. Uruchomienie na GitHubie czeka na zniesienie reguły.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Reviewer | Minimalny w tej zmianie (TS, AI SDK, zod) | Bez niego workflow nie da werdyktu, a zmiana byłaby niesprawdzalna | Plan |
| Faza local-only | Tylko lokalnie: actionlint + lokalny przebieg | Zgodne z CLAUDE.md; nic nie opuszcza komputera firmowego | Plan |
| Wejście | Tytuł + opis PR, diff przycinany do 200 000 znaków po granicy pliku | Opis to tani kontekst intencji, limit trzyma koszt | Plan |
| Bramka | Concurrency na poziomie joba; brak wymaganego checka do weryfikacji na GitHubie | Obca etykieta nie anuluje review; pominięty job nie udaje zaliczonego | Research + Plan |
| Komentarz | Jeden, aktualizowany (marker `<!-- ai-cr -->`) | Brak szumu przy push i retry | Plan |
| Dostawca | OpenAI przez `@ai-sdk/openai`, domyślnie `gpt-4o-mini` | Jeden dostawca w projekcie; AI SDK zostawia drogę do OpenRouter | Plan |
| Sekret | `AI_REVIEW_OPENAI_API_KEY` (sekret repo) | Odróżnia narzędzie CI od klucza kont FR-012 i reguły „No global model key” | Plan |
| Błędy | Fail-closed: brak klucza / błąd API / zły JSON → czerwono, bez `ai-cr:passed` | Bramka nie może przepuścić bez oceny | Plan |
| Bramka commitów | Nowa gałąź `isReviewer` → `npm run check` (z kontrolą `dist/`) | Commitowany bundle łatwo rozjeżdża się ze źródłem | Plan |

## Scope

**In scope:** reviewer (`.github/actions/ai-reviewer/`), `action.yml`, `.github/workflows/ai-review.yml`,
uzupełnienie `requirements.md`, gałąź w `.githooks`, CLAUDE.md, `test-plan.md`.

**Out of scope:** push i repo na GitHubie, branch protection, OpenRouter/ToolLoopAgent/promptfoo,
PR z forków, komentarze inline, kryteria parked, jakiekolwiek zmiany aplikacji.

## Architecture / Approach

Workflow (triggery, diff `origin/main...HEAD`, komentarz, etykiety, bramka) → composite
action (Node 24, przekazanie danych przez `env`, walidacja werdyktu) → reviewer
(`dist/review.js`: env + plik diffa → przycięcie → AI SDK `structured output` wg zod →
JSON na stdout, kod 1 przy błędzie). Notkę o przycięciu dopisuje reviewer, nie model.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Reviewer | `dist/review.js` + testy na mocku modelu, uzupełnione wymagania | Zgodność majorów `ai` / `@ai-sdk/openai`; instalacja npm w sieci firmowej |
| 2. Composite action i workflow | `action.yml`, `ai-review.yml`, zielony actionlint | Zachowanie na GitHubie (concurrency, komentarz) niesprawdzalne lokalnie |
| 3. Bramka commitów i dokumentacja | `isReviewer` w pre-commit/Stop, CLAUDE.md, test-plan | Wydłużenie commitów dotykających reviewera |

**Prerequisites:** Node 22 i npm (są), Docker (actionlint), własny klucz OpenAI w env do ręcznego przebiegu.
**Estimated effort:** ~2–3 sesje w 3 fazach.

## Open Risks & Assumptions

- Concurrency na jobie i zachowanie pominiętego checka to wniosek z semantyki GHA — do sprawdzenia przy pierwszym PR na GitHubie.
- Prompt injection z tytułu/opisu/diffa może przekonać model do `pass`; łagodzone schematem i promptem, człowiek nadal decyduje o merge.
- `rhysd/actionlint:1.7.7` i pakiety npm muszą dać się pobrać przez sieć firmową.

## Success Criteria (Summary)

- Lokalnie: reviewer na prawdziwym diffie zwraca ocenę zgodną ze schematem, actionlint i testy są zielone.
- Commit z zepsutym reviewerem albo nieaktualnym `dist/` jest blokowany.
- Po zniesieniu fazy local-only workflow można włączyć samym dodaniem sekretu i pushem.
