# Test Plan

> Phased test rollout for this project. Strategy is frozen at the top
> (§1–§5); cookbook patterns at the bottom (§6) fill in as phases ship.
> Read before writing any new test.
>
> Refresh: re-run `/10x-test-plan --refresh` when stale (see §8).
>
> Last updated: 2026-10-05

## 1. Strategy

Testy w tym projekcie podlegają trzem nienegocjowalnym zasadom:

1. **Koszt × sygnał.** Wygrywa najtańszy test, który daje prawdziwy sygnał
   dla danego ryzyka. Nie podnosić testu do e2e, bo „wydaje się
   bezpieczniej”. Nie kłaść modelu wizyjnego na deterministyczny diff, który
   już łapie regresję.
2. **Obawy użytkownika są dowodem pierwszej klasy.** Ryzyka oparte na „autor
   obawia się X, a awaria wyszłaby gdzieś w obszarze Y” ważą tyle samo co
   zapisy PRD czy dane o churnie.
3. **Ryzyka są scenariuszami, nie miejscami w kodzie.** Ten plan opisuje,
   *co może się zepsuć* i *dlaczego uważamy to za prawdopodobne* — na
   podstawie dokumentów, wywiadu i *sygnałów* z kodu (churn, struktura, baza
   testów). NIE twierdzi, że wie, która linia odpowiada za awarię. Tę wiedzę
   wytwarza `/10x-research` w każdej fazie wdrażania. Jeśli plan i research
   różnią się co do miejsca awarii, prawdą jest research.

Zakres hot-spotów użyty do ważenia prawdopodobieństwa: `Api`, `Articles`,
`Data`, `Generation`, `Sessions`, `Migrations` (bez plików Designer i
snapshotu), `Program.cs`, `web/src`, `tests/rewise.Tests` — ostatnie 30 dni
(do 2026-10-03), 40 commitów w zakresie.

## 2. Risk Map

Najważniejsze scenariusze awarii, uporządkowane według ryzyko = wpływ ×
prawdopodobieństwo. Kolumna Source cytuje *dowód, który wyniósł ryzyko* —
nigdy konkretny plik jako „miejsce awarii” (to zadanie researchu, §1 zasada 3).

| # | Risk (failure scenario) | Impact | Likelihood | Source (evidence — not anchor) |
|---|---|---|---|---|
| 1 | Frontend i API rozjeżdżają się w kształcie odpowiedzi; ekran przestaje pokazywać stan (status, otwarty test, ostatni wynik, wykluczenie), a nic nie zgłasza błędu | High | High | wywiad P2, P4; CLAUDE.md: granica to HTTP, bez wspólnego projektu DTO; hot-spot dir `web/src/app` (154 zmiany plików/30 dni) |
| 2 | Odpowiedzi z testu post-add po cichu zasilają dobór pytań (FR-011) albo flaga post-add jest ustawiana źle (z żądania, przy niepierwszym teście, w sesji) — historia z miesiąca używania traci wartość | High | Medium | wywiad P1; PRD FR-008, US-01; roadmap S-06 Risk („pominięcie filtra nie rzuca błędu”); hot-spot dirs `Sessions` (13), `Data` (21) |
| 3 | Wiersz biblioteki pokazuje zły stan albo złą akcję: Start zamiast Continue, blokada w niewłaściwym wierszu, wykluczenie nie aktualizuje wiersza, 404/409 nie przeładowuje listy | Medium | High | wywiad P3; hot-spot dir `web/src/app/library` (43) |
| 4 | Nieudane generowanie gubi artykuł albo zostawia go na zawsze w `Queued`/`Generating` (zły klucz, timeout, restart w trakcie lease, ponowienie) | High | Medium | PRD guardrail „nieudane generowanie nie kasuje treści”; roadmap S-02 (ręczne kroki 3.5, 3.6, 4.8 czekają na klucz); hot-spot dir `Generation` (12) |
| 5 | **Nadużycie (IDOR):** konto A czyta albo zmienia artykuł, test, sesję lub odpowiedź konta B przez znane id — w nowym endpoincie albo przez obejście bariery | High | Medium | PRD guardrail + FR-003; otwarta rejestracja FR-001; lessons.md „Bypassing the account barrier…”; hot-spot dirs `Data` (21), `Api` (16) |
| 6 | **Wyciek klucza odpowiedzi:** poprawna opcja trafia do przeglądarki przed udzieleniem odpowiedzi, co zatruwa ten sam sygnał co ryzyko #2 | Medium | Medium | otarcie z impl-review S-02 F5: zamierzony podgląd szczegółów artykułu niósł `CorrectOptionIndex` (usunięty w S-03) — nie wyciek przed odpowiedzią w teście, ale ponownie użyty DTO wyciekłby tak samo; roadmap S-03 / S-05; hot-spot `Api/TestSessionEndpoints.cs` (`LoadStateAsync` — jedyne miejsce budowy kształtu przed odpowiedzią) |
| 7 | **Nadużycie kosztowe:** obejście dziennego limitu generowania (ponowienia, równoległe żądania) nabija rachunek u dostawcy modelu | Medium | Low | PRD FR-001 (Socrates); roadmap otwarte pytanie 12; infrastructure.md rejestr ryzyk „otwarta rejestracja jako wektor kosztowy” |
| 8 | Każda warstwa jest zielona osobno, ale złożona aplikacja w przeglądarce nie przechodzi minimalnego przepływu: rejestracja → wklejenie artykułu → gotowe pytania → test post-add → wynik (zerwane połączenie przez proxy, token nie dochodzi do `/api`, strażnik tras odsyła zalogowanego do logowania, odpytywanie nie kończy się na `Ready`) | High | Low | prośba autora 2026-10-05 (jeden test e2e); PRD Success Criteria kroki 1–4 i 7; CLAUDE.md: granica to HTTP + bearer, lokalnie przez proxy — testy kontraktu i komponentu mockują HTTP, więc tych połączeń nie widzą; hot-spot dir `web/src/app` (154) |

Wysoki wpływ × niskie prawdopodobieństwo bez testu: wyczerpanie grantu Azure
i zimny start (rejestr ryzyk infrastructure.md) — to alerty budżetowe i pomiar
w F-01, nie test.

### Risk Response Guidance

| Risk | What would prove protection | Must challenge | Context `/10x-research` must ground | Likely cheapest layer | Anti-pattern to avoid |
|------|-----------------------------|----------------|--------------------------------------|-----------------------|-----------------------|
| #1 | Zmiana nazwy, typu albo obecności pola w prawdziwej odpowiedzi API wywraca test frontendu, zanim ekran przestanie pokazywać stan | „Specyfikacje frontendu są zielone, więc ekran działa z API” | Gdzie frontend deklaruje kształt odpowiedzi; czy testy integracyjne backendu mogą utrwalić prawdziwe odpowiedzi jako fikstury czytane przez Vitest; które odpowiedzi niosą stan ekranu — także ciało 409 sesji (liczniki jako rozszerzenia ProblemDetails, poza zasięgiem schematu OpenAPI) | kontrakt dwustronny: test integracyjny backendu porównuje znormalizowane odpowiedzi z commitowanymi fiksturami i pada przy różnicy + spec Vitest czyta te same fikstury (sam zapis fikstur nie łapie awarii) | Ręcznie pisane mocki HTTP, które powielają założenia frontendu zamiast pochodzić z API |
| #2 | Odpowiedzi post-add nie zmieniają ani klasyfikacji słabe/opanowane, ani wag; serwer ignoruje flagę post-add z żądania; tylko pierwszy test artykułu jest post-add, sesja nigdy | „Filtr w jednym zapytaniu oznacza filtr we wszystkich ścieżkach zasilających dobór” | Każde zapytanie zasilające FR-011; skąd test bierze flagę i jak kopiuje ją odpowiedź; ograniczenia w schemacie | integracja (Testcontainers) | Problem wyroczni: oczekiwana wartość wzięta z logiki selektora zamiast z reguły PRD/CLAUDE.md |
| #3 | Każda kombinacja stanu wiersza (status × otwarty test × wykluczenie × błąd 404/409/inny) daje właściwą akcję, etykietę i komunikat, a błąd zostaje w swoim wierszu | „Szczęśliwa ścieżka Start/Exclude pokrywa bibliotekę” | Macierz stanów wiersza i karty sesji; reakcje na kody błędów; jednostką jest cały ekran biblioteki (stan błędów trzyma rodzic), nie pojedynczy wiersz | komponent (Vitest) na fiksturach z #1 | Snapshot DOM bez znaczenia; mock serwisu zamiast warstwy HTTP |
| #4 | Po każdej awarii modelu artykuł istnieje z treścią i kończy w `Failed` albo `Ready`; nic nie wisi po upływie lease; ponowienie nie dubluje pytań | „201 przy dodaniu znaczy, że treść jest bezpieczna” | Kolejność zapis → wywołanie modelu; lease, liczba prób, opóźnienie ponowienia, wyścig na wersji wiersza | integracja z fałszywym generatorem (wyjątek, timeout) + ręczny smoke z kluczem | Test tylko szczęśliwej ścieżki fałszywego generatora |
| #5 | Cudzy id w ścieżce endpointu `/api` → 404 i żaden wiersz się nie zmienia; cudzy id w ciele → ta sama odpowiedź co dla nieistniejącego (400 dla `questionId` w `POST /api/tests/{own}/answers`, nie 404); trasy bez id → cudze wiersze ani się nie pojawiają, ani nie liczą; nowy endpoint bez wpisu w rejestrze tras jest wykrywany | „Globalny filtr zapytań chroni wszystko, także zapisy” | Pełna lista endpointów i zapisów; sesje bez artykułu; zapisy odpowiedzi z kluczem złożonym | integracja: dwa konta, przegląd po wszystkich endpointach | Sprawdzanie tylko odczytów, bez zapisów i bez listy endpointów |
| #6 | Żadna odpowiedź zawierająca pytanie przed udzieleniem odpowiedzi nie niesie poprawnej opcji | „Brak jednego pola w DTO wystarczy” | Wszystkie odpowiedzi z pytaniami (szczegóły artykułu, test, sesja, wznowienie) | integracja / kontrakt | Sprawdzenie jednej nazwy pola zamiast całego kształtu odpowiedzi |
| #7 | Zlecenie ponad limit w oknie 24 h dostaje 429 i niczego nie zapisuje — także przez ponowienie i przy równoległych żądaniach. Wyścig był realny (Faza 3: 10 równoległych dodań przy L − 1 → 10 × 201, 25 od zera → 24–25 × 201); zamknięty blokadą `pg_advisory_xact_lock` na konto braną przed COUNT w tej samej transakcji (a71c7de) | „Limit liczy dodania, więc liczy też ponowienia” | Co wlicza się do limitu; okno czasowe; zachowanie przy wyścigu | integracja | Test wyłącznie sekwencyjny |
| #8 | Nowy użytkownik w prawdziwej przeglądarce, na prawdziwym API i bazie (generator `Sample`), bez mocków HTTP: zakłada konto, wkleja artykuł, widzi `Ready` z liczbą pytań, odpowiada na wszystkie pytania testu post-add i widzi wynik, w którym poprawne + błędne = liczba pytań, z dopiskiem post-add; artykuł jest na liście biblioteki | „Zielone testy kontraktu i komponentu znaczą, że całość działa razem” — mockują HTTP, pomijają proxy, interceptor, strażnika i odpytywanie | Jak uruchomić stos lokalnie (Postgres w Compose, API w Development z `Sample`, `ng serve` z proxy) i czy zrobi to `webServer`; unikalne konto na przebieg (otwarta rejestracja, limit 20 generowań/24 h na konto); jak czekać na `Ready` bez stałych opóźnień; stabilne selektory (role, etykiety) | jeden test e2e (Playwright, Chromium) — świadomie jeden, smoke przepływu | Dublowanie macierzy stanów z #3 w e2e; stałe `sleep`; oczekiwana liczba poprawnych odpowiedzi wzięta z generatora `Sample` (wyrocznia z implementacji) zamiast sumy = liczba pytań; zależność od danych z poprzednich przebiegów |

## 3. Phased Rollout

Każdy wiersz to osobna faza wdrażania, która otwiera własny folder zmiany
przez `/10x-new`. Status przesuwa się od lewej do prawej; orkiestrator
aktualizuje go, gdy na dysku pojawiają się artefakty.

| # | Phase name | Goal (one line) | Risks covered | Test types | Status | Change folder |
|---|---|---|---|---|---|---|
| 1 | Kontrakt frontend↔API i stany biblioteki | Udowodnić, że rozjazd kształtu odpowiedzi łamie test, a macierz stanów wiersza biblioteki jest chroniona | #1, #3 | kontrakt + komponent | complete | `context/archive/2026-10-03-testing-api-contract-library/` |
| 2 | Integralność sygnału doboru | Udowodnić, że odpowiedzi post-add i wyciek klucza nie zatruwają doboru FR-011 | #2, #6 | integracja | complete | `context/archive/2026-10-05-testing-selection-signal-integrity/` |
| 3 | Bariera kont i nadużycia | Udowodnić, że żaden endpoint nie oddaje ani nie zmienia cudzych danych, a limit generowania jest szczelny | #5, #7 | integracja | complete | `context/archive/2026-10-05-testing-account-barrier-abuse/` |
| 4 | Ścieżki awarii generowania | Udowodnić, że żadna awaria modelu ani restart nie gubi ani nie zawiesza artykułu | #4 | integracja + ręczny smoke | complete | `context/archive/2026-10-05-testing-generation-failure-paths/` |
| 5 | Bramki jakości lokalnie | Zablokować regresję w pętli agenta i przed commitem (faza lokalna, bez CI) | przekrojowo | hook po edycji + pre-commit | complete | `context/archive/2026-10-05-testing-local-quality-gates/` |
| 6 | Smoke e2e minimalnego przepływu | Udowodnić jednym testem w przeglądarce, że złożona aplikacja przechodzi rejestrację → artykuł → test post-add → wynik | #8 | e2e (jeden test) | complete | `context/archive/2026-10-05-testing-e2e-smoke/` |

## 4. Stack

Klasyczna baza testów projektu (profil: `meaningful` — xUnit + Testcontainers,
15 plików testów backendu; Vitest + jsdom, 17 specyfikacji w `web/`; brak e2e
i CI). Stan 2026-10-05: 22 pliki testów backendu (252 testy), 20 plików specyfikacji web (253 testy).

| Layer | Tool | Version | Notes |
|---|---|---|---|
| unit + integracja (API) | xUnit + `Microsoft.AspNetCore.Mvc.Testing` | 2.9.3 / 8.0.31 | `dotnet test rewise.sln`, wymaga Dockera |
| baza w testach | Testcontainers.PostgreSql | 4.15.0 | obraz `postgres:18`, zgodny z `docker-compose.yml` |
| unit + komponent (web) | Vitest + jsdom (Angular 21) | ^4.0.8 / ^28.0.0 | `npm test -- --watch=false` w `web/`; dziś mockuje HTTP |
| kontrakt frontend↔API | xUnit `ContractFixtureTests` → JSON w `web/src/testing/contract/` → strażnik kluczy `contract.ts` w Vitest | — | od §3 Phase 1; regeneracja tylko z `UPDATE_CONTRACT_FIXTURES=1` (CLAUDE.md) |
| e2e | Playwright (`@playwright/test`) na zainstalowanym Google Chrome (`channel: 'chrome'`) | 1.63.0 | od §3 Phase 6; `npm run e2e` w `web/` (najpierw `tests/e2e/prepare.mjs`: Postgres z Compose, `dotnet ef database update`); dokładnie jeden test smoke (#8) w `web/tests/e2e/smoke.spec.ts`; stany i błędy zostają w kontrakcie + komponencie, bo tam są tańsze (§1 zasada 1); konfiguracja w `context/foundation/test-stack.md` § E2E |
| hooki agenta + bramka commitu | Claude Code PostToolUse (ESLint pliku) + Stop (`end-of-turn.mjs`); git pre-commit (`.githooks/`, `core.hooksPath`) | — | od §3 Phase 5; mechanika wspólna w `.githooks/gates.mjs`; trait `NoDocker` dla klas bez kontenera |

**Stack grounding tools (current session):**
- Docs: none — Context7 / docs MCP niedostępne w tej sesji; wersje z manifestów lokalnych; checked: 2026-10-03
- Search: none — Exa.ai niedostępne w tej sesji; WebSearch/WebFetch dostępne, nieużyte; checked: 2026-10-03
- Runtime/browser: Playwright 1.63.0 na zainstalowanym Google Chrome (`npx playwright install chromium` pada w sieci firmowej — przechwytywanie TLS, `SELF_SIGNED_CERT_IN_CHAIN`); eksploracja przez `npx -y @playwright/cli@0.1.22` 0.1.22 (sesja `-s=rewise`); claude-in-chrome dostępny — nieużyty; checked: 2026-10-05
- Provider/platform: GitHub Actions — workflow `.github/workflows/ai-review.yml` przygotowany i sprawdzony `actionlint` (Docker), nieuruchomiony: faza lokalna, brak remote GitHub i Azure; checked: 2026-10-27

## 5. Quality Gates

| Gate | Where | Required? | Catches |
|---|---|---|---|
| build + lint (`dotnet build rewise.sln`, `npm run lint`, `npm run build`) | lokalnie | required | dryf składni, typów, nullowalności |
| testy API (`dotnet test rewise.sln`) | lokalnie | required | regresje logiki, bariery, migracji |
| testy web (`npm test -- --watch=false`) | lokalnie | required | regresje komponentów |
| test kontraktu frontend↔API (`ContractFixtureTests` w `dotnet test` + specy kontraktu w `npm test`) | lokalnie | required (od §3 Phase 1) | rozjazd kształtu odpowiedzi |
| hook po edycji + Stop + pre-commit | lokalnie (pętla agenta i każdy commit, także z VS) | required (od §3 Phase 5) | regresje w chwili edycji i przed commitem; pre-commit blokuje bez Dockera przy zmianie .NET |
| smoke e2e (`npm run e2e` w `web/`; Docker, `.env`, connection string w user-secrets) | lokalnie, przed zamknięciem zmiany dotykającej przepływu; poza pre-commit, hookiem Stop i CI | recommended (od §3 Phase 6) | zerwane połączenia między warstwami (proxy, token, strażnik, odpytywanie) |
| CI: AI code review (`.github/workflows/ai-review.yml`, akcja `.github/actions/ai-reviewer`; sekret repozytorium `AI_REVIEW_OPENAI_API_KEY`) | GitHub Actions, każdy PR do `main` | przygotowany, nieuruchomiony (faza local-only) | wiążący werdykt pass/fail modelu nad diffem PR; brak werdyktu = czerwony check (fail-closed) |
| bramka reviewera (`npm run check` w `.github/actions/ai-reviewer/`: typecheck, Vitest, build, `dist/` zgodny ze `src/`) | lokalnie (pre-commit ściśle; Stop bez porównania `dist/` z indeksem) | required | regresje reviewera i nieprzebudowany `dist/review.js` |

## 6. Cookbook Patterns

Jak dodawać nowe testy w tym projekcie. Każda podsekcja wypełnia się po
wdrożeniu odpowiedniej fazy; wcześniej brzmi „TBD — see §3 Phase N”.

### 6.1 Test kontraktu odpowiedzi API dla ekranu

- **Kiedy:** ekran zależy od nowej odpowiedzi API albo nowego pola w istniejącej.
- **Gdzie:** backend — nowy przypadek w `tests/rewise.Tests/ContractFixtureTests.cs`
  (seed ze stałymi Id i datami przez helpery `ApiFactory`, zapis/porównanie przez
  `ContractFixture`); fikstura ląduje w `web/src/testing/contract/<nazwa>.json`;
  frontend — akcesor w `web/src/testing/contract.ts` (strażnik dokładnych kluczy)
  i spec typu `*.contract.spec.ts` obok ekranu (wzór: `web/src/app/article/article.contract.spec.ts`).
- **Asercja:** spec renderuje ekran na fiksturze i sprawdza widoczny stan;
  strażnik nazywa pole, którego typ frontendu już nie zna.
- **Wyrocznia:** prawdziwa odpowiedź API, nie ręcznie pisany mock.
- **Pułapki:** specy nigdy nie importują JSON-a wprost (tylko akcesory);
  `UPDATE_CONTRACT_FIXTURES=1` tylko świadomie, po zmianie kształtu, nigdy w profilu
  powłoki — z nią test zapisuje i przechodzi; odpowiedzi błędów (409 z licznikami)
  też są kontraktem.

### 6.2 Test stanu komponentu (wiersz biblioteki, karta sesji)

- **Kiedy:** nowy stan wiersza, nowa akcja albo nowa reakcja na kod błędu.
- **Gdzie:** `web/src/app/library/library.matrix.spec.ts` — macierz przypadków
  na fiksturach z §6.1, HTTP przez `HttpTestingController`, nie mock serwisu.
- **Jednostka:** cały ekran biblioteki (rodzic trzyma stan błędów i blokad per wiersz),
  nie pojedynczy `app-article-row`.
- **Asercja:** dla każdej komórki (status × otwarty test × wykluczenie × 404/409/inny
  błąd) właściwa akcja, etykieta i komunikat; błąd i „Saving…” zostają w swoim wierszu;
  404/409 przeładowują listę.
- **Dowód skuteczności:** negacja warunku w szablonie (np. `openTestId`) musi dać
  czerwone przypadki — sprawdzone w fazie 1.
- **Pułapki:** snapshot DOM bez znaczenia; mock serwisu zamiast warstwy HTTP.

### 6.3 Test reguły doboru i flagi post-add

- **Kiedy:** nowe wejście reguły doboru (FR-011) albo nowe zapytanie czytające odpowiedzi,
  nowe miejsce ustawiania flagi post-add, nowe żądanie, które mogłoby ją nieść, albo nowa
  odpowiedź API z pytaniami (nowy DTO, drugi builder obok `LoadStateAsync`).
- **Gdzie:** `tests/rewise.Tests/SelectionSignalIntegrityTests.cs` (flaga i wejście doboru),
  `tests/rewise.Tests/AnswerKeyExposureTests.cs` (każda ścieżka z pytaniami: start i wznowienie
  testu artykułu, start i wznowienie sesji, `GET /api/tests/{id}` obu — przed odpowiedzią i po
  jednej), wspólna asercja `tests/rewise.Tests/AnswerKeyShape.cs`
  (`AssertHidesUnansweredKeys(JsonElement, IReadOnlySet<Guid>)`). Selektor nagrywający
  podpięty przez `WithWebHostBuilder` + `ConfigureTestServices`, konto w tym samym hoście przez
  `ApiFactory.CreateCallerAsync(host)`.
- **Asercja:** flaga — odpowiedź (`isPostAdd`) i wiersze w bazie (`TestSession.IsPostAdd`,
  `Answer.IsPostAdd`) zgodne z regułą (pierwszy test artykułu `true`, kolejny `false`, sesja
  `false`), mimo że żądania startu i odpowiedzi niosą `isPostAdd`/`is_post_add` o przeciwnej
  wartości; dobór — nagrani kandydaci (`SessionCandidate`) po odpowiedziach wyłącznie post-add są
  równi „nigdy nie zadanemu” (`0, 0, null, false`) niezależnie od poprawności, a po sesji i
  kolejnym teście liczą dokładnie wysłane odpowiedzi spoza post-add; klucz — każda ścieżka
  z pytaniami przechodzi przez `AnswerKeyShape`.
- **Wyrocznia:** reguła PRD/CLAUDE.md, nie logika selektora. Dla #2 niezmienniczość stanów
  obserwowana na granicy `ISessionQuestionSelector` (bez wag i bez podziału miejsc); dla #6
  allowlista kluczy całego drzewa JSON (korzeń, pytanie, `answer` = `null` albo dokładnie
  `selectedOptionIndex, isCorrect, correctOptionIndex`), nie denylista nazw — nowe pole
  w payloadzie wymaga świadomej zmiany `AnswerKeyShape`. Payload testu/sesji celowo nie ma
  fikstury kontraktu (§6.1): losowe id, czasy i kolejność wymagałyby normalizacji, allowlista
  jest tańsza.
- **Dowód skuteczności:** mutacje M1–M5 z §3 Phase 2 dały czerwone testy (wyniki w §6.7): `Answer`
  dla każdego pytania i dodatkowe pole klucza w DTO (#6); usunięty `!a.IsPostAdd` w `SessionPool`,
  stała flaga przy zapisie odpowiedzi i w `StartAsync` (#2). Nowy test w tym obszarze powtarza
  taką mutację.
- **Pułapki:** seedowanie flagi helperami `ApiFactory` zamiast przez HTTP — dla testów sygnału
  flagę ma zapisać serwer (seed wolno użyć tylko do członkostwa w puli, gdy test nie dotyczy
  flagi); typowane DTO gubią nadmiarowe pola — ciała czytać jako `JsonDocument`; wznowienie
  otwartej sesji omija selektor — przed kolejnym nagraniem ukończyć poprzednią sesję; wyrocznia
  z podziału 7/3 (`WeakQuestionShare`) wiąże test z konfiguracją selektora — test 7 + 3
  w `CrossLibrarySessionEndpointsTests` zostaje jako uzupełnienie, nie wzorzec.

### 6.4 Nowy endpoint `/api`: wpis w `ApiRouteRegistryTests` (dwa konta)

- **Kiedy:** każda nowa trasa w grupie `/api` (albo zmiana metody lub wzorca istniejącej).
- **Gdzie:** rejestr `Registry` w `tests/rewise.Tests/ApiRouteRegistryTests.cs` — metoda + wzorzec tak,
  jak podaje `RoutePattern.RawText` (trasa grupy zmapowana na `""` ma końcowy ukośnik: `/api/articles/`),
  i `RouteKind`: `ForeignIdNotFound` (trasa z `{id}`), `CallerScoped`, `Anonymous`, `CallerOnly`.
  Trasa `ForeignIdNotFound` podaje co najmniej jeden `ProbeResource` (`Article`, `ArticleTest`,
  `CrossLibrarySession`) i potrzebuje przypadku w `SeedTargetAsync` (zasób A w stanie, w którym wywołanie
  właściciela coś by zmieniło, plus ciało żądania) — bez niego sonda rzuca „add a case to SeedTargetAsync”.
- **Asercja:** detektor porównuje zbiór tras z `EndpointDataSource` z rejestrem (brak i nadmiar w obie
  strony) i pilnuje, że jedyna trasa spoza `/api` to `GET /health`; sonda: B wywołuje trasę z id A →
  404, migawka wszystkich wierszy A (z `Version` = `xmin`) bez zmian, B bez żadnych wierszy.
- **Wyrocznia:** reguła FR-003 (404 dla cudzego id w ścieżce), nie kod handlera. Cudzy id w ciele dostaje
  odpowiedź jak nieistniejący — osobny test (wzór: `questionId` → 400 w tej samej klasie).
- **Pułapki:** nowa trasa przechodzi tylko z wpisem w rejestrze — nie „naprawiać” detektora wpisem bez
  rodzaju lub zasobu; trasa tworząca wiersz z surowego cudzego id (zwykłe FK nie sprawdzają właściciela)
  jest łapana dopiero przez ponowny odczyt bazy, nie przez sam status.

### 6.4a Test równoległy: bramka startowa + dokładne liczby

- **Kiedy:** niezmiennik liczony odczytem po stronie aplikacji (COUNT → INSERT, sprawdź → zapisz), np. limit
  generowania.
- **Gdzie:** wzór `tests/rewise.Tests/DailyLimitConcurrencyTests.cs`; seed przez `ApiFactory.SeedRequestsAsync`.
- **Jak:** wszystkie żądania zbudowane najpierw, każde `Task` czeka na wspólną bramkę
  `TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)`, potem `SetResult` i
  `Task.WhenAll`; jeden `HttpClient` (osobne zakresy i połączenia per żądanie dają prawdziwy Read Committed).
- **Asercja:** dokładne liczby (np. przy L − 1 dokładnie 1 × 201 i reszta 429), histogram statusów
  w komunikacie błędu, plus ponowny odczyt bazy (liczba wierszy w oknie = L).
- **Dowód skuteczności:** na starym kodzie testy były czerwone (10 × 201 przy L − 1); break-check
  usuwający samą blokadę (transakcja zostaje) → wszystkie 4 czerwone — sama transakcja w Read Committed
  nie wystarcza.
- **Pułapki:** test wyłącznie sekwencyjny; asercja „≤ L” zamiast dokładnej liczby, gdy wynik po poprawce
  jest deterministyczny.

### 6.5 Test ścieżki awarii generowania

- **Kiedy:** nowa gałąź obsługi wyjątku w `GenerationProcessor`, nowy stan albo warunek pobrania zadania,
  nowa reguła lease lub ponowień, nowy writer artykułu w trakcie generowania, nowe mapowanie statusu lub wyjścia
  modelu w `OpenAiQuestionGenerator` (albo nowy `IQuestionGenerator`).
- **Gdzie:** procesor — `tests/rewise.Tests/GenerationFailurePathTests.cs` (każdy test ma własny host z
  `api.WithWebHostBuilder` i `MutableTimeProvider` w miejscu `TimeProvider`; fałszywka, procesor i opcje z tego
  hosta, odczyt z bazy przez kontekst właściciela); scenariusze skryptowane per tytuł w `FakeQuestionGenerator`
  (`Script` dla wyników synchronicznych, `ScriptAsync` z `Throw(Exception)` i `Gate()`).
  Klasa OpenAI — `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs`, bez bazy: konstruktor `internal` z
  `PipelineTransport` (`new HttpClientPipelineTransport(new HttpClient(handler))`), fałszywy `HttpMessageHandler`
  liczy żądania i zwraca odpowiedzi w kształcie Chat Completions.
- **Asercja:** dla artykułu — stan (`Queued` po pierwszej awarii z próbą w zapasie, `Failed` z kategorią albo
  `Ready`), liczba prób, `GenerationError`, treść równa zapisanej, liczba pytań (0 przy awarii, dokładnie jeden zestaw
  przy sukcesie) i liczba wywołań generatora (`CallsFor`). Dla wyścigów — dokładne liczby (jedno wywołanie przy
  8 równoległych pobraniach, wyłącznie zestaw zwycięzcy po przejęciu lease), żadne zadanie nie rzuca. Dla OpenAI —
  kategoria wyjątku, liczba żądań (brak ponowień SDK), anulowanie wywołującego jako `OperationCanceledException`, a
  `Message` wyjątku bez tytułu, treści, klucza i `error.message` OpenAI (linie logu pilnuje `GenerationLoggingTests`).
- **Wyrocznia:** guardrail PRD („nieudane generowanie nie kasuje treści”) + CLAUDE.md (stan końcowy `Failed`/`Ready`,
  ponowienia ograniczone `MaxAttempts`) i reguła kategorii z planu S-02 (429/5xx/timeout → `Transient`, zła treść →
  `InvalidOutput`, 400 → `Permanent`), od S-08 (FR-012) 401/403/`insufficient_quota` → `ApiKeyRejected` — nie kod
  procesora.
- **Dowód skuteczności:** mutacje M1–M8 z §3 Phase 4 dały czerwone testy (wyniki w §6.7). Nowy test w tym obszarze
  powtarza taką mutację.
- **Pułapki:** czas przesuwany zapisem `GenerationStartedAt`/`UpdatedAt` do bazy zmienia `xmin`, więc w teście
  przejęcia odrzuca spóźniony zapis zamiast przejęcia — przesuwać `MutableTimeProvider`; stałe `Task.Delay` zamiast
  `Gate().Entered`; artykuł testu zostawiony w `Generating` (kolejny test po przesunięciu zegara go przejmie) — każdy
  test kończy w stanie końcowym, a klasa opróżnia kolejkę na starcie testu; ponowne sprawdzenie `IsClaimable` po
  załadowaniu artykułu chroni węższe okno (pobrane przed przejęciem, załadowane po nim), w które test równoległy nie
  trafia — test pilnuje konfliktu `xmin` przy przejęciu, nie tego sprawdzenia.

### 6.5a Bramki lokalne: co blokuje commit i jak dodać klasę testów

- **Momenty:** po edycji — ESLint jednego pliku `web/src` (`.claude/hooks/lint-edited-file.mjs`); koniec tury —
  hook Stop dla working tree, best-effort, jedna próba ponowna; commit — `.githooks/pre-commit` dla indeksu, ściśle.
- **Gałęzie (pre-commit):** plik .NET (`.cs|.csproj|.sln|.props|.targets|appsettings*.json` poza `web/`) albo fikstura
  kontraktu → `dotnet build` (ostrzeżenia = błędy, `--artifacts-path obj/pre-commit`) + pełny `dotnet test`, bez Dockera
  blokada; plik `web/` (bez `.md`) → `npm run lint`, `ngc` app + spec, `npm test`, `npm run build`; plik
  `.github/actions/ai-reviewer/` (bez `.md`) → `npm run check` tam; reszta (w tym `.github/workflows/*.yml`) → nic.
- **Nowa klasa testów bez kontenera:** `[Trait("Category", "NoDocker")]` — wtedy hook Stop uruchamia ją także bez Dockera
  (`--filter Category=NoDocker`). Klasa z `ApiFactory`/`PostgresFixture` traitu nie dostaje. Brak traitu nie jest luką
  w bramce commitu, tylko w pętli agenta.
- **Nowy typ pliku, od którego zależą testy:** dopisać go do klasyfikatora w `.githooks/gates.mjs` (obie bramki naraz).
- **Dowód skuteczności:** mutacja przez skrypt, który staguje i uruchamia `sh .githooks/pre-commit` (ten sam plik i indeks
  co `git commit`, bez ryzyka przypadkowego commita) oraz `echo '{}' | node .claude/hooks/end-of-turn.mjs`, z cofnięciem
  po każdym przypadku — wzór i wyniki w §6.7 Phase 5.
- **Pułapki:** `--no-verify`; `UPDATE_CONTRACT_FIXTURES` (obie bramki je usuwają — nie obchodzić); build przyrostowy bez
  `TreatWarningsAsErrors` pomija kompilator i gubi ostrzeżenie przy drugim przebiegu; argument zaczynający się od `//`
  w Git Bash jest przerabiany na ścieżkę (`MSYS_NO_PATHCONV=1`); domyślny timeout narzędzia Bash (120 s) krótszy niż
  commit z kodem; plik zastage'owany częściowo i nieśledzony plik w zakresie są odrzucane.

### 6.6 Smoke e2e przepływu w przeglądarce

- **Kiedy:** nowy krok minimalnego przepływu (PRD Success Criteria), którego połączenia między warstwami
  (proxy, token, strażnik tras, odpytywanie) nie widzi żaden tańszy test. Nowe e2e tylko dla ryzyka, którego nie
  złapie kontrakt (§6.1) ani komponent (§6.2) — stany wiersza, kody błędów i warianty zostają tam. Domyślnie
  rozszerzać **ten sam** test o kolejny krok, nie dopisywać drugiego.
- **Gdzie:** `web/tests/e2e/smoke.spec.ts` — jeden test `new user gets through the minimal flow in the browser (#8)`,
  kroki oznaczone numerowanymi komentarzami (`// 1. Register …`, `// 2. Paste an article.` …); limit testu 90 s musi
  zostać powyżej najdłuższego czekania na krok; konfiguracja `web/playwright.config.ts` (`webServer`: API `dotnet run … --launch-profile http`
  z `Sample` + `npm start -- --port ${E2E_PORT ?? 4200}`, `reuseExistingServer` poza CI, `retries: 0`, `workers: 1`,
  trace i zrzut tylko przy porażce); przygotowanie bazy `web/tests/e2e/prepare.mjs`. Uruchomienie: `npm run e2e`
  w `web/` (Docker, `.env`, connection string w user-secrets); cały stos z zimnego startu ~22 s, sam test ~12 s.
- **Asercja:** po każdej akcji widoczny stan ekranu, którego nie da się osiągnąć bez działającego połączenia —
  np. e-mail zalogowanego obok „Logged in as” (z `/api/me` — wymaga tokenu; nagłówek „Your library” i „Log out”
  widać także bez niego), status `Ready` artykułu (czekanie na tekst do 30 s,
  `Generation failed` kończy od razu), „Question i of N”, wynik „<c> correct, <i> incorrect” z dopiskiem post-add,
  wiersz biblioteki („Last test: … (post-add)”). Na starcie test sprawdza markę „Rewise” i „API ok” — to pilnuje,
  że `reuseExistingServer` nie podpiął cudzej aplikacji.
- **Wyrocznia:** wyłącznie UI i oceny serwera: liczba pytań N z ekranu artykułu, poprawność z komunikatu
  Correct/Incorrect po każdej odpowiedzi, a wynik = zliczenie tych komunikatów (c + i = N). Nigdy generator
  `Sample` (jego 5 pytań, opcje z dopiskiem „(correct)”) — to wyrocznia z implementacji.
- **Selektory:** role, etykiety i tekst; bez `data-testid` i bez selektorów CSS. Nowy krok przed pisaniem sprawdzić
  w przeglądarce przez `npx -y @playwright/cli@0.1.22 -s=rewise` (snapshot ról), nie zgadywać nazw.
- **Dane:** każdy przebieg rejestruje świeże konto `e2e-<runId>@example.test` (adnotacja `test-data` w raporcie)
  i unikalny tytuł artykułu (treść ≥ 500 znaków). Sprzątania nie ma — MVP nie usuwa kont; konto, artykuł i test
  zostają w bazie dev `rewise`, a bariera kont izoluje przebiegi. Nie polegać na danych z poprzednich przebiegów.
- **Dowód skuteczności:** dwa celowe złamania z §3 Phase 6 dały czerwony test w swoim kroku (wyniki w §6.7). Nowy
  krok powtarza takie złamanie połączenia, które ma chronić, i sprawdza, że pada jego asercja, a nie limit czasu testu.
- **Pułapki:** regex w `toHaveText`/`getByText` nie normalizuje białych znaków (string tak) — szablony Angulara łamią
  tekst w nowych liniach, więc kotwiczone regexy potrzebują `\s*`; kilka `role="status"` naraz (nagłówek „API ok” +
  strona) — zawężać przez `page.getByRole('main')`; nazwy przycisków opcji zmieniają się po odpowiedzi („(your answer)”,
  „(correct answer)”) — klikać po pozycji; „Add article” występuje 3× (link, nagłówek, przycisk) — rola w `main`;
  zoneless render po „Next” — czekać na oczekiwany tekst „Question i of N”, nigdy stały `sleep`; `ng serve`, nie
  build + preview — tylko serwer deweloperski stosuje `proxy.conf.json`; `reuseExistingServer` bierze każdą aplikację
  na porcie — przy zajętym 4200 `E2E_PORT=<wolny port>`; goły `npx playwright test` pomija `prepare.mjs` (Playwright 1.63
  uruchamia `webServer` przed `globalSetup`, a `/health` nie dotyka bazy); przeglądarka to zainstalowany Chrome, bo
  `npx playwright install` pada w sieci firmowej.

### 6.7 Per-rollout-phase notes

(Uzupełniane po każdej fazie.)

- **Phase 1 (`testing-api-contract-library`, complete):** 5 fikstur (lista, szczegóły
  Ready/Failed, sesja otwarta, brak materiału 409). Dowody: zmiana nazwy pola DTO →
  czerwony `dotnet test`, po regeneracji czerwony `npm test` wskazujący pole; negacja
  `openTestId` → czerwona macierz. Korekty researchu przeniesione do §2 (#1, #3) 2026-10-05.
- **Phase 2 (`testing-selection-signal-integrity`):** testy `AnswerKeyExposureTests` (test
  artykułu i sesja: start, wznowienie, odczyt, przed odpowiedzią i po jednej),
  `SelectionSignalIntegrityTests` (`Article_tests_ignore_a_post_add_flag_in_the_request`,
  `A_session_ignores_a_post_add_flag_in_the_request`,
  `Post_add_answers_leave_the_selection_input_as_never_answered_and_later_answers_count`),
  helper `AnswerKeyShape`; dwa sprawdzenia po nazwie `correctOptionIndex` przepięte na helper.
  Dowody: M1 (`Answer` dla każdego pytania w `LoadStateAsync`) i M2 (pole `CorrectOptionIndex`
  w `TestQuestionResponse`) → po 4/4 czerwone (oba `AnswerKeyExposureTests`,
  `Test_state_reveals_the_correct_option_only_for_answered_questions`,
  `Start_with_exactly_the_threshold_creates_a_session_of_all_pool_questions`); M3 (bez
  `!a.IsPostAdd` w `CountedAnswers` `SessionPool.LoadAsync`) → czerwony test wejścia doboru;
  M4 (`IsPostAdd = false` przy zapisie odpowiedzi) → czerwone test wejścia doboru
  i `Article_tests_ignore_a_post_add_flag_in_the_request`; M5 (`isPostAdd = false`
  w `StartAsync`) → te same dwa (test wejścia doboru też, bo bez testu post-add artykuł nie
  wchodzi do puli). Cały zestaw 208/208 zielony. Korekta źródła #6 przeniesiona do §2
  2026-10-05. Możliwa kontynuacja: ograniczenie w bazie wiążące `answers.is_post_add`
  z `test_sessions.is_post_add` (dziś równość pilnuje tylko kod zapisu odpowiedzi i test z tej
  fazy).
- **Phase 3 (`testing-account-barrier-abuse`):** `ApiRouteRegistryTests` (rejestr 15 tras `/api` — research
  liczył 13, bo `register|login|refresh` był jednym wierszem — sonda dwóch kont dla 6 tras z `{id}`,
  `/api/tests/{id}` dla testu artykułu i sesji; `questionId` cudzy → 400) i `DailyLimitConcurrencyTests`
  (4 testy równoległe). Wyścig limitu potwierdzony (p2 9e99152 celowo czerwone), naprawiony blokadą
  advisory w `CreateAsync`/`RetryAsync` (p3 a71c7de). Korekty przeniesione do §2 (#5, #7) 2026-10-05.
- **Phase 4 (`testing-generation-failure-paths`, smoke z kluczem wykonany 2026-10-07):** research nie znalazł
  defektu w kodzie produkcyjnym; luki były w tym, co umiała fałszywka. `GenerationFailurePathTests` (6: inny wyjątek
  i timeout → `Transient` → `Failed` z treścią; zatrzymanie hosta → `Generating` → po lease `Ready`; 8 równoległych
  pobrań → jedno wywołanie; przejęcie lease → tylko drugi zestaw; spóźniony sukces po wyczerpanym przejęciu odrzucony —
  zachowanie przyjęte, nie wymóg PRD), `OpenAiQuestionGeneratorTests`, dopisane asercje w
  `GenerationProcessorTests` (treść przy `InvalidOutput`, kategoria porzuconego `Generating`) i
  `ArticleEndpointsTests` (201 zapisuje treść po `Trim()`). Jedyna zmiana produkcyjna: konstruktor `internal` z
  transportem w `OpenAiQuestionGenerator`. Dowody: M1 (filtr OCE bez warunku tokenu) → czerwony test timeoutu; M2
  (filtr usunięty) → czerwony test zatrzymania hosta; M3 (inny wyjątek jako `Permanent`) → czerwone testy innego
  wyjątku i timeoutu; M4 z planu (bez ponownego `IsClaimable`) zielona 10/10 — okno za wąskie, zastąpiona M4′
  (ignorowany konflikt `xmin` przy przejęciu) → czerwony test równoległy; M5 (`catch` w `TrySaveAsync` rzuca dalej) →
  oba testy przejęcia czerwone; M6 (401 → `Transient`) → czerwony przypadek 401; M7 (`maxRetries: 2`) → 4 czerwone
  (429, 500, sieć, timeout); M8 (OCE bez filtra tokenu) → czerwony test anulowania wywołującego. Timeout SDK OpenAI
  2.14 idzie gałęzią OCE (`TaskCanceledException`), nie `ClientResultException` ze statusem 0. Ręczne kroki S-02 3.5,
  3.6, 4.8 (faza 6 planu) odłożone 2026-10-05 do czasu klucza, wykonane 2026-10-07 po S-08 na kluczu konta: klucz
  unieważniony u OpenAI → `Failed` (`ApiKeyRejected`) bez ponawiania, z treścią i bez klucza w logu; restart API w
  `Generating` → po lease `Ready`; nowy klucz + „Try again” → `Ready` (4a7a628).
- **Phase 5 (`testing-local-quality-gates`):** hooki agenta istniały od `6099282` (2026-10-03, poza folderem zmiany);
  research znalazł trzy ciche luki hooka Stop (brak Dockera, commit w trakcie tury, ręczna edycja fikstury) i brak
  bramki commitu, do której hook odsyłał. Dodane: `.githooks/pre-commit` + `pre-commit.mjs` + wspólny `gates.mjs`,
  `.githooks/* text eol=lf`, trait `NoDocker` na 5 klasach (65 testów, 1,7 s), hook Stop bez Dockera uruchamia te klasy.
  Dowody (mutacje Q1–Q12, obie bramki): Q1 CS8602 → build; Q2 ESLint; Q3 błąd szablonu → ngc; Q4 zmiana nazwy pola DTO
  i Q12 to samo z `UPDATE_CONTRACT_FIXTURES=1` → `ContractFixtureTests`, fikstury bez zmian; Q5 ręczna edycja fikstury →
  `ContractFixtureTests` tylko w pre-commit (decyzja); Q6 bez `!a.IsPostAdd` → `SelectionSignalIntegrityTests`; Q7
  nieoznaczony `IgnoreQueryFilters()` → `BarrierGuardTests`, w hooku Stop także bez Dockera; Q8 negacja `openTestId` →
  macierz biblioteki; Q9 Docker wyłączony → blokada commitu, hook Stop tylko `NoDocker`; Q10 plik mieszany i Q11
  nieśledzony `.cs` → odrzucenie. Q1 ujawniło defekt hooka Stop: ostrzeżenie znikało przy kolejnym buildzie
  przyrostowym — naprawione `-p:TreatWarningsAsErrors=true` (81bff2d). Blokada `bin/` przez VS (symulowana uchwytem)
  nie blokuje commitu dzięki `--artifacts-path`. Czas: commit samego `.md` 0,4 s, `.cs` + web 69 s. Commit z VS 2022
  potwierdzony przez autora. Ograniczenie: informacja hooka Stop przy kodzie 0 (stderr) nie dociera do agenta.
- **Phase 6 (`testing-e2e-smoke`, complete):** Playwright 1.63.0 na zainstalowanym Chrome (pobranie Chromium blokuje
  przechwytywanie TLS w sieci firmowej), `npm run e2e` = `prepare.mjs` + `playwright test`, jeden test w
  `web/tests/e2e/smoke.spec.ts` (p1 1756fd2 infrastruktura + seed, p2 9071b4c pełny przepływ, p3 929b160 dowód).
  Zielony 4× z rzędu, zimny start ~22 s (test ~12 s), z istniejącym `ng serve` ~10 s. Dowody (oba serwery z zimnego
  startu, `E2E_PORT=4210`): złamanie 1 — `withToken` w `auth.interceptor.ts` bez nagłówka `Authorization` → czerwony
  w kroku 1 (`smoke.spec.ts:49`): brak „Logged in as <e-mail>”, strona „Could not load your account.” (401 z
  `/api/me`); nagłówek „Your library” i „Log out” były widoczne mimo złamania — łapie je dopiero asercja na e-mailu;
  złamanie 2 — `isFinalStatus` w `articles.ts` traktujący `Generating` jako końcowy → czerwony w kroku 3
  (`smoke.spec.ts:63`): otrzymano „Generating questions… (0 s)” — asercja statusu, nie limit testu. Po cofnięciu obu
  zielony w 21,9 s. Na tej maszynie port 4201 trzymał `ng serve` innego projektu — stąd asercja marki i „API ok” na
  starcie. Ręczne sprawdzenia planu (1.2, 1.5, 1.6, 2.4, 2.5, 3.4, 4.2) potwierdzone przez autora (8c44d5a).
  Po impl-review API w e2e ma `Generation__Generator=Sample` w `webServer.env` — bez tego przełączenie
  `appsettings.Development.json` na OpenAI obciążałoby każdy przebieg kosztem modelu.

## 7. What We Deliberately Don't Test

- **Jakość pytań z prawdziwego modelu** — drogie i niedeterministyczne; autor
  sprawdza ręcznie (ręczny krok S-02 3.4). Testy generowania sprawdzają
  ścieżki awarii i walidację, nie trafność treści. Re-evaluate, jeśli pojawi
  się zbiór wzorcowych artykułów. (Source: Phase 2 interview Q5.)
- **Kitchen sink (`/dev/kitchen-sink`)** — strona tylko deweloperska, usuwana
  z buildu produkcyjnego. Re-evaluate, jeśli zacznie pełnić rolę bramki
  regresji wizualnej. (Source: Phase 2 interview Q5.)

## 8. Freshness Ledger

- Strategy (§1–§5) last reviewed: 2026-10-03
- Stack versions last verified: 2026-10-03
- AI-native tool references last verified: 2026-10-03

Refresh (`/10x-test-plan --refresh`) when:

- a new top-3 risk surfaces from the roadmap or archive,
- a recommended tool's `checked:` date is older than three months,
- the project's tech stack changes (new framework, new test runner — w tym powrót na .NET 10),
- §7 negative-space no longer matches what the team believes.
