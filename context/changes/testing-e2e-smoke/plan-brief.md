# Smoke e2e minimalnego przepływu — plan w skrócie

> Full plan: `context/changes/testing-e2e-smoke/plan.md`
> Research: `context/changes/testing-e2e-smoke/research.md`

## What & Why

Faza 6 planu testów, ryzyko #8: każda warstwa jest zielona osobno, ale testy kontraktu i komponentu mockują HTTP,
więc nie widzą proxy `ng serve`, `authInterceptor`, strażnika tras, odpytywania do `Ready` ani workera. Jeden test
Playwright w prawdziwej przeglądarce, na prawdziwym API i bazie (generator `Sample`), ma udowodnić, że złożona
aplikacja przechodzi rejestrację → artykuł → test post-add → wynik → bibliotekę.

## Starting Point

Brak Playwrighta i `test-stack.md`. Stos lokalny to Postgres z Compose, API w Development na `:5084` i `ng serve` na
`:4200` — jedyny serwer z proxy. Bramka commitu odrzuca nieśledzone pliki w `web/`, a katalogi wyjściowe Playwrighta
nie są dziś ignorowane.

## Desired End State

`npm run e2e` w `web/` z zimnego startu podnosi Postgresa, nakłada migracje, uruchamia API i `ng serve` (albo używa
działających, np. API z VS F5) i przechodzi jeden test na nowym koncie. Dwa celowe złamania dają czerwony test
w oczekiwanym kroku. Test nie jest bramką; plan testów i CLAUDE.md opisują komendę.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) | Source |
| --- | --- | --- | --- |
| Serwer frontendu | `ng serve`, nie build + preview | Tylko `ng serve` stosuje `proxy.conf.json`, a proxy jest jednym z połączeń z ryzyka #8 | Research |
| Uruchamianie stosu | Przygotowanie (Compose `--wait` + `dotnet ef database update`) + `webServer` dla API i `ng serve`, `reuseExistingServer` | Jedna komenda z zimnego startu, a API z VS F5 zostaje użyte | Plan |
| Kolejność przygotowania | `globalSetup`; jeśli Playwright startuje `webServer` wcześniej — skrypt `e2e` przed `playwright test` | `/health` nie dotyka bazy, więc nie gwarantuje schematu | Plan |
| Baza | Baza dev, unikalne konto na przebieg | Bariera kont izoluje asercje od resztek; brak drugiego schematu do utrzymania | Plan |
| Skill setupu | `/10x-e2e-setup` z jawnymi odstępstwami: `auth: none`, bez `storageState`, seed = pierwszy odcinek smoke'a | Zostaje łańcuch `/10x-e2e` i zapis w `test-stack.md` | Plan |
| Wyrocznia | N z UI, zliczenie `data-correct` z ocen serwera, wynik = zliczenie, c + i = N | Nic z generatora `Sample` (anty-wzorzec z §2 #8) | Research |
| Dowód skuteczności | Dwa złamania: token nie dochodzi do `/api`; odpytywanie kończy się na `Generating` | Oba to połączenia, które mockowane warstwy omijają | Plan |
| Miejsce w bramkach | Poza pre-commit, Stop i CI; „recommended” lokalnie | §5 planu testów; wymaga Dockera, API i `ng serve` | Research |

## Scope

**In scope:**
- `@playwright/test` + Chromium w `web/`, `playwright.config.ts`, przygotowanie bazy, `.gitignore`, skrypt `e2e`
- Jeden test `web/tests/e2e/smoke.spec.ts`
- Dwa tymczasowe złamania z cofnięciem
- `test-stack.md` (nowy), test-plan §3/§4/§5/§6.6/§6.7, jedna pozycja w CLAUDE.md

**Out of scope:**
- Drugi test e2e, macierz stanów #3, ścieżki błędów #4, testy wizualne
- Projekt `setup`/`storageState`, osobna baza `rewise_e2e`, sprzątanie kont
- Wpięcie do bramek i CI, typechecking e2e, przeglądarki inne niż Chromium

## Architecture / Approach

`npm run e2e` → przygotowanie (Compose + migracje) → `webServer`: API (`dotnet run --launch-profile http`, `/health`)
i `ng serve` (`:4200`, proxy na `:5084`) → Chromium: rejestracja → `/articles/new` → `/articles/:id` (odpytywanie do
`Ready`) → `/tests/:id` (pętla pytań) → wynik → `/` (wiersz biblioteki).

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Infrastruktura (`/10x-e2e-setup` z odstępstwami) | Playwright, konfiguracja, przygotowanie, zielony seed rejestracji, `test-stack.md` | Skill wraca do swoich domyślnych ustawień; pobranie Chromium przez sieć firmową |
| 2. Pełny przepływ (`/10x-e2e`) | Jeden test całego przepływu, bez `sleep` i bez wyroczni z `Sample` | Lokatory łamiące tryb strict (`role="status"`, nazwy opcji) |
| 3. Dowód skuteczności | Dwa czerwone przebiegi w oczekiwanych krokach i cofnięcie | Złamanie pada „gdzieś”, a nie w nazwanym kroku |
| 4. Dokumentacja | Plan testów, CLAUDE.md | — |

**Prerequisites:** Docker włączony, `.env` z hasłami Compose, connection string w user-secrets, `dotnet tool restore`,
`git config core.hooksPath .githooks`.
**Estimated effort:** ~1–2 sesje w 4 fazach.

## Open Risks & Assumptions

- Pobranie Chromium (`npx playwright install chromium`) przez sieć firmową — niesprawdzone; weryfikacja w fazie 1.
- Kolejność `webServer` vs `globalSetup` w zainstalowanej wersji — rozstrzyga implementujący (plan ma wariant zapasowy).
- Równoległy `dotnet run` przy VS trzymającym `bin/` może nie zbudować — wtedy reuse API z VS.
- Każdy przebieg zostawia w bazie dev jedno konto z artykułem i testem (przyjęte).

## Success Criteria (Summary)

- Jedna komenda `npm run e2e` przechodzi cały minimalny przepływ na nowym koncie, trzy razy z rzędu.
- Token nieprzekazany do `/api` albo odpytywanie przerwane przed `Ready` daje czerwony test w nazwanym kroku.
- Test plan i CLAUDE.md mówią, jak to uruchomić i dlaczego nie jest bramką.
