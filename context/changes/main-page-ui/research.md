---
date: 2026-10-01T10:00:37+02:00
researcher: Claude (claude-opus-5-5)
git_commit: fe8c7f1
branch: main
repository: rewise (10xDevs 4.0)
topic: "Restyle strony głównej (biblioteka `/`) — audyt obecnego UI pod kontrakt design-systemu /10x-ui"
tags: [research, frontend, angular, css, library, design-tokens, 10x-ui]
status: complete
last_updated: 2026-10-01
last_updated_by: Claude (claude-opus-5-5)
last_updated_note: "Rozstrzygnięte pytania otwarte 1–6 (decyzje autora z 2026-10-01, zapisane w change.md)"
---

# Research: restyle strony głównej (biblioteka `/`)

**Date**: 2026-10-01T10:00:37+02:00
**Researcher**: Claude (claude-opus-5-5)
**Git Commit**: fe8c7f1
**Branch**: main
**Repository**: rewise (10xDevs 4.0)

## Research Question

Zmiana `main-page-ui` dotyczy wyglądu (restyle) strony głównej — decyzja autora z 2026-10-01
(pytanie doprecyzowujące: „Wygląd / restyle”). Research ma ustalić, zgodnie z routerem
`/10x-ui` (`.claude/skills/10x-ui/SKILL.md`, krok 2): gdzie w repo jest **źródło wartości**
(tokeny) i **katalog współdzielonych komponentów**, które widoki z nich korzystają, oraz
sporządzić **listę zarzutów** (charges) dla jednego widoku — biblioteki pod `/` — z plikiem,
linią i skutkiem dla użytkownika.

## Summary

- **Repo nie ma systemu: ani tokenów, ani współdzielonych komponentów** (przypadek „Nothing yet”
  z `/10x-ui`). W żadnym pliku `.css` pod `web/src` nie ma `var(--…)` ani `:root`; brak katalogu
  komponentów współdzielonych; jedyny wspólny arkusz to `web/src/styles.css` (jedyny wpis
  `styles` w `web/angular.json`), który definiuje 7 selektorów globalnych w 6 regułach: `.form`, `.form label`,
  `.form input`, `.form button`, `.field-error`, `.form-error`, `.hint` (`web/src/styles.css:3-37`).
  Pierwszą fazą planu jest więc wprowadzenie kontraktu (blok tokenów + 2–3 prymitywy), nie wybór
  motywu.
- **Brak zależności UI**: `web/package.json` ma w `dependencies` tylko `@angular/*` 21.2, `rxjs`,
  `tslib`; brak Tailwinda, PostCSS, fontów, ikon; `index.html` linkuje tylko `favicon.ico`
  (`web/src/index.html:8`). Brak Playwrighta / narzędzia do zrzutów ekranu.
- **Decyzja projektowa jest odłożona wprost do tej chwili**: „Plain CSS. The design system is
  decided when real views exist (`/10x-ui`).” (`context/archive/2026-09-29-frontend-shell/plan.md:37`,
  `plan-brief.md:25`). Teksty UI są po angielsku — decyzja z S-01
  (`context/archive/2026-09-29-account-registration-and-login/plan.md:354`).
- **Komponenty używają domyślnej enkapsulacji `Emulated`** (brak `encapsulation` w `web/src/app/**`),
  więc style widoków są zakresowane; tokeny widoczne dla wszystkich komponentów muszą trafić do
  globalnego `styles.css` (`:root`).
- Biblioteka ma 7 zarzutów (niżej, sekcja „Lista zarzutów”); 3 z nich (brak tokenów, brak
  prymitywu przycisku, brak focusu) dotyczą też pozostałych 5 widoków.

## Detailed Findings

### Źródło wartości (tokeny) — brak

Literały kolorów w bibliotece i w plikach, które ona dziedziczy (powłoka, style globalne):

| Wartość | Rola (wnioskowana) | Miejsca |
| --- | --- | --- |
| `#555` | tekst przygaszony | `web/src/styles.css:34`, `web/src/app/library/library.css:29,41,55`, `web/src/app/test/test.css:11` |
| `firebrick` | błąd / niepowodzenie | `web/src/styles.css:29`, `web/src/app/app.css:11`, `web/src/app/library/library.css:46`, `web/src/app/article/article.css:15`, `web/src/app/test/test.css:36-37,50` |
| `green` | sukces / ok | `web/src/app/app.css:7`, `web/src/app/article/article.css:11`, `web/src/app/test/test.css:41-42,46` |
| `#b26b00` / `#8a5300` | ostrzeżenie (etykieta „Excluded”) | `web/src/app/library/library.css:65,67` |

- W `test.css` `firebrick` oznacza „twoja wybrana odpowiedź”, nie tylko „błąd”; poprawny wybór
  dostaje obie klasy, a `.correct` wygrywa kolejnością w pliku (`web/src/app/test/test.css:35-43`).
  Przy zamianie na tokeny rola `destructive` nie pokrywa `.selected` 1:1.
- Odstępy wymyślane per plik: `gap` 0.25/0.5/0.75/1rem (`library.css:5,34,53`), `padding: 0.4rem 1rem`
  przycisków skopiowane w `styles.css:24`, `article.css:7`, `test.css:7`; `max-width: 48rem`
  trzy razy (`article-new.css:6`, `test.css:17,26`); `margin-top: 0` na `h2` w 5 widokach (raport agenta,
  `article.css:2`, `article-new.css:2`, `login.css:2`, `register.css:2`, `test.css:2`).
- Typografia: tylko `font-family: system-ui, sans-serif` w powłoce (`web/src/app/app.css:2`),
  rozmiary `0.9em` / `1.2em` lokalnie; brak skali.
- Jedyny `border-radius` w całym froncie: `library.css:66`.

### Współdzielone komponenty — brak

- `web/src/app/` zawiera wyłącznie foldery funkcji; `articles`, `auth`, `health`, `tests` to serwisy
  bez `.html/.css`. Każdy komponent ma dokładnie jeden `styleUrl`, brak `@import`.
- Przyciski nie mają klasy wspólnej: `font: inherit` powtórzone w `library.css:12-14,20-22,59-61`,
  `article.css:5-8`, `test.css:5-8`, `styles.css:21-25`. Pozostałe klasy przycisków
  (`.start-session`, `.start-test`, `.toggle-exclusion`, `.next`) są tylko nazwami pod testy — bez CSS.
- Wzorzec „link vs przycisk w tym samym miejscu”: „Continue session” to `<a>`, „Start session”
  to `<button>` (`web/src/app/library/library.html:16,18`); „Continue test” `<a>` vs „Start test”
  `<button>` (`library.html:52,54`; ten sam wzorzec w `article.html:56,61`). `a.test-link`
  i `a.session-link` nie mają stylu przycisku.
- `.article-status` ma dwie niezależne definicje (`library.css:39-47`, `article.css:10-16`) z różną
  semantyką kolorów (biblioteka: `Ready` przygaszony; artykuł: `Ready` zielony). Przy `Emulated`
  nie przeciekają między sobą, ale ten sam status wygląda inaczej na dwóch ekranach.

### Widok biblioteki — struktura i stany

- Kolejność: nagłówek (`h2` + e-mail + „Log out”) → „Add article” jako zwykły link w `<p>` →
  blok sesji → lista (`web/src/app/library/library.html:2-25`).
- Stany obsłużone w szablonie: błąd konta (`:6-8`), błąd listy (`:27-28`), pusta lista (`:30-31`),
  błąd sesji (`:22-24`), błąd wiersza (`:79-81`), oczekiwanie per przycisk („Starting…”, „Saving…”,
  `:19,60,72-73`), `disabled` (`:9,18,58,70`).
- **Brak stanu ładowania**: gdy `articleList()` to `null` i `articlesFailed()` to `false`, żadna
  gałąź `@if` nie renderuje treści (`library.html:27-29`, `library.ts:43`); to samo dla e-maila
  (`library.html:4-8`, `library.ts:39`). Blok sesji pokazuje „Start session”, zanim odpowie
  `GET /api/sessions/open` (`library.ts:53,64-67`) — kliknięcie wtedy jest nieszkodliwe, bo POST
  wznawia otwartą sesję (`library.ts:63`).
- Wiersze `Ready` układają do 5 elementów (liczba pytań, „Last test”, akcja testu, etykieta
  wyłączenia, przełącznik) w jednym `flex-wrap` o rozmiarze `0.9em` i kolorze `#555`
  (`library.css:49-57`); lista to `<ul>` z punktorami (`library.css:32-37`).

### Powłoka aplikacji

- Każdy ekran, także `/login`, zaczyna się od `<h1>Rewise</h1>` i linii „API ok / API unreachable”
  z `role="status"` (`web/src/app/app.html:1-17`). Linia statusu API zostaje z decyzji S-01
  (`context/archive/2026-09-29-account-registration-and-login/plan.md:352`).
- Nawigacja i wylogowanie żyją w widoku biblioteki, nie w powłoce (`library.html:2-10`); inne ekrany
  mają tylko powtarzane „Back to your library” (`article.html:4,88`, `article-new.html:36`, `test.html:4,55`).
- Brak `max-width` na `.shell` (`app.css:1-4`), brak `@media` w całym froncie; `index.html`
  ma meta viewport (`index.html:7`), tytuł karty „RewiseWeb” (`index.html:5`).

### Dostępność (a11y floor)

- Brak `:focus`, `:focus-visible` i `outline` w jakimkolwiek `.css` pod `web/src` — widoczny jest
  tylko domyślny focus przeglądarki.
- Komunikaty asynchroniczne: `role="alert"` na `.form-error`, `role="status"` na statusie API;
  brak `aria-live`. Konwencja przyjęta niejawnie w S-02
  (`context/changes/article-paste-question-generation/plan.md:265`).
- Kontrast `#8a5300` na białym i `#555` przy `0.9em` nie został zmierzony (luka).

### Ograniczenia dla planu

- **Selektory testów** w `web/src/app/library/library.spec.ts` (zliczone wywołania `querySelector`):
  `.account`, `.empty`, `.article-status`, `.last-test`, `.question-count`, `.excluded`,
  `.articles li`, `.session [role="alert"]`, `[role="alert"]`, `a.add-article`, `a.session-link`,
  `a.test-link`, `button.start-session`, `button.start-test`, `button.toggle-exclusion`, oraz
  pierwsze `a` / `button` w elemencie. Zmiana tagu (np. `a.session-link` → `button`) albo
  przestawienie kolejności przycisków łamie testy; restyle musi zachować tagi i klasy albo
  świadomie zaktualizować spec.
- Teksty sprawdzane dosłownie: „No articles yet”, „Add article”, „Generating questions”, „Ready”,
  „Could not load your articles”, „Could not load your account” (`library.spec.ts:71,81,98-99,344,354`).
- Budżet `anyComponentStyle` w `web/angular.json`: 4 kB ostrzeżenie / 8 kB błąd.
- Reguły projektu: plain CSS (CLAUDE.md, „Stack & conventions”), granica Angular ↔ API bez zmian.
  Nowa zależność (np. font, biblioteka) wymaga jawnej decyzji autora w `change.md`
  (`/10x-ui`, „Proposing a system”).

## Lista zarzutów (widok: biblioteka `/`)

| # | Kategoria | Plik:linia | Skutek dla użytkownika |
| --- | --- | --- | --- |
| C1 | Brak tokenów | `library.css:29,41,46,55,65,67`; `styles.css:29,34`; `app.css:7,11` | Te same role (przygaszony, błąd, ok, ostrzeżenie) są wpisane literałami w 3 plikach; każda zmiana palety to edycja wielu plików i rozjazd odcieni między ekranami. |
| C2 | Brak współdzielonego komponentu (przycisk / akcja) | `library.html:9,12,16,18,52,54,66`; `library.css:12-14,20-22,59-61` | Wszystkie akcje — „Add article”, „Start session”, „Start test”, „Exclude from sessions”, „Log out” — mają domyślny wygląd przeglądarki i tę samą wagę; główna akcja produktu (sesja przekrojowa) nie wyróżnia się od wylogowania. |
| C3 | Brak współdzielonego komponentu (link vs przycisk) | `library.html:16` vs `:18`, `:52` vs `:54` | Ta sama akcja w tym samym miejscu wygląda raz jak link, raz jak przycisk, zależnie od tego, czy test/sesja jest otwarta. |
| C4 | Przypadkowa architektura (powłoka) | `app.html:2-15`; `library.html:2-10` | Pierwsze, co widzi użytkownik na każdym ekranie, to diagnostyka „API ok”; nawigacja i wylogowanie są tylko w bibliotece, więc z innych ekranów wylogowanie wymaga powrotu do biblioteki. |
| C5 | Brakujący stan (loading) | `library.html:4-8,27-29`; `library.ts:39,43,53` | Do odpowiedzi API pod nagłówkiem jest pusto (brak listy, brak e-maila) — wygląda jak pusta biblioteka bez komunikatu. |
| C6 | Hierarchia wiersza listy | `library.css:32-37,49-57`; `library.html:39-78` | Do 5 elementów w jednej zawijanej linii, wszystkie szare i w `0.9em`, z punktorem listy — trudno odróżnić informację (wynik, liczba pytań) od akcji. |
| C7 | a11y: focus | brak reguł w `web/src/**/*.css` | Nawigacja klawiaturą opiera się na domyślnym focusie przeglądarki; po dodaniu własnych teł/obramowań przycisków może zniknąć bez tokenu `--ring`. |

Odnotowane, poza zakresem tego widoku (do odroczenia, nie do usunięcia): rozbieżne
`.article-status` na ekranie artykułu (`article.css:10-16`), `firebrick` jako „wybrana” w teście
(`test.css:35-38`), `.field-error` bez roli i `aria-describedby` (`login.html:12,20`,
`register.html:9,23`, `article-new.html:10,23`), tytuł karty „RewiseWeb” (`index.html:5`).

## Code References

- `web/src/styles.css:1-37` — jedyny arkusz globalny; klasy formularzy, błędów i podpowiedzi.
- `web/src/app/app.html:1-18`, `web/src/app/app.css:1-12` — powłoka: `h1`, status API, `router-outlet`.
- `web/src/app/library/library.html:1-88` — szablon biblioteki.
- `web/src/app/library/library.css:1-73` — style biblioteki.
- `web/src/app/library/library.ts:16-21,39-55` — etykiety statusów i sygnały stanów.
- `web/src/app/library/library.spec.ts` — selektory i teksty, na których opierają się testy.
- `web/angular.json` — `styles: ["src/styles.css"]`, budżet `anyComponentStyle`.

## Architecture Insights

- Wzorzec stanu przez atrybut `data-*` (`data-state`, `data-status`, `data-correct`) jest już
  używany w 4 komponentach (`app.html:3`, `library.html:37`, `article.html:8`, `test.html:39`) — naturalny punkt
  zaczepienia dla wariantów stylu bez nowych klas.
- Globalne klasy w `styles.css` są już de facto współdzielonymi „komponentami CSS”; rozszerzenie
  tego pliku o `:root` z tokenami i klasy prymitywów (np. przycisk, przycisk główny) mieści się
  w „plain CSS” i nie wymaga zależności.
- Przy `Emulated` style komponentu nie sięgają do dzieci — wspólne prymitywy muszą być globalne
  albo osobnymi komponentami Angulara.

## Historical Context (from prior changes)

- `context/archive/2026-09-29-frontend-shell/plan.md:37` — design system odłożony do `/10x-ui`, gdy
  istnieją prawdziwe widoki (wspiera tę zmianę).
- `context/archive/2026-09-29-account-registration-and-login/plan.md:352,354` — powłoka zachowuje
  status API; teksty UI po angielsku.
- `context/archive/2026-09-29-account-registration-and-login/change.md:18` — globalne style formularzy
  w `styles.css` dodane poza planem, zaakceptowane w impl-review (F9).
- `context/archive/2026-09-30-article-library-list/plan.md:144-146` — format wiersza „Last test…”,
  błędy pod wierszem, przycisk zablokowany tylko we własnym wierszu.
- `context/archive/2026-09-30-cross-library-session/plan.md:187-191` — blok sesji nad listą, widoczny
  także przy pustej liście.
- `context/archive/2026-09-30-exclude-article-from-draw/plan.md:236-243` — etykieta wyłączenia
  „wyraźna, ale nie ukrywa reszty wiersza”; zmiana w miejscu, bez przestawiania wierszy.
- Odroczone w poprzednich planach (nie wchodzą w restyle): sortowanie/filtry/paginacja listy,
  osobna sekcja wyłączonych, historia sesji w bibliotece, pasek procentowy generowania.
- Żaden impl-review nie zgłosił uwag wizualnych, a11y ani responsywności; `lessons.md` nie ma wpisów o UI.

## Related Research

Nie dotyczy — żaden wcześniejszy `research.md` w `context/changes/` ani `context/archive/` nie
dotyczy wyglądu frontendu.

## Open Questions

1. **Motyw / źródło wartości** — `/10x-ui` wymaga w `change.md` jednego nazwanego motywu albo źródła
   tokenów. Nic w repo go nie wskazuje. Właściciel: autor.
2. **Zakres powłoki** — czy zmiana obejmuje `app.html` (status API, nawigacja, wylogowanie w powłoce),
   czy tylko bibliotekę + globalne tokeny. Przeniesienie wylogowania zmienia też inne ekrany.
3. **Status API** — zostaje widoczny (decyzja S-01), czy schodzi do mniej eksponowanej formy?
4. **Tryb ciemny** — brak decyzji; jeśli tak, wyłącznie na warstwie tokenów.
5. **Zależności** — czy dopuszczalny jest font webowy lub cokolwiek poza plain CSS (domyślnie: nie).
6. **Bramka wizualna** — repo nie ma narzędzia do zrzutów; tańsza ścieżka to strona „kitchen sink”
   ze stanami biblioteki i ręczny zrzut (desktop + jedna szerokość mobilna).
7. **Kontrast** `#555`/`0.9em` i `#8a5300` — niezmierzony; do sprawdzenia przy doborze tokenów.

### Rozstrzygnięcia (2026-10-01, decyzje autora — szczegóły w `change.md`)

1. Motyw: **shadcn/ui Neutral** (słownik ról + wartości presetu, bez instalacji shadcn i Tailwinda).
   Wartości do pobrania z bieżącego źródła shadcn przy planowaniu — przykładowe hexy z rozmowy są
   przybliżeniem, nie źródłem.
2. Zakres: tokeny + prymitywy + powłoka + biblioteka; pozostałe ekrany tylko przez style globalne.
3. Status API: zostaje w powłoce (decyzja S-01); forma i miejsce do ustalenia w planie.
4. Tryb ciemny: tak, jako drugi zestaw tokenów; jasny domyślny. Mechanizm przełączania
   (`prefers-color-scheme` i/lub przełącznik) — do planu.
5. Zależności: dozwolone, każda jawnie nazwana w planie.
6. Bramka wizualna: kitchen sink + ręczny zrzut (desktop + jedna szerokość mobilna).

Otwarte zostaje pytanie 7 (kontrast) — rozstrzyga się przy wpisywaniu wartości tokenów.
