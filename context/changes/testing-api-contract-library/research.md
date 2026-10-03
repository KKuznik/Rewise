---
date: 2026-10-03T08:48:43+02:00
researcher: Claude (Opus 5.5) dla konrad.kuznicki
git_commit: d1025a9
branch: main
repository: rewise (lokalne, bez remote)
topic: "Ugruntowanie fazy 1 planu testów: kontrakt frontend↔API (#1) i macierz stanów wiersza biblioteki (#3)"
tags: [research, testing, contract, vitest, xunit, library, article-row, session-card]
status: complete
last_updated: 2026-10-03
last_updated_by: Claude (Opus 5.5)
---

# Research: kontrakt frontend↔API i stany biblioteki (faza 1 planu testów)

**Data**: 2026-10-03T08:48:43+02:00
**Badacz**: Claude (Opus 5.5)
**Commit**: d1025a9 (drzewo robocze ma tylko nieśledzone pliki skilli i `test-plan.md`, w kodzie nic)
**Gałąź**: main
**Repozytorium**: rewise (lokalne)

## Pytanie badawcze

Faza 1 `context/foundation/test-plan.md` obejmuje ryzyka #1 i #3. Pytania:

1. Gdzie naprawdę biegnie ścieżka awarii przy rozjeździe kształtu odpowiedzi?
2. Czy wytyczna „fikstury z prawdziwego API konsumowane przez Vitest” jest wykonalna i czy w ogóle złapie awarię?
3. Jaka jest pełna macierz stanów wiersza biblioteki i karty sesji? Które jej komórki i ścieżki błędów nie mają testu?
4. Jaka jest najtańsza warstwa testu dla każdego z obu ryzyk?

## Podsumowanie

**#1 jest realne i dziś niczym nie chronione.** Każda strona granicy testuje się wobec własnego obrazu drugiej strony:

- **Kształt po stronie frontendu.** Opisują go ręcznie pisane interfejsy TS (`web/src/app/articles/articles.ts:7-57`, `web/src/app/tests/tests.ts:8-76`, `web/src/app/auth/auth.ts:26-31`).
- **Odpowiedzi w specach frontendu.** Wszystkie 17 specyfikacji, które dotykają HTTP, dostaje odpowiedzi przez `HttpTestingController.flush(literał)` z fabryk lokalnych dla pliku. Np. `articleSummary` jest w `web/src/app/library/library.spec.ts:12-28` i osobno w `web/src/app/library/article-row.spec.ts:9`. W `web/` nie ma ani jednej fikstury JSON.
- **Testy backendu.** Czytają JSON przez `JsonDocument.GetProperty("…")` albo przez prywatne rekordy testowe, nigdy przez produkcyjne DTO (`tests/rewise.Tests/ArticleEndpointsTests.cs:193-200,347-352`; `TestSessionEndpointsTests.cs:349-357`).

Skutek: zmiana nazwy pola w C# wywraca tylko te testy backendu, które czytają tę nazwę przez `GetProperty`. Rekordy testowe po cichu dostają wartość domyślną. Żaden test frontendu nie zauważy zmiany.

**Typy TS i rekordy C# są dziś zgodne.** Porównanie `ArticleSummary` ↔ `ArticleSummaryResponse`, `CompletedTestSummary` ↔ `CompletedTestSummary`, `ArticleDetail` ↔ `ArticleDetailsResponse` nie wykazało rozjazdu (`Api/ArticleEndpoints.cs:18-51` vs `web/src/app/articles/articles.ts:13-57`). Ryzyko dotyczy przyszłej zmiany, nie obecnego błędu.

**Wytyczna #1 jest wykonalna, ale wymaga trzech uzupełnień:**

1. **Fikstury muszą być deterministyczne.** W przeciwnym razie każde uruchomienie testów zmienia pliki w repo. Losowe są Guid encji tworzonych przez HTTP, czas (`TimeProvider.System`, `Program.cs:63`) i e-mail konta (`ApiFactory.cs:79`).
2. **Pętla musi być zamknięta z obu stron.** Test backendu porównuje znormalizowaną odpowiedź z zapisaną fiksturą i pada przy różnicy (regeneracja jest świadomym krokiem). Spec frontendu konsumuje ten sam plik. Jednostronny zapis fikstur („test backendu nadpisuje plik”) nie łapie niczego, jeśli nikt nie przegeneruje plików.
3. **Sam typ TS nie wystarczy.** JSON importowany do specu ma typ literalny (`status: string`), a nie wiadomo jeszcze, czy builder `@angular/build:unit-test` w ogóle sprawdza typy przy `npm test` (otwarte pytanie 1). Ochrona musi więc być w czasie działania: spec renderuje prawdziwy komponent na fiksturze i sprawdza widoczny stan. Opcjonalnie dochodzi jawny strażnik kluczy i typów fikstury.

**#3: macierz jest w dużej mierze pokryta, ale zostało 14 luk.** Wiersz (`library/article-row.html:1-53`) jest czysto prezentacyjny. Stan „w toku” i błędy trzyma `Library` w mapach po id (`library/library.ts:38-42`), a jedna mapa `startErrors` jest wspólna dla błędów startu testu i wykluczenia. Brakuje testów m.in. dla:

- 500 albo timeoutu startu testu na poziomie ekranu,
- dokładnego tekstu 409 przy starcie,
- czyszczenia wspólnej mapy błędów krzyżowo między akcjami,
- przeżycia błędu innego wiersza po przeładowaniu listy (mapa nie jest czyszczona),
- `Ready` + `openTestId` + `excluded` naraz,
- liczby pojedynczej „1 question”,
- 409 sesji z `excludedArticles > 0` na poziomie ekranu,
- błędu sesji obok linku „Continue session”.

Wytyczna „komponent (Vitest) na fiksturach z #1” trzyma się. „Mock serwisu zamiast warstwy HTTP” nie występuje: żaden spec nie mockuje serwisu.

**Najtańsze warstwy:**

| Ryzyko | Warstwa | Za mało |
|---|---|---|
| #1 | test integracyjny xUnit porównujący znormalizowane odpowiedzi z commitowanymi fiksturami + spec Vitest importujący te fikstury przez `HttpTestingController.flush` | sam OpenAPI/Swashbuckle |
| #3 | spec Vitest na `Library` z `HttpTestingController` (fikstury z #1 jako baza, nadpisania pól dla komórek macierzy) | sam spec `ArticleRow` z wejściami |

## Szczegółowe ustalenia

### 1. Granica: co frontend deklaruje i co faktycznie czyta (#1)

**Deklaracje.** Ręczne interfejsy, daty jako `string` (ISO), unie łańcuchów dla statusu i błędu:

- `ArticleStatus` i `GenerationError`: `web/src/app/articles/articles.ts:7,10`.
- `ArticleSummary`: `articles.ts:23-36`.
- `ArticleDetail` = `Omit<ArticleSummary,'lastCompletedTest'>` + pola szczegółów: `articles.ts:48-57`.
- `TestSession`, `TestQuestion`, `TestAnswer`, `AnswerResult`: `web/src/app/tests/tests.ts:8-47`.
- `SessionShortage` (ciało 409, niewyeksportowane): `tests.ts:69-76`.
- `AccessTokenResponse`: `web/src/app/auth/auth.ts:26-31`.
- `Me` (jedyne wywołanie HTTP bezpośrednio z komponentu): `web/src/app/library/library.ts:13-15,49`.

**Pola, które niosą stan ekranu biblioteki** (`library/article-row.html`):

| Pole | Gdzie czytane |
|---|---|
| `id` | `:4`, `library.html:33-40` |
| `title` | `:4` |
| `status` | `:7-11,17,33` |
| `excluded` | `:13,46`, `library.ts:113` |
| `questionCount` | `:20` |
| `lastCompletedTest.{correctCount,incorrectCount,completedAt,isPostAdd}` | `:22-26` |
| `openTestId` | `:35` |

Nieczytane: `createdAt` i `lastCompletedTest.id`.

**Ciche tryby awarii przy rozjeździe** (obserwacja z kodu, nie uruchamiane):

- `status` spoza unii daje `undefined` w etykiecie. `STATUS_LABELS` to wyczerpujący `Record` (`library/article-row.ts:7-12`), a wiersz nie pokazuje wtedy żadnych akcji, bo wszystko wisi pod `status === 'Ready'` (`article-row.html:17,33`).
- Zmiana nazwy `excluded` sprawia, że znika plakietka „Excluded from sessions” i przełącznik pokazuje „Exclude”, czyli nieprawdę (`article-row.html:13,46`).
- Zmiana nazwy `openTestId` sprawia, że wiersz pokazuje „Start test” zamiast „Continue test” (`:35-40`). POST `/tests` i tak wznowi otwarty test (200, `Api/TestSessionEndpoints.cs:62-144`), więc szkoda jest głównie w wyświetlanym stanie.
- Zmiana nazwy któregoś licznika 409 sesji powoduje, że `isSessionShortage` wymaga pięciu liczb (`tests.ts:78-93`) i spada do ogólnego „The session could not start right now…” (`tests.ts:116`). To rozjazd bez błędu: FR-009 traci komunikat „ile brakuje”.

**Strona API.** Rekordy C# w `Api/ArticleEndpoints.cs:12-51` i `Api/TestSessionEndpoints.cs:11-37`. Serializacja to domyślne ustawienia minimal API: brak `ConfigureHttpJsonOptions`, `JsonStringEnumConverter`, `JsonPropertyName` i `JsonIgnore` w kodzie aplikacji (raport subagenta, wyszukiwanie po całym repo). Wynika z tego:

- nazwy w camelCase,
- `null` jest emitowany (testy to sprawdzają, `ArticleEndpointsTests.cs:245,316-317`),
- `Status` to `string` z `GenerationStatus.ToString()` (`ArticleEndpoints.cs:172,242`).

Ciało 409 sesji to ProblemDetails z pięcioma licznikami jako rozszerzeniami w korzeniu (`TestSessionEndpoints.cs:182-192`). 409 „przegrany wyścig” ma tylko `detail` (`:234-236`). 404 i 204 mają puste ciało, bo `AddProblemDetails` nie jest zarejestrowane.

### 2. Jak dziś testują się obie strony (#1)

**Frontend.** Każdy spec z HTTP używa `provideHttpClient()` + `provideHttpClientTesting()` + `expectOne(url).flush(body, {status})`. Spece komponentów `ArticleRow` i `SessionCard` ustawiają wejścia bezpośrednio. Żaden spec nie mockuje serwisu: `useValue` służy tylko do `ActivatedRoute`, a `vi.spyOn` tylko do `Router.navigateByUrl` i `Date.now`. Fabryki są zduplikowane:

- `articleSummary`: `library.spec.ts:12-28`, `article-row.spec.ts:9`, plus `dev/kitchen-sink.ts:18`,
- `articleDetail`: `articles.spec.ts:10-27`, `article/article.spec.ts:14`.

**Backend.** Odpowiedzi czytane są na trzy sposoby:

- `JsonDocument` z surowymi nazwami (`ArticleEndpointsTests.cs:193-200,347-352,677`; `CrossLibrarySessionEndpointsTests.cs:604-613`),
- prywatne rekordy testowe (`ArticleEndpointsTests.cs:715`; `TestSessionEndpointsTests.cs:349-357`; `CrossLibrarySessionEndpointsTests.cs:530-540`),
- typy frameworka `ProblemDetails` i `AccessTokenResponse`.

Produkcyjne DTO nie są używane w asercjach, choć są widoczne: `ProjectReference` w `tests/rewise.Tests/rewise.Tests.csproj`, rekordy `public` w `rewise.Api`. Po zmianie nazwy właściwości `GetProperty` rzuca `KeyNotFoundException`, a rekord testowy dostaje `Guid.Empty`, `false` albo `null` i pada tylko wtedy, gdy test sprawdza tę wartość.

**Weryfikacja zarzutu z „Must challenge”** („spece frontendu są zielone, więc ekran działa z API”): potwierdzony. Zielone spece dowodzą wyłącznie zgodności z literałami pisanymi przez tę samą osobę co interfejs TS.

### 3. Wykonalność fikstur z prawdziwego API (#1)

| Element | Stan | Źródło |
|---|---|---|
| Znalezienie katalogu repo z testu | jest wzorzec: wspinanie się do `rewise.sln` (metoda prywatna, do wydzielenia) | `tests/rewise.Tests/BarrierGuardTests.cs:61-71` |
| Stały czas | `TimeProvider` wstrzykiwany (`TryAddSingleton`), `ApiFactory` go nie podmienia; prywatny `FixedTimeProvider` już istnieje | `Program.cs:63`; `WeightedSessionQuestionSelectorTests.cs:207` |
| Stałe Guid | encje mają ustawialne `Id`, generowane po stronie klienta; seedy mogą je ustawić, ale helpery dziś nie przyjmują `Id`; encje tworzone przez POST mają losowe Id | `Data/*.cs`; `ApiFactory.cs:144,181` |
| Seed stanów wiersza | `SeedArticleAsync(accountId, status, createdAt?, questionPositions?, excludedFromDrawAt?)` obejmuje 4 statusy i wykluczenie; `SeedTestSessionAsync(..., isPostAdd, startedAt, completedAt?, correct, incorrect)` obejmuje test otwarty, zakończony post-add i nie-post-add | `ApiFactory.cs:144,181` |
| Seed otwartej sesji przekrojowej | brak helpera; `POST /api/sessions` losuje (`Random.Shared`, ziarnisty konstruktor `internal`) | `ApiFactory.cs:277` (tylko zakończona); `Sessions/WeightedSessionQuestionSelector.cs:15-21` |
| Helper do unikania | `SeedAnswersAsync` celowo tworzy niekompletne testy „zakończone” | `ApiFactory.cs:237` |
| Pliki fikstur poza obrazem | `.dockerignore` wyklucza i `tests/`, i `web/`; plik w `web/src/...` jest też wyłączony z buildu .NET (`DefaultItemExcludes`) | `.dockerignore`; CLAUDE.md |
| Import JSON w specu | `tsconfig.spec.json` dziedziczy `module: preserve`, czyli efektywnie `resolveJsonModule: true` i `moduleResolution: bundler` (`tsc --showConfig`, raport subagenta); builder bundluje przez esbuild, który ładuje `.json`; `include` specu to `src/**`, plik spoza `web/` wejdzie przez względny import, ale nie sprawdzono tego uruchomieniem | `web/tsconfig.spec.json`; `web/angular.json` (target `test` bez opcji) |

**Wniosek.** Najmniej tarcia daje katalog w `web/src/...` (np. `web/src/testing/contract/*.json`). Jest pod `include`, pod lintem i poza obrazem. Plik pisze test backendu, który zna katalog repo. Wymagana normalizacja przed zapisem i porównaniem:

- Guid zamieniane na stabilne zastępniki albo seedowane stałe Id,
- czas z podmienionego `TimeProvider` lub stałych dat w seedach,
- tokeny i e-mail poza fiksturą.

**OpenAPI jako alternatywa — odrzucona jako główny mechanizm.** `AddSwaggerGen` jest zarejestrowane zawsze, a `UseSwagger` tylko w Development (`Program.cs:18-32,179-183`). `WebApplicationFactory` domyślnie startuje w Development, więc dokument jest prawdopodobnie osiągalny z testu (nie sprawdzono). Ale:

- rozszerzenia ProblemDetails (liczniki 409 sesji) nie trafią do schematu, bo to słownik w czasie działania,
- schemat nie mówi nic o wartościach (`status` jako `string`),
- wymagałby generatora typów po stronie TS, a to nowa zależność.

Fikstury z prawdziwych odpowiedzi pokrywają oba braki.

### 4. Macierz stanów wiersza biblioteki (#3)

Wejścia wiersza: `article`, `starting`, `toggling`, `error`. Wyjścia: `startTest`, `toggleExclusion` (`library/article-row.ts:22-30`).

| Wejście | Renderowane |
|---|---|
| każdy status | link tytułu (`article-row.html:4`), plakietka statusu: Queued i Generating `badge-muted`, Ready `badge-success`, Failed `badge-destructive` (`:5-11`) |
| `excluded` | plakietka „Excluded from sessions” **poza** strażnikiem `Ready` (`:13-15`) |
| status ≠ Ready | brak liczby pytań, ostatniego testu, akcji i błędu (wszystko pod `@if (row.status === 'Ready')`, `:17,33`) |
| Ready | „N question(s)” (`:20`); „Last test: X correct, Y incorrect · data” + „ (post-add)” albo „Not tested yet” (`:22-28`) |
| Ready + `openTestId` | link „Continue test” (`:35-36`) |
| Ready bez `openTestId` | przycisk „Start test” / „Starting…”, `disabled` przy `starting` (`:38-40`) |
| Ready | przełącznik „Exclude from sessions” / „Include in sessions” / „Saving…”, `disabled` przy `toggling` (`:42-48`) |
| Ready + `error` | `<p class="form-error" role="alert">` (`:50-52`) |

**Reakcje na błędy** (`library/library.ts`):

- **Start testu** (`:84-109`):
  - kliknięcie dodaje id do `starting` i czyści błąd wiersza;
  - sukces nawiguje, a odrzucona nawigacja oddaje przycisk;
  - `startTestFailure` (`tests.ts:53-61`) mapuje 404 na przeładowanie listy, 409 na „The test could not start right now. Reload the page and try again.” pod wierszem, a każdy inny błąd, w tym timeout, na „Could not start the test. Try again.”.
- **Wykluczenie** (`:112-141`):
  - 204 aktualizuje wiersz w miejscu, a jeśli w trakcie leciało przeładowanie, przeładowuje ponownie;
  - `exclusionFailure` (`articles.ts:80-88`) mapuje 404 i 409 na przeładowanie, a inny błąd na „Could not update the article. Try again.” pod wierszem.
- **Wspólna mapa błędów.** `startErrors` (`:42`) przyjmuje błędy obu akcji i ostatni wygrywa. Mapa nie jest czyszczona przy przeładowaniu listy, więc błąd innego wiersza przeżywa przeładowanie.

**Karta sesji** (`library/session-card.html`, `library.ts:55-81`):

- „Continue session” (link) albo „Start session” / „Starting…”;
- błąd `role="alert"` stoi **poza** if/else (`:13-15`), więc pokazałby się też obok linku;
- `startSessionFailure` (`tests.ts:96-119`) dla 409 z pięcioma licznikami składa zdania o brakujących pytaniach, o artykułach czekających na pierwszy test (gdy > 0) i o wykluczonych (gdy > 0); dla 409 bez kompletu liczników i dla każdego innego błędu daje komunikat ogólny;
- błąd odczytu otwartej sesji daje „Start session”.

**Pokrycie dziś.** Testy pokrywają m.in.:

- wszystkie 4 statusy (etykieta, plakietka, brak akcji dla 3 statusów różnych od Ready) w `article-row.spec.ts`;
- ostatni test post-add i nie-post-add z dokładnym tekstem, start testu z blokadą tylko klikniętego wiersza, 409 startu pod własnym wierszem (dwa wiersze), 404 startu (przeładowanie), wykluczenie 204 w miejscu bez żądania listy, 404 i 409 wykluczenia (przeładowanie), 500 wykluczenia pod własnym wierszem, 409 sesji z licznikami (`articlesAwaitingFirstTest: 1, excludedArticles: 0`), 500 sesji i 409 sesji bez liczników — w `library.spec.ts`;
- 404, 409, 500, 400, 0 i timeout na poziomie samych helperów w `articles.spec.ts` i `tests.spec.ts`.

**Luki** (wyliczone z porównania nazw przypadków z macierzą; testów nie uruchamiano):

1. 500 i timeout startu testu na ekranie `Library`. Tekst „Could not start the test. Try again.” pod wierszem testuje tylko helper.
2. 409 startu sprawdzane przez `toContain`, nie dokładnym tekstem.
3. Wspólna mapa błędów: błąd startu czyszczony kliknięciem wykluczenia w tym samym wierszu i odwrotnie.
4. Błąd innego wiersza po przeładowaniu 404/409. Mapa nie jest przycinana — przypadek do rozstrzygnięcia: oczekiwane czy wada?
5. Start i wykluczenie w toku jednocześnie w jednym wierszu.
6. `questionCount === 1` („1 question”).
7. `Ready` + `openTestId` + `excluded` naraz.
8. Status ≠ Ready z `excluded: true`: plakietka się renderuje (`article-row.html:13`). Komentarz API mówi „always false before Ready” (`Api/ArticleEndpoints.cs:21`), więc to stan nieosiągalny z API; zostawić bez testu albo przypiąć regułę.
9. Status ≠ Ready z `error` albo z `lastCompletedTest`: ukryte, bez testu. `lastCompletedTest` jest liczony niezależnie od statusu (`context/archive/2026-09-30-article-library-list/plan.md:58`), więc po ponowieniu z `Failed` może nieść wartość.
10. Ostatni test (post-add i nie-post-add) w samym `article-row.spec.ts`. Jest tylko w `library.spec.ts`, co wystarcza, jeśli macierz idzie na poziomie `Library`.
11. 409 sesji z `excludedArticles > 0` na ekranie. Jest tylko w `tests.spec.ts`.
12. Błąd sesji obok „Continue session”.
13. Timeout sesji na ekranie.
14. 400 i timeout wykluczenia na ekranie. Jest tylko helper.

**Ekran szczegółów artykułu** (`article/`) ma własną logikę, niewspółdzieloną z wierszem: osobne sygnały i inne reakcje na 404/409, np. start 404 daje „not found”, a 204 wykluczenia czyta artykuł ponownie (`article.ts:44-46,112-113,135-148`). Faza 1 dotyczy biblioteki. Szczegóły korzystają z `ArticleDetail`, więc fikstura szczegółów obsłuży kontrakt #1, ale macierz #3 dla tego ekranu jest poza zakresem tej fazy, chyba że plan zdecyduje inaczej.

## Odwołania do kodu

- `web/src/app/articles/articles.ts:7-57` — typy `ArticleSummary` i `ArticleDetail`; `:80-88` `exclusionFailure`.
- `web/src/app/tests/tests.ts:8-76` — typy testu i sesji; `:53-61` `startTestFailure`; `:78-119` `isSessionShortage` / `startSessionFailure`.
- `web/src/app/library/article-row.html:1-53`, `article-row.ts:7-30` — macierz wiersza.
- `web/src/app/library/library.ts:38-42,55-151` — stan per wiersz, reakcje, przeładowanie.
- `web/src/app/library/session-card.html:6-15` — karta sesji.
- `web/src/app/library/library.spec.ts:12-28` — fabryka `articleSummary` (literał do zastąpienia fiksturą).
- `Api/ArticleEndpoints.cs:12-51,130-179` — DTO i endpoint listy.
- `Api/TestSessionEndpoints.cs:11-37,147-246` — DTO testu i sesji, ciało 409 z licznikami.
- `Program.cs:18-32,63,179-183` — Swashbuckle, `TimeProvider`.
- `tests/rewise.Tests/ApiFactory.cs:42-60,144,181,237,277` — fabryka i seedy.
- `tests/rewise.Tests/BarrierGuardTests.cs:61-71` — `FindRepositoryRoot`.
- `.dockerignore` — `tests/` i `web/` poza obrazem.

## Wnioski architektoniczne

- **Granica „HTTP + bearer, bez wspólnego projektu DTO” (CLAUDE.md) wyklucza współdzielenie typów.** Kontrakt może żyć tylko w artefakcie danych (fikstura), który obie strony testują. To zgodne z regułą, nie jej obejście: fikstura nie wchodzi do buildu ani obrazu.
- **Kierunek zależności.** Backend jest źródłem prawdy (wiodący szkielet). Fikstura powstaje z prawdziwej odpowiedzi, a frontend ją konsumuje. Zmiana po stronie API wymaga świadomej regeneracji i dopiero wtedy wywraca frontend: to dokładnie sygnał, którego chce #1.
- **Test komponentu na poziomie `Library` jest właściwą jednostką dla #3.** Stan i błędy żyją w rodzicu (`library.ts:38-42`), więc test samego `ArticleRow` z wejściami nie sprawdzi izolacji błędu w wierszu ani przeładowania.

## Kontekst historyczny

- `context/archive/2026-09-30-article-library-list/plan.md:58` — `questionCount` = 0 poza `Ready`, pola testów liczone niezależnie od statusu, a UI pokazuje je tylko przy `Ready`. **Wspiera** lukę 9.
- `context/archive/2026-09-30-article-library-list/plan.md:131` — wydzielenie mapowania błędów startu, żeby biblioteka i ekran artykułu reagowały tak samo. **Częściowo aktualne:** helper jest wspólny (`startTestFailure`), ale reakcja na 404 się różni (przeładowanie vs „not found”).
- `context/archive/2026-09-30-cross-library-session/reviews/impl-review.md:81` — uwaga, że rozjazd kontraktu dałby „undefined” w komunikacie sesji. **Nieaktualne co do skutku:** `isSessionShortage` wymaga dziś pięciu liczb (`tests.ts:87-93`) i spada do komunikatu ogólnego. **Aktualne co do istoty:** rozjazd jest nadal cichy.
- `context/archive/2026-09-30-post-add-article-test/reviews/impl-review.md:24` — nowe DTO wymusiło ręczną poprawkę fikstur w `articles.spec.ts`. To przykład ręcznej synchronizacji, którą #1 ma zastąpić.

## Powiązane badania

Brak wcześniejszego `research.md` o testach kontraktu w `context/changes/**` ani w `context/archive/**` (wyszukiwanie „kontrakt|contract test|fixture|fikstur”).

## Korekty do planu testów (backport dla `/10x-test-plan`)

- **#1, „Likely cheapest layer”:** uściślić na „test integracyjny backendu porównujący znormalizowane odpowiedzi z commitowanymi fiksturami + spec Vitest importujący te same fikstury”. Jednostronny zapis fikstur nie łapie awarii.
- **#1, „Context to ground”:** dodać ciało 409 sesji (liczniki jako rozszerzenia ProblemDetails). To najcichszy rozjazd i nie obejmie go żaden schemat OpenAPI.
- **#3:** hot-spot `web/src/app/library` się potwierdza. Wytyczna bez korekty, z dopiskiem, że jednostką jest `Library` (stan błędów w rodzicu), nie sam `ArticleRow`.
- Żadne z ryzyk nie okazało się spekulatywne.

## Otwarte pytania

1. **Czy `npm test` (`@angular/build:unit-test`) sprawdza typy specu?** Od tego zależy, czy `const rows: ArticleSummary[] = fixture` cokolwiek łapie w pętli testów. Jeśli nie, ochrona typów działa tylko w `npm run build`, które specy pomija. Do sprawdzenia w planie celowym zepsuciem.
2. **Format fikstur i normalizacja.** Zastępniki Guid (np. `"<article-1>"`) czy seedowane stałe Id; stały `TimeProvider` czy stałe daty w seedach. Wpływa to na dopasowanie `expectOne` po URL z id.
3. **Regeneracja.** Zmienna środowiskowa (np. `UPDATE_CONTRACT_FIXTURES=1`) czy osobny test lub komenda. Reguła: domyślnie test porównuje i pada, a nie nadpisuje.
4. **Zakres endpointów w fazie 1.** Minimum dla #1/#3 to `GET /api/articles` (wszystkie komórki macierzy), 409 `POST /api/sessions` z licznikami i `GET /api/sessions/open`. Opcjonalnie `GET /api/articles/{id}` i `TestSession`. Wybór należy do planu; ryzyko #6 (klucz odpowiedzi) jest osobną fazą 2.
5. **Luka 4 (błąd innego wiersza przeżywa przeładowanie):** zachowanie zamierzone czy wada? Decyzja autora przed zapisaniem oczekiwania w teście.
6. **Seed otwartej sesji przekrojowej:** nowy helper czy podmiana `ISessionQuestionSelector` na deterministyczny.
