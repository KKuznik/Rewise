<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Restyle strony głównej — tokeny shadcn/ui Neutral, powłoka i biblioteka

- **Plan**: context/changes/main-page-ui/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3, 4, 5
- **Date**: 2026-10-01
- **Verdict**: NEEDS ATTENTION
- **Findings**: 0 critical, 3 warnings, 5 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | WARNING |
| Success Criteria | WARNING |

Ponownie uruchomione kryteria automatyczne (2026-10-01): testy 216/216 (17 plików), lint czysty, build
bez ostrzeżeń, `grep -rl "kitchen-sink" dist/` — brak, grep literałów kolorów — brak, 4 zrzuty istnieją.
Wszystkie adaptacje (przełącznik w powłoce w fazie 2, `startSession`, `error: string|null|undefined`,
`?theme=`, eslint-disable dla autofocus, czerwony tekst „API unreachable”, `.account` przygaszone,
nagłówki `h3`) są realne i zgłoszone w trakcie implementacji — nie są ukrytym dryfem.

## Findings

### F1 — Odpowiedzi w teście po udzieleniu odpowiedzi są przygaszone do 50%

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/styles.css:163-166 (z web/src/app/test/test.html:20)
- **Detail**: Globalne `:disabled { opacity: 0.5; cursor: not-allowed }` z fazy 1 łapie przyciski `.option`, które są wyłączone dokładnie wtedy, gdy pokazują wynik („(correct answer)” / „(your answer)” w `--success` / `--destructive`). Najważniejszy stan ekranu testu ma kontrast ok. 2:1 i kursor „zakazu”. Regresja względem stanu sprzed zmiany; kryterium 1.5 („6 ekranów czytelnych”) jej nie złapało, bo stan po odpowiedzi nie był sprawdzany.
- **Fix**: W `test.css` dodać `.options .option:disabled { opacity: 1; cursor: default; }`.
- **Decision**: FIXED

### F2 — Tekst odpowiedzi w teście wycentrowany zamiast do lewej

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/styles.css:119-134 (z web/src/app/test/test.css:25-28)
- **Detail**: Bazowy `button` ma teraz `display: inline-flex; justify-content: center`, więc `text-align: left` w `.options .option` nie działa — treść odpowiedzi i etykieta `(correct answer)` są wycentrowane w przycisku na całą szerokość.
- **Fix**: W `.options .option` dodać `justify-content: flex-start; flex-wrap: wrap;`.
- **Decision**: FIXED

### F3 — Focus ring i badge „muted” poniżej progów kontrastu w motywie jasnym

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/styles.css:45, 213-217
- **Detail**: `--ring` w jasnym motywie to `oklch(0.708 0 0)` — ok. 2.6:1 na białym, poniżej 3:1 dla elementów nietekstowych (WCAG 1.4.11); plan wymaga widocznego focusu. `.badge-muted` (`--muted-foreground` na `--muted`) ma ok. 4.3:1 przy 14px — kryterium 1.7 mierzyło tylko tekst na `--background`/`--card`. Oba to wartości z presetu.
- **Fix**: Jasny `--ring` → `oklch(0.556 0 0)` (ciemny bez zmian), a `.badge-muted` z tłem `--background` zamiast `--muted` (tekst `--muted-foreground` daje wtedy 4.73:1); odnotować odstępstwo od presetu w tokens.md.
- **Decision**: FIXED

### F4 — Nowe komponenty z szablonem inline, istniejące z templateUrl/styleUrl

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/src/app/theme/theme-toggle.ts, web/src/app/library/session-card.ts, web/src/app/library/article-row.ts, web/src/app/dev/kitchen-sink.ts
- **Detail**: Wszystkie dotychczasowe komponenty (login, register, library, article, article-new, test, app) mają `templateUrl` + `styleUrl`; cztery nowe używają `template` / `styles` inline. Plan mówił „z szablonem i stylami” bez rozstrzygnięcia formy.
- **Fix**: Rozdzielić na pliki `.html` / `.css` jak w sąsiednich komponentach.
- **Decision**: FIXED

### F5 — Kitchen sink kopiuje szkielety i pusty stan; przykładowy komunikat sesji zmyślony

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: web/src/app/dev/kitchen-sink.ts:97, 118-179
- **Detail**: Szkielety i pusty stan są kopią markupu i CSS z biblioteki (2 karty zamiast 3), więc mogą się rozjechać z prawdziwym widokiem. Przykładowy błąd sesji „You need 10 questions…” nie odpowiada prawdziwemu komunikatowi z `tests.ts:100` („A session needs X questions; you have Y (Z missing).”).
- **Fix**: Użyć 3 szkieletów i komunikatu zbudowanego przez `startSessionFailure` (albo jego dosłownego tekstu).
- **Decision**: FIXED — 3 szkielety, komunikat w formacie startSessionFailure (tests.ts:100); markup szkieletów nadal kopią biblioteki

### F6 — afterEach w library.spec.ts przerywa sprzątanie po błędzie verify()

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: web/src/app/library/library.spec.ts:51-55
- **Detail**: `httpTesting.verify()` stoi przed `vi.restoreAllMocks()` i `localStorage.clear()`; gdy rzuci, reszta sprzątania się nie wykonuje. W break-checku fazy 4 jeden zepsuty test dał 32 czerwone w pliku — trudno wtedy wskazać przyczynę. Kolejność istnieje od przed zmianą (identyczna w fe8c7f1); ten sam układ jest w app.spec.ts.
- **Fix**: Przenieść `httpTesting.verify()` na koniec `afterEach` (library.spec.ts i app.spec.ts).
- **Decision**: FIXED — faktyczna przyczyna: rzucający verify() pomijał globalny reset TestBed („Cannot configure the test module…”), sama zmiana kolejności nie pomagała; afterEach w library.spec.ts i app.spec.ts woła verify() w try/finally z TestBed.resetTestingModule(). Break-check: 1 czerwony zamiast 32.

### F7 — `?theme=` w kitchen sink zapisuje wybór do localStorage

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/dev/kitchen-sink.ts:218-223
- **Detail**: Parametr idzie przez `Theme.set`, który zapisuje `rewise.theme`; zrzut z `?theme=dark` zostawia ciemny motyw w profilu deweloperskim. Strona tylko w dev, skutek niegroźny.
- **Fix**: Ustawić tylko `document.documentElement.dataset.theme` (bez zapisu) albo dopisać zdanie do komentarza w kitchen sink, że parametr zapamiętuje wybór.
- **Decision**: FIXED — komentarz w KitchenSink.ngOnInit, zachowanie bez zmian

### F8 — Skrypt inline w index.html wymaga uwzględnienia przy CSP w F-01

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Architecture
- **Location**: web/src/index.html:9-24
- **Detail**: Dziś brak CSP; gdy F-01 doda nagłówki na Static Web Apps, skrypt motywu bez hasha/nonce zostanie zablokowany i wróci błysk motywu. Ryzyko nie jest zapisane w runbooku wdrożenia.
- **Fix**: Dopisać punkt do banera w `context/deployment/deploy-plan.md` (hash `sha256-` skryptu albo `security.autoCsp`).
- **Decision**: FIXED — punkt w banerze context/deployment/deploy-plan.md
