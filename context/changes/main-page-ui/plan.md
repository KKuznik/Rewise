# Restyle strony głównej — tokeny shadcn/ui Neutral, powłoka i biblioteka — plan implementacji

## Overview

Wprowadzamy pierwszy kontrakt design-systemu we froncie (`web/`): semantyczne tokeny w słowniku
shadcn/ui Neutral (jasny domyślny + ciemny), font Geist i współdzielone prymitywy CSS. Na tym budujemy
nową powłokę aplikacji (nagłówek ze statusem API, przełącznikiem motywu i wylogowaniem) oraz bibliotekę
`/` (karta sesji, karty-wiersze, szkielety ładowania). Bramką wizualną jest strona kitchen sink dostępna
tylko w dev. Zmiana zamyka zarzuty C1–C7 z `research.md`.

## Current State Analysis

- Brak tokenów i współdzielonych komponentów: w `web/src/**/*.css` nie ma `var(--…)` ani `:root`;
  jedyny wspólny arkusz to `web/src/styles.css:1-37` (formularze, `.form-error`, `.hint`).
- Kolory wpisane literałami: `#555`, `firebrick`, `green`, `#b26b00`/`#8a5300`
  (`library.css:29,41,46,55,65,67`, `styles.css:29,34`, `app.css:7,11`, `article.css:11,15`,
  `test.css:11,36-37,41-42,46,50`).
- Powłoka (`web/src/app/app.html:1-17`) to `h1` + linia statusu API nad `router-outlet`, bez nawigacji;
  wylogowanie żyje w bibliotece (`library.html:9`).
- Biblioteka nie ma stanu ładowania (`library.html:27-29`), akcje mają domyślny wygląd przeglądarki
  i tę samą wagę, a wiersze `Ready` układają do 5 elementów w jednej szarej linii (`library.css:49-57`).
- Brak stylów focusu w całym froncie.
- Komponenty mają enkapsulację `Emulated` (brak `encapsulation` w `web/src/app/**`), a widoki nadpisują
  przyciski selektorami o wyższej specyficzności (`.article button`, `.test button` —
  `article.css:5-8`, `test.css:5-8`).
- Zależności UI: brak (`web/package.json`: tylko `@angular/*`, `rxjs`, `tslib`).

## Desired End State

- `web/src/styles.css` jest jedynym źródłem wartości: tokeny Neutral + `success`/`warning`, każdy
  zdefiniowany raz przez `light-dark()`, skale odstępów/typografii/promieni, focus ring `--ring`.
- Motyw: bez zapisanego wyboru aplikacja jest jasna; użytkownik wybiera Light / Dark / System
  w nagłówku, wybór przetrwa przeładowanie i nie powoduje mrugnięcia przy starcie.
- Każdy ekran ma nagłówek: „Rewise” (link do `/`), status API jako mała kropka z tekstem, przełącznik
  motywu i — tylko dla zalogowanych — „Log out”.
- Biblioteka: karta sesji z jedynym przyciskiem primary na stronie, karty-wiersze artykułów
  z badge'ami statusu, szkielety podczas ładowania, pusty stan, „Add article” jako przycisk drugorzędny.
- Pozostałe ekrany (artykuł, dodawanie, test, logowanie, rejestracja) czytelne w obu motywach dzięki
  stylom bazowym i tokenom — bez przebudowy ich układu.
- `/dev/kitchen-sink` (tylko build deweloperski) pokazuje wszystkie stany prymitywów, karty sesji
  i wiersza; zrzuty w obu motywach na desktopie i 390 px są w folderze zmiany.

Weryfikacja: `npm run lint`, `npm test -- --watch=false`, `npm run build` w `web/`, plus zrzuty
kitchen sink i ręczne przejście ekranów.

### Key Discoveries:

- Testy biblioteki opierają się na tagach i klasach: `a.add-article`, `a.session-link`, `a.test-link`,
  `button.start-session`, `button.start-test`, `button.toggle-exclusion`, `.articles li`, `.account`,
  `.empty`, `.article-status`, `.last-test`, `.question-count`, `.excluded`, `[role="alert"]`
  (`web/src/app/library/library.spec.ts`), oraz na dosłownych tekstach („No articles yet”,
  „Add article”, „Generating questions”, „Ready”, „Could not load your articles”,
  „Could not load your account” — `library.spec.ts:71,81,98-99,344,354`).
- `library.spec.ts:473-480` klika **pierwszy** `button` w bibliotece, zakładając, że to „Log out” —
  test przenosi się do `app.spec.ts`.
- `library.spec.ts:119` sprawdza brak jakiegokolwiek `button` w wierszu artykułu, który nie jest `Ready`.
- `app.spec.ts:22-58` sprawdza `.api-status` i trzy teksty: „Checking API…”, „API ok”, „API unreachable”.
- `Auth.isLoggedIn` to computed signal (`web/src/app/auth/auth.ts:71`), `Auth.logout()` nie zwraca
  błędu (`auth.ts:131-143`).
- Wartości shadcn Neutral (ui.shadcn.com/docs/theming, pobrane 2026-10-01) są w OKLCH; preset nie ma
  tokenów sukcesu ani ostrzeżenia.
- Budżet `anyComponentStyle` 4 kB / 8 kB (`web/angular.json:39-41`); `styles.css` liczy się do budżetu
  `initial` (500 kB).
- npm 10.9.0 na tej maszynie wywraca się przy ponownym rozwiązywaniu drzewa (CLAUDE.md, „Frontend”).

## What We're NOT Doing

- Przebudowy układu ekranów artykułu, dodawania, testu, logowania i rejestracji — dostają tylko style
  bazowe, tokeny w miejsce literałów kolorów i usunięcie lokalnych nadpisań przycisków; ich szlif to
  osobne zmiany.
- Tailwinda, `shadcn init`, PostCSS ani biblioteki komponentów — kopiujemy wyłącznie wartości tokenów.
- Komponentów Angulara dla prymitywów (`<app-button>`) — prymitywy to globalne klasy CSS.
- Zestawu ikon — status i przełącznik są tekstowe (kropka statusu to element CSS).
- Narzędzia do testów zrzutowych (Playwright, `toHaveScreenshot`) — bramka to kitchen sink + ręczne zrzuty.
- Zmian w API, w tekstach komunikatów z `tests.ts` / `articles.ts` ani w logice biblioteki
  (kolejność listy, ładowanie, obsługa błędów zostają).
- Przeniesienia „Logged in as …” i `/api/me` do powłoki — zostają w bibliotece.
- Sortowania, filtrów, sekcji wyłączonych artykułów, historii sesji (odroczone w poprzednich planach).

## Implementation Approach

Kontrakt przed pikselami: najpierw tokeny i prymitywy w `styles.css` (faza 1), potem mechanizm motywu
(faza 2), dopiero potem widoki — powłoka (faza 3) i biblioteka (faza 4) — budowane wyłącznie z tokenów
i klas prymitywów. Kitchen sink (faza 5) renderuje prawdziwe komponenty wydzielone w fazie 4, więc nie
dubluje markupu. Selektory i teksty testów zostają nienaruszone poza świadomie przeniesionym testem
wylogowania.

## Critical Implementation Details

- **Specyficzność przy `Emulated`:** reguła komponentu `.article button` dostaje atrybut `_ngcontent-*`
  i wygrywa z globalnym `button`/`.btn`. Lokalne reguły przycisków w `article.css:5-8` i `test.css:5-8`
  trzeba usunąć w fazie 1, inaczej prymitywy nie zadziałają na tych ekranach. Ten sam mechanizm dotyczy
  `library.css:12-14,20-22,59-61`.
- **Motyw bez mrugnięcia:** `data-theme` musi być ustawiony na `<html>` przez inline `<script>`
  w `web/src/index.html` przed załadowaniem bundla; serwis motywu tylko czyta i aktualizuje ten sam
  klucz `localStorage`. Klucz jest zduplikowany (skrypt nie może importować TS) — oba miejsca
  opatrzone komentarzem wskazującym drugie. Odczyt i zapis `localStorage` w `try/catch` (tryb prywatny).
- **Kitchen sink poza produkcją:** `isDevMode()` to wywołanie funkcji i nie usuwa martwego kodu; warunek
  trasy musi używać `typeof ngDevMode === 'undefined' || ngDevMode`, które build produkcyjny zamienia
  na `false`, żeby lazy chunk kitchen sink nie trafił do `dist`.
- **Instalacja fontu:** `npx -y --package=npm@11 -- npm install @fontsource-variable/geist` w `web/`
  (nie systemowym npm 10.9.0); przed instalacją `npm view @fontsource-variable/geist version`
  potwierdza nazwę paczki.

## Phase 1: Tokeny, font i prymitywy

### Overview

Jedno źródło wartości w `styles.css`, style bazowe elementów i klasy prymitywów; literały kolorów we
wszystkich widokach zastąpione tokenami. Po tej fazie aplikacja wygląda inaczej, ale jest jeszcze
zawsze jasna (brak przełącznika — `data-theme` nieustawiony = jasny).

### Changes Required:

#### 1. Zależność fontu

**File**: `web/package.json`, `web/package-lock.json`, `web/angular.json`

**Intent**: Dodać Geist (font domyślny shadcn) serwowany z buildu, bez CDN — decyzja autora
„zależności dozwolone, każda nazwana w planie”.

**Contract**: nowa zależność `@fontsource-variable/geist` w `dependencies`; w `angular.json`
→ `build.options.styles` wpis `node_modules/@fontsource-variable/geist/index.css` **przed**
`src/styles.css` (to samo w konfiguracji `test`, jeśli ma własne `styles`).

#### 2. Tokeny

**File**: `web/src/styles.css`

**Intent**: Wprowadzić semantyczne tokeny shadcn Neutral oraz dwa tokeny spoza presetu, każdy raz,
z wartością jasną i ciemną; zapisać źródło wartości komentarzem przy bloku.

**Contract**: `:root { color-scheme: light; }`, `:root[data-theme='dark'] { color-scheme: dark; }`,
`:root[data-theme='system'] { color-scheme: light dark; }`; tokeny jako `light-dark(<jasny>, <ciemny>)`:
`--background`, `--foreground`, `--card`, `--card-foreground`, `--primary`, `--primary-foreground`,
`--secondary`, `--secondary-foreground`, `--muted`, `--muted-foreground`, `--accent`,
`--accent-foreground`, `--destructive`, `--border`, `--input`, `--ring` — wartości 1:1 z presetu Neutral
(ui.shadcn.com/docs/theming, `:root` i `.dark`, 2026-10-01). Dodatkowo
`--success` / `--success-foreground` i `--warning` / `--warning-foreground`:
success `oklch(0.527 0.154 150.069)` / ciemny `oklch(0.723 0.219 149.579)`,
warning `oklch(0.555 0.163 48.998)` / ciemny `oklch(0.828 0.189 84.429)`.
Skale: `--radius: 0.625rem` (+ `--radius-sm`, `--radius-lg` pochodne), odstępy `--space-1…--space-8`
(0.25rem krok), typografia `--font-sans: 'Geist Variable', system-ui, sans-serif`, `--text-sm`,
`--text-base`, `--text-lg`, `--text-xl`. Wartości surowe + źródło zapisać też w
`context/changes/main-page-ui/tokens.md`.

#### 3. Style bazowe i prymitywy

**File**: `web/src/styles.css`

**Intent**: Dać wszystkim ekranom wspólny wygląd przez elementy bazowe i kilka klas — bez komponentów
Angulara, żeby tagi i klasy z testów zostały.

**Contract**:
- bazowe: `body` (tło, kolor, font, `margin: 0`), `a`, `h1–h3`, `input`, `textarea` (obramowanie
  `--input`, promień, tło `--background`), `button` i `.btn` jako jeden wygląd drugorzędny
  (obramowanie `--border`, tło `--background`, hover `--accent`), `:disabled` (obniżona
  przezroczystość, `cursor: not-allowed`), `:focus-visible` dla `a`, `button`, `input`, `textarea`,
  `select` — obrys `--ring` 2px z offsetem;
- warianty: `.btn-primary` (tło `--primary`, tekst `--primary-foreground`), `.btn-ghost`
  (bez obramowania); `a.btn` wygląda jak przycisk;
- `.card` (tło `--card`, obramowanie `--border`, `--radius-lg`, padding), `.badge` z wariantami
  `.badge-success`, `.badge-warning`, `.badge-destructive`, `.badge-muted`;
- `.skeleton` (tło `--muted`, animacja pulsowania wyłączona przy `prefers-reduced-motion: reduce`),
  `.visually-hidden`;
- istniejące `.form*`, `.field-error`, `.form-error` (kolor `--destructive`), `.hint`
  (`--muted-foreground`, bez zmniejszania czcionki) przepisane na tokeny — nazwy klas bez zmian.

#### 4. Literały kolorów w widokach

**File**: `web/src/app/app.css`, `web/src/app/library/library.css`, `web/src/app/article/article.css`,
`web/src/app/test/test.css`, pozostałe `*.css` w `web/src/app`

**Intent**: Usunąć każdy literał koloru i lokalne nadpisania przycisków, żeby oba motywy działały
na wszystkich ekranach (C1). Bez zmian układu poza bibliotekami w fazach 3–4.

**Contract**: `#555` → `var(--muted-foreground)`, `firebrick` → `var(--destructive)`,
`green` → `var(--success)`, `#b26b00`/`#8a5300` → `var(--warning)`; usunięte reguły
`.article button`, `.test button`, `.library-header button`, `.session button`,
`.article-practice button` (zastępuje je baza). `.option.selected` / `.option.correct` w `test.css`
zachowują kolejność reguł (`.correct` po `.selected`).

### Success Criteria:

#### Automated Verification:

- Lint przechodzi: `cd web && npm run lint`
- Testy przechodzą bez zmian w specach: `cd web && npm test -- --watch=false`
- Build przechodzi bez ostrzeżeń budżetu: `cd web && npm run build`
- Brak literałów kolorów w stylach widoków: `grep -rnE "#[0-9a-fA-F]{3,6}\b|firebrick|\bgreen\b|rgb\(" web/src/app --include=*.css` nie zwraca nic

#### Manual Verification:

- Każdy z 6 ekranów otwiera się w jasnym motywie z fontem Geist, czytelny, bez rozjechanego układu
- Focus klawiaturą (Tab) jest widoczny na przyciskach, linkach i polach na bibliotece, logowaniu i teście
- Kontrast tekstu `--muted-foreground`, `--success`, `--warning`, `--destructive` na `--background` i `--card` wynosi co najmniej 4.5:1 w obu motywach (DevTools, z ręcznie ustawionym `data-theme="dark"`)

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne
potwierdzenie przed fazą 2.

---

## Phase 2: Motyw jasny i ciemny

### Overview

Wybór motywu Light / Dark / System, domyślnie Light, zapamiętany i nakładany przed pierwszym renderem.

### Changes Required:

#### 1. Skrypt startowy

**File**: `web/src/index.html`

**Intent**: Ustawić `data-theme` na `<html>` zanim załaduje się bundle, żeby nie było mrugnięcia.

**Contract**: inline `<script>` w `<head>`: czyta `localStorage['rewise.theme']` w `try/catch`;
wartość z `{light, dark, system}` → `document.documentElement.dataset.theme`, w każdym innym
przypadku `'light'`. Tytuł karty zmieniony na „Rewise”.

#### 2. Serwis motywu

**File**: `web/src/app/theme/theme.ts` (nowy), `web/src/app/theme/theme.spec.ts` (nowy)

**Intent**: Jedno miejsce stanu motywu dla UI.

**Contract**: `@Injectable({ providedIn: 'root' }) class Theme` z `type ThemeChoice = 'light' | 'dark' | 'system'`,
`readonly choice: Signal<ThemeChoice>` (stan początkowy z `data-theme` na `<html>`, w razie braku `'light'`),
`set(choice: ThemeChoice): void` — ustawia sygnał, `data-theme` i zapisuje do `localStorage['rewise.theme']`
(`try/catch`). Stała klucza eksportowana; komentarz wskazuje skrypt w `index.html`.

#### 3. Przełącznik

**File**: `web/src/app/theme/theme-toggle.ts` (nowy, z szablonem i stylami), `theme-toggle.spec.ts` (nowy)

**Intent**: Kontrolka w nagłówku powłoki.

**Contract**: komponent `app-theme-toggle`: natywny `<select>` z etykietą dostępną „Theme”
i opcjami „Light” / „Dark” / „System”, wartość z `Theme.choice`, zmiana woła `Theme.set`.

### Success Criteria:

#### Automated Verification:

- Testy serwisu: domyślnie `light` bez zapisu; `set('dark')` ustawia `data-theme` i zapis; nieprawidłowa wartość w `localStorage` daje `light`; wyjątek `localStorage` nie przerywa `set`: `cd web && npm test -- --watch=false`
- Test przełącznika: zmiana opcji woła `Theme.set` z wybraną wartością: `cd web && npm test -- --watch=false`
- Lint i build: `cd web && npm run lint && npm run build`

#### Manual Verification:

- Po wyborze „Dark” i przeładowaniu strona od razu jest ciemna, bez błysku jasnego tła
- „System” podąża za ustawieniem systemu (przełączenie trybu w Windows / emulacja w DevTools)
- Pierwsze wejście w czystym profilu (pusty `localStorage`) daje motyw jasny, także przy ciemnym systemie

**Implementation Note**: Zatrzymaj się na ręczne potwierdzenie przed fazą 3.

---

## Phase 3: Powłoka

### Overview

Nagłówek wspólny dla wszystkich ekranów; wylogowanie przeniesione z biblioteki (C4).

### Changes Required:

#### 1. Szablon i logika powłoki

**File**: `web/src/app/app.ts`, `web/src/app/app.html`, `web/src/app/app.css`

**Intent**: Zastąpić `h1` + linię statusu nagłówkiem: marka, status API, motyw, wylogowanie;
treść w kontenerze o ograniczonej szerokości.

**Contract**:
- `<header>`: `<h1 class="brand"><a routerLink="/">Rewise</a></h1>` (jedyny `h1` na stronie; widoki
  zachowują własne `h2`), po prawej: `p.api-status[data-state]` z `role="status"` (kropka CSS +
  dotychczasowe trzy teksty, `--text-sm`, `--muted-foreground`; kolor kropki `--success` / `--muted-foreground` /
  `--destructive`), `app-theme-toggle`, `button.logout` „Log out” tylko gdy `Auth.isLoggedIn()`,
  `disabled` w trakcie, po `Auth.logout()` nawigacja na `/login`;
- `<main>` z `max-width` (~48rem) i marginesem bocznym `--space-4`; na 390 px nagłówek się zawija
  bez poziomego przewijania.
- `App` importuje `RouterLink` i `ThemeToggle`, wstrzykuje `Auth` i `Router`.

#### 2. Biblioteka bez wylogowania

**File**: `web/src/app/library/library.ts`, `library.html`, `library.css`

**Intent**: Usunąć przycisk i metodę `logout` oraz sygnał `loggingOut`; nagłówek biblioteki zostaje
z `h2` i „Logged in as …”.

**Contract**: brak `logout()` / `loggingOut` w `Library`; `.account` i komunikat błędu konta bez zmian.

#### 3. Testy

**File**: `web/src/app/app.spec.ts`, `web/src/app/library/library.spec.ts`

**Intent**: Przenieść test wylogowania i pokryć widoczność przycisku.

**Contract**: `app.spec.ts` dostaje `provideRouter([])`; nowe testy: „Log out” widoczny przy zapisanym
tokenie i niewidoczny bez niego; kliknięcie woła `/api/auth/logout` i nawiguje na `/login`.
Z `library.spec.ts` usunięty test `logs out and goes to /login` (`:473-480`). Testy `.api-status`
bez zmian.

### Success Criteria:

#### Automated Verification:

- Testy powłoki i biblioteki przechodzą, łącznie z przeniesionym testem wylogowania: `cd web && npm test -- --watch=false`
- Lint i build: `cd web && npm run lint && npm run build`

#### Manual Verification:

- Na `/login` i `/register` nagłówek ma markę, status API i przełącznik, bez „Log out”
- Po zalogowaniu „Log out” jest na każdym ekranie (biblioteka, artykuł, dodawanie, test) i wylogowuje na `/login`
- Przy zatrzymanym API kropka i tekst pokazują „API unreachable” w kolorze `--destructive`
- Na szerokości 390 px nagłówek mieści się bez poziomego przewijania

**Implementation Note**: Zatrzymaj się na ręczne potwierdzenie przed fazą 4.

---

## Phase 4: Biblioteka

### Overview

Karta sesji, karty-wiersze, szkielety i pusty stan (C2, C3, C5, C6); wiersz i karta sesji wydzielone
do komponentów, żeby kitchen sink renderował prawdziwy markup.

### Changes Required:

#### 1. Karta sesji

**File**: `web/src/app/library/session-card.ts` (nowy, z szablonem i stylami)

**Intent**: Wyróżniona karta nad listą z jedyną akcją primary na stronie.

**Contract**: komponent prezentacyjny `app-session-card` z wejściami `openSessionId: string | null`,
`starting: boolean`, `error: string | null` i wyjściem `start`. Treść: `.card` z nagłówkiem
„Cross-library session”, zdaniem „A mix of questions from your whole library, weighted toward the ones
you get wrong.”, `a.session-link.btn.btn-primary` „Continue session” albo
`button.start-session.btn-primary` „Start session” / „Starting…”, pod spodem `p.form-error[role=alert]`.
Biblioteka opakowuje go w `div.session` (selektor `.session [role="alert"]` z testów).

#### 2. Wiersz artykułu

**File**: `web/src/app/library/article-row.ts` (nowy, z szablonem i stylami)

**Intent**: Karta artykułu z wyraźnym podziałem na informację i akcje.

**Contract**: komponent prezentacyjny `app-article-row` z wejściami `article: ArticleSummary` (wymagane),
`starting: boolean`, `toggling: boolean`, `error: string | null` i wyjściami `startTest`, `toggleExclusion`.
Wiersz 1: link tytułu + `span.article-status.badge` (`Ready` → success, `Failed` → destructive,
`Queued`/`Generating` → muted; teksty z `STATUS_LABELS`) + `span.excluded.badge-warning`, gdy wyłączony.
Wiersz 2 (tylko `Ready`): `span.question-count`, `span.last-test` (teksty bez zmian).
Akcje (tylko `Ready`): `a.test-link.btn` / `button.start-test`, `button.toggle-exclusion.btn-ghost`; na
desktopie po prawej, na 390 px pod metadanymi. Błąd wiersza `p.form-error[role=alert]` pod kartą.
`<li class="card">` zostaje w szablonie biblioteki, komponent jest w nim.

#### 3. Szablon i style biblioteki

**File**: `web/src/app/library/library.ts`, `library.html`, `library.css`

**Intent**: Złożyć widok z nowych komponentów; dodać ładowanie i pusty stan.

**Contract**: kolejność: nagłówek (`h2` „Your library”, `.account`) → `div.session` z kartą sesji →
nagłówek listy z `a.add-article.btn` „Add article” → lista. Gdy `articleList()` jest `null`
i brak błędu: 3 karty `.skeleton` w kształcie wiersza w kontenerze `role="status"` z tekstem
`.visually-hidden` „Loading your articles…”. Pusta lista: `p.empty` z tekstem dokładnie
„No articles yet” + osobny `p.hint` „Paste an article you have just read to get your first questions.”
`ul.articles` bez punktorów, odstęp między kartami `--space-3`. Logika `Library` bez zmian poza
przekazaniem stanu do komponentów; plik `library.css` mieści się w 4 kB.

#### 4. Testy

**File**: `web/src/app/library/library.spec.ts`, `session-card.spec.ts`, `article-row.spec.ts` (nowe)

**Intent**: Zachować istniejące testy bez zmian selektorów; dodać stany, których nie było.

**Contract**: nowe testy biblioteki: szkielety z `role="status"` i tekstem „Loading your articles…”
widoczne przed odpowiedzią listy i znikają po niej; podpowiedź pustego stanu. Testy komponentów:
karta sesji (link vs przycisk, `disabled` + „Starting…”, emisja `start`, komunikat błędu); wiersz
(badge dla 4 statusów, brak `button` dla nie-`Ready`, emisje `startTest` / `toggleExclusion`, „Saving…”).

### Success Criteria:

#### Automated Verification:

- Wszystkie istniejące testy biblioteki przechodzą bez zmiany selektorów i tekstów: `cd web && npm test -- --watch=false`
- Nowe testy szkieletu, pustego stanu, karty sesji i wiersza przechodzą: `cd web && npm test -- --watch=false`
- Lint i build bez ostrzeżenia budżetu `anyComponentStyle`: `cd web && npm run lint && npm run build`

#### Manual Verification:

- Na bibliotece jest dokładnie jeden przycisk primary („Start session” albo „Continue session”)
- Przy spowolnionej sieci (DevTools, Slow 3G) widać szkielety, a układ nie skacze po załadowaniu
- Wiersz wyłączonego artykułu ma badge „Excluded from sessions” i zachowuje resztę treści
- Na 390 px akcje wiersza przechodzą pod metadane, bez poziomego przewijania; w motywie ciemnym wszystkie stany są czytelne

**Implementation Note**: Zatrzymaj się na ręczne potwierdzenie przed fazą 5.

---

## Phase 5: Kitchen sink, bramka wizualna i dokumentacja

### Overview

Strona ze wszystkimi stanami, zrzuty jako dowód i aktualizacja CLAUDE.md.

### Changes Required:

#### 1. Trasa i strona

**File**: `web/src/app/dev/kitchen-sink.ts` (nowy, z szablonem i stylami), `web/src/app/app.routes.ts`

**Intent**: Jeden URL ze wszystkimi stanami w obu motywach, bez API i bez logowania; nieobecny w buildzie
produkcyjnym.

**Contract**: trasa `dev/kitchen-sink` dodana do `routes` tylko pod warunkiem
`typeof ngDevMode === 'undefined' || ngDevMode`, **przed** trasą `**`, bez `authGuard`. Strona renderuje
na danych na sztywno: przyciski (default, primary, ghost, `a.btn`, hover opisany, `disabled`, focus
przez `autofocus` na jednym), badge'e 4 wariantów, `.form-error`, `.hint`, pole tekstowe z błędem,
kartę sesji w 4 stanach (start, starting, continue, error), wiersz artykułu dla `Queued`, `Generating`,
`Failed`, `Ready` nietestowany, `Ready` z ostatnim testem post-add, `Ready` z otwartym testem,
`Ready` wyłączony, `starting`, `toggling` i z błędem, oraz szkielety i pusty stan. Przełącznik motywu
jest w nagłówku powłoki.

#### 2. Zrzuty

**File**: `context/changes/main-page-ui/screenshots/` (nowy katalog)

**Intent**: Dowód bramki dla review.

**Contract**: 4 zrzuty kitchen sink: `light-desktop.png`, `dark-desktop.png`, `light-390.png`,
`dark-390.png` (desktop ≥ 1280 px szerokości).

#### 3. Dokumentacja

**File**: `CLAUDE.md` (sekcje „Stack & conventions” → frontend i „Repository state”)

**Intent**: Następna sesja ma wiedzieć, gdzie są tokeny i prymitywy, zamiast wymyślać nowe.

**Contract**: wpis: tokeny shadcn Neutral + `success`/`warning` w `web/src/styles.css` przez `light-dark()`,
prymitywy jako globalne klasy (`.btn`, `.btn-primary`, `.btn-ghost`, `.card`, `.badge-*`, `.skeleton`,
`.visually-hidden`), zakaz literałów kolorów w stylach komponentów, motyw `data-theme` + klucz
`rewise.theme`, font `@fontsource-variable/geist`, `/dev/kitchen-sink` tylko w dev.

### Success Criteria:

#### Automated Verification:

- Build produkcyjny nie zawiera kitchen sink: `cd web && npm run build && ! grep -rl "kitchen-sink" dist/` (brak trafień)
- Testy, lint i build przechodzą: `cd web && npm test -- --watch=false && npm run lint && npm run build`
- 4 zrzuty istnieją: `ls context/changes/main-page-ui/screenshots/{light,dark}-{desktop,390}.png`

#### Manual Verification:

- `http://localhost:4200/dev/kitchen-sink` pod `npm start` pokazuje wszystkie wymienione stany bez logowania
- Na zrzutach każdy stan jest czytelny w obu motywach, a `disabled` i błąd różnią się wyraźnie od stanu domyślnego
- Przejście pełnego przepływu (rejestracja → artykuł → test → sesja) w motywie ciemnym nie ujawnia nieczytelnego ekranu

---

## Testing Strategy

### Unit Tests:

- `Theme`: domyślny `light`, zapis i odczyt, nieprawidłowa wartość, wyjątek `localStorage`.
- `ThemeToggle`: zmiana opcji → `Theme.set`.
- `App`: dotychczasowe trzy stany `.api-status`; „Log out” widoczny/niewidoczny zależnie od tokenu;
  wylogowanie → `/api/auth/logout` + `/login`.
- `SessionCard`, `ArticleRow`: stany i emisje jak w fazie 4.
- `Library`: wszystkie dotychczasowe testy poza przeniesionym wylogowaniem; szkielety i pusty stan.

### Integration Tests:

- Brak nowych — zmiana nie dotyka API.

### Manual Testing Steps:

1. Czysty profil przeglądarki → `/login` jest jasny; wybór „Dark” → przeładowanie bez błysku.
2. Zalogowanie → biblioteka: szkielety przy Slow 3G, karta sesji, karty artykułów, jeden przycisk primary.
3. Tab przez bibliotekę i nagłówek: focus widoczny na każdym elemencie, w obu motywach.
4. Zatrzymanie API → kropka „API unreachable”.
5. 390 px (DevTools): nagłówek, karta sesji i wiersze bez poziomego przewijania.
6. Ekrany artykułu, dodawania i testu w motywie ciemnym: tekst i statusy czytelne.

## Performance Considerations

Font Geist variable (woff2, ok. 30–70 kB) dochodzi do pierwszego ładowania; mieści się w budżecie
`initial` 500 kB. Szkielet nie zmienia liczby żądań.

## Migration Notes

Nie dotyczy — brak zmian danych i API. Zapisany wybór motywu to nowy klucz `localStorage`; jego brak
oznacza motyw jasny.

## References

- Research: `context/changes/main-page-ui/research.md`
- Decyzje autora: `context/changes/main-page-ui/change.md` (Notes)
- Kontrakt UI: `.claude/skills/10x-ui/SKILL.md`, `.claude/skills/10x-ui/references/ui-quality-checklist.md`
- Wartości tokenów: https://ui.shadcn.com/docs/theming (Neutral, 2026-10-01)
- Decyzja o odłożeniu design-systemu: `context/archive/2026-09-29-frontend-shell/plan.md:37`
- Teksty UI po angielsku: `context/archive/2026-09-29-account-registration-and-login/plan.md:354`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Tokeny, font i prymitywy

#### Automated

- [x] 1.1 Lint przechodzi — 8129207
- [x] 1.2 Testy przechodzą bez zmian w specach — 8129207
- [x] 1.3 Build przechodzi bez ostrzeżeń budżetu — 8129207
- [x] 1.4 Brak literałów kolorów w stylach widoków — 8129207

#### Manual

- [x] 1.5 Każdy z 6 ekranów czytelny w jasnym motywie z fontem Geist — 8129207
- [x] 1.6 Focus klawiaturą widoczny na bibliotece, logowaniu i teście — 8129207
- [x] 1.7 Kontrast tokenów statusu i muted ≥ 4.5:1 w obu motywach — 8129207

### Phase 2: Motyw jasny i ciemny

#### Automated

- [x] 2.1 Testy serwisu motywu przechodzą — e779747
- [x] 2.2 Test przełącznika przechodzi — e779747
- [x] 2.3 Lint i build — e779747

#### Manual

- [x] 2.4 Ciemny motyw po przeładowaniu bez błysku — e779747
- [x] 2.5 System podąża za ustawieniem systemu — e779747
- [x] 2.6 Czysty profil daje motyw jasny także przy ciemnym systemie — e779747

### Phase 3: Powłoka

#### Automated

- [x] 3.1 Testy powłoki i biblioteki z przeniesionym wylogowaniem przechodzą — 82bc8d2
- [x] 3.2 Lint i build — 82bc8d2

#### Manual

- [x] 3.3 Login i rejestracja bez „Log out” w nagłówku — 82bc8d2
- [x] 3.4 „Log out” na każdym ekranie po zalogowaniu — 82bc8d2
- [x] 3.5 „API unreachable” przy zatrzymanym API — 82bc8d2
- [x] 3.6 Nagłówek na 390 px bez poziomego przewijania — 82bc8d2

### Phase 4: Biblioteka

#### Automated

- [x] 4.1 Istniejące testy biblioteki przechodzą bez zmiany selektorów — 49e3403
- [x] 4.2 Nowe testy szkieletu, pustego stanu, karty sesji i wiersza przechodzą — 49e3403
- [x] 4.3 Lint i build bez ostrzeżenia budżetu komponentu — 49e3403

#### Manual

- [x] 4.4 Dokładnie jeden przycisk primary na bibliotece — 49e3403
- [x] 4.5 Szkielety przy wolnej sieci, układ nie skacze — 49e3403
- [x] 4.6 Wyłączony artykuł z badge i pełną treścią — 49e3403
- [x] 4.7 Wiersze na 390 px i w motywie ciemnym czytelne — 49e3403

### Phase 5: Kitchen sink, bramka wizualna i dokumentacja

#### Automated

- [x] 5.1 Build produkcyjny nie zawiera kitchen sink — aa0c350
- [x] 5.2 Testy, lint i build przechodzą — aa0c350
- [x] 5.3 4 zrzuty istnieją — aa0c350

#### Manual

- [x] 5.4 Kitchen sink pokazuje wszystkie stany bez logowania — aa0c350
- [x] 5.5 Zrzuty czytelne w obu motywach, disabled i błąd wyraźne — aa0c350
- [x] 5.6 Pełny przepływ w motywie ciemnym bez nieczytelnego ekranu — aa0c350
