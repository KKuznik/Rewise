# Wznowienie wdrożenia rewise-api — co zostało do zrobienia

> **Nieaktualne od 2026-09-28.** Wdrożenie przesunięte na koniec kamienia milowego M-1
> (roadmap F-01, `deferred`); zmieniły się też baza (Neon Free zamiast Flexible Server),
> subskrypcja (istniejące konto autora, bez oferty powitalnej) i wersja .NET (chwilowo 8).
> Źródłem prawdy są `context/deployment/deploy-plan.md` i `context/foundation/infrastructure.md`
> (sekcja „Aktualizacja 2026-09-28”). Plik zostawiony jako zapis stanu z 2026-09-21.

Przerwane 2026-09-21. Kod jest gotowy i zweryfikowany lokalnie; stoi wyłącznie
część azure'owa, bo Azure CLI nie jest zainstalowane, a `az login` jest interaktywne.

Pełny runbook z uzasadnieniami: `context/deployment/deploy-plan.md`.
Ten plik to skrócona lista kroków — jeśli oba się rozjadą, źródłem prawdy jest runbook.

---

## 1. Ręcznie, przez człowieka

- [ ] **Budżet, zanim powstanie pierwszy zasób.** Portal → Cost Management → Budgets →
      subskrypcja → alerty na **$1** i **$10**. Grant Consumption nie ma twardego
      sufitu: po wyczerpaniu Azure nie zatrzymuje aplikacji, tylko zaczyna naliczać.

- [ ] **Azure CLI:** `winget install -e --id Microsoft.AzureCLI`,
      potem **restart Claude Code** (powłoka narzędzia czyta PATH przy starcie).

- [ ] **Zalecane:** `winget install -e --id Microsoft.DotNet.SDK.10`.
      Na maszynie jest najwyżej 9.0.316, a projekt celuje w `net10.0`, więc
      `dotnet build` zwraca `NETSDK1045`. Wdrożenia to nie blokuje (obraz buduje
      się na `sdk:10.0`), blokuje lokalne `dotnet run` i `rewise.http`.

- [ ] `az login`

- [ ] Rozszerzenie i namespace'y:
      ```
      az extension add --name containerapp --upgrade
      az provider register --namespace Microsoft.App
      az provider register --namespace Microsoft.OperationalInsights
      ```

- [ ] Grupa zasobów i środowisko — tworzą granicę uprawnień dla przyszłego
      service principala, dlatego ręcznie:
      ```
      az group create --name rg-rewise --location westeurope
      az containerapp env create --name env-rewise --resource-group rg-rewise --location westeurope
      ```

- [ ] **Klasyczny PAT do GHCR** z zakresem `write:packages` (tokeny fine-grained
      nie obsługują Packages). Wystawić jako `GHCR_PAT` w powłoce, z której pójdzie
      push. Nie wklejać do repozytorium ani do konwersacji.

## 2. Build, push, deploy — mogę wykonać ja

- [ ] ```
      docker build -t ghcr.io/<uzytkownik>/rewise-api:0.1.0 .
      printf '%s' "$GHCR_PAT" | docker login ghcr.io -u <uzytkownik> --password-stdin
      docker push ghcr.io/<uzytkownik>/rewise-api:0.1.0
      ```
- [ ] **Przestawić pakiet na Public** — GitHub → Packages → `rewise-api` →
      Package settings → Change visibility. Pierwszy push tworzy pakiet prywatny,
      a wtedy anonimowy pull z Container Apps nie zadziała i rewizja nie wstanie.
- [ ] ```
      az containerapp up --name rewise-api --resource-group rg-rewise \
        --environment env-rewise \
        --image ghcr.io/<uzytkownik>/rewise-api:0.1.0 \
        --target-port 8080 --ingress external
      ```
- [ ] ```
      az containerapp update --name rewise-api --resource-group rg-rewise \
        --min-replicas 0 --max-replicas 2
      ```

## 3. Weryfikacja — również moja

- [ ] `GET https://<FQDN>/health` → `200 {"status":"ok"}` po HTTPS, bez pętli przekierowań
- [ ] `/weatherforecast` → `404`, `/openapi/v1.json` → `404`
- [ ] Rewizje i skalowanie: jedna rewizja ze 100% ruchu, `minReplicas 0`, `maxReplicas 2`
- [ ] Logi startowe bez wyjątków
- [ ] **Pomiar zimnego startu** po zwinięciu repliki do zera; powyżej 3 s → osobna
      decyzja o `--min-replicas 1` (~$5,6/mc) albo ReadyToRun
- [ ] **`az resource list -g rg-rewise -o table`** — w grupie nie powinno być
      rejestru kontenerów. Zasób `Microsoft.ContainerRegistry` oznacza, że gdzieś
      poszło `--source .` zamiast `--image`, i wraca koszt ~$5/mc
- [ ] Uzupełnić tabelę „Rejestr wdrożeń" w `deploy-plan.md` (data, rewizja, obraz, FQDN)
- [ ] Zaktualizować „Repository state" w CLAUDE.md — teraz mówi **not yet deployed**

---

## Decyzje zamknięte 2026-09-21 — nie otwierać ponownie bez nowego powodu

### Rejestr obrazów: GHCR, nie ACR

Azure Container Registry nie ma darmowego poziomu (Basic $0,167/dobę ≈ $5/mc,
~$61/rok) i był jedyną pozycją psującą bilans „$0 przez pierwszy rok".
Obraz idzie więc do **GitHub Container Registry jako pakiet publiczny** —
publiczne pakiety GHCR są bezpłatne, bez limitu składowania i transferu.

Konsekwencje, obie już naniesione na `infrastructure.md` i `deploy-plan.md`:

- **`az containerapp up --source .` odpada** — ta komenda sama tworzy ACR.
  Build lokalnie, deploy przez `--image`.
- **Obraz jest publiczny.** Zawiera wyłącznie skompilowaną aplikację; connection
  string i klucz modelu są sekretami Container Apps, nigdy warstwą obrazu.
  Odpada pull przez managed identity.
- Push wymaga klasycznego PAT z `write:packages`. Krok 8 (CI na OIDC) zdejmie ten
  token: Actions logują się do GHCR wbudowanym `GITHUB_TOKEN`.

Przy tym układzie cały pierwszy rok kosztuje **$0** — compute z grantu Consumption,
Log Analytics w progu 5 GB/mc, Static Web Apps Free, Postgres z oferty powitalnej,
rejestr za darmo.

### Cloudflare — sprawdzony ponownie, nadal odpada

Powód odrzucenia nie jest cenowy, więc nie zmienia go żadna obniżka:

- Workers nie uruchomią .NET. Jedyna droga to Containers, a te **nie mają
  darmowego poziomu** — wymagają planu Workers Paid $5/mc, w którym mieści się
  375 vCPU-minut miesięcznie. Azure daje 3 000 za darmo.
- **Brak gwarancji czasu życia instancji**: `sleepAfter` domyślnie 10 min, dysk
  efemeryczny. Dyskwalifikujące przy `has_background_jobs: true` i FR-007.
- **Brak własnego Postgresa** — D1 to SQLite, Hyperdrive to pooler do bazy
  zewnętrznej. Doszedłby trzeci dostawca.

### Inne darmowe platformy — przejrzane, bez zmiany decyzji

| Platforma | Dlaczego nie |
| --- | --- |
| **Koyeb** | Darmowy web service wygląda dobrze, ale darmowy Postgres ma limit **5 godzin aktywnego czasu** — to trial, nie baza |
| **Google Cloud Run** | Darmowy grant identyczny co do kształtu z Azure (180k vCPU-s), ale **tylko w wybranych regionach USA**, a GCP nie ma darmowego Postgresa |
| **Oracle Always Free** | W czerwcu 2026 ścięli ARM z 4 OCPU/24 GB do 2/12, a **bezczynne instancje są odzyskiwane** (<20% wykorzystania przez 7 dni) — aplikacja, która z założenia śpi, jest kandydatem do skasowania. Do tego samodzielna administracja VM, Postgresem, TLS i backupami |
| **Northflank Sandbox** | Jedyna realna alternatywa „wszystko u jednego dostawcy za $0" (2 serwisy + 1 baza, always-on, bez usypiania). Nie wybrana, bo oznaczałaby porzucenie całego researchu i rejestru ryzyk dla Azure; warta zapamiętania, gdyby Azure zaczął kosztować |

### Postgres po 12 miesiącach — miejsce lądowania wskazane

Ryzyko „darmowa oferta wygasa → wymuszona migracja lub $14,53/mc" jest w rejestrze
oznaczone jako **pewne**. Od teraz ma nazwany cel: **Neon Free** — 0,5 GB na projekt,
100 CU-h/mc, bezterminowo, dane nie znikają.

Nie migrować tam od razu. Neon usypia po 5 minutach niezależnie od `minReplicas=0`,
więc wejście do sesji zebrałoby **dwa zimne starty naraz** — a to uderza w NFR
„bez zauważalnej zwłoki". Rok na Azure (in-region, wewnątrz grupy zasobów),
decyzja na 60 dni przed wygaśnięciem.

---

## Stan kodu na moment przerwania

Gotowe i zweryfikowane lokalnie (Docker 28.5.1), nic tu nie zostało do dokończenia:

- `Program.cs` — `/health` jedynym endpointem, `/weatherforecast` i rekord
  `WeatherForecast` usunięte, `UseHttpsRedirection()` usunięte,
  `UseForwardedHeaders` dodane (`KnownIPNetworks` — `KnownNetworks` jest
  przestarzałe w .NET 10, ASPDEPR005)
- `Dockerfile` + `.dockerignore` — `sdk:10.0` → `aspnet:10.0`, port 8080, non-root
- `rewise.csproj` — `Microsoft.AspNetCore.OpenApi` 10.0.10 → 10.0.12, przez co
  `Microsoft.OpenApi` schodzi z podatnego 2.0.0 na 2.12.0 (łatka: 2.7.5).
  `NU1903` zamknięty, bullet usunięty z CLAUDE.md
- `rewise.http` — przestawiony na `/health`
- Pre-flight: build bez ostrzeżeń, `/health` → `200`, `/weatherforecast` → `404`,
  `/openapi/v1.json` → `404`, nasłuch na `[::]:8080`, `uid=1654(app)`

## Poza zakresem tego wdrożenia

Kroki 5–8 z `infrastructure.md`: Postgres, Container Apps Job dla FR-007, Angular,
CI na OIDC. Powody odroczenia każdego z nich — w `deploy-plan.md`, sekcja „Odroczone".
Projekt wciąż nie jest repozytorium git, więc do czasu `git init` jedynym
mechanizmem cofnięcia jest przełączenie ruchu między rewizjami obrazu.
