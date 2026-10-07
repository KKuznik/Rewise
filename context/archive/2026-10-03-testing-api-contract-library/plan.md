# Kontrakt frontend↔API i macierz stanów biblioteki — plan implementacji

## Overview

Faza 1 planu testów (`context/foundation/test-plan.md` §3) dotyczy dwóch ryzyk:

- **#1:** rozjazd kształtu odpowiedzi między frontendem a API;
- **#3:** zły stan albo zła akcja w wierszu biblioteki.

Odpowiedź na oba to jeden artefakt danych: **fikstury JSON z prawdziwych odpowiedzi API**.

- Test xUnit seeduje stały stan, pobiera odpowiedzi przez HTTP i porównuje je z commitowanymi plikami. Przy różnicy pada.
- Spece Vitest czytają te same pliki przez strażnika kształtu i na nich sprawdzają macierz stanów ekranu `Library`.

Zmiana nazwy, typu albo obecności pola po stronie API wywraca więc najpierw `dotnet test`. Po świadomej regeneracji wywraca `npm test`, zanim ekran przestanie pokazywać stan.

## Current State Analysis

Oparte na `context/changes/testing-api-contract-library/research.md`.

- **Frontend.** Kształt odpowiedzi to ręczne interfejsy TS (`web/src/app/articles/articles.ts:7-57`, `web/src/app/tests/tests.ts:8-76`). Spece dostają odpowiedzi jako literały z lokalnych fabryk (`web/src/app/library/library.spec.ts:12-28`). W `web/` nie ma fikstur JSON.
- **Backend.** Testy nie używają produkcyjnych DTO. Czytają `JsonDocument.GetProperty` albo prywatne rekordy (`tests/rewise.Tests/ArticleEndpointsTests.cs:193-200,715`).
- **Zgodność dziś.** Typy TS i rekordy C# się zgadzają (`Api/ArticleEndpoints.cs:18-51`). Ryzyko dotyczy przyszłych zmian.
- **Wiersz.** `ArticleRow` jest czysto prezentacyjny. Stan „w toku” i błędy trzyma `Library` w mapach po id (`web/src/app/library/library.ts:38-42`). Jedna mapa `startErrors` obsługuje obie akcje i nie jest czyszczona w `loadArticles` (`library.ts:144-151`).
- **Luki.** Research wylicza 14 luk w pokryciu macierzy (sekcja „Luki”).

### Key Discoveries:

- **`npm test` sprawdza typy specu.** Potwierdzone 2026-10-03: obiekt z kluczem `isExcluded` zamiast `excluded` daje `TS2561` i build Vitesta pada. Powód: builder `@angular/build:unit-test` buduje przez plugin `angular-compiler` (`web/node_modules/@angular/build/src/builders/unit-test/runners/vitest/build-options.js:106-128`).
- **JSON importowany do TS ma szerokie typy.** `status` staje się `string`, więc samo przypisanie do `ArticleSummary` nie zadziała bez zawężenia. Nadmiarowych kluczy z JSON-a kompilator nie wykrywa.
- **Pliki fikstur poza obrazem i buildem .NET.** `.dockerignore` wyklucza `web/` i `tests/`, a `rewise.csproj` ma `DefaultItemExcludes` dla `web/**`.
- **Ścieżki `web/src/...`.** `tsconfig.spec.json` obejmuje `src/**`, lint obejmuje `src/**/*.ts` (`web/angular.json:72-76`). `tsconfig.app.json` obejmuje `src/**/*.ts`, więc helper w `web/src/testing/` jest sprawdzany typami w buildzie aplikacji, ale nie trafia do bundla, bo nic go nie importuje.
- **Determinizm.** Kolejność listy wynika z `OrderByDescending(a => a.CreatedAt)` (`Api/ArticleEndpoints.cs:137`), więc różne `createdAt` w seedach dają stałą kolejność. Encje mają ustawialne `Id` generowane po stronie klienta (`Data/*.cs`). Endpointy w zakresie nie wpisują do odpowiedzi czasu z zegara, tylko z danych, więc jawne daty w seedach wystarczą.
- **Helpery seedów** (`tests/rewise.Tests/ApiFactory.cs:144,181`) nie przyjmują dziś `id` ani tytułu. Helpera otwartej sesji przekrojowej nie ma (`ApiFactory.cs:277` seeduje tylko zakończoną).
- **Szukanie katalogu repo.** Wzorzec to `FindRepositoryRoot` w `tests/rewise.Tests/BarrierGuardTests.cs:61-71`, dziś prywatny.
- **Typy niewyeksportowane.** `SessionShortage` i `OpenSession` (`web/src/app/tests/tests.ts:64-76`) nie są eksportowane.

## Desired End State

**Backend.**

- `dotnet test rewise.sln` zawiera `ContractFixtureTests`. Test seeduje dwa konta i dla 5 odpowiedzi porównuje JSON z plikami w `web/src/testing/contract/`. Przy różnicy pada z komunikatem, który pokazuje oczekiwany i otrzymany JSON oraz podpowiada `UPDATE_CONTRACT_FIXTURES=1`.
- Z tą zmienną test zapisuje pliki.
- Dwa kolejne przebiegi bez flagi nie zmieniają żadnego bajtu.

**Frontend.**

- `npm test` zawiera spec kontraktu: każda fikstura przechodzi przez strażnika, a strażnik odrzuca nadmiarowy klucz, brakujący klucz, zły typ i obcą wartość unii.
- `npm test` zawiera spec macierzy `Library` na fiksturach. Pokrywa wszystkie komórki z fikstury listy oraz osiągalne luki z researchu.

**Dowód działania.** Zmiana nazwy `Excluded` w `ArticleSummaryResponse` daje czerwony `dotnet test`. Po regeneracji `npm test` jest czerwony z nazwą pola, przed jakąkolwiek zmianą w szablonie.

## What We're NOT Doing

- **Bez zmian kodu produkcyjnego** poza eksportem typów `SessionShortage` i `OpenSession` z `tests.ts`. Luka 4 (błąd innego wiersza zostaje po przeładowaniu) to zachowanie zamierzone i test je przypina.
- **Bez testów stanów nieosiągalnych z API:**
  - status ≠ Ready z `excluded: true` (luka 8; `Api/ArticleEndpoints.cs:21` „always false before Ready”),
  - status ≠ Ready z błędem w wierszu (błąd powstaje tylko z akcji, a tych przy statusie ≠ Ready nie ma),
  - status ≠ Ready z `lastCompletedTest` (luka 9; ponowienie istnieje tylko z `Failed`, a `Failed` nie ma pytań ani testów),
  - błąd sesji obok „Continue session” (luka 12; `sessionError` ustawia tylko `startSession`, a przycisk nie istnieje, gdy jest link).
- **Bez timeoutu startu testu, wykluczenia i sesji na poziomie ekranu.** Mapowanie timeoutu sprawdzają już testy helperów (`tests.spec.ts`, `articles.spec.ts`). Ekran testujemy dla 500 i błędu sieci (status 0), które przechodzą tę samą gałąź „inny błąd”.
- **Bez fikstur `TestSession`, `AnswerResult` i auth.** Ekran testu i klucz odpowiedzi to ryzyko #6 (faza 2).
- **Bez fikstur dla odpowiedzi bez ciała** (204, 404). Frontend czyta z nich tylko status.
- **Bez macierzy stanów ekranu szczegółów artykułu.** Dostaje kontrakt (fikstury + strażnik) i jeden render.
- **Bez zastępowania istniejących fabryk** w `library.spec.ts`, `article-row.spec.ts`, `articles.spec.ts`. Testują zachowania z nadpisaniami. Nowe spece macierzy i kontraktu stoją obok nich.
- **Bez OpenAPI/Swashbuckle jako źródła kontraktu.** Nie opisuje liczników 409 ani wartości unii (research §3).
- **Bez hooków i CI.** To faza 5 planu testów.
- **Bez edycji `context/foundation/test-plan.md`.** Status §3, cookbook §6.1/§6.2 i backport korekt z researchu uzgadnia `/10x-test-plan`.

## Implementation Approach

Backend jest źródłem prawdy (wiodący szkielet). Fikstura to dosłowna odpowiedź API ze stałego stanu: stałe Id, tytuły i daty w seedach. Nie stosujemy zastępników po fakcie, żeby normalizator nie maskował rozjazdu typu.

Frontend nie ufa importowi JSON-a. Strażnik ma mapę walidatorów typu `{ [K in keyof T]-?: … }`, więc kompilator wymusza walidator dla każdego pola interfejsu, a w czasie działania strażnik odrzuca klucz spoza mapy. Rozjazd w dowolną stronę daje czerwony spec z nazwą pola.

Oczekiwania macierzy zapisujemy w specu wprost z reguł (etykiety, akcje), a nie wyliczamy z fikstury. Inaczej wyrocznią byłby test sam dla siebie.

## Critical Implementation Details

- **Porównanie musi być semantyczne, nie bajtowe.** Na tej maszynie jest `core.autocrlf=true`, więc plik po checkoucie może mieć CRLF. Porównanie przez `JsonNode.DeepEquals` na sparsowanym JSON-ie. Zapis z wcięciami, z `\n` i końcowym znakiem nowej linii.
- **Pole `traceId` w ProblemDetails.** Jeśli 409 sesji okaże się mieć `traceId` (zależnie od tego, czy ścieżka `TypedResults.Problem` używa `IProblemDetailsService`), to jest losowe. Comparer usuwa wtedy wyłącznie `traceId`, z komentarzem w kodzie. Strażnik frontendu dopuszcza je jako opcjonalne pole ProblemDetails. Nie usuwamy żadnego innego pola.
- **409 sesji wymaga braku otwartej sesji.** `POST /api/sessions` najpierw wznawia otwartą sesję i zwraca 200 (`Api/TestSessionEndpoints.cs:147-240`). Dlatego otwarta sesja żyje na osobnym koncie B, a 409 pochodzi z konta A.
- **Spece nie mogą mutować wspólnego modułu fikstur.** Accessory w `contract.ts` zwracają kopię (`structuredClone`), bo moduł JSON jest współdzielony między testami jednego przebiegu.

## Faza 1: Fikstury z prawdziwego API (backend)

### Overview

Seedy z jawnymi Id, tytułami i datami. Test pobierający 5 odpowiedzi, porównujący je z plikami i nadpisujący je na flagę. Pierwsze wygenerowanie fikstur.

### Changes Required:

#### 1. Helpery seedów

**File**: `tests/rewise.Tests/ApiFactory.cs`

**Intent**: Pozwolić seedować stan o stałych Id i tytułach, żeby odpowiedź API była identyczna w każdym przebiegu. Dodać seed otwartej sesji przekrojowej, której dziś nie da się utworzyć deterministycznie.

**Contract**:
- `SeedArticleAsync(…, Guid? id = null, string title = "Seeded")`: nowe opcjonalne parametry na końcu, istniejące wywołania bez zmian.
- `SeedTestSessionAsync(…, Guid? id = null)`: jak wyżej.
- Nowy `SeedOpenSessionAsync(Guid accountId, Guid id, Guid articleId, DateTimeOffset startedAt)`: `TestSession` z `ArticleId = null`, `IsPostAdd = false`, `CompletedAt = null`, z zamrożonymi pytaniami artykułu w kolejności pozycji, bez odpowiedzi. Zapis jako właściciel przez `CreateContext(accountId)`.

#### 2. Wspólne odnalezienie repozytorium

**File**: `tests/rewise.Tests/RepositoryPaths.cs` (nowy), `tests/rewise.Tests/BarrierGuardTests.cs`

**Intent**: Jeden helper zamiast prywatnej metody, bo test fikstur też musi znaleźć `web/`.

**Contract**: `static class RepositoryPaths { string Root; string ContractFixtures; }`. `Root` wspina się do `rewise.sln` jak dziś `BarrierGuardTests.cs:61-71`. `ContractFixtures` = `Root/web/src/testing/contract`. `BarrierGuardTests` korzysta z `Root`.

#### 3. Porównanie i zapis fikstur

**File**: `tests/rewise.Tests/ContractFixture.cs` (nowy)

**Intent**: Pojedynczy punkt, który decyduje, czy odpowiedź zgadza się z kontraktem, albo zapisuje nowy kontrakt na żądanie.

**Contract**: `static Task AssertMatchesAsync(string fileName, HttpResponseMessage response, HttpStatusCode expectedStatus)`:
- sprawdza status;
- parsuje ciało do `JsonNode`;
- przy `UPDATE_CONTRACT_FIXTURES=1` zapisuje plik (wcięcia, `\n`, końcowa nowa linia) i przechodzi;
- bez flagi: brak pliku → porażka z podpowiedzią flagi; różnica (`JsonNode.DeepEquals`) → porażka z oczekiwanym i otrzymanym JSON-em oraz podpowiedzią flagi;
- usuwa `traceId` tylko wtedy, gdy występuje (Critical Implementation Details).

#### 4. Test fikstur kontraktu

**File**: `tests/rewise.Tests/ContractFixtureTests.cs` (nowy, `IClassFixture<ApiFactory>`)

**Intent**: Wyprodukować z prawdziwego API wszystkie odpowiedzi niosące stan biblioteki i szczegółów, w stanach pokrywających macierz.

**Contract**: dwa konta przez `CreateCallerAsync()`. Stałe Guid w czytelnej postaci, np. `00000000-0000-0000-0000-0000000000a1`. Daty z października 2026 o pełnych sekundach, rosnące w kolejności wierszy.

Konto A, artykuły z różnymi `createdAt` i tytułami opisującymi stan:

| Id | Stan |
|---|---|
| a1 | Queued |
| a2 | Generating |
| a3 | Failed |
| a4 | Ready, 5 pytań, bez testów |
| a5 | Ready, 1 pytanie, bez testów |
| a6 | Ready, 5 pytań, otwarty test post-add |
| a7 | Ready, 5 pytań, zakończony post-add 3/2 |
| a8 | Ready, 5 pytań, wykluczony, zakończony post-add + późniejszy zakończony nie-post-add 4/1 + otwarty test nie-post-add |
| a9 | Ready, 5 pytań, wykluczony, zakończony post-add, bez otwartego testu |

Konto B: jeden artykuł Ready z zakończonym post-add i otwarta sesja przekrojowa `SeedOpenSessionAsync` o stałym id.

Fikstury (5 plików, jeden test na plik):

| Plik | Żądanie | Konto | Status |
|---|---|---|---|
| `articles-list.json` | `GET /api/articles` | A | 200 |
| `article-details-ready.json` | `GET /api/articles/{a8}` | A | 200 |
| `article-details-failed.json` | `GET /api/articles/{a3}` | A | 200 |
| `session-shortage.json` | `POST /api/sessions` | A | 409 z licznikami |
| `session-open.json` | `GET /api/sessions/open` | B | 200 |

Wartości liczników 409 bierzemy z prawdziwej odpowiedzi. Seed daje pulę mniejszą niż 10 oraz artykuły czekające na pierwszy test i wykluczone, więc zdania o obu pojawią się w komunikacie. Test sprawdza też, że `excludedArticles > 0` i `articlesAwaitingFirstTest > 0`, żeby regeneracja nie zgubiła po cichu tych komórek.

#### 5. Pierwsze wygenerowanie

**File**: `web/src/testing/contract/*.json` (5 nowych plików)

**Intent**: Zacommitować kontrakt wygenerowany przez test, nie pisany ręcznie.

**Contract**: pliki powstają wyłącznie z `UPDATE_CONTRACT_FIXTURES=1 dotnet test rewise.sln --filter ContractFixtureTests`.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Wszystkie testy API przechodzą, w tym `ContractFixtureTests` i `BarrierGuardTests`: `dotnet test rewise.sln`
- Drugi przebieg `dotnet test rewise.sln --filter ContractFixtureTests` bez flagi przechodzi, a `git status --short web/src/testing/contract` jest pusty po przebiegu z flagą i bez niej
- Usunięcie jednego pliku fikstury daje czerwony test z podpowiedzią `UPDATE_CONTRACT_FIXTURES=1` (plik przywrócony po sprawdzeniu)

#### Manual Verification:

- Przegląd 5 plików JSON: stałe Id i daty, brak tokenów i e-maili, kolejność listy a9…a1, liczniki 409 zgodne z seedem

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie przeglądu fikstur.

---

## Faza 2: Strażnik kontraktu i test kontraktu (frontend)

### Overview

Helper zawężający fikstury do typów frontendu z dokładnym zbiorem kluczy. Spec kontraktu. Jeden render szczegółów artykułu z fikstury. Ręczny dowód, że rozjazd wywraca oba testy.

### Changes Required:

#### 1. Eksport typów odpowiedzi sesji

**File**: `web/src/app/tests/tests.ts`

**Intent**: Strażnik musi znać typy ciała 409 i otwartej sesji. To jedyna zmiana w kodzie produkcyjnym.

**Contract**: `export interface SessionShortage`, `export interface OpenSession`. Bez zmiany pól.

#### 2. Strażnik i dostęp do fikstur

**File**: `web/src/testing/contract.ts` (nowy)

**Intent**: Zamienić surowy JSON na typy frontendu i wywrócić test przy każdym rozjeździe kluczy, typów albo wartości unii.

**Contract**:
- Walidatory jako `{ [K in keyof T]-?: (value: unknown) => boolean }` dla `ArticleSummary`, `CompletedTestSummary`, `ArticleDetail`, `PostAddTestSummary`, `SessionShortage` i `OpenSession`. Kompilator wymusza walidator dla każdego pola.
- W czasie działania strażnik odrzuca brakujący klucz, nadmiarowy klucz, zły typ i wartość spoza unii (`ArticleStatus`, `GenerationError`). Błąd podaje ścieżkę pola (np. `articles-list.json[3].excluded`).
- Dla `SessionShortage` dopuszczone są dodatkowo pola ProblemDetails: `type`, `title`, `status`, `detail` i opcjonalnie `traceId`.
- Eksportowane accessory zwracają kopię: `articlesList(): ArticleSummary[]`, `articleDetailsReady(): ArticleDetail`, `articleDetailsFailed(): ArticleDetail`, `sessionShortage(): unknown` (surowe ciało do `flush`, sprawdzone strażnikiem), `sessionOpen(): OpenSession`.
- Plik nie importuje `vitest`, bo jest też sprawdzany typami w buildzie aplikacji.

#### 3. Spec kontraktu

**File**: `web/src/testing/contract.spec.ts` (nowy)

**Intent**: Każda fikstura musi przejść przez strażnika niezależnie od tego, czy któryś test ekranu czyta dane pole. Strażnik musi naprawdę odrzucać rozjazd.

**Contract**:
- Po jednym teście na plik fikstury.
- Testy strażnika na zmodyfikowanej kopii fikstury: nadmiarowy klucz (`isExcluded`), brakujący klucz (`excluded`), zły typ (`questionCount: "5"`), obcy status (`"Archived"`), brak licznika 409. Każdy kończy się błędem z nazwą pola.

#### 4. Render szczegółów artykułu z fikstury

**File**: `web/src/app/article/article.contract.spec.ts` (nowy)

**Intent**: Powiązać kontrakt `ArticleDetail` z ekranem, który go czyta.

**Contract**: wzorem `article.spec.ts` (`HttpTestingController`, stub `ActivatedRoute`):
- `article-details-ready.json` → widoczne „Completed tests: N”, ostatni test, wynik post-add, „Continue test”, notka „Excluded from sessions — …”;
- `article-details-failed.json` → komunikat błędu generowania i „Try again”.

Wartości oczekiwane zapisane w specu, nie wyliczane z fikstury.

### Success Criteria:

#### Automated Verification:

- Testy web przechodzą: `cd web && npm test -- --watch=false`
- Lint przechodzi: `cd web && npm run lint`
- Build produkcyjny przechodzi, a bundel nie zawiera `testing/contract`: `cd web && npm run build`

#### Manual Verification:

- Dowód rozjazdu: zmiana nazwy `Excluded` → `IsExcluded` w `ArticleSummaryResponse` daje czerwony `dotnet test`; po regeneracji czerwony `npm test` z błędem wskazującym pole; cofnięcie i regeneracja

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie dowodu rozjazdu.

---

## Faza 3: Macierz stanów biblioteki na fiksturach + dokumentacja

### Overview

Spec ekranu `Library` przez `HttpTestingController` na fiksturach z fazy 1. Pokrywa każdą komórkę fikstury listy i osiągalne luki z researchu. Dokumentacja komendy regeneracji.

### Changes Required:

#### 1. Spec macierzy

**File**: `web/src/app/library/library.matrix.spec.ts` (nowy)

**Intent**: Udowodnić, że każda kombinacja stanu wiersza z prawdziwego API daje właściwą akcję, etykietę i komunikat, a błąd zostaje w swoim wierszu.

**Contract**: setup wzorem `library.spec.ts:30-66,145-151`: `/api/me` z literałem, bo `MeResponse` jest poza zakresem fikstur. `/api/articles` i `/api/sessions/open` pochodzą z `contract.ts`. Przypadki:

1. **Wiersze listy.** Dla każdego wiersza `articles-list.json`, identyfikowanego po id, tabela oczekiwań zapisana w specu:
   - plakietka statusu i jej klasa;
   - plakietka „Excluded from sessions”;
   - „N question(s)”, w tym „1 question” dla a5;
   - ostatni test z „ (post-add)” albo bez, albo „Not tested yet”;
   - akcja „Continue test” (link do `openTestId`) albo „Start test”;
   - przełącznik „Exclude from sessions” / „Include in sessions”;
   - brak akcji dla a1–a3.
2. **Start testu, 500 i status 0.** Dokładny tekst „Could not start the test. Try again.” tylko pod klikniętym wierszem. Przycisk wraca.
3. **Start testu, 409.** Dokładny tekst „The test could not start right now. Reload the page and try again.”.
4. **Wspólna mapa błędów.** Błąd startu znika po kliknięciu przełącznika w tym samym wierszu, a błąd wykluczenia znika po kliknięciu „Start test”. Błąd innego wiersza nie znika.
5. **Błąd zostaje po przeładowaniu** (decyzja autora, luka 4). Błąd 500 startu w wierszu a4, potem 404 startu w a7 przeładowuje listę (flush tej samej fikstury). Błąd pod a4 zostaje.
6. **Obie akcje w toku w jednym wierszu.** Oba przyciski wyłączone, inne wiersze aktywne.
7. **Wykluczenie, 400 i status 0.** „Could not update the article. Try again.” pod własnym wierszem.
8. **Karta sesji, otwarta sesja.** `session-open.json` daje link „Continue session” do id z fikstury.
9. **Karta sesji, 409.** Gdy `/api/sessions/open` zwraca 204, „Start session” → `session-shortage.json` daje dokładny komunikat z liczbą brakujących pytań, zdaniem o artykułach czekających na pierwszy test i zdaniem o wykluczonych. Liczby wpisane w specu i równe licznikom fikstury.
10. **Karta sesji, status 0.** „Could not start the session. Try again.”.

#### 2. Dokumentacja

**File**: `CLAUDE.md`

**Intent**: Następny agent musi wiedzieć, że zmiana DTO wymaga regeneracji fikstur i gdzie one żyją.

**Contract**:
- **Commands.** Punkt o fiksturach kontraktu: `UPDATE_CONTRACT_FIXTURES=1 dotnet test rewise.sln --filter ContractFixtureTests`, pliki w `web/src/testing/contract/`, regeneracja tylko świadomie, po zmianie kształtu odpowiedzi, a potem `npm test`.
- **Repository state.** Wzmianka o `ContractFixtureTests`, `RepositoryPaths`, `contract.ts` i `library.matrix.spec.ts`.

### Success Criteria:

#### Automated Verification:

- Testy web przechodzą: `cd web && npm test -- --watch=false`
- Lint przechodzi: `cd web && npm run lint`
- Testy API nadal przechodzą: `dotnet test rewise.sln`

#### Manual Verification:

- Dowód macierzy: negacja warunku `row.openTestId` w `article-row.html:35` daje czerwone przypadki „Continue test”/„Start test”; cofnięcie
- Wpis w CLAUDE.md czytelny i zgodny z faktycznym poleceniem

**Implementation Note**: Po fazie i zielonej weryfikacji automatycznej zatrzymaj się na ręczne potwierdzenie. Potem wróć do `/10x-test-plan`, żeby uzgodnić status fazy 1, cookbook §6.1/§6.2 i korekty z researchu.

---

## Testing Strategy

### Unit Tests:

- Strażnik kontraktu (`contract.spec.ts`) na zmodyfikowanych kopiach fikstur: nadmiarowy klucz, brakujący klucz, zły typ, obca wartość unii, brak licznika 409.

### Integration Tests:

- `ContractFixtureTests`: prawdziwe API na Testcontainers Postgres, stały seed, porównanie semantyczne z commitowanymi plikami.
- `library.matrix.spec.ts` i `article.contract.spec.ts`: prawdziwe komponenty i serwisy, odpowiedzi przez `HttpTestingController` z fikstur.

### Manual Testing Steps:

1. Zmiana nazwy pola DTO w C#: czerwony `dotnet test`, a po regeneracji czerwony `npm test`. Cofnięcie.
2. Zepsucie warunku akcji w `article-row.html`: czerwony spec macierzy. Cofnięcie.
3. Przegląd wygenerowanych fikstur pod kątem danych wrażliwych i determinizmu.

## Performance Considerations

`ContractFixtureTests` stawia własny kontener Postgres (`IClassFixture<ApiFactory>`, jak inne klasy testów). Dodaje kilka sekund do `dotnet test`. Spece frontendu nie mają kosztu sieciowego.

## Migration Notes

Brak zmian schematu i migracji.

## References

- Research: `context/changes/testing-api-contract-library/research.md`
- Plan testów: `context/foundation/test-plan.md` §2 (#1, #3), §3 faza 1
- Wzorzec specu ekranu: `web/src/app/library/library.spec.ts:30-66,145-151`
- Wzorzec seedów: `tests/rewise.Tests/ApiFactory.cs:144-230`
- Wzorzec katalogu repo: `tests/rewise.Tests/BarrierGuardTests.cs:61-71`
- DTO: `Api/ArticleEndpoints.cs:12-51`, `Api/TestSessionEndpoints.cs:11-37,182-192`

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Fikstury z prawdziwego API (backend)

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — b8d52d6
- [x] 1.2 Wszystkie testy API przechodzą, w tym `ContractFixtureTests` i `BarrierGuardTests`: `dotnet test rewise.sln` — b8d52d6
- [x] 1.3 Drugi przebieg `dotnet test rewise.sln --filter ContractFixtureTests` bez flagi przechodzi, a `git status --short web/src/testing/contract` jest pusty po przebiegu z flagą i bez niej — b8d52d6
- [x] 1.4 Usunięcie jednego pliku fikstury daje czerwony test z podpowiedzią `UPDATE_CONTRACT_FIXTURES=1` (plik przywrócony po sprawdzeniu) — b8d52d6

#### Manual

- [x] 1.5 Przegląd 5 plików JSON: stałe Id i daty, brak tokenów i e-maili, kolejność listy a9…a1, liczniki 409 zgodne z seedem — b8d52d6

### Phase 2: Strażnik kontraktu i test kontraktu (frontend)

#### Automated

- [x] 2.1 Testy web przechodzą: `cd web && npm test -- --watch=false` — 5c07e61
- [x] 2.2 Lint przechodzi: `cd web && npm run lint` — 5c07e61
- [x] 2.3 Build produkcyjny przechodzi, a bundel nie zawiera `testing/contract`: `cd web && npm run build` — 5c07e61

#### Manual

- [x] 2.4 Dowód rozjazdu: zmiana nazwy `Excluded` → `IsExcluded` w `ArticleSummaryResponse` daje czerwony `dotnet test`; po regeneracji czerwony `npm test` z błędem wskazującym pole; cofnięcie i regeneracja — 5c07e61

### Phase 3: Macierz stanów biblioteki na fiksturach + dokumentacja

#### Automated

- [x] 3.1 Testy web przechodzą: `cd web && npm test -- --watch=false` — 3f9ac83
- [x] 3.2 Lint przechodzi: `cd web && npm run lint` — 3f9ac83
- [x] 3.3 Testy API nadal przechodzą: `dotnet test rewise.sln` — 3f9ac83

#### Manual

- [x] 3.4 Dowód macierzy: negacja warunku `row.openTestId` w `article-row.html:35` daje czerwone przypadki „Continue test”/„Start test”; cofnięcie — 3f9ac83
- [x] 3.5 Wpis w CLAUDE.md czytelny i zgodny z faktycznym poleceniem — 3f9ac83
