# Klucz modelu podawany przez konto (BYOK) — plan implementacji

## Overview

Każde konto zapisuje na ekranie ustawień własny klucz OpenAI. Generowanie pytań (FR-007) używa wyłącznie klucza właściciela artykułu, a globalny `OpenAI:ApiKey` znika z kodu, konfiguracji i Compose. Dzięki temu publiczna wersja aplikacji nie może wydać pieniędzy autora: otwarta rejestracja (FR-001) przestaje być kosztem na jego rachunku. Klucz jest szyfrowany przez ASP.NET Core Data Protection, a pierścień kluczy przechowuje Postgres. Przy okazji tokeny bearer przestają tracić ważność po każdym restarcie lub redeployu.

## Current State Analysis

- Klucz pochodzi z konfiguracji i jest związany z singletonem:
  - `OpenAiOptions.ApiKey` ma `[Required]` (`Generation/OpenAiOptions.cs:11-13`), a `Program.cs:100-107` zatrzymuje start bez klucza.
  - `OpenAiQuestionGenerator` buduje jeden `ChatClient` z tym kluczem w konstruktorze (`Generation/OpenAiQuestionGenerator.cs:82`) i jest rejestrowany jako singleton (`Program.cs:108`).
  - `IQuestionGenerator.GenerateAsync(title, content, ct)` (`Generation/IQuestionGenerator.cs:7`) nie ma parametru klucza.
- `GenerationProcessor` (singleton, `Program.cs:110`) wybiera zadanie jednym wyjątkiem od bariery (`GenerationProcessor.cs:33-41`). Potem tworzy scope z `CurrentAccount.Id` właściciela (`:51-53`), więc odczyt danych konta w tym scope przechodzi przez barierę bez nowego wyjątku.
- Obsługa porażek generowania:
  - Ponowienie następuje dla każdej kategorii poza `Permanent` (`GenerationProcessor.cs:168`).
  - Odpowiedź 401 od OpenAI dziś daje `Permanent` (`OpenAiQuestionGenerator.cs:114-133`), a UI pokazuje wtedy ogólne „Questions could not be generated”.
  - `GenerationError` przechowuje nazwę kategorii jako tekst (`Data/Article.cs:24`).
- `Account` (`Data/Account.cs:6-8`) nie ma własnych pól i nie podlega filtrowi bariery (`Api/MeEndpoints.cs:26-30`).
  - Encja `IAccountOwned` dostaje automatycznie filtr, FK, indeks i strażnika zapisu (`Data/RewiseDbContext.cs:147-233`).
- Data Protection nie jest skonfigurowane: brak `AddDataProtection`, a `AddBearerToken` (`Program.cs:121`) używa domyślnego pierścienia.
  - W kontenerze ten pierścień ginie przy restarcie, co opisuje baner `context/deployment/deploy-plan.md`.
  - Nic w aplikacji nie jest dziś szyfrowane w spoczynku.
- Testy podstawiają fałszywy klucz i generator (`tests/rewise.Tests/ApiFactory.cs:48-59`). `FakeQuestionGenerator` implementuje obecny kontrakt generatora.
- Frontend:
  - Trasy są w `web/src/app/app.routes.ts` (lazy, `authGuard`), a nagłówek w `web/src/app/app.html:3-20`.
  - Wzorzec formularza to `web/src/app/article-new/article-new.ts`.
  - Komunikaty porażki generowania są w `web/src/app/article/article.ts:11-15`.
  - `authInterceptor` (`web/src/app/auth/auth.interceptor.ts:24-49`) traktuje każde 401 jako wygasłą sesję.
- Dokumenty zakładają jeden globalny klucz:
  - CLAUDE.md (reguła „Tokens live in env vars”, akapity „Question generation” i „`--profile full`”);
  - `docker-compose.yml` (`OpenAI__ApiKey`) i `.env.example` (`OPENAI_API_KEY`);
  - notatka F-01 w `context/foundation/roadmap.md`, `context/foundation/infrastructure.md` i `context/deployment/deploy-plan.md`.
  - PRD nie ma wymagania dotyczącego ustawień, a roadmapa nie ma slice'a dla tej zmiany.

## Desired End State

- **Ekran ustawień.** Zalogowany użytkownik ma w nagłówku link „Settings”. Na `/settings` widzi stan klucza: „Not set” albo „sk-…abcd · saved <data>”. Może wpisać nowy klucz (zastępuje poprzedni) albo usunąć zapisany.
- **Weryfikacja przed zapisem.** API sprawdza klucz w OpenAI, zanim go zapisze. Odrzucony klucz albo klucz bez dostępu do `OpenAI:Model` daje komunikat przy polu, a pełny klucz nigdy nie wraca z API.
- **Dodanie bez klucza.** Przy generatorze `OpenAI` dodanie artykułu albo „Try again” bez zapisanego klucza kończy się 409 `api-key-required`, zanim cokolwiek zostanie zapisane i zanim zadziała limit dzienny. Formularz zachowuje wklejony tekst i pokazuje link do ustawień.
- **Generowanie.** Worker generuje kluczem właściciela artykułu. Usunięty klucz daje `Failed` z kategorią `ApiKeyMissing`, bez wywołania modelu. Klucz odrzucony przez OpenAI daje `ApiKeyRejected`, bez automatycznego ponowienia. Oba komunikaty w UI prowadzą do ustawień.
- **Brak globalnego klucza.** API startuje w każdym środowisku bez `OpenAI:ApiKey`; profil Compose `full` też nie potrzebuje już klucza w `.env`. Generator `Sample` (tylko Development, także E2E smoke) nie wymaga klucza konta.
- **Bezpieczeństwo przechowywania.** Klucz leży w bazie wyłącznie jako szyfrogram Data Protection, pod barierą kont. Nie pojawia się w żadnej odpowiedzi API, logu ani komunikacie błędu, co potwierdzają testy.
- **Dokumenty.** PRD ma FR-012, roadmapa ma S-08 w M-1, a CLAUDE.md, `deploy-plan.md` i `infrastructure.md` opisują nowy model klucza.

### Key Discoveries:

- Scope konta w procesorze (`Generation/GenerationProcessor.cs:51-53`) to jedyne miejsce, gdzie worker może odczytać klucz bez nowego wyjątku od bariery.
- Lista kategorii wymagających ponowienia jest dziś wyrażona negatywnie (`GenerationProcessor.cs:168`: „nie `Permanent`”). Nowe kategorie trafiłyby do ponowień, jeśli warunek nie zostanie odwrócony na jawną listę.
- `OpenAiQuestionGenerator` nie przepisuje `error.message` z odpowiedzi, bo może on cytować klucz (`OpenAiQuestionGenerator.cs:190-192`). Kody błędów przechodzą przez allow-listę (`:221-243`). Weryfikator klucza musi trzymać się tej samej zasady.
- Kontrakt kategorii błędu jest wyczerpujący po stronie frontendu: `GENERATION_ERRORS` to `Record` w `web/src/testing/contract.ts:110`, a `FAILURE_MESSAGES` jest w `web/src/app/article/article.ts:11-15`. Kompilator wymusi więc obsługę nowych kategorii.
- `RewiseDbContext` przyjmuje `ICurrentAccount` w konstruktorze (`Data/RewiseDbContext.cs:20`). `PersistKeysToDbContext` tworzy kontekst we własnym scope bez konta, co jest poprawne, bo tabela kluczy Data Protection nie jest `IAccountOwned`.

## What We're NOT Doing

- Wybór modelu przez użytkownika: wszyscy używają globalnego `OpenAI:Model` (`gpt-4o-mini`).
- Rezerwa na klucz autora: nie ma globalnego klucza, także w Development. Lokalnie autor wpisuje klucz w ustawieniach swojego konta.
- Zmiana limitu dziennego: `Articles:DailyGenerationLimit` = 20 obowiązuje bez zmian.
- Zapisanie artykułu „na później” bez klucza i automatyczny start generowania po dodaniu klucza.
- Szyfrowanie samego pierścienia Data Protection (certyfikat, Key Vault). Pełny zrzut bazy zawiera szyfrogram i pierścień; to świadomie przyjęty kompromis, do rewizji w F-01.
- Inni dostawcy modeli niż OpenAI.
- Rate limiting `/api/auth/*` i reszty API, które zostają w F-01. Ta zmiana dodaje limit wyłącznie na zapis klucza.
- Zmiany E2E smoke: przepływ działa na `Sample`, który nie wymaga klucza.
- Admin, podgląd kluczy innych kont, usuwanie konta.

## Implementation Approach

Kolejność idzie od danych do UI. Faza 1 daje bezpieczny magazyn: szyfrowanie, encję pod barierą i trwały pierścień. Faza 2 wystawia go przez API z weryfikacją i limitem prób. Faza 3 przełącza generowanie na klucz konta i dopiero wtedy usuwa globalny klucz, więc do końca fazy 2 aplikacja działa jak dziś. Faza 4 to frontend na gotowym kontrakcie, a faza 5 aktualizuje dokumenty.

**Warunek wstępny dla fazy 3:** S-02 (`article-paste-question-generation`) ma zaległe kroki ręczne 3.4–3.6 i 4.8, a jego plan wykonuje je na kluczu w `dotnet user-secrets`. Należy je zrobić i zarchiwizować S-02 przed fazą 3. Po niej globalny klucz już nie działa, a kroki S-02 trzeba by przepisać na klucz konta.

## Critical Implementation Details

- **Kolejność middleware.** `UseRateLimiter()` musi stać po `UseAuthentication()` (`Program.cs:185`). Polityka zapisu klucza dzieli limit po identyfikatorze konta z claimu `NameIdentifier`, a przed uwierzytelnieniem tego claimu nie ma.
- **Ostrzeżenie Data Protection.** Bez szyfrowania pierścienia (np. certyfikatem) Data Protection na Linuksie loguje przy starcie ostrzeżenie „No XML encryptor configured”. To oczekiwane przy tej decyzji; nie wyciszać go kodem, tylko opisać w `deploy-plan.md`.
- **Konflikty 409 przy ponowieniu.** `POST /api/articles/{id}/retry` już zwraca 409, gdy artykuł nie jest w `Failed` albo przy konflikcie współbieżności. Nowe 409 `api-key-required` frontend rozpoznaje wyłącznie po rozszerzeniu ProblemDetails `code`, nigdy po samym statusie.

## Faza 1: Magazyn klucza

### Overview

Trwały pierścień Data Protection w Postgresie, encja klucza pod barierą kont, serwis zapisu i odczytu oraz migracja. Ta faza nie zmienia jeszcze żadnego endpointu ani generowania.

### Changes Required:

#### 1. Pakiet i konfiguracja Data Protection

**File**: `rewise.csproj`, `Program.cs`

**Intent**: Pierścień kluczy ma przetrwać restart i redeploy. Inaczej zaszyfrowane klucze użytkowników stałyby się nieczytelne, a tokeny bearer dalej traciłyby ważność.

**Contract**: Pakiet `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` w wersji 8.0.x zgodnej z resztą pakietów ASP.NET Core 8; po dodaniu sprawdzić `dotnet list package --vulnerable`. Rejestracja: `AddDataProtection().SetApplicationName("rewise").PersistKeysToDbContext<RewiseDbContext>()`.

#### 2. Kontekst bazy i encja klucza

**File**: `Data/RewiseDbContext.cs`, `Data/AccountApiKey.cs` (nowy)

**Intent**: Klucz należy do konta i podlega barierze FR-003 tak samo jak artykuły. Encja `IAccountOwned` dostaje filtr, FK, indeks i strażnika automatycznie. Kolumna na `Account` ominęłaby barierę.

**Contract**:
- `RewiseDbContext` implementuje `IDataProtectionKeyContext` (`DbSet<DataProtectionKey> DataProtectionKeys`).
- `AccountApiKey : IAccountOwned` ma pola `Id`, `AccountId`, `ProtectedKey` (szyfrogram, `text not null`), `Last4` (`varchar(4) not null`) i `UpdatedAt`.
- Unikalny indeks na `account_id` gwarantuje jeden klucz na konto.
- Nazwy tabel w snake_case: `account_api_keys`, `data_protection_keys`.

#### 3. Serwis klucza konta

**File**: `Settings/AccountApiKeys.cs` (nowy; katalog `Settings/` obok `Generation/`, `Sessions/`)

**Intent**: Jedno miejsce szyfruje i odszyfrowuje klucz, żeby endpointy i worker nie dotykały `IDataProtector` bezpośrednio.

**Contract**: Scoped serwis pracujący na kontekście z bieżącym kontem.
- `GetStatusAsync(ct)` zwraca `(configured, last4, updatedAt)`, bez odszyfrowania.
- `GetPlaintextAsync(ct)` zwraca `string?` i jest używane wyłącznie przez procesor generowania.
- `SaveAsync(plaintext, ct)` dodaje albo zastępuje klucz konta.
- `RemoveAsync(ct)` usuwa klucz.
- Protector ma purpose `"Rewise.AccountApiKey.v1"`.
- Gdy dwa równoległe zapisy wstawią klucz dla tego samego konta, naruszenie unikalnego indeksu trafia do wywołującego jako konflikt, a nie wyjątek 500.

#### 4. Migracja

**File**: `Migrations/<timestamp>_AddAccountApiKeys.cs`

**Intent**: Tabele `account_api_keys` i `data_protection_keys` powstają w jednej migracji, uruchamianej osobno (`dotnet ef database update`), nigdy przy starcie.

**Contract**: Migracja tworzy obie tabele. `has-pending-model-changes` po migracji jest czyste.

#### 5. Testy

**File**: `tests/rewise.Tests/AccountApiKeyTests.cs` (nowy)

**Intent**: Pokazać, że klucz jest szyfrowany, izolowany i czytelny po restarcie hosta.

**Contract**:
- Szyfrogram w bazie nie zawiera jawnego klucza ani jego fragmentu dłuższego niż `Last4`.
- Drugie konto nie widzi ani nie nadpisuje klucza pierwszego.
- Klucz zapisany przez jeden host (`ApiFactory`) odszyfrowuje drugi host na tej samej bazie, co dowodzi trwałego pierścienia.
- Zapis po zapisie zastępuje klucz, a usunięcie pozostawia `configured = false`.
- `MigrationTests` obejmuje nową migrację.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Brak podatnych pakietów: `dotnet list package --vulnerable --include-transitive`
- Migracja stosuje się lokalnie i model jest zgodny: `dotnet ef database update` oraz `dotnet ef migrations has-pending-model-changes`
- Testy przechodzą (w tym `AccountApiKeyTests`, `MigrationTests`, `BarrierGuardTests`): `dotnet test rewise.sln`

#### Manual Verification:

- W pgAdminie `account_api_keys.protected_key` zawiera szyfrogram, a `data_protection_keys` ma wpis pierścienia po pierwszym starcie API
- Restart API z VS nie wylogowuje zalogowanego użytkownika (token bearer zachowuje ważność)

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 2.

---

## Faza 2: API ustawień klucza

### Overview

Trzy trasy w grupie `/api` z weryfikacją klucza w OpenAI przed zapisem i limitem prób zapisu na konto.

### Changes Required:

#### 1. Weryfikator klucza

**File**: `Settings/IApiKeyVerifier.cs`, `Settings/OpenAiApiKeyVerifier.cs` (nowe)

**Intent**: Literówka w kluczu albo brak dostępu do modelu ma wyjść przy zapisie, a nie dopiero jako `Failed` artykułu. Sprawdzenie dostępu do konkretnego `OpenAI:Model` zamyka ryzyko klucza bez dostępu do `gpt-4o-mini`.

**Contract**:
- `VerifyAsync(string apiKey, CancellationToken ct)` zwraca wynik `Valid | Rejected | NoModelAccess | Unavailable`.
- Implementacja wywołuje `GET /v1/models/{OpenAI:Model}` przez `OpenAIModelClient.GetModelAsync` z pakietu `OpenAI` 2.x, bez wbudowanych ponowień, z krótkim timeoutem (10 s).
- Mapowanie odpowiedzi: 401 daje `Rejected`; 403 i 404 dają `NoModelAccess`; sieć, timeout, 429 i 5xx dają `Unavailable`.
- Żaden komunikat ani log nie zawiera klucza ani `error.message` z odpowiedzi.
- Konstruktor `internal` z `PipelineTransport` służy testom, jak w `OpenAiQuestionGenerator`.
- Rejestracja jako singleton.

#### 2. Endpointy ustawień

**File**: `Api/SettingsEndpoints.cs` (nowy), `Program.cs`

**Intent**: Użytkownik czyta stan swojego klucza, zapisuje nowy i usuwa go. Pełny klucz nigdy nie opuszcza serwera.

**Contract** (wszystko w grupie `/api`, rejestracja `api.MapSettingsEndpoints()`):

| Trasa | Odpowiedzi |
| --- | --- |
| `GET /api/settings/api-key` | 200 `{ configured: bool, required: bool, last4: string \| null, updatedAt: string \| null }` |
| `PUT /api/settings/api-key` z `{ apiKey }` | 204; 400 `ValidationProblem` na `apiKey`; 409 przy konflikcie równoległego zapisu; 429 ponad limit prób; 503 `Unavailable` |
| `DELETE /api/settings/api-key` | 204, także gdy klucza nie było |

- W `GET` pole `required` = `IQuestionGenerator.RequiresApiKey`, czyli `false` przy `Sample`.
- `PUT` najpierw sprawdza format: po przycięciu prefiks `sk-`, długość 20–200, bez białych znaków. Dopiero potem woła weryfikator.
- Komunikaty 400 w `PUT`:
  - `Rejected`: „OpenAI rejected this key.”;
  - `NoModelAccess`: „This key has no access to model {OpenAI:Model}.”.
- Odrzucony klucz daje 400, nigdy 401, żeby `authInterceptor` nie uznał go za wygasłą sesję.

#### 3. Limit prób zapisu

**File**: `Program.cs`

**Intent**: Przy otwartej rejestracji endpoint weryfikacji mógłby służyć jako darmowa sprawdzarka skradzionych kluczy, więc liczba prób jest ograniczona na konto.

**Contract**:
- `AddRateLimiter` z polityką `"api-key-write"`: okno stałe, 10 żądań na godzinę, partycja po claimie `NameIdentifier`.
- `UseRateLimiter()` stoi po `UseAuthentication()`.
- Polityka jest przypięta wyłącznie do `PUT /api/settings/api-key`.
- Odrzucenie zwraca 429.

#### 4. Testy i rejestr tras

**File**: `tests/rewise.Tests/SettingsEndpointsTests.cs`, `tests/rewise.Tests/OpenAiApiKeyVerifierTests.cs` (nowe), `tests/rewise.Tests/ApiRouteRegistryTests.cs`, `tests/rewise.Tests/ApiFactory.cs`, `tests/rewise.Tests/ContractFixtureTests.cs`

**Intent**: Pokryć kontrakt tras, mapowanie odpowiedzi OpenAI, limit i brak wycieku klucza.

**Contract**:
- **`ApiFactory`:** podstawia skryptowalny `FakeApiKeyVerifier`.
- **`ApiRouteRegistryTests`:** trzy trasy jako `RouteKind.CallerScoped`.
- **`SettingsEndpointsTests`:**
  - format 400;
  - `Rejected` i `NoModelAccess` dają 400 z komunikatem przy polu;
  - `Unavailable` daje 503;
  - zapis, odczyt maski i usunięcie;
  - 11. `PUT` w godzinie daje 429, a limit jest liczony osobno dla każdego konta;
  - odpowiedzi i logi nie zawierają znacznika klucza (wzorzec LEAK-MARKER z `GenerationLoggingTests`).
- **`OpenAiApiKeyVerifierTests`:** fałszywy `HttpMessageHandler` przez wewnętrzny konstruktor; 401, 403, 404, 429, 500 i timeout dają właściwy wynik, a komunikaty nie zawierają klucza.
- **`ContractFixtureTests`:** nowe fixtures `api-key-status-set.json` i `api-key-status-empty.json` w `web/src/testing/contract/`.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy przechodzą (w tym `SettingsEndpointsTests`, `OpenAiApiKeyVerifierTests`, `ApiRouteRegistryTests`, `ContractFixtureTests`): `dotnet test rewise.sln`

#### Manual Verification:

- Przez Swagger (profil `http`): `PUT` z prawdziwym kluczem daje 204, `GET` pokazuje `last4`, `PUT` z `sk-invalid-…` daje 400 z komunikatem przy `apiKey`, `DELETE` daje 204
- Drugie konto w `GET` widzi `configured: false`

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 3.

---

## Faza 3: Generowanie kluczem konta

### Overview

Generator dostaje klucz przy każdym wywołaniu, a procesor ładuje go z konta właściciela. Brak klucza blokuje dodanie artykułu i ponowienie. Globalny klucz znika.

### Changes Required:

#### 1. Kontrakt generatora

**File**: `Generation/IQuestionGenerator.cs`, `Generation/OpenAiQuestionGenerator.cs`, `Generation/SampleQuestionGenerator.cs`

**Intent**: Singleton nie może trzymać cudzego klucza, więc klucz przychodzi z wywołaniem. `Sample` deklaruje, że klucza nie potrzebuje.

**Contract**:
- `bool RequiresApiKey { get; }`: `OpenAI` = `true`, `Sample` = `false`.
- `GenerateAsync(string? apiKey, string title, string content, CancellationToken ct)`.
  - `OpenAiQuestionGenerator` tworzy `ChatClient` na wywołanie, z tymi samymi opcjami (bez ponowień, `NetworkTimeout`).
  - Brak klucza przy `RequiresApiKey = true` to błąd programisty (`ArgumentException`), bo procesor sprawdza klucz wcześniej.
- `QuestionGenerationErrorCategory` dostaje dwie nowe wartości: `ApiKeyMissing` i `ApiKeyRejected`.
- Mapowanie statusów z `OpenAiQuestionGenerator.cs:114-133`: 401, 403 oraz 429 z kodem `insufficient_quota` dają `ApiKeyRejected`. Reszta mapowania bez zmian.

#### 2. Procesor generowania

**File**: `Generation/GenerationProcessor.cs`

**Intent**: Klucz właściciela jest czytany w scope jego konta, więc bez nowego wyjątku od bariery. Porażki związane z kluczem kończą generowanie bez płatnych ponowień.

**Contract**:
- Po ustawieniu konta (`:51-53`) i przed przejęciem zadania procesor odczytuje klucz przez `AccountApiKeys.GetPlaintextAsync`, gdy `RequiresApiKey`.
- Brak klucza daje `RecordFailureAsync(ApiKeyMissing, …)` bez wywołania modelu.
- Warunek ponowienia (`:168`) zmienia się z „nie `Permanent`” na jawną listę: ponawiane są tylko `Transient` i `InvalidOutput`.
- Klucz nie trafia do `reason`, logu ani wyjątku.

#### 3. Blokada dodania i ponowienia bez klucza

**File**: `Api/ArticleEndpoints.cs`

**Intent**: Nie zapisywać artykułu, który nie ma szans się wygenerować, i nie zużywać na niego limitu dziennego.

**Contract**:
- Gdy `IQuestionGenerator.RequiresApiKey` i konto nie ma klucza, wynik to 409 ProblemDetails z rozszerzeniem `code: "api-key-required"`.
- W `CreateAsync` sprawdzenie stoi po walidacji 400 (`:99-102`), a przed `BeginLimitTransactionAsync` (`:104`).
- W `RetryAsync` stoi po sprawdzeniu 404 i stanu `Failed` (`:275-280`), a przed limitem (`:283`).

#### 4. Usunięcie globalnego klucza

**File**: `Generation/OpenAiOptions.cs`, `Program.cs`, `docker-compose.yml`, `.env.example`, `tests/rewise.Tests/ApiFactory.cs`, `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs`, `tests/rewise.Tests/FakeQuestionGenerator.cs`

**Intent**: Aplikacja nie ma skąd wziąć klucza autora, więc nie może go wydać.

**Contract**:
- `OpenAiOptions` traci `ApiKey`; `Model`, `TimeoutSeconds` i walidacja timeout < lease (`Program.cs:105`) zostają.
- `docker-compose.yml` traci `OpenAI__ApiKey`, a `.env.example` traci `OPENAI_API_KEY`.
- `ApiFactory` przestaje ustawiać `OpenAI:ApiKey`.
- `FakeQuestionGenerator` implementuje nowy kontrakt i zapisuje, jaki klucz dostał, żeby test mógł sprawdzić, że to klucz właściciela.

#### 5. Testy

**File**: `tests/rewise.Tests/ArticleEndpointsTests.cs`, `tests/rewise.Tests/GenerationProcessorTests.cs`, `tests/rewise.Tests/GenerationLoggingTests.cs`, `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs`, `tests/rewise.Tests/ContractFixtureTests.cs`

**Intent**: Udowodnić, że generowanie używa klucza właściciela, a nie innego konta. Brak klucza ma blokować i kończyć się właściwą kategorią, a klucz nie może wyciekać.

**Contract**:
- **Dodanie i ponowienie:**
  - `POST` bez klucza daje 409 `api-key-required`, bez artykułu i bez wpisu `GenerationRequest`;
  - to samo dla `retry`;
  - z kluczem działa jak dziś;
  - przy `Sample` klucz nie jest wymagany.
- **Procesor:**
  - dwa konta z różnymi kluczami: generator dostaje klucz właściciela artykułu;
  - klucz usunięty po zakolejkowaniu daje `Failed` + `ApiKeyMissing` bez wywołania generatora;
  - `ApiKeyRejected` daje `Failed` po jednej próbie.
- **Logowanie:** znacznik klucza nie występuje w żadnej linii logu procesora.
- **`OpenAiQuestionGeneratorTests`:**
  - 401, 403 i `insufficient_quota` dają `ApiKeyRejected`;
  - klucz z wywołania trafia do nagłówka `Authorization`, co sprawdza fałszywy handler.
- **Fixtures kontraktu:** `article-api-key-required.json` (ciało 409) i `article-details-failed-api-key.json`.

### Success Criteria:

#### Automated Verification:

- Build bez ostrzeżeń: `dotnet build rewise.sln`
- Testy przechodzą (w tym `ArticleEndpointsTests`, `GenerationProcessorTests`, `GenerationLoggingTests`, `OpenAiQuestionGeneratorTests`, `GenerationFailurePathTests`, `DailyLimitConcurrencyTests`): `dotnet test rewise.sln`
- W kodzie aplikacji nie ma odwołań do `OpenAI:ApiKey` / `OpenAI__ApiKey` / `OPENAI_API_KEY` (poza `context/archive/`)

#### Manual Verification:

- `docker compose --profile full up -d --build` startuje API bez klucza w `.env`
- Z `Generation:Generator=OpenAI` w Development: konto bez klucza dostaje 409 `api-key-required` przy dodaniu, a po zapisaniu prawdziwego klucza artykuł kończy w `Ready`

`ApiKeyRejected` na prawdziwym kluczu (np. unieważnionym u dostawcy) nie jest krokiem ręcznym. Pokrywają go testy `OpenAiQuestionGeneratorTests` i `GenerationProcessorTests`.

**Implementation Note**: Przed fazą 3 S-02 musi mieć wykonane kroki 3.4–3.6 i 4.8 (zob. Implementation Approach). Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 4.

---

## Faza 4: Frontend

### Overview

Ekran `/settings`, link w nagłówku i obsługa braku lub odrzucenia klucza w formularzu dodania oraz na ekranie artykułu.

### Changes Required:

#### 1. Serwis i ekran ustawień

**File**: `web/src/app/settings/api-key.ts`, `web/src/app/settings/settings.ts|html|css` (nowe), `web/src/app/app.routes.ts`

**Intent**: Użytkownik zapisuje, zastępuje i usuwa swój klucz, widząc tylko jego maskę.

**Contract**:
- **Serwis `ApiKeys`:** metody `status()`, `save(apiKey)` i `remove()`. Mapper błędów `apiKeyFailure` w stylu `exclusionFailure`:
  - 400 przekazuje komunikat pola;
  - 429 daje „Too many attempts. Try again in an hour.”;
  - 503 daje „Could not reach OpenAI to check the key. Try again.”;
  - wszystko inne daje komunikat ogólny.
- **Trasa i stan:** `/settings` z `authGuard`, lazy. Ekran pokazuje stan „Not set” albo „sk-…{last4} · saved {data}”.
- **Formularz:**
  - pole `type="password"`, `autocomplete="off"`, `spellcheck="false"`, z podpowiedzią (`.hint`), że klucz jest używany tylko do generowania pytań dla tego konta i nie jest pokazywany ponownie;
  - przycisk „Save key” / „Checking…”;
  - po sukcesie pole jest czyszczone, a stan odświeżany.
- **Usuwanie:** „Remove key” z potwierdzeniem drugim kliknięciem w tym samym miejscu, bez `window.confirm`.
- **Styl:** prymitywy z `styles.css` (`.card`, `.form`, `.btn-primary`, `.btn-ghost`, `.badge-*`), bez literałów kolorów.

#### 2. Link w nagłówku

**File**: `web/src/app/app.html`

**Intent**: Ustawienia mają być osiągalne z każdego ekranu po zalogowaniu.

**Contract**: `<a class="btn btn-ghost" routerLink="/settings">Settings</a>` w bloku `@if (auth.isLoggedIn())`, przed „Log out”.

#### 3. Brak klucza przy dodaniu i ponowieniu

**File**: `web/src/app/article-new/article-new.ts|html`, `web/src/app/article/article.ts|html`, `web/src/app/articles/articles.ts`

**Intent**: Użytkownik bez klucza dowiaduje się o tym, zanim straci wklejony tekst, i dostaje link do ustawień.

**Contract**:
- **Formularz dodania:**
  - 409 z `code: "api-key-required"` pokazuje komunikat „Add your OpenAI API key in Settings to generate questions.” z `routerLink="/settings"`, a formularz zachowuje treść;
  - po wejściu formularz pobiera `status()` i przy `required && !configured` pokazuje tę samą podpowiedź nad polem, przy czym formularz zostaje aktywny.
- **Ekran artykułu, ponowienie:** to samo 409 przy „Try again” daje ten sam komunikat pod przyciskiem.
- **`FAILURE_MESSAGES`:**
  - `ApiKeyMissing`: „No OpenAI API key is set for your account.”;
  - `ApiKeyRejected`: „OpenAI rejected your API key or it has no credit left.”;
  - oba z linkiem do ustawień.
- **Typy:** `GenerationError` w `articles.ts` dostaje nowe wartości.

#### 4. Kontrakt i testy

**File**: `web/src/testing/contract.ts`, `web/src/testing/contract.spec.ts`, `web/src/app/settings/*.spec.ts`, `web/src/app/article-new/article-new.spec.ts`, `web/src/app/article/article.contract.spec.ts`

**Intent**: Frontend czyta nowe odpowiedzi API wyłącznie przez akcesory kontraktu i ma testy stanów ekranu.

**Contract**:
- **Akcesory:** `apiKeyStatusSet`, `apiKeyStatusEmpty`, `articleApiKeyRequired`, `articleDetailsFailedApiKey` z kształtami key-exact; `GENERATION_ERRORS` z nowymi wartościami.
- **Specy ustawień:**
  - stan pusty i stan z maską;
  - zapis: sukces, 400 z komunikatem pola, 429 i 503;
  - usunięcie z potwierdzeniem;
  - przycisk zablokowany w trakcie.
- **Spec formularza dodania:** 409 `api-key-required` zachowuje treść i pokazuje link.
- **Spec kontraktu artykułu:** fixture `ApiKeyRejected` renderuje komunikat z linkiem.

### Success Criteria:

#### Automated Verification:

- Testy frontendu przechodzą: `cd web && npm test -- --watch=false`
- Lint czysty: `cd web && npm run lint`
- Build frontendu: `cd web && npm run build`
- Fixtures zgodne z API: `dotnet test rewise.sln --filter ContractFixtureTests`

#### Manual Verification:

- W przeglądarce: „Settings” w nagłówku, zapis prawdziwego klucza pokazuje maskę, fałszywy klucz daje komunikat przy polu, usunięcie wraca do „Not set”
- Bez klucza: formularz dodania pokazuje podpowiedź, wysłanie daje komunikat z linkiem, wklejony tekst zostaje w polu
- Z kluczem: pełny przepływ biblioteka → Add article → `Ready` → pytania działa jak przed zmianą
- Oba motywy i szerokość telefonu: ekran ustawień czytelny, bez przewijania w poziomie

Kroki w przeglądarce wykonuje się przy `npm start` z API uruchomionym z VS i generatorze `OpenAI`.

**Implementation Note**: Po automatycznej weryfikacji zatrzymaj się na ręczne potwierdzenie przed fazą 5.

---

## Faza 5: Dokumenty

### Overview

Reguły agenta, PRD, roadmapa i dokumenty wdrożeniowe opisują nowy model klucza.

### Changes Required:

#### 1. CLAUDE.md

**File**: `CLAUDE.md`

**Intent**: Reguły agenta nie mogą dalej mówić, że klucz modelu pochodzi z konfiguracji.

**Contract**:
- **Hard rules:**
  - „Tokens live in env vars” i „Images go to GHCR”: klucz modelu nie jest sekretem aplikacji, tylko danymi konta (`account_api_keys`), szyfrowanymi przez Data Protection z pierścieniem w `data_protection_keys`, i nigdy nie wraca z API ani nie trafia do logów;
  - nowa reguła: nie wolno wprowadzać globalnego klucza modelu ani rezerwy na klucz autora;
  - nowa reguła: nie wolno usuwać wierszy `data_protection_keys`, bo to unieważnia zapisane klucze i tokeny; to operacja wyłącznie ludzka.
- **Commands:**
  - akapit „Question generation”: klucz wpisuje się na `/settings`; `Sample` go nie wymaga; `--profile full` nie potrzebuje klucza;
  - limit `PUT /api/settings/api-key` (10 na godzinę na konto).
- **Repository state:** encja `AccountApiKey`, trasy ustawień, migracja `AddAccountApiKeys`, nowe testy, ekran `/settings`.

#### 2. PRD i roadmapa

**File**: `context/foundation/prd.md`, `context/foundation/roadmap.md`

**Intent**: Produkt oficjalnie przenosi koszt modelu na konto użytkownika, co zamyka odłożone ryzyko z FR-001.

**Contract**:
- **PRD:**
  - FR-012 w sekcji „Konto i dostęp”: „Użytkownik podaje własny klucz dostawcy modelu, którym generowane są pytania z jego artykułów; bez klucza dodanie artykułu jest wstrzymane z komunikatem.” Priorytet `must-have`, z adnotacją przy FR-001 o zamknięciu wektora kosztowego;
  - NFR o treści artykułu: treść trafia do dostawcy modelu na koncie użytkownika.
- **Roadmapa:**
  - slice S-08 `account-model-api-key` w „At a glance”, „Slices” i „Backlog Handoff”, zależny od S-02;
  - notatka F-01 bez sekretu `OpenAI__ApiKey`, z wymaganiem trwałości `data_protection_keys` na Neonie.

#### 3. Dokumenty wdrożeniowe

**File**: `context/deployment/deploy-plan.md`, `context/foundation/infrastructure.md`

**Intent**: F-01 nie może wdrażać sekretu, którego już nie ma, i musi wiedzieć, że pierścień Data Protection leży w bazie.

**Contract**:
- **`deploy-plan.md`, baner:**
  - klucz modelu nie jest już sekretem Container Apps;
  - pierścień Data Protection jest w `data_protection_keys`, więc `autoConfigureDataProtection` nie jest potrzebne, a tokeny i klucze przeżywają redeploy;
  - ostrzeżenie „No XML encryptor configured” jest oczekiwane.
- **`deploy-plan.md`, sekcja Rollback:** cofnięcie poniżej `AddAccountApiKeys` usuwa zapisane klucze i pierścień, co wylogowuje wszystkich i wymaga ponownego wpisania kluczy; tylko po backupie i jako operacja człowieka.
- **`infrastructure.md`:** wiersz „Model LLM” w tabeli kosztów: płaci użytkownik własnym kluczem, a nie autor.

### Success Criteria:

#### Automated Verification:

- W dokumentach fundamentowych i CLAUDE.md nie ma instrukcji ustawiania `OpenAI:ApiKey` przez `dotnet user-secrets` (poza `context/archive/` i historycznymi wpisami oznaczonymi jako nieaktualne)

#### Manual Verification:

- CLAUDE.md, PRD (FR-012), roadmapa (S-08) i `deploy-plan.md` czytają się spójnie z zaimplementowanym zachowaniem

**Implementation Note**: Po weryfikacji zmiana jest gotowa do `/10x-impl-review`.

---

## Testing Strategy

### Unit Tests:

- **Weryfikator klucza:** mapowanie 401, 403, 404, 429, 500 i timeout; brak klucza w komunikatach.
- **Generator OpenAI:**
  - nowe kategorie dla 401, 403 i `insufficient_quota`;
  - klucz z wywołania trafia do nagłówka `Authorization`.
- **Frontend:** mapper `apiKeyFailure`; stany ekranu ustawień; obsługa 409 w formularzu dodania.

### Integration Tests:

- **Magazyn:** szyfrogram ≠ jawny klucz; izolacja dwóch kont; odczyt przez drugi host na tej samej bazie.
- **Trasy ustawień:** pełny kontrakt, limit 10 na godzinę per konto, wpisy w rejestrze tras.
- **Dodanie i ponowienie bez klucza:** 409 bez zapisu i bez zużycia limitu.
- **Procesor:**
  - klucz właściciela (dwa konta, różne klucze);
  - `ApiKeyMissing` bez wywołania modelu;
  - `ApiKeyRejected` bez ponowienia.
- **Brak wycieku:** znacznik klucza nie pojawia się w żadnej odpowiedzi ani linii logu (wzorzec `GenerationLoggingTests`).
- **Kontrakt:** fixtures dla stanu klucza, 409 i `Failed` z nowymi kategoriami.

### Manual Testing Steps:

1. `dotnet ef database update`, F5 (`http`), `npm start`; w `appsettings.Development.json` ustawić tymczasowo `Generation:Generator` = `OpenAI`.
2. Bez klucza: dodać artykuł, zobaczyć komunikat z linkiem, przejść do Settings.
3. Wpisać fałszywy klucz i zobaczyć komunikat przy polu. Wpisać prawdziwy i zobaczyć maskę.
4. Wrócić do formularza (tekst zachowany po powrocie wstecz) albo wkleić ponownie, wysłać i dojść do `Ready`.
5. Usunąć klucz i kliknąć „Try again” na artykule w `Failed`; zobaczyć komunikat z linkiem.
6. Zrestartować API i sprawdzić, że sesja nadal trwa, a klucz dalej działa.
7. Przywrócić `Generation:Generator` = `Sample` (nie commitować zmiany).

## Performance Considerations

Jedno dodatkowe zapytanie i jedno `Unprotect` na zadanie generowania, a `ChatClient` tworzony per wywołanie to tani obiekt. Wszystko to jest pomijalne wobec wywołania modelu. Weryfikacja przy zapisie to jedno lekkie wywołanie OpenAI z timeoutem 10 s, ograniczone limitem 10 na godzinę. Pierścień Data Protection jest czytany z bazy przy starcie i buforowany w pamięci.

## Migration Notes

- `AddAccountApiKeys` dodaje dwie tabele i niczego nie zmienia w istniejących danych. Uruchamia się osobnym krokiem przed przełączeniem ruchu, zgodnie z regułą „Migrations run before the traffic shift”.
- Po migracji istniejące konta mają `configured = false`. Przy generatorze `OpenAI` każde konto, także autora, musi raz wpisać klucz.
- Pierwszy start po migracji generuje nowy pierścień w bazie. Tokeny bearer wydane wcześniej (pierścień ulotny) przestają być ważne, więc trzeba się raz zalogować ponownie.
- Cofnięcie migracji usuwa zapisane klucze i pierścień. Ostrzeżenie trafia do `deploy-plan.md` (faza 5).

## References

- Plan S-02 (generowanie, worker, bariera): `context/changes/article-paste-question-generation/plan.md`
- Decyzja o osobnej zmianie: `context/changes/article-paste-question-generation/change.md`
- Wyjątek od bariery w workerze: `Generation/GenerationProcessor.cs:33-53`
- Wzorzec limitu i lekcja o wyścigach: `context/foundation/lessons.md`, `Api/ArticleEndpoints.cs:388-407`
- Wzorzec braku wycieku w logach: `tests/rewise.Tests/GenerationLoggingTests.cs`
- Pierścień Data Protection w F-01: `context/deployment/deploy-plan.md` (baner, „Konta i grupa `/api`”)
- Ryzyko kosztowe otwartej rejestracji: `context/foundation/prd.md` (FR-001), `context/foundation/infrastructure.md` (rejestr ryzyk)

## Progress

> Convention: `- [ ]` pending, `- [x]` done. Append ` — <commit sha>` when a step lands. Do not rename step titles. See `references/progress-format.md`.

### Phase 1: Magazyn klucza

#### Automated

- [x] 1.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 8e484b7
- [x] 1.2 Brak podatnych pakietów: `dotnet list package --vulnerable --include-transitive` — 8e484b7
- [x] 1.3 Migracja stosuje się lokalnie i model jest zgodny: `dotnet ef database update` oraz `dotnet ef migrations has-pending-model-changes` — 8e484b7
- [x] 1.4 Testy przechodzą (w tym `AccountApiKeyTests`, `MigrationTests`, `BarrierGuardTests`): `dotnet test rewise.sln` — 8e484b7

#### Manual

- [x] 1.5 W pgAdminie `account_api_keys.protected_key` zawiera szyfrogram, a `data_protection_keys` ma wpis pierścienia po pierwszym starcie API
- [x] 1.6 Restart API z VS nie wylogowuje zalogowanego użytkownika (token bearer zachowuje ważność)

### Phase 2: API ustawień klucza

#### Automated

- [x] 2.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — dd17c75
- [x] 2.2 Testy przechodzą (w tym `SettingsEndpointsTests`, `OpenAiApiKeyVerifierTests`, `ApiRouteRegistryTests`, `ContractFixtureTests`): `dotnet test rewise.sln` — dd17c75

#### Manual

- [x] 2.3 Przez Swagger (profil `http`): `PUT` z prawdziwym kluczem daje 204, `GET` pokazuje `last4`, `PUT` z `sk-invalid-…` daje 400 z komunikatem przy `apiKey`, `DELETE` daje 204
- [x] 2.4 Drugie konto w `GET` widzi `configured: false`

### Phase 3: Generowanie kluczem konta

#### Automated

- [x] 3.1 Build bez ostrzeżeń: `dotnet build rewise.sln` — 96dfa87
- [x] 3.2 Testy przechodzą (w tym `ArticleEndpointsTests`, `GenerationProcessorTests`, `GenerationLoggingTests`, `OpenAiQuestionGeneratorTests`, `GenerationFailurePathTests`, `DailyLimitConcurrencyTests`): `dotnet test rewise.sln` — 96dfa87
- [x] 3.3 W kodzie aplikacji nie ma odwołań do `OpenAI:ApiKey` / `OpenAI__ApiKey` / `OPENAI_API_KEY` (poza `context/archive/`) — 96dfa87

#### Manual

- [x] 3.4 `docker compose --profile full up -d --build` startuje API bez klucza w `.env`
- [x] 3.5 Z `Generation:Generator=OpenAI` w Development: konto bez klucza dostaje 409 `api-key-required` przy dodaniu, a po zapisaniu prawdziwego klucza artykuł kończy w `Ready`

### Phase 4: Frontend

#### Automated

- [x] 4.1 Testy frontendu przechodzą: `cd web && npm test -- --watch=false` — 68587ff
- [x] 4.2 Lint czysty: `cd web && npm run lint` — 68587ff
- [x] 4.3 Build frontendu: `cd web && npm run build` — 68587ff
- [x] 4.4 Fixtures zgodne z API: `dotnet test rewise.sln --filter ContractFixtureTests` — 68587ff

#### Manual

- [x] 4.5 W przeglądarce: „Settings” w nagłówku, zapis prawdziwego klucza pokazuje maskę, fałszywy klucz daje komunikat przy polu, usunięcie wraca do „Not set”
- [x] 4.6 Bez klucza: formularz dodania pokazuje podpowiedź, wysłanie daje komunikat z linkiem, wklejony tekst zostaje w polu
- [x] 4.7 Z kluczem: pełny przepływ biblioteka → Add article → `Ready` → pytania działa jak przed zmianą
- [x] 4.8 Oba motywy i szerokość telefonu: ekran ustawień czytelny, bez przewijania w poziomie

### Phase 5: Dokumenty

#### Automated

- [x] 5.1 W dokumentach fundamentowych i CLAUDE.md nie ma instrukcji ustawiania `OpenAI:ApiKey` przez `dotnet user-secrets` (poza `context/archive/` i historycznymi wpisami oznaczonymi jako nieaktualne) — 1b3554c

#### Manual

- [x] 5.2 CLAUDE.md, PRD (FR-012), roadmapa (S-08) i `deploy-plan.md` czytają się spójnie z zaimplementowanym zachowaniem
