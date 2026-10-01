# Restyle strony głównej — Plan Brief

> Full plan: `context/changes/main-page-ui/plan.md`
> Research: `context/changes/main-page-ui/research.md`

## What & Why

Frontend powstawał funkcja po funkcji i nie ma żadnego systemu wyglądu: kolory są literałami w plikach,
wszystkie akcje wyglądają jak domyślne przyciski przeglądarki, a pierwszym elementem każdego ekranu jest
diagnostyka „API ok”. Zmiana wprowadza kontrakt design-systemu (tokeny shadcn/ui Neutral, jasny + ciemny,
prymitywy CSS) i buduje na nim powłokę oraz bibliotekę `/` — tak, żeby główna akcja produktu, sesja
przekrojowa, była od razu widoczna.

## Starting Point

Angular 21, plain CSS, enkapsulacja `Emulated`; jedyny wspólny arkusz `web/src/styles.css` z klasami
formularzy. Zero tokenów, zero współdzielonych komponentów, zero zależności UI, brak stylów focusu
i stanu ładowania listy. Testy biblioteki opierają się na tagach, klasach i dosłownych tekstach.

## Desired End State

Każdy ekran ma nagłówek z marką, małym statusem API, przełącznikiem motywu i „Log out” dla zalogowanych.
Biblioteka pokazuje kartę sesji z jedynym przyciskiem primary, karty artykułów z badge'ami statusu,
szkielety podczas ładowania i pusty stan. Aplikacja jest jasna domyślnie, a ciemna na żądanie, bez
mrugnięcia. Pozostałe ekrany są czytelne w obu motywach. Strona `/dev/kitchen-sink` pokazuje wszystkie
stany i służy jako bramka zrzutów.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Źródło tokenów | shadcn/ui Neutral, wartości OKLCH skopiowane do `styles.css` | Słownik ról z kursu bez Tailwinda i bez instalacji shadcn | Research (decyzja autora) |
| Zakres | Tokeny + prymitywy + powłoka + biblioteka; reszta ekranów tylko przez style globalne | Reguła `/10x-ui`: jeden widok + globalne tokeny | Research (decyzja autora) |
| Tryb ciemny | Light / Dark / System w `<select>`, domyślnie Light, `localStorage` + skrypt w `index.html` | Jasny jest główny, ciemny na żądanie, bez błysku przy starcie | Plan |
| Mechanizm tokenów | `light-dark()` + `color-scheme` na `data-theme` | Każdy token zdefiniowany raz zamiast dwóch bloków | Plan |
| Kolory statusu | Dodatkowe `--success` i `--warning` (OKLCH, kontrast ≥ 4.5:1) | Preset ich nie ma, a aplikacja używa zielonego i ostrzeżenia | Plan |
| Font | `@fontsource-variable/geist`, serwowany z buildu | Domyślny font motywu, działa offline, bez CDN | Plan |
| Prymitywy | Globalne klasy CSS (`.btn`, `.btn-primary`, `.card`, `.badge-*`, `.skeleton`) | Zachowują tagi i klasy, na których stoją testy | Plan |
| Status API | Kropka + krótki tekst w nagłówku, `role=status`, teksty bez zmian | Diagnostyka zostaje (S-01), ale przestaje dominować; testy bez zmian | Plan |
| Wylogowanie | Przeniesione do powłoki; „Logged in as” zostaje w bibliotece | Dostępne z każdego ekranu bez wołania `/api/me` w powłoce | Plan |
| Sesja | Karta nad listą z jedynym przyciskiem primary | Główna akcja produktu wyróżniona (C2, C3) | Plan |
| Lista | Karty-wiersze: tytuł + badge, metadane, akcje (na mobile pod spodem) | Oddziela informację od akcji (C6) | Plan |
| Ładowanie | 3 karty-szkielety z `role=status` i ukrytym tekstem | Układ nie skacze, stan ma nazwę dla czytników (C5) | Plan |
| Bramka wizualna | `/dev/kitchen-sink` tylko w dev + 4 ręczne zrzuty | Wszystkie stany na jednym URL, brak narzędzia zrzutowego w repo | Plan |

## Scope

**In scope:**
- Tokeny, font, style bazowe, prymitywy, focus ring w `styles.css`
- Zamiana literałów kolorów we wszystkich widokach na tokeny
- Serwis i przełącznik motywu, skrypt startowy
- Powłoka z nagłówkiem i wylogowaniem
- Biblioteka: karta sesji, wiersz artykułu (nowe komponenty), szkielety, pusty stan
- Kitchen sink, zrzuty, wpis w CLAUDE.md

**Out of scope:**
- Przebudowa układu ekranów artykułu, dodawania, testu, logowania, rejestracji
- Tailwind, shadcn init, biblioteka komponentów, ikony, Playwright
- Zmiany API, logiki biblioteki i komunikatów błędów

## Architecture / Approach

Kontrakt przed pikselami: `styles.css` trzyma tokeny i prymitywy (globalne, bo style komponentów są
zakresowane), widoki używają wyłącznie tokenów i klas. Biblioteka składa się z dwóch nowych komponentów
prezentacyjnych (`app-session-card`, `app-article-row`), które renderuje też kitchen sink — jedna kopia
markupu. Motyw: inline skrypt ustawia `data-theme` przed bundlem, serwis `Theme` go aktualizuje.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Tokeny, font i prymitywy | Jedno źródło wartości, wspólny wygląd wszystkich ekranów | Lokalne reguły widoków przebijają globalne prymitywy (specyficzność `Emulated`) |
| 2. Motyw jasny i ciemny | Light / Dark / System bez błysku | Klucz `localStorage` zduplikowany w skrypcie i serwisie |
| 3. Powłoka | Nagłówek z marką, statusem, motywem, wylogowaniem | Przeniesienie testu wylogowania |
| 4. Biblioteka | Karta sesji, karty-wiersze, szkielety, pusty stan | Zachowanie wszystkich selektorów i tekstów testów |
| 5. Kitchen sink, bramka, dokumentacja | Strona stanów, 4 zrzuty, wpis w CLAUDE.md | Trasa dev przecieka do buildu produkcyjnego |

**Prerequisites:** Node 22.12 i `web/` z zainstalowanymi zależnościami; font instalowany przez `npx -y --package=npm@11 -- npm install` (npm 10.9.0 się wywraca).
**Estimated effort:** ~3–4 sesje w 5 fazach.

## Open Risks & Assumptions

- `light-dark()` wymaga przeglądarek z 2024+ (Chrome 123, Firefox 120, Safari 17.5) — zakładamy, że dla autora to wystarcza.
- Paczka `@fontsource-variable/geist` — nazwa potwierdzana `npm view` przed instalacją.
- Wartości `--success` / `--warning` są propozycją; kontrast weryfikowany ręcznie w fazie 1.

## Success Criteria (Summary)

- Na bibliotece od razu widać jedną główną akcję (sesja), a artykuły czyta się jako osobne karty z wyraźnym statusem.
- Motyw jasny i ciemny działają na każdym ekranie, focus jest widoczny, nic nie przewija się poziomo na 390 px.
- Wszystkie dotychczasowe testy przechodzą, a nowe stany (ładowanie, motyw, wylogowanie w powłoce) mają testy.
