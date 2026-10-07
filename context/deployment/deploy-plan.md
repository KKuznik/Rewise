---
project: rewise
component: backend API (rewise-api)
platform: Azure Container Apps (Consumption), westeurope
image_registry: ghcr.io (pakiet publiczny, bezpłatny)
status: wstrzymane do fazy końcowej (decyzja 2026-09-28); kod zweryfikowany lokalnie na net10.0
started_at: 2026-09-21
updated_at: 2026-10-07
---

# Deploy plan — rewise-api

> **Wstrzymane do fazy końcowej — aktualizacja 2026-09-28.** Autor pracuje na komputerze
> firmowym: nic nie jest publikowane (GHCR, Azure), dopóki cały przepływ M-1 nie działa
> lokalnie (roadmap F-01, status `deferred`). Przed wznowieniem ten runbook wymaga zmian:
>
> - **Subskrypcja:** istniejące konto autora, nie nowe — brak oferty powitalnej i kredytu.
>   Grant Container Apps Consumption przysługuje jej co miesiąc bez zmian; budżet z alertami
>   (krok 0.1) nadal obowiązkowy.
> - **Baza:** Neon Free zamiast Azure Flexible Server — connection string (`SSL Mode=Require`)
>   jako sekret Container Apps; założenie projektu Neon to krok ręczny autora.
> - **Obraz wymaga connection stringa (od F-03, 2026-09-29):** bez `ConnectionStrings__Rewise`
>   aplikacja celowo nie startuje (`InvalidOperationException` w `Program.cs`), w każdym środowisku.
>   Pre-flight „`docker run` obrazu → `/health` 200” niżej już tak nie przejdzie — lokalnie robi go
>   profil Compose `full` (`docker compose --profile full up -d --build`). W kroku 2 sekret
>   (`--secrets` + `--env-vars ConnectionStrings__Rewise=secretref:...`) musi wejść **razem
>   z pierwszą rewizją**, inaczej rewizja wpada w pętlę restartów i nigdy nie dostaje ruchu.
> - **.NET:** kod na .NET 8 od 2026-09-28 (VS 2022) — `net8.0`, obrazy `sdk:8.0`/`aspnet:8.0`,
>   Swashbuckle zamiast `Microsoft.AspNetCore.OpenApi`, `KnownNetworks` zamiast `KnownIPNetworks`.
>   Przed pierwszym deployem powrót na `net10.0` i obrazy `sdk:10.0`/`aspnet:10.0` (koniec wsparcia
>   .NET 8: 2026-11-10). Opisy kodu, zależności i pre-flightu niżej dotyczą stanu na `net10.0`
>   z 2026-09-21; pre-flight na .NET 8 (2026-09-28): `/health` 200, `/swagger/v1/swagger.json` 404
>   w Production, uid 1654, port 8080, brak podatnych pakietów.
> - **Migracje:** osobny krok `dotnet ef database update` na bazie Neon przed przełączeniem ruchu.
> - **CORS (od frontend-shell, 2026-09-29):** Angular na Static Web Apps i API na Container Apps
>   to różne originy. Lokalnie nie widać tego, bo `ng serve` przez `web/proxy.conf.json` przekazuje
>   `/health` i `/api` pod `http://localhost:5084`, a frontend używa względnych adresów. Polityka
>   CORS w API z originem Static Web Apps czytanym z konfiguracji (nie wpisanym w kod) jest więc
>   wymaganiem F-01 — bez niej każde wywołanie z przeglądarki na produkcji zostanie zablokowane.
> - **Adres bazowy API (od frontend-shell, 2026-09-29):** sam CORS nie wystarczy. Względne `/health`
>   i `/api` na Static Web Apps trafiają do originu SWA, nie do Container Apps, a powiązany backend
>   („linked backend”) wymaga planu Standard (do potwierdzenia w F-01). F-01 musi więc wprowadzić adres
>   bazowy API z konfiguracji — plik environment w buildzie albo runtime `config.json` — doklejany
>   przez interceptor `HttpClient`; lokalnie zostaje pusty, żeby proxy dalej działało.
>   **Uwaga (od S-01):** `authInterceptor` (`web/src/app/auth/auth.interceptor.ts`) rozpoznaje wyłącznie
>   względne `/api…` — dopiero wtedy dokleja token i obsługuje 401. Interceptor adresu bazowego musi więc
>   stać **po** nim w `withInterceptors([...])` albo `authInterceptor` musi dopasowywać skonfigurowany
>   origin API; inaczej na produkcji żadne żądanie nie dostanie tokenu. Nie rozszerzać dopasowania na
>   dowolny origin — token nie może trafić poza API.
> - **Konta i grupa `/api` (od S-01, 2026-09-29):** grupa, która w „Co już zrobiono → Kod” jeszcze
>   nie istniała, już jest — `app.MapGroup("/api").RequireAuthorization()` z filtrem konta, schemat
>   bearer z Identity, `/api/auth/*` i `/api/me`. Tokeny bearer (dostępowy i odświeżający) chroni
>   **pierścień kluczy Data Protection**: Container Apps konfiguruje go automatycznie
>   (`autoConfigureDataProtection`, .NET 8.0.4+), ale utrata lub rotacja kluczy unieważnia wszystkie
>   wydane tokeny, a każde inne środowisko (np. przenosiny na App Service) wymaga własnego,
>   trwałego magazynu kluczy — inaczej każda replika i każdy restart wylogowują użytkowników.
>   *Zastąpione od S-08 (2026-10-07) — zob. punkt „Klucz modelu na koncie” niżej: pierścień ma już
>   trwały magazyn w Postgresie, więc `autoConfigureDataProtection` nie jest potrzebne.*
> - **Klucz modelu na koncie (od S-08 `account-model-api-key`, 2026-10-07):**
>   - **Klucz modelu nie jest już sekretem Container Apps.** Nie ma globalnego `OpenAI:ApiKey` ani
>     zmiennej `OpenAI__ApiKey`; API startuje bez klucza w każdym środowisku. Każde konto zapisuje
>     własny klucz OpenAI na `/settings` (FR-012), a aplikacja trzyma go w `account_api_keys` wyłącznie
>     jako szyfrogram Data Protection. Jedynym sekretem aplikacji w kroku 2 zostaje connection string.
>     Po wdrożeniu każde konto (także autora) musi raz wpisać klucz, zanim doda artykuł (inaczej 409
>     `api-key-required`).
>   - **Pierścień Data Protection leży w bazie** — `AddDataProtection().SetApplicationName("rewise")
>     .PersistKeysToDbContext<RewiseDbContext>()`, tabela `data_protection_keys` na Neonie. Dlatego
>     `autoConfigureDataProtection` Container Apps nie jest potrzebne, a tokeny bearer i zapisane klucze
>     kont przeżywają restart, redeploy, skalowanie do zera i przenosiny na inną usługę; Container Apps
>     Job generujący pytania (krok 6) czyta ten sam pierścień z tej samej bazy. Tabela powstaje
>     z migracji `AddAccountApiKeys`, więc migracja musi przejść **przed** pierwszą rewizją z tym kodem.
>     Wierszy `data_protection_keys` nie wolno usuwać — wylogowuje to wszystkich i czyni każdy zapisany
>     klucz nieczytelnym (artykuły kończą jako `ApiKeyMissing`, dopóki konto nie wpisze klucza ponownie).
>   - **Ostrzeżenie „No XML encryptor configured” przy starcie jest oczekiwane.** Na Linuksie Data
>     Protection loguje je, bo pierścień nie jest szyfrowany certyfikatem ani Key Vault — świadomie
>     przyjęty kompromis **wyłącznie na fazę lokalną** (baza tylko na `127.0.0.1`). Skutek: kto odczyta
>     bazę (zrzut, branch lub backup Neona, pgAdmin, wyciek connection stringa), odszyfruje klucze OpenAI
>     wszystkich kont i może podrobić tokeny bearer, bo ten sam pierścień je chroni. Nie wyciszać
>     ostrzeżenia w kodzie. **Warunek F-01, przed pierwszym publicznym adresem:** pierścień szyfrowany
>     `ProtectKeysWithCertificate` (certyfikat jako sekret Container Apps) albo `ProtectKeysWithAzureKeyVault`.
>   - **Pierwszy start po migracji tworzy nowy pierścień** — tokeny wydane wcześniej (pierścień
>     ulotny) tracą ważność raz; trzeba się zalogować ponownie.
>   - Limit `PUT /api/settings/api-key` (10 na godzinę na konto, polityka `api-key-write`) jest
>     w pamięci, więc liczony osobno na każdą replikę — przy `--max-replicas 2` realnie do 20.
> - **Utwardzenie auth przed publicznym adresem (z impl-review S-01, F8):** lokalnie świadomie pominięte,
>   w F-01 do rozstrzygnięcia przed pierwszym deployem:
>   - **Limit per IP na `PUT /api/settings/api-key` i `/api/auth/register` (z impl-review S-08, F2).**
>     Dzisiejszy limit zapisu klucza (10/h) liczy się na konto, a rejestracja jest otwarta: kto założy N kont,
>     sprawdzi 10·N kluczy na godzinę, więc endpoint pozostaje spowolnioną sprawdzarką skradzionych kluczy.
>     Rozwiązanie: łańcuch limiterów (`PartitionedRateLimiter.CreateChained`) z partycją per IP
>     z `X-Forwarded-For` obok partycji per konto.
>   - **Rate limiting per IP na `/api/auth/*`** (wbudowany w .NET 8, `AddRateLimiter`) — dziś go nie ma, a
>     otwarta rejestracja to wektor kosztowy z rejestru ryzyk. IP klienta pochodzi z `X-Forwarded-For`
>     (już skonfigurowane `UseForwardedHeaders`).
>     Rozważyć też `POST /api/articles` i `/retry`. Od testing-account-barrier-abuse dzienny limit jest
>     sprawdzany pod `pg_advisory_xact_lock` na konto (`BeginLimitTransactionAsync`). Każde żądanie, które
>     czeka na tę blokadę, trzyma połączenie z puli Npgsql (domyślnie 100), bez `lock_timeout`, więc czeka
>     do `CommandTimeout` (30 s, potem 500). Ponad 100 równoległych żądań jednego konta chwilowo
>     wyczerpałoby pulę dla wszystkich.
>   - **Lockout 5 prób / 5 min** pozwala każdemu trzymać znany e-mail stale zablokowany; rate limiting
>     go łagodzi — zdecydować, czy lockout zostaje jedyną ochroną przed brute force.
>   - **Enumeracja kont jest możliwa** (`/register` zwraca `DuplicateUserName`; login dla nieznanego
>     e-maila odpowiada szybciej) — przyjęte przy otwartej rejestracji, nie polegać na jednym komunikacie
>     logowania jako ochronie.
>   - **Refresh token nie jest rotowany** (ważny 14 dni, unieważnia go dopiero logout) — skrócić
>     `RefreshTokenExpiration` albo przyjąć świadomie, skoro token leży w `localStorage`.
> - **Skrypt motywu a CSP (od main-page-ui, 2026-10-01):** `web/src/index.html` ma inline `<script>`, który
>   ustawia `data-theme` na `<html>` przed załadowaniem bundla (klucz `rewise.theme`). Dziś nie ma CSP;
>   jeśli F-01 doda ją na Static Web Apps (`globalHeaders` w `staticwebapp.config.json`), `script-src`
>   musi dopuścić ten skrypt hashem `sha256-…` (przeliczyć po każdej zmianie skryptu) albo build musi
>   wstawiać go przez Angular `security.autoCsp`. Bez tego skrypt zostanie zablokowany, a strona przy
>   każdym wejściu mignie jasnym motywem u osób, które wybrały ciemny.
> - **Logi jako JSON w Production (od generation-failure-logging, 2026-10-06):** dziś działa domyślny,
>   wielowierszowy formatter konsoli bez zakresów. Log Analytics zapisuje stdout wiersz po wierszu, więc
>   stos wyjątku (np. linia Kestrela przy nieobsłużonym 500) rozpada się na wiele rekordów, a `EventId` ma
>   tylko pierwszy. Zdarzenia generowania (`GenerationLogEvents`, 2001–2005) mają jednowierszowy tekst,
>   a stos trafia tylko do pola stanu `StackTrace`, które widać dopiero w formatterze strukturalnym. F-01:
>   `builder.Logging.AddJsonConsole(o => o.IncludeScopes = true)` w Production (albo `Logging:Console:FormatterName=json`
>   w `appsettings.Production.json`). Zweryfikować na rewizji, że jedno zdarzenie to jeden rekord.
>
> Źródło decyzji: `context/foundation/infrastructure.md`, sekcja „Aktualizacja 2026-09-28”.

Realizacja kroków 1–4 z `context/foundation/infrastructure.md` → „Pierwsze kroki".
Kroki 5–8 (Postgres, Container Apps Job dla FR-007, Angular, CI na OIDC) są poza
zakresem tego wdrożenia.

## Stan

| Etap | Status |
| --- | --- |
| Kod aplikacji pod Container Apps | **gotowe** |
| Dockerfile + `.dockerignore` | **gotowe** |
| NU1903 / GHSA-v5pm-xwqc-g5wc zamknięte | **gotowe** |
| Pre-flight lokalny (build + run + audyt) | **gotowe** |
| Faza lokalna (roadmap F-03 … S-08) | **w toku — wdrożenie wstrzymane do jej końca** |
| Powrót na .NET 10 (kod chwilowo na .NET 8) | czeka |
| Krok 0 — budżet, Azure CLI, `az login`, `rg-rewise`, `env-rewise`, PAT do GHCR, projekt Neon | czeka na człowieka (faza końcowa) |
| Build i push obrazu do GHCR + przestawienie pakietu na Public | czeka |
| `az containerapp up --image` + ustawienie replik | czeka |
| Weryfikacja produkcyjna | czeka |

## Rejestr obrazów: GHCR, nie ACR

Decyzja z 2026-09-21. Azure Container Registry nie ma darmowego poziomu (Basic
$0,167/dobę ≈ $5/mc), więc obraz idzie do **GitHub Container Registry jako pakiet
publiczny** — publiczne pakiety GHCR są bezpłatne, bez limitu składowania
i transferu, a Container Apps ciągną je anonimowo. Przy tym układzie cały pierwszy
rok kosztuje **$0**: compute z grantu Consumption, Log Analytics w progu 5 GB/mc,
Static Web Apps Free, Postgres z oferty powitalnej, rejestr za darmo.

Dwie konsekwencje, obie istotne dla komend niżej:

- **`az containerapp up --source .` odpada** — ta ścieżka sama tworzy ACR. Obraz
  budujemy lokalnie i podajemy przez `--image`.
- **Obraz jest publiczny.** Zawiera wyłącznie skompilowaną aplikację; connection
  string jest sekretem Container Apps, nigdy warstwą obrazu. (Klucz modelu dla FR-007
  od S-08 nie jest sekretem aplikacji, tylko zaszyfrowaną daną konta w bazie — zob. baner.)
  Odpada za to pull przez managed identity.

## Co już zrobiono

### Kod

- `Program.cs` — usunięty `/weatherforecast` wraz z rekordem `WeatherForecast`.
  Jedyny endpoint na poziomie głównym to `/health` (nieuwierzytelniony, obsługuje
  też automatyczne probes platformy).
- `Program.cs` — usunięty `UseHttpsRedirection()`. W kontenerze nie ma HTTPS ani
  dev-certów; TLS terminuje ingress. Zostawienie tego dawało pętlę przekierowań —
  pozycja z rejestru ryzyk oznaczona jako pewna (P).
- `Program.cs` — dodany `UseForwardedHeaders` z `XForwardedFor` + `XForwardedProto`
  oraz wyczyszczonymi `KnownIPNetworks` / `KnownProxies`. Bez wyczyszczenia tych
  list middleware po cichu ignoruje nagłówki, bo IP frontu Container Apps nie jest
  siecią zaufaną z definicji. Bezpieczne dokładnie dlatego, że jedyną drogą do
  aplikacji jest ten ingress.
  Uwaga: .NET 10 oznacza `KnownNetworks` jako przestarzałe (ASPDEPR005) —
  właściwa nazwa to `KnownIPNetworks`.
- **Grupa `app.MapGroup("/api").RequireAuthorization()` celowo jeszcze nie powstała.**
  CLAUDE.md wiąże ją z pierwszym prawdziwym endpointem, a takiego nie ma;
  `RequireAuthorization()` bez zarejestrowanego schematu uwierzytelniania wywraca
  aplikację w runtime. Zakłada ją dopiero pierwszy endpoint domenowy.
  *Aktualizacja: grupa istnieje od S-01 (konta, schemat bearer) — zob. baner wyżej.*
- `rewise.http` — przestawiony z `/weatherforecast` na `/health`.

### Zależności

`Microsoft.AspNetCore.OpenApi` podniesiony **10.0.10 → 10.0.12**. Powód: 10.0.10
wymaga `Microsoft.OpenApi [2.0.0, )`, co rozwiązuje się na podatne 2.0.0
(GHSA-v5pm-xwqc-g5wc / CVE-2026-49451, HIGH, CWE-674 — uncontrolled recursion przy
parsowaniu dokumentu OpenAPI). Wersja 10.0.12 wymaga `[2.12.0, 3.0.0)`.

Zweryfikowane w obrazie `mcr.microsoft.com/dotnet/sdk:10.0`:

```
Microsoft.AspNetCore.OpenApi   10.0.12
Microsoft.OpenApi              2.12.0     # łatka to 2.7.5
```

`dotnet list package --vulnerable --include-transitive` → *„has no vulnerable
packages"*. Przy restore nie pojawia się już `NU1903`. Bullet o NU1903 usunięty
z CLAUDE.md, zgodnie z jego własną instrukcją.

### Kontener

`Dockerfile` — wielostopniowy, `sdk:10.0` → `aspnet:10.0`, `ASPNETCORE_HTTP_PORTS=8080`
jawnie, `EXPOSE 8080`, uruchomienie jako non-root (`USER $APP_UID`).
`rewise.csproj` kopiowany przed resztą kodu, żeby warstwa `restore` trzymała cache.

`.dockerignore` wyklucza `bin/`, `obj/`, `context/`, `.claude/`, `.git/`.
`obj/` jest tu istotne, nie kosmetyczne: w drzewie leżą artefakty restore wykonanego
pod SDK 9, które w kontenerze z SDK 10 kolidują z nowym restore.

### Wynik pre-flightu (2026-09-21, lokalnie, Docker 28.5.1)

Build bez ostrzeżeń. Kontener nasłuchuje na `http://[::]:8080`, użytkownik
`uid=1654(app)`, środowisko `Production`.

| Sprawdzenie | Wynik |
| --- | --- |
| `GET /health` | `200`, `{"status":"ok"}` |
| `GET /weatherforecast` | `404` |
| `GET /openapi/v1.json` | `404` (mapowane tylko w Development) |
| `dotnet list package --vulnerable` | brak podatności |

Uwaga środowiskowa: na maszynie deweloperskiej **nie ma .NET 10 SDK** (najwyższy
to 9.0.316), więc `dotnet build` zwróci `NETSDK1045`. Zgodnie z CLAUDE.md rozwiązaniem
jest doinstalowanie SDK (`winget install -e --id Microsoft.DotNet.SDK.10`), nigdy
obniżenie `TargetFramework`. Wdrożenia to nie blokuje — obraz buduje się w kontenerze
na `sdk:10.0`; blokuje wyłącznie lokalne `dotnet run` i `rewise.http`.

## Krok 0 — do wykonania ręcznie

CLAUDE.md: *„Destructive actions are human-only"*. infrastructure.md o kroku 2:
*„Te operacje wykonać ręcznie — tworzą granicę uprawnień"*.

1. **Budżet, zanim powstanie pierwszy zasób.** Portal → Cost Management → Budgets →
   subskrypcja → alerty na **$1** i **$10**. Grant Consumption nie ma twardego
   sufitu; po jego wyczerpaniu Azure nie zatrzymuje aplikacji, tylko zaczyna naliczać.

2. **Azure CLI** (obecnie niezainstalowane):
   ```
   winget install -e --id Microsoft.AzureCLI
   ```
   potem nowy terminal — a najpewniej restart Claude Code, bo powłoka narzędzia
   czyta PATH przy starcie.

3. **Logowanie** (interaktywne; tokeny lądują w `~/.azure/`):
   ```
   az login
   ```

4. **Rozszerzenie i namespace'y:**
   ```
   az extension add --name containerapp --upgrade
   az provider register --namespace Microsoft.App
   az provider register --namespace Microsoft.OperationalInsights
   ```

5. **Grupa zasobów i środowisko** — granica uprawnień, do której zostanie kiedyś
   przypięty service principal:
   ```
   az group create --name rg-rewise --location westeurope
   az containerapp env create --name env-rewise --resource-group rg-rewise --location westeurope
   ```

6. **Token do GHCR.** Wygenerować **klasyczny** personal access token z zakresem
   `write:packages` (GitHub → Settings → Developer settings → Personal access tokens
   → Tokens (classic)). Tokeny fine-grained nie obsługują Packages — to
   udokumentowane ograniczenie, nie pomyłka w konfiguracji.

   Token wystawić jako zmienną środowiskową `GHCR_PAT` w powłoce, z której pójdzie
   push. **Nie wklejać go do repozytorium ani do konwersacji** — reguła „Tokens live
   in env vars" z CLAUDE.md.

## Krok 1 — build i push obrazu

```
docker build -t ghcr.io/<uzytkownik>/rewise-api:0.1.0 .
printf '%s' "$GHCR_PAT" | docker login ghcr.io -u <uzytkownik> --password-stdin
docker push ghcr.io/<uzytkownik>/rewise-api:0.1.0
```

**Następnie przestawić widoczność pakietu na Public:** GitHub → Packages →
`rewise-api` → Package settings → Change visibility → Public.

To nie jest krok opcjonalny. Pierwszy push tworzy pakiet **prywatny**, a wtedy
`az containerapp up` bez poświadczeń rejestru nie pobierze obrazu i rewizja nie
wstanie. Wariant alternatywny — zostawić pakiet prywatny i podać
`--registry-server ghcr.io --registry-username <uzytkownik> --registry-password "$GHCR_PAT"`
— działa, ale wsadza długożyciowy token do konfiguracji aplikacji i wchodzi
w limit 500 MB składowania dla pakietów prywatnych na planie Free.

## Krok 2 — deploy

```
az containerapp up --name rewise-api --resource-group rg-rewise \
  --environment env-rewise \
  --image ghcr.io/<uzytkownik>/rewise-api:0.1.0 \
  --target-port 8080 --ingress external

az containerapp update --name rewise-api --resource-group rg-rewise \
  --min-replicas 0 --max-replicas 2
```

## Krok 3 — weryfikacja

```
FQDN=$(az containerapp show --name rewise-api --resource-group rg-rewise \
  --query properties.configuration.ingress.fqdn -o tsv)

curl -i "https://$FQDN/health"                                          # 200 {"status":"ok"}, bez petli przekierowan
curl -o /dev/null -w "%{http_code}\n" "https://$FQDN/weatherforecast"   # 404
curl -o /dev/null -w "%{http_code}\n" "https://$FQDN/openapi/v1.json"   # 404

az containerapp revision list --name rewise-api --resource-group rg-rewise -o table
az containerapp show --name rewise-api --resource-group rg-rewise --query "properties.template.scale" -o json
az containerapp logs show --name rewise-api --resource-group rg-rewise --tail 50
```

**Zimny start** — odczekać, aż replika zwinie się do zera, potem:

```
curl -o /dev/null -w "%{time_total}\n" "https://$FQDN/health"
```

Powyżej 3 s uruchomić mitygację z rejestru ryzyk (`--min-replicas 1` ≈ $5,6/mc albo
publikacja ReadyToRun) — nie w tym wdrożeniu, jako osobna decyzja.

**Kontrola kosztu** — w grupie zasobów nie powinno być rejestru ani niczego
nieoczekiwanego; jeśli pojawił się zasób typu `Microsoft.ContainerRegistry`, to
znaczy, że gdzieś poszło `--source .` zamiast `--image`:

```
az resource list -g rg-rewise -o table
```

## Rollback

Rewizje są niezmienne; cofnięcie to przekierowanie ruchu — sekundy i zero kosztu:

```
az containerapp revision list --name rewise-api --resource-group rg-rewise -o table
az containerapp ingress traffic set --name rewise-api --resource-group rg-rewise \
  --revision-weight <poprzednia-rewizja>=100
```

Warunek: tag obrazu poprzedniej rewizji musi nadal istnieć w GHCR. Nie kasować
starych tagów pakietu, dopóki odpowiadające im rewizje są osiągalne.

Rewizje z obrazem sprzed S-08 (`account-model-api-key`) nie są celem rollbacku: wymagają globalnego
`OpenAI:ApiKey`, którego w Container Apps nie ma, więc nie wystartują i nie dostaną ruchu. Dziś to
bez znaczenia (pierwszy obraz w F-01 będzie już po S-08), ale gdyby kiedyś wdrożono starszy obraz,
cofać tylko do rewizji z S-08 lub nowszej.

**Zastrzeżenie danych.** Rollback przywraca obraz, nie schemat bazy. Gdy dojdzie
Postgres, migracje uruchamiać osobnym krokiem **przed** przełączeniem ruchu, nigdy
przy starcie aplikacji — `Program.cs` nie woła `Database.Migrate()`. Dotyczy to
w szczególności kolumny `is_post_add`, której rozróżnienia nie da się odtworzyć
po fakcie.

**Nie cofać schematu poniżej `AddTestSessions` na bazie produkcyjnej bez kopii**
(od S-03). `Down` tej migracji usuwa tabele `answers`, `test_session_questions`
i `test_sessions`, czyli całą historię odpowiedzi z `is_post_add` — `dotnet ef
database update <wcześniejsza-migracja>` na Neonie tylko po zrobieniu brancha
lub backupu, jako operacja człowieka.

Cofnięcie poniżej `AddArticleDrawExclusion` (od S-07) usuwa kolumnę
`excluded_from_draw_at`: historia odpowiedzi zostaje, ale wszystkie wyłączone
artykuły po cichu wracają do losowania sesji przekrojowej (FR-006).

**Nie cofać schematu poniżej `AddAccountApiKeys` bez kopii** (od S-08). `Down` tej
migracji usuwa tabele `account_api_keys` i `data_protection_keys`: znikają wszystkie
zapisane klucze kont i pierścień Data Protection, więc wszyscy zostają wylogowani,
a każde konto musi ponownie wpisać klucz modelu. Tylko po branchu lub backupie Neona,
jako operacja człowieka.

## Rejestr wdrożeń

| Data | Rewizja | Obraz | Uwagi |
| --- | --- | --- | --- |
| _(do uzupełnienia po pierwszym deployu)_ | | | |

## Odroczone

| Krok infrastructure.md | Powód odroczenia |
| --- | --- |
| 5 — Postgres Flexible Server B1ms | **Zastąpione 2026-09-28: Neon Free.** Istniejąca subskrypcja autora nie ma oferty powitalnej, więc B1ms kosztowałby ok. $14,5/mc od pierwszego dnia. Lokalnie Postgres w Docker Compose (roadmap F-03); projekt Neon zakłada autor ręcznie w fazie końcowej |
| 6 — Container Apps Job dla FR-007 | Brak kodu wołającego model. Job nie ma ingressu, więc od pierwszej migracji potrzebna tabela stanu generowania, którą odczytuje API |
| 7 — Angular na Static Web Apps Free | Szkielet frontendu jest w `web/` (frontend-shell, 2026-09-29), ale działa tylko lokalnie przez proxy — hosting wymaga CORS i adresu bazowego API z banera wyżej; granica to HTTP + token bearer, a auth nie istnieje po żadnej stronie |
| 8 — CI na federated credential OIDC | Projekt nie jest repozytorium git. Service principal: Contributor **ograniczony do `rg-rewise`**, nigdy Owner, nigdy na poziomie subskrypcji; dopasowanie `subject` jest case-sensitive. Ten krok zdejmuje też PAT z kroku 0.6: build w Actions loguje się do GHCR wbudowanym `GITHUB_TOKEN` (`permissions: packages: write`), więc klasyczny token można wtedy unieważnić. Wynik `az role assignment list` zapisać w repo jako punkt odniesienia do audytu |

Do czasu `git init` jedynym mechanizmem cofnięcia jest przełączenie ruchu między
rewizjami obrazu.
