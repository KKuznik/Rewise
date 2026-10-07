---
project: rewise
researched_at: 2026-09-21
updated_at: 2026-09-28
recommended_platform: Azure Container Apps (Consumption), istniejąca subskrypcja autora
database_host: Neon Free (zamiast Azure Database for PostgreSQL Flexible Server — decyzja 2026-09-28)
image_registry: ghcr.io (pakiet publiczny, bezpłatny)
runner_up: Render
context_type: mvp
tech_stack:
  language: C# / TypeScript
  framework: ASP.NET Core minimal API (backend) + Angular (frontend)
  runtime: .NET 8 (tymczasowo, do powrotu na .NET 10 przed wdrożeniem) / Node
  database: PostgreSQL (Npgsql) — lokalnie Docker, docelowo Neon Free
---

## Aktualizacja 2026-09-28 — nadrzędna wobec sekcji niżej

Trzy decyzje autora zmieniają założenia researchu z 2026-09-21. Tam, gdzie tekst niżej się z nimi rozjeżdża, obowiązuje ta sekcja.

1. **Faza tylko lokalna.** Praca odbywa się na komputerze firmowym: nic nie trafia na GitHub (ani git, ani GHCR) i nic nie jest publikowane w Azure, dopóki cały przepływ M-1 nie działa lokalnie. Zależności (Postgres) działają w Docker Compose, API uruchamia się z Visual Studio 2022. Wdrożenie (roadmap F-01) to ostatni krok kamienia milowego.
2. **Istniejące konto Azure, bez oferty powitalnej.** Autor nie zakłada nowego konta (wymaga karty, a karty autor nie podaje na kontach testowych). Wdrożenie idzie na **własną, już istniejącą subskrypcję autora**, która nie ma 12-miesięcznej darmowej oferty ani kredytu na start. Nie zmienia to kosztu compute: darmowy grant Container Apps Consumption (180 000 vCPU-s, 360 000 GiB-s, 2 mln requestów miesięcznie) przysługuje każdej subskrypcji co miesiąc, bez terminu. Nie zmienia też Static Web Apps Free ani progu 5 GB w Log Analytics. **Zmienia natomiast bazę**: Postgres Flexible Server B1ms na tej subskrypcji kosztowałby ok. $14,5/mc od pierwszego dnia.
3. **Baza na Neon Free zamiast Azure Flexible Server.** Neon Free: 0,5 GB na projekt, 100 CU-h/mc, bezterminowo, bez karty, dane nie znikają. To, co rejestr ryzyk traktował jako „miejsce lądowania po 12 miesiącach”, staje się bazą od pierwszego wdrożenia. Lokalnie baza to Postgres w Dockerze w tej samej wersji głównej co w Neon.
4. **.NET 8 zamiast .NET 10 (tymczasowo).** Visual Studio 2022 oficjalnie nie wspiera .NET 10, więc projekt przechodzi na `net8.0` (roadmap F-03). **Wsparcie .NET 8 kończy się 2026-11-10**, a obraz trafi do publicznego rejestru, więc powrót na `net10.0` (i obrazy `sdk:10.0`/`aspnet:10.0`) jest warunkiem F-01. Kod nie sięga w tym czasie po API z .NET 9+.

### Koszt po zmianach

| Element | Lokalnie (teraz) | Po wdrożeniu | Koszt |
|---|---|---|---|
| API | VS 2022 (F5) albo obraz w Compose (profil `full`) | Azure Container Apps Consumption, `minReplicas=0` | $0 w ramach miesięcznego grantu; **brak twardego sufitu**, więc budżet z alertami przed pierwszym zasobem |
| Zadanie w tle (FR-007) | ten sam obraz w trybie workera jako usługa Compose (do rozstrzygnięcia w S-02) | Container Apps Job | $0 w ramach tego samego grantu |
| Baza | `postgres` w Docker Compose, nazwany wolumen | **Neon Free** | $0 bezterminowo, w limitach 0,5 GB i 100 CU-h/mc |
| Frontend | `ng serve` | Static Web Apps Free | $0 |
| Rejestr obrazów | lokalny Docker | GHCR, pakiet publiczny | $0 |
| Logi | konsola | Log Analytics (5 GB/mc za darmo) | $0 |
| Model LLM (FR-007) | ~~prawdziwy klucz w `dotnet user-secrets`~~ od S-08: klucz konta wpisany na `/settings` (generator `OpenAI`); domyślnie `Sample` bez klucza | ~~sekret Container Apps~~ od S-08: klucz każdego konta w bazie (`account_api_keys`, szyfrogram Data Protection) — brak sekretu aplikacji | **płatny u dostawcy, przez użytkownika** — od S-08 każde wywołanie idzie na rachunek właściciela klucza, nie autora (autor płaci tylko za własne konto) |

### Nowe ryzyka z tej zmiany

| Ryzyko | Prawd. | Wpływ | Mitygacja |
|---|---|---|---|
| **Dwa zimne starty naraz**: Neon usypia compute po 5 min bezczynności niezależnie od `minReplicas=0`, więc wejście do sesji po przerwie to start kontenera plus wybudzenie bazy (NFR „bez zauważalnej zwłoki”) | W | Ś | Zmierzyć w F-01 ścieżkę `/health` → pierwsze zapytanie do bazy; timeout połączenia w connection stringu dłuższy niż czas wybudzenia; w razie potrzeby `minReplicas=1` po stronie API (to nie budzi bazy) |
| Baza u innego dostawcy niż compute: ruch między Azure `westeurope` a regionem Neona idzie publicznym internetem | P | N | Region Neona najbliższy `westeurope` (Frankfurt — potwierdzić przy zakładaniu projektu); `SSL Mode=Require` w connection stringu; connection string jako sekret Container Apps |
| Limit 0,5 GB na projekt w Neon Free | N | Ś | Tekst artykułów i historia odpowiedzi jednego użytkownika są daleko od limitu; przy otwartej rejestracji (FR-001) monitorować rozmiar bazy |
| .NET 8 bez wsparcia od 2026-11-10 | **P** | Ś | Powrót na .NET 10 jako warunek F-01; do tego czasu żadnych API z .NET 9+ |
| Visual Studio 2022 nie otworzy projektu po powrocie na .NET 10 | **P** | Ś | Przy powrocie: VS 2026, VS Code z C# Dev Kit albo Rider — decyzja autora (roadmap, otwarte pytanie 13) |
| Wywołania modelu z lokalnego środowiska idą na prawdziwy rachunek | Ś | N | Klucz z limitem wydatków u dostawcy; bez pętli ponawiania bez limitu w kodzie FR-007 |

> **Aktualizacja 2026-10-07 (S-08 `account-model-api-key`, PRD FR-012):** klucz modelu nie jest już konfiguracją aplikacji. Każde konto podaje własny klucz OpenAI w ustawieniach; aplikacja przechowuje go zaszyfrowany przez ASP.NET Core Data Protection, a pierścień kluczy leży w Postgresie (`data_protection_keys`, na Neonie po wdrożeniu). Nie ma globalnego klucza ani rezerwy na klucz autora, więc koszt modelu ponosi właściciel klucza — otwarta rejestracja przestaje być kosztem modelu na rachunku autora. Ryzyko „Wywołania modelu z lokalnego środowiska idą na prawdziwy rachunek” dotyczy odtąd wyłącznie własnego konta autora przy generatorze `OpenAI`. Kompromis: pierścień nie jest szyfrowany certyfikatem ani Key Vault (ostrzeżenie „No XML encryptor configured” przy starcie), więc pełny zrzut bazy zawiera szyfrogram i pierścień — do rewizji w F-01. Szczegóły wdrożeniowe: `context/deployment/deploy-plan.md`, baner.

Nieaktualne od tej zmiany: pozycja rejestru ryzyk „Darmowa oferta Postgresa wygasa po 12 miesiącach” (baza nie jest w Azure) oraz krok 5 w „Pierwsze kroki” (zastąpiony Neonem). Krok 1 zakłada budżet na istniejącej subskrypcji, nie na nowym koncie.

## Rekomendacja

**Wdrażaj na Azure Container Apps (plan Consumption), z Angularem na Azure Static Web Apps Free i bazą na Azure Database for PostgreSQL Flexible Server.**

Decydujące były dwie odpowiedzi z wywiadu: **minimalizacja kosztu jako priorytet** oraz **wymóg procesów żyjących poza requestem** (`has_background_jobs: true`, długie generowanie pytań w FR-007). Container Apps jako jedyna platforma na krótkiej liście spełnia oba naraz: darmowy grant 180 000 vCPU-s + 360 000 GiB-s + 2 mln requestów na subskrypcję miesięcznie pokrywa aplikację dla jednego użytkownika z ogromnym zapasem przy `minReplicas=0`, a **Container Apps Jobs (GA)** obsługują przetwarzanie w tle bez utrzymywania workera 24/7 — rozliczane wyłącznie za sekundy faktycznego wykonania. Postgres Flexible Server B1ms jest darmowy przez 12 miesięcy na nowym koncie, a Static Web Apps Free hostuje Angulara z własną domeną i odnawialnym SSL za $0. **Łączny koszt przez pierwszy rok: $0.**

> **Rejestr obrazów: GHCR, nie ACR — decyzja z 2026-09-21.** Bilans $0 trzyma się tylko wtedy, gdy obraz nie mieszka w Azure Container Registry: ACR nie ma darmowego poziomu (Basic $0,167/dobę ≈ $5/mc, ~$61/rok). Obrazy idą więc do **GitHub Container Registry jako pakiet publiczny** — publiczne pakiety GHCR są bezpłatne, bez limitu składowania i transferu, a Container Apps ciągną je anonimowo. Konsekwencja dla ścieżki deployu: **`az containerapp up --source .` odpada**, bo sam tworzy ACR; obraz budujemy lokalnie i podajemy przez `--image` (krok 4 w „Pierwsze kroki"). Cena decyzji: obraz jest publiczny — zawiera wyłącznie skompilowaną aplikację, bo connection string i klucz modelu są sekretami Container Apps — i odpada pull przez managed identity. Log Analytics mieści się w darmowym progu (pierwsze 5 GB ingestu miesięcznie na konto rozliczeniowe), czego aplikacja dla jednego użytkownika nie zbliży się do wyczerpania.

Ta decyzja zamyka **otwarte pytanie nr 5 z PRD** („wdrożenie pod publicznym adresem"). Odrzuca też — świadomie — pierwotny zapis `deployment_target: azure-app-service`, który według `tech-stack.md` był **pierwszą domyślną wartością karty rejestru przyjętą dlatego, że rozstrzygnięcie odłożono**, a nie decyzją. Kierunek Azure zostaje; zmienia się usługa: App Service → Container Apps. Powód jest jednoznaczny: App Service w wariancie darmowym (F1) ma limit 60 CPU-min/dobę, brak Always On, brak własnej domeny i brak TLS, więc nie uruchomi zadań w tle; wariant, który je uruchomi (B1, $13,14/mc), kosztuje od pierwszego dnia, a rollback przez sloty wymaga dopiero Standard ($69,35/mc). Container Apps dają rollback przez rewizje **za darmo na każdym poziomie**.

> **Zmiana w CLAUDE.md — wykonana.** Bullet o deployment targecie wskazuje Azure Container Apps, a zakres uprawnień service principala jest doprecyzowany (Contributor ograniczony do grupy zasobów projektu). Ten plik jest kontraktem decyzji; CLAUDE.md jest jego odbiciem w regułach dla agenta.

## Porównanie platform

Wszystkie ceny: USD, retail pay-as-you-go, **West Europe**, sprawdzone 2026-09-21.

### Twarde filtry — odrzucone przed punktacją

| Platforma | Powód odrzucenia |
|---|---|
| **Netlify** | Brak jakiegokolwiek runtime .NET (tylko TS/JS/Go). Brak deploymentu kontenerów — istnieją wyłącznie prośby o funkcję na forum. Background Functions kończą się po 15 min. Nie uruchomi serwera ASP.NET Core. |
| **Vercel** | Brak natywnego .NET; runtime'y to Node/Bun/Python/Rust/Go/Ruby/Wasm, a wspierane runtime'y społecznościowe to Bash/Deno/PHP. Jedyna droga to **Container Images (beta, za bramką uprawnień)**: stateless, request-driven, **scale-to-zero po 5 min bez ruchu**, max 300 s na Hobby. Odpada na twardym filtrze procesów trwałych. |
| **Cloudflare** | Workers nie wspierają .NET (JS/TS/Python/Rust + Wasm). **Cloudflare Containers są GA od 2026-04-13**, ale wymagają planu Workers Paid ($5/mc), `sleepAfter` domyślnie 10 min, a docs stwierdzają wprost: *„no guarantee any instance runs for a given duration"* — platforma może zatrzymać instancję. Dyskwalifikujące przy `has_background_jobs: true`. **Ponowna weryfikacja 2026-09-21: bez zmian.** Containers nadal nie mają darmowego poziomu; w $5/mc mieści się 375 vCPU-minut miesięcznie, podczas gdy Azure daje 3 000 za darmo. Cloudflare nie oferuje też własnego Postgresa — D1 to SQLite, a Hyperdrive to wyłącznie pooler do bazy zewnętrznej. |

Wszystkie trzy pozostają w pełni zdatne do hostowania **statycznego builda Angulara** — odrzucenie dotyczy wyłącznie backendu.

### Macierz punktowa — platformy po filtrach

| Platforma | CLI-first | Zarządzane | Docs dla agenta | Stabilne API deployu | MCP / integracja | Koszt/mc |
|---|---|---|---|---|---|---|
| **Azure Container Apps** | Pass | Pass | Partial | Pass | Partial | **$0 → $14,5** |
| **Render** | Pass | Pass | Partial | Pass | **Pass** | $6 → $13 |
| **Azure App Service** | Pass | Pass | Partial | Pass | Pass | $13 → $28 |
| **Railway** | Partial | Partial | Pass | Pass | Pass | $6–8 |
| **Fly.io** | Pass | Pass | Pass | Pass | Partial | $45–50 |

**Azure Container Apps** — *CLI-first: Pass.* `az containerapp up/update/revision *`, `az containerapp logs show`, `az containerapp job create/start/execution list` — wszystko GA, nic istotnego nie jest wyłącznie portalowe (portal ma wręcz luki: reguły skalowania TCP i uruchomienie joba z nadpisanym szablonem wymagają CLI/ARM). *Zarządzane: Pass* — brak systemu operacyjnego do łatania, TLS terminowany na froncie, KEDA i probes automatyczne. *Docs: Partial* — `MicrosoftDocs/azure-docs` jest publiczne i aktywne (~11k gwiazdek), ale `original_content_git_url` wskazuje na **prywatne** `azure-docs-pr`, więc mirror bywa w tyle; `learn.microsoft.com/llms.txt` i `azure.microsoft.com/llms.txt` zwracały **404** przy sprawdzeniu. *Deploy API: Pass* — niezmienne rewizje, tryb single domyślnie utrzymuje 100% ruchu na starej rewizji dopóki nowa nie przejdzie startup+readiness; rollback = przekierowanie ruchu na wcześniejszą rewizję, za darmo. *MCP: Partial* — oficjalny Azure MCP Server (`github.com/microsoft/mcp`, NuGet `Azure.Mcp`, npm `@azure/mcp`) ma dedykowaną stronę narzędzi Container Apps, ale indeks narzędzi w sekcji Containers wymienia ACR/AKS/Functions i **pomija Container Apps** — pokrycie nierówne, status GA niepotwierdzony wprost. Rekompensuje to oficjalny `Azure/container-apps-deploy-action` + `azure/login@v2` z OIDC.

**Render** — najmocniejsza historia narzędziowa dla agenta na całej liście: **MCP server GA od 2025-08-21** (`mcp.render.com/mcp`, ~25 narzędzi, wtyczka `render@claude-plugins-official` do Claude Code), plus agent skills przez `render skills install --tool claude`, plus `llms.txt` i `llms-full.txt` (1 MB). Zarządzany Postgres 13–18 z PITR. Traci na dwóch rzeczach: **zero oficjalnej dokumentacji .NET** (87 quickstartów frameworkowych, żaden dla .NET/C#/Blazor; `llms-full.txt` bez treści .NET — cały materiał jest firm trzecich) oraz polityka darmowego Postgresa, która kasuje instancję **wraz z danymi** 30 dni po utworzeniu + 14 dni karencji, bez backupów. Background workers nie mają darmowego tieru w ogóle. Realny koszt: $6/mc (darmowy web z usypianiem + płatny Postgres) do $13/mc (web Starter $7 + Postgres $6), a tygodniowe okno PITR wymaga workspace Pro → $38/mc.

**Azure App Service** — jedyna platforma z **natywnym, pierwszorzędnym runtime .NET 10 (GA od Ignite 2025, LTS do 2028-11-10)**: żadnego Dockerfile'a, dokumentacja Microsoftu, `appservice` jako dedykowany namespace w Azure MCP. Przegrywa na strukturze cenowej wobec priorytetu „minimalizacja kosztu": F1 jest darmowe, ale ma 60 CPU-min/dobę, **brak Always On** (a więc brak zadań w tle), zero własnych domen i brak TLS poza `*.azurewebsites.net`. Pierwszy sensowny poziom to B1 $13,14/mc, a **sloty deploymentowe — czyli czysty rollback przez swap — zaczynają się dopiero od Standard $69,35/mc**; Basic ich nie ma. Uwaga poboczna: runtime .NET 10 przeniesiono na obrazy Ubuntu (z Debiana), co wymaga weryfikacji pakietów natywnych.

**Railway** — najniższy koszt bieżący ($20/vCPU/mc + $10/GB RAM/mc → ~$6/mc usage; Hobby $5/mc zawiera $5 zużycia) i bardzo dobra ergonomia: `llms.txt` + `llms-full.txt` + markdown pod każdą stroną przez dopisanie `.md`, oficjalny MCP (`mcp.railway.com`, `railway setup agent --oauth` dla Claude Code), monorepo z per-service root directory, cron GA. Odpada z czołówki na dwóch punktach zderzających się z kontraktami projektu: **Postgres jest wprost opisany jako „unmanaged"**, a volume backups jako *„a newer feature that is still under development"* — to stoi w sprzeczności z guardrailem PRD *„raz zapisany artykuł i jego pytania pozostają dostępne"*. Do tego **nie istnieje `railway rollback`** — cofnięcie do poprzedniego deploymentu jest wyłącznie operacją z dashboardu, co łamie kryterium CLI-first. Dodatkowa niepewność: dokumentacja Railway mówi *„Railpack does not yet support .NET, so a Dockerfile is required"*, podczas gdy własny szablon „Minimal API .NET 10" twierdzi, że Railpack buduje go bez Dockerfile'a — traktować .NET na Railpacku jako faktycznie preview.

**Fly.io** — technicznie bardzo dobre dopasowanie (`fly launch` wykrywa .NET ≥6.0 przez parsowanie `TargetFramework`, `llms.txt` GA, udokumentowany wzorzec osobnej grupy `[processes]` dla workera, która nigdy się nie autostopuje) i **jedyna platforma z jawnie udokumentowaną pułapką procesów w tle**: proxy ocenia bezczynność wyłącznie po ruchu przychodzącym, więc *„maszyna wykonująca 20-minutowe zadanie i maszyna nicnierobiąca wyglądają identycznie"*. Odpada na koszcie przy priorytecie oszczędności: **darmowy tier zniesiony w 2024** (zostaje trial: 2 VM-godziny albo 7 dni), a **Managed Postgres startuje od $38/mc** + $0,28/GB storage. Realny MVP to ~$45–50/mc, czyli 3–8× drożej niż alternatywy. Warstwa danych jest dodatkowo w ruchu: niezarządzany Fly Postgres jest bez wsparcia, MPG v1 nie ma etykiety GA, **MPG v2 jest w becie i ograniczone do regionów `dfw` i `yyz`**, a partnerstwo z Supabase wygasło 2025-04-11. `flymcp` to repozytorium organizacji Fly z 4 commitami opisane jako wrapper dla Claude Desktop — eksperyment, nie produkt.

### Krótka lista

#### 1. Azure Container Apps (rekomendacja)

Wygrywa, bo jako jedyna godzi dwa wymagania, które w pozostałych opcjach się wykluczają: **zerowy koszt** i **przetwarzanie w tle**. Darmowy grant Consumption pokrywa 0,25 vCPU pracujące bez przerwy przez ~8,3 dnia miesięcznie — aplikacja dla jednego użytkownika nie zbliża się do tego pułapu, a `minReplicas=0` oznacza, że za bezczynność płacisz $0 (stawka idle, $0,000004/s, jest 8,5× niższa od active). Zadania w tle realizują **Container Apps Jobs** — zasób GA z wyzwalaczami Manual/Schedule/Event, oparty na KEDA, rozliczany wyłącznie za czas wykonania. To trafia dokładnie w kształt FR-007: użytkownik wkleja artykuł, job generuje pytania i kończy się, a użytkownik może odejść od ekranu i wrócić po gotowe. Rollback przez rewizje jest natychmiastowy i bezpłatny na każdym poziomie — przewaga nad App Service, gdzie ta sama zdolność kosztuje $69,35/mc. Kierunek Azure zachowuje ciągłość z zapisanym w projekcie targetem i daje najlepszą ścieżkę CI: `azure/login@v2` z federated credential OIDC, czyli **brak długożyciowego sekretu w repozytorium**, co wprost realizuje regułę „Tokens are scoped, not master keys".

#### 2. Render

Gdyby priorytetem był komfort agenta zamiast kosztu, Render byłby liderem. Ma najdojrzalszą powierzchnię narzędziową: MCP server GA z ~25 narzędziami i oficjalną wtyczką do Claude Code, agent skills instalowane jedną komendą, `render.yaml` jako deklaratywne IaC obejmujące web/worker/cron/static/bazę w jednym pliku, oraz pełny korpus docs w `llms-full.txt`. Zarządzany Postgres z ciągłym backupem i PITR jest jakościowo lepszy od „unmanaged" u Railway. Luka wobec rekomendacji jest dwuczęściowa: **koszt nie schodzi do zera** (darmowy Postgres to de facto 30-dniowy trial zakończony skasowaniem danych, a darmowych workerów nie ma wcale), oraz **brak jakiejkolwiek oficjalnej dokumentacji .NET** — przy autorze, który sam zadeklarował `can_judge_agent: false`, oznacza to, że agent buduje Dockerfile z materiałów firm trzecich bez autorytatywnego punktu odniesienia.

#### 3. Azure App Service

Traci do rekomendacji wyłącznie na strukturze cenowej, nie na jakości. Ma to, czego Container Apps nie mają: natywny runtime .NET 10 bez Dockerfile'a, pełną dokumentację Microsoftu dla dokładnie tego stacku, dedykowany namespace `appservice` w Azure MCP oraz sloty deploymentowe ze swapem jako najczystszym modelem rollbacku i `--action preview|swap|reset` do wymiany z podglądem. Gdyby budżet wynosił $70/mc, App Service na Standard byłby pierwszym wyborem. Przy priorytecie „minimalizacja kosztu" darmowy poziom F1 jest nie do użycia dla tego produktu (60 CPU-min/dobę, brak Always On, brak TLS na własnej domenie), a poziom użyteczny zaczyna się od $13,14/mc, rosnąc do $28/mc po wygaśnięciu darmowej oferty na Postgresa. Pozostaje naturalną ścieżką ucieczki, jeśli zimne starty scale-to-zero okażą się nie do zniesienia.

## Cross-check antybiasowy: Azure Container Apps

Cross-check przeprowadzono dwukrotnie — najpierw na pierwotnym liderze (Render), potem ponownie po zmianie rekomendacji na Container Apps w wyniku pytania o wariant zerokosztowy. Poniżej wersja dla platformy ostatecznie wybranej; ustalenia dotyczące Rendera zachowano w rejestrze ryzyk tam, gdzie są przenośne.

### Adwokat diabła — słabości

1. **Darmowy grant nie ma twardego sufitu, a rejestracja jest otwarta.** 180 000 vCPU-s wygląda bezpiecznie przy jednym użytkowniku, ale FR-001 przyjmuje ryzyko wprost: *„otwarta rejestracja zaprasza obcych — każde nowe konto to koszt generowania pytań na rachunku autora"*. Ten sam wektor uderza w compute, nie tylko w rachunek za model. Azure po wyczerpaniu grantu **nie zatrzymuje aplikacji — zaczyna naliczać**. Bez ręcznie założonego budżetu i alertu $0 zamienia się w rachunek bez ostrzeżenia.
2. **Zimny start scale-to-zero zderza się z wymaganiem niefunkcjonalnym.** `minReplicas=0` oznacza, że pierwszy request po okresie bezczynności to start kontenera plus start runtime'u .NET. PRD wymaga *„przejścia do kolejnego pytania bez zauważalnej zwłoki"* — w trakcie sesji aplikacja jest ciepła, ale **wejście do sesji to dokładnie ten zimny start**. Dodatkowo KEDA skaluje po ruchu przychodzącym, a sesja quizowa to seria krótkich, rozproszonych requestów — istnieje ryzyko skalowania w dół w trakcie.
3. **Jobs nie mają ingressu ani Dapr.** Dobre dla kosztu (rozliczane wyłącznie po stawce active, brak stawki idle), ale oznacza, że zadanie generujące pytania **nie może wystawić własnego endpointu postępu**. NFR wymaga, by *„przez cały czas trwania użytkownik widział oznakę postępu"*. Trzeba zapisywać postęp do bazy i odpytywać przez API — dodatkowa warstwa, której nie byłoby przy always-on workerze ze strumieniem zdarzeń.
4. **Darmowy Postgres to oferta powitalna, nie tier.** Wymaga **nowego** konta Azure i wygasa po 12 miesiącach; potem B1ms kosztuje $14,53/mc compute, a storage i backup są rozliczane osobno. Nie ma ścieżki „zostań za darmo" — jest „zapłać albo migruj bazę produkcyjną z danymi". Ta druga operacja mieści się w kategorii, którą CLAUDE.md klasyfikuje jako human-only.
5. **Największa powierzchnia do nauczenia się z całej krótkiej listy, przy samoocenie `can_judge_agent: false`.** Resource group, Container Apps Environment, rejestracja aplikacji w Entra, federated credentials z **case-sensitive** dopasowaniem subject, reguły firewalla na PG Flexible Server, reguły skalowania KEDA. Autor zadeklarował, że nie rozpozna momentu, w którym agent odchodzi od praktyki stacku — a to jest platforma oferująca najwięcej okazji, żeby odejść niezauważenie.
6. **Azure MCP pokrywa Container Apps nierówno.** Istnieje dedykowana strona narzędzi Container Apps, ale indeks narzędzi w sekcji Containers wymienia ACR/AKS/Functions i **pomija Container Apps**, a strony nie niosą ani banera preview, ani jawnego oświadczenia GA. Wybierając Container Apps zamiast App Service, świadomie bierzesz słabsze strukturalne wsparcie dla agenta (App Service ma pełny namespace `appservice`).

### Pre-mortem — jak to mogło się rozsypać

Pierwsze tygodnie były bezkosztowe i satysfakcjonujące — aplikacja spała, granty się nie wyczerpywały, rachunek pokazywał $0. Założenie brzmiało: „skoro darmowy grant pokrywa 8 dni ciągłej pracy, jeden użytkownik go nie ruszy". Potem projekt trafił na listę zgłoszeń kursu i dwadzieścia osób założyło konta, żeby zobaczyć, jak działa. Każda wkleiła po kilka artykułów. Zadania generujące ruszyły równolegle, KEDA rozbiła je na repliki, a grant wyparował w trzy dni. Drugie założenie — „Azure mnie zatrzyma, kiedy skończy się darmowe" — było fałszywe: naliczanie po prostu ruszyło dalej. Alert budżetowy nie istniał, bo nikt go nie założył; rachunek zobaczono przy kolejnym rozliczeniu.

Trzecie: żeby to naprawić szybko, agent dostał wcześniej service principal z rolą Contributor — ale przy zakładaniu środowiska wygodniej było nadać ją na poziomie subskrypcji, „tymczasowo". Autor nie miał jak ocenić, że to odejście od własnej reguły z CLAUDE.md, bo sam zapisał, że tego nie rozpozna. Tymczasowe zostało na stałe.

Czwarte: po dwunastu miesiącach wygasła darmowa baza. Migracja Postgresa z danymi produkcyjnymi poszła pod presją czasu, ręcznie, w nocy, bez próbnego przebiegu. Artykuły przetrwały; historia odpowiedzi zasilająca FR-011 — nie w całości.

### Nieznane niewiadome

- **Darmowy grant nie ma twardego capu i nie ma domyślnego alertu.** Subskrypcja pay-as-you-go po wyczerpaniu kredytu nalicza dalej, bez przerwy w działaniu. Budżet i alert trzeba założyć ręcznie, **zanim** cokolwiek pojedzie. Grant jest liczony **na subskrypcję na miesiąc kalendarzowy**, nie na aplikację.
- **`--max-inactive-revisions` oraz deployment labels to funkcje preview** — wymagają `--allow-preview true`. Domyślnie środowisko przechowuje **100 nieaktywnych rewizji**.
- **.NET Data Protection jest automatycznie konfigurowane na Container Apps** (.NET 8.0.4+, `autoConfigureDataProtection`) — cichy plus dla FR-002, o którym dowiesz się dopiero wtedy, gdy przeniesiesz się na wielo­instancyjny App Service i przestanie działać, bo tam magazyn kluczy trzeba okablować samodzielnie.
- **`az webapp up` jest oznaczone jako Deprecated** w bieżącej referencji CLI (podobnie `az webapp deployment source config-zip`). Agent sięgający po starszy tutorial App Service trafi na komendę wycofaną. Odpowiednikiem dla Container Apps jest `az containerapp up` (GA).
- **`llms.txt` Azure zwracało 404** przy sprawdzeniu 2026-09-21, a strony docs mają `original_content_git_url` wskazujący na **prywatne** repo `azure-docs-pr` — publiczny mirror `MicrosoftDocs/azure-docs` może być w tyle za treścią na stronie. Agent czytający docs Azure z GitHuba czyta wersję potencjalnie starszą.
- **Probes `exec` i gRPC nie są wspierane**; Container Apps samo dokłada TCP startup/liveness/readiness na porcie ingress, a ruch probe'ów nie jest rozliczany. Endpoint `/health` musi odpowiadać bez autoryzacji — co pokrywa się z wyjątkiem już zapisanym w CLAUDE.md.
- **Container Apps oczekują portu ustawionego przez `--target-port`, App Service przez zmienną `WEBSITES_PORT`.** To dwa różne mechanizmy dla tego samego problemu; obrazy .NET 8+ nasłuchują domyślnie na **8080**, nie na 80. Przeniesienie konfiguracji między tymi usługami nie jest kopiowaniem.

## Historia operacyjna

- **Preview deploys**: Container Apps nie mają natywnych środowisk per-PR. Model wbudowany to **rewizje**: `az containerapp update` tworzy nową rewizję, a w trybie multiple można kierować na nią część ruchu (`az containerapp ingress traffic set --revision-weight <rev>=10`). W trybie single (domyślnym) stara rewizja trzyma 100% ruchu, dopóki nowa nie przejdzie startup + readiness — zero-downtime bez konfiguracji. **Deployment labels, które dałyby stabilny URL per rewizja, są w preview.** Dla podglądu gałęzi alternatywą jest osobna aplikacja Container App w tym samym środowisku. Frontend na Static Web Apps Free ma **3 środowiska staging** w cenie.
- **Sekrety**: `az containerapp secret set --secrets modelkey=<wartość>`, referowane z definicji kontenera jako `secretref:modelkey`; docelowo referencja do Key Vault przez managed identity. Klucz modelu dla FR-007 czytany z konfiguracji, nigdy z kodu. W CI **żaden długożyciowy sekret nie jest przechowywany**: `azure/login@v2` używa federated credential OIDC (`permissions: id-token: write` + credential na aplikacji Entra lub user-assigned managed identity; **dopasowanie subject jest case-sensitive**). Rotacja klucza modelu i hasła administratora Postgresa — ręcznie, w portalu.
- **Rollback**: `az containerapp ingress traffic set --name rewise-api --resource-group rg-rewise --revision-weight <poprzednia-rewizja>=100`, ewentualnie `az containerapp revision activate` dla rewizji dezaktywowanej. Czas cofnięcia: sekundy, koszt: zero, dostępne na każdym poziomie cenowym. **Zastrzeżenie danych: rollback przywraca obraz, nie schemat bazy.** Migracje EF Core nie cofają się same — dotyczy to w szczególności kolumny `is_post_add` w tabeli odpowiedzi, której rozróżnienia nie da się odtworzyć po fakcie. Migracje uruchamiać osobnym krokiem przed przełączeniem ruchu, nigdy przy starcie aplikacji.
- **Zatwierdzenie**: ręcznie, przez człowieka — utworzenie i usunięcie grupy zasobów, usunięcie serwera Postgres, rotacja hasła administratora bazy i klucza modelu, każde przypisanie roli poza grupą zasobów, podniesienie planu. Agent bez nadzoru: `az containerapp update` (nowa rewizja), `az containerapp ingress traffic set` w obrębie istniejących rewizji, `az containerapp job start`, odczyt logów i metryk, ustawianie niewrażliwych zmiennych środowiskowych. **Service principal: rola Contributor ograniczona do grupy zasobów projektu — nigdy Owner, nigdy na poziomie subskrypcji.** Service principal i rejestracja aplikacji w Entra są bezpłatne (Entra ID Free jest wliczone w każdą subskrypcję).
- **Logi**: `az containerapp logs show --name rewise-api --resource-group rg-rewise --follow --tail 100` dla strumienia na żywo; `az containerapp job execution list --name <job>` dla historii wykonań zadań; `az monitor log-analytics query` dla zapytań historycznych. Wszystko GA i tylko do odczytu w tym kształcie.

## Rejestr ryzyk

| Ryzyko | Źródło | Prawd. | Wpływ | Mitygacja |
|---|---|---|---|---|
| Wyczerpanie darmowego grantu bez ostrzeżenia; naliczanie idzie dalej | Adwokat diabła / Nieznane niewiadome | Ś | W | Założyć Azure Budget z alertem na $1 i $10 **przed pierwszym deployem**; ustawić `--max-replicas` na zadaniach generujących, żeby ograniczyć równoległość |
| Otwarta rejestracja (FR-001) zamienia się w wektor kosztowy — obce konta palą grant i budżet modelu | Pre-mortem + guardrail PRD | Ś | W | Limit liczby artykułów na konto na dobę; monitoring liczby wykonań joba; świadomie przyjęte w PRD, ale teraz z progiem alertowym. **Aktualizacja 2026-10-07:** część „budżet modelu” zamknięta przez S-08 (FR-012) — każde konto generuje własnym kluczem, aplikacja nie ma klucza autora; część „grant compute” zostaje (budżet z alertami, `--max-replicas`, rate limiting w F-01) |
| Zimny start scale-to-zero psuje wejście do sesji (NFR „bez zauważalnej zwłoki") | Adwokat diabła | W | Ś | Zmierzyć realny czas pierwszego requestu; jeśli >3 s — `minReplicas=1` (~$5,6/mc przy głównie bezczynnej aplikacji) albo publikacja self-contained / ReadyToRun dla skrócenia startu .NET |
| Zadanie w tle nie może wystawić postępu (brak ingressu w Jobs) vs NFR „oznaka postępu" | Adwokat diabła | W | Ś | Zaprojektować tabelę stanu generowania od pierwszej migracji; API odczytuje postęp, frontend odpytuje. Decyzja architektoniczna, nie obejście |
| Rollback nie cofa migracji — utrata rozróżnienia `is_post_add` | Nieznane niewiadome + reguła CLAUDE.md | Ś | **W** | Migracje jako osobny krok przed przełączeniem ruchu, nigdy przy starcie; kolumna `is_post_add boolean not null` obecna w **pierwszej** migracji tabeli odpowiedzi |
| ~~Darmowa oferta Postgresa wygasa~~ *(nieaktualne od 2026-09-28 — baza na Neon, zob. sekcja „Aktualizacja”)* po 12 miesiącach → wymuszona migracja lub $14,53/mc | Adwokat diabła / Pre-mortem | **P** | Ś | Wpisać datę wygaśnięcia do kalendarza w dniu utworzenia bazy. Miejsce lądowania jest już wskazane: **Neon Free** — 0,5 GB na projekt, 100 CU-h/mc, bezterminowo, dane nie znikają, compute usypia po 5 min. Decyzja „płacić vs migrować" na 60 dni przed wygaśnięciem, nie w dniu. Uwaga przy migracji: Neon usypia niezależnie od `minReplicas=0`, więc wejście do sesji zbierze **dwa zimne starty naraz** |
| Service principal dostaje szerszy zakres „tymczasowo" i tak zostaje | Pre-mortem | Ś | **W** | Zakres nadać raz, przy tworzeniu grupy zasobów, ręcznie; zapisać wynik `az role assignment list` w repozytorium jako punkt odniesienia do audytu |
| Rozjazd portów: `--target-port` (Container Apps) vs `WEBSITES_PORT` (App Service), obrazy .NET 8+ na 8080 | Nieznane niewiadome | Ś | N | `--target-port 8080` w komendzie tworzącej; `ASPNETCORE_HTTP_PORTS=8080` jawnie w Dockerfile; nie kopiować konfiguracji między usługami Azure |
| Agent czyta nieaktualne docs Azure (mirror za prywatnym repo, `llms.txt` 404) | Nieznane niewiadome | Ś | N | Traktować `learn.microsoft.com` jako źródło prawdy, GitHub-owy mirror jako wygodę; weryfikować komendy przez `az <grupa> --help` |
| Azure MCP pokrywa Container Apps nierówno; status GA niepotwierdzony | Wynik researchu | Ś | N | Oprzeć pętlę operacyjną na `az` CLI (GA, kompletne), MCP traktować jako udogodnienie; `Azure/container-apps-deploy-action` jako ścieżka CI |
| Funkcje preview w ścieżce deploymentu (deployment labels, `--max-inactive-revisions`) | Wynik researchu | N | N | Nie opierać na nich rollbacku ani podglądu; rollback przez wagi ruchu, który jest GA |
| Pierwszy `docker push` tworzy pakiet GHCR jako **prywatny** — anonimowy pull z Container Apps kończy się błędem | Docs GitHuba, 2026-09-21 | **P** | N | Po pierwszym pushu przestawić widoczność pakietu na Public, **zanim** pójdzie `az containerapp up`; alternatywnie podać `--registry-server ghcr.io` z użytkownikiem i tokenem |
| Obraz w GHCR jest publiczny; push wymaga **klasycznego** PAT z `write:packages` (tokeny fine-grained nie obsługują Packages) — czyli długożyciowego sekretu | Decyzja o rejestrze 2026-09-21 | **P** | N | W obrazie wyłącznie skompilowana aplikacja; connection string i klucz modelu jako sekrety Container Apps, nigdy w warstwach. PAT w zmiennej środowiskowej, podawany przez `--password-stdin` — nigdy w repozytorium ani w konwersacji. Docelowo zastąpiony przez `GITHUB_TOKEN` w Actions (krok 8), co znosi sekret całkowicie |
| Prywatny pakiet GHCR na planie Free ma limit 500 MB składowania i 1 GB transferu/mc | Docs GitHuba, 2026-09-21 | N | N | Nie dotyczy, dopóki pakiet jest publiczny (bez limitów). Gdyby kiedyś wrócić na prywatny — obraz `aspnet:10.0` z aplikacją zjada istotną część 500 MB przy kilku tagach; wtedy czyścić stare tagi |
| HTTPS terminowane na froncie — aplikacja widzi zwykły HTTP | Wynik researchu | **P** | Ś | `UseForwardedHeaders` z `X-Forwarded-For`/`X-Forwarded-Proto` od pierwszego endpointu; inaczej przekierowania i ciasteczka dla FR-002 zachowają się błędnie |

Legenda: P = pewne/wysokie, W = wysokie, Ś = średnie, N = niskie.

## Pierwsze kroki

Komendy zweryfikowane wobec tego stacku (.NET 10, ASP.NET Core minimal API), nie wobec ogólnych tutoriali platformy.

> **Sprostowanie stanu maszyny (2026-09-21).** `bootstrap-verification/verification.md` zapisał SDK 10.0.302, ale na maszynie deweloperskiej **.NET 10 SDK nie jest zainstalowane** — najwyższy dostępny to 9.0.316, więc `dotnet build` zwraca `NETSDK1045`. Wdrożenia to nie blokuje, bo build odbywa się w obrazie `mcr.microsoft.com/dotnet/sdk:10.0`; blokuje wyłącznie lokalne `dotnet build` / `dotnet run` i `rewise.http`. Zgodnie z CLAUDE.md rozwiązaniem jest doinstalowanie SDK, nigdy obniżenie `TargetFramework`.
>
> **Aktualizacja 2026-09-28:** autor pracuje w Visual Studio 2022, które oficjalnie nie wspiera .NET 10, więc projekt chwilowo przechodzi na .NET 8 (decyzja autora, zob. sekcja „Aktualizacja 2026-09-28”). Reguła „nie obniżać `TargetFramework`” obowiązuje dalej poniżej `net8.0`.

1. **Zabezpieczyć budżet, zanim cokolwiek powstanie.** ~~Założyć subskrypcję na nowym koncie Azure (warunek darmowej oferty Postgresa)~~ — *nieaktualne od 2026-09-28: istniejąca subskrypcja autora, baza na Neon.* Na tej subskrypcji założyć Budget z alertem: Cost Management → Budgets, próg $1 i $10. To pierwszy krok, nie ostatni — pre-mortem pokazuje, dlaczego.

2. **Grupa zasobów i środowisko.** Te operacje wykonać ręcznie — tworzą granicę uprawnień, do której zostanie przypięty service principal:
   ```
   az extension add --name containerapp --upgrade
   az provider register --namespace Microsoft.App
   az provider register --namespace Microsoft.OperationalInsights
   az group create --name rg-rewise --location westeurope
   az containerapp env create --name env-rewise --resource-group rg-rewise --location westeurope
   ```
   Środowisko wyłącznie Consumption **nie ma opłaty za zarządzanie** (miesięczna stawka $0,143/h dotyczy planu Dedicated i prywatnych endpointów).

3. **Dockerfile wielostopniowy, port 8080.** `mcr.microsoft.com/dotnet/sdk:10.0` do budowania, `mcr.microsoft.com/dotnet/aspnet:10.0` jako runtime. Obrazy .NET 8+ domyślnie nasłuchują na 8080 — ustawić to jawnie (`ASPNETCORE_HTTP_PORTS=8080`) i nie wiązać Kestrela z localhostem. TLS kończy się na froncie Container Apps, więc **nie** uruchamiać HTTPS ani dev-certów w kontenerze; zamiast tego `UseForwardedHeaders` w `Program.cs`. Warstwy `restore` uporządkować przed kopiowaniem kodu, żeby cache builda działał.

4. **Pierwszy deploy — obraz z GHCR.** Nie używać `az containerapp up --source .`: ta ścieżka zakłada Azure Container Registry i sama go tworzy, co wyprowadza projekt z bilansu $0. Obraz budujemy lokalnie i wypychamy do GHCR:
   ```
   docker build -t ghcr.io/<uzytkownik>/rewise-api:0.1.0 .
   printf '%s' "$GHCR_PAT" | docker login ghcr.io -u <uzytkownik> --password-stdin
   docker push ghcr.io/<uzytkownik>/rewise-api:0.1.0
   ```
   `GHCR_PAT` to **klasyczny** personal access token z zakresem `write:packages` — tokeny fine-grained nie obsługują Packages. Token żyje w zmiennej środowiskowej i wchodzi przez `--password-stdin`; nigdy w repozytorium, nigdy w konwersacji.

   **Zanim pójdzie deploy, przestawić widoczność pakietu na Public** (GitHub → Packages → rewise-api → Package settings). Pierwszy push tworzy pakiet prywatny, a wtedy anonimowy pull z Container Apps kończy się błędem.

   ```
   az containerapp up --name rewise-api --resource-group rg-rewise \
     --environment env-rewise \
     --image ghcr.io/<uzytkownik>/rewise-api:0.1.0 \
     --target-port 8080 --ingress external
   az containerapp update --name rewise-api --resource-group rg-rewise \
     --min-replicas 0 --max-replicas 2
   ```
   Warunek wstępny z reguł projektu jest już spełniony: `/weatherforecast` i rekord `WeatherForecast` usunięte, `/health` jest jedynym endpointem na poziomie głównym (obsługuje też automatyczne probes). Właściwe endpointy rejestrować w `app.MapGroup("/api").RequireAuthorization()` — grupa powstaje dopiero z pierwszym endpointem domenowym, bo `RequireAuthorization()` bez zarejestrowanego schematu uwierzytelniania wywraca aplikację w runtime.

5. ~~**Postgres w ramach darmowej oferty.**~~ *Zastąpione 2026-09-28: baza na **Neon Free** (projekt w regionie najbliższym `westeurope`, connection string z `SSL Mode=Require` jako sekret Container Apps, Npgsql bez zmian). Założenie projektu Neon to krok ręczny autora w fazie końcowej. Pierwotny tekst:* `az postgres flexible-server create` na poziomie Burstable **B1ms** (750 h/mc + 32 GB przez 12 miesięcy na nowym koncie). Connection string wstawić jako sekret Container Apps, nie jako zwykłą zmienną. Przy pierwszym podpięciu bazy podmienić dostawcę EF Core na **Npgsql**. Datę wygaśnięcia oferty zapisać w kalendarzu tego samego dnia.

6. **Zadanie generujące pytania (FR-007) jako Container Apps Job.** `az containerapp job create` z wyzwalaczem Event lub Manual, `--replica-timeout` dobrany do najdłuższego realnego generowania. Artykuł zapisywać do bazy **przed** wywołaniem modelu — nieudane generowanie nie może skasować treści, która już istniała. Job nie ma ingressu, więc postęp zapisywać do tabeli stanu, którą odczytuje API.

7. **Angular osobno.** `ng new` w dedykowanym katalogu z własnym `package.json`, hosting na **Azure Static Web Apps Free** ($0, 2 własne domeny, odnawialne SSL, 3 środowiska staging, limit 250 MB, brak SLA). Granica z backendem to HTTP plus token bearer — bez `UseStaticFiles` serwującego build Angulara i bez współdzielonego projektu DTO.

8. **CI bez długożyciowego sekretu.** `azure/login@v2` z federated credential OIDC (`permissions: id-token: write`) + `Azure/container-apps-deploy-action`. Service principal z rolą **Contributor ograniczoną do `rg-rewise`**. Uwaga: dopasowanie `subject` w federated credential jest case-sensitive. Ten krok znosi też ostatni długożyciowy sekret po stronie rejestru: build w Actions loguje się do GHCR wbudowanym `GITHUB_TOKEN` (`permissions: packages: write`), więc klasyczny PAT z kroku 4 przestaje być potrzebny i można go unieważnić.

## Poza zakresem

Niniejsze badanie nie obejmowało:
- Konfiguracji obrazów Docker (poza wskazaniem portu i obrazów bazowych wymaganych do oceny platformy)
- Budowy pipeline'ów CI/CD
- Architektury produkcyjnej: wieloregionowości, wysokiej dostępności, disaster recovery, zobowiązań SLA
- Wyboru dostawcy modelu językowego i kosztu wywołań dla FR-007 — to osobna decyzja, choć dzieli z tą platformą rejestr ryzyk kosztowych
