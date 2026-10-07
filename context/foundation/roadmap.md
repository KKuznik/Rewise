---
project: Rewise
version: 1
status: draft
created: 2026-09-23
updated: 2026-10-07
prd_version: 1
main_goal: speed
top_blocker: time
milestone_id: first-full-review-loop
milestone_seq: 1
milestone_status: open
---

# Roadmap: Rewise

> Wyprowadzona z `context/foundation/prd.md` (v1) + automatycznie sprawdzonego stanu kodu.
> Edycja w miejscu; archiwizacja, gdy dokument zostanie zastąpiony.
> Pozycje poniżej są ułożone w kolejności zależności. Tabela „At a glance” jest indeksem.

## Milestone

**M-1: Pierwszy pełny przepływ powtórek** — Status: open

- **Intent:** Autor przechodzi cały minimalny przepływ z PRD — konto, logowanie, wklejenie artykułu, pytania, test do artykułu, sesja przekrojowa z doborem pytań i wynik — i może zacząć miesiąc realnego używania, od którego zależy kryterium główne.
- **Source materials:** `context/foundation/prd.md` (v1)
- **Done when:** every F-NN and S-NN below is `done`.
- **Scope anchors:** FR-001–FR-012 (FR-012 dodane 2026-10-07 z S-08), US-01 (kroki 1–7 minimalnego przepływu z sekcji Kryteria sukcesu).

## Vision recap

Wartościowe artykuły trafiają do zakładek i tam zostają; po kilku tygodniach zostaje tylko świadomość, że „coś o tym czytałem”. Rewise ma wymuszać powrót do przeczytanego materiału: użytkownik wkleja tekst, aplikacja generuje z niego pytania jednokrotnego wyboru, a okresowa sesja przekrojowa podsuwa częściej to, co pamięta słabiej. Wartość mierzy się realnym użyciem przez autora, nie porównaniem z Anki.

## North star

**S-02: Użytkownik wkleja artykuł i dostaje wygenerowane z niego pytania** — gwiazda przewodnia, czyli najmniejszy przepływ od początku do końca, którego działanie dowodzi, że pomysł na produkt się broni; ustawiona tak wcześnie, jak pozwalają zależności, bo wszystko dalej ma sens tylko wtedy, gdy pytania faktycznie odnoszą się do treści wklejonego tekstu. Przy celu `speed` to też najwcześniejszy moment, w którym autor dostaje coś, czego może używać.

## At a glance

| ID   | Change ID                         | Outcome (user can …)                                                                 | Prerequisites | PRD refs                    | Status   |
| ---- | --------------------------------- | ------------------------------------------------------------------------------------ | ------------- | --------------------------- | -------- |
| F-03 | local-dev-environment             | (foundation) API na .NET 8 uruchamia się z VS 2022 i łączy z lokalnym Postgresem w Dockerze | —       | FR-003 (baza), NFR 3        | done |
| F-01 | api-first-deploy                  | (foundation) API działa pod publicznym adresem i przechodzi produkcyjny przegląd     | S-01…S-08 (faza końcowa) | Otwarte pytanie 5, NFR 3 | deferred |
| F-02 | frontend-shell                    | (foundation) osobny frontend rozmawia z API wyłącznie przez HTTP                     | —             | Access Control              | done |
| S-01 | account-registration-and-login    | użytkownik zakłada konto, loguje się, wylogowuje i widzi swoją pustą bibliotekę      | F-02, F-03    | FR-001, FR-002, FR-003      | done |
| S-02 | article-paste-question-generation | użytkownik wkleja artykuł i po wygenerowaniu w tle widzi pytania do niego            | S-01          | US-01, FR-004, FR-007, FR-003 | done |
| S-03 | post-add-article-test             | użytkownik od razu po dodaniu przechodzi test do artykułu i widzi wynik              | S-02          | US-01, FR-008               | done |
| S-04 | article-library-list              | użytkownik przegląda listę artykułów i uruchamia test do wybranego                   | S-03          | FR-005, FR-008              | done |
| S-05 | cross-library-session             | użytkownik jednym przyciskiem uruchamia sesję z całej biblioteki i widzi licznik wyników | S-03       | FR-009, FR-010              | done |
| S-06 | adaptive-question-selection       | użytkownik w kolejnej sesji dostaje pytania dobrane według swojej historii odpowiedzi | S-05          | FR-011                      | done |
| S-07 | exclude-article-from-draw         | użytkownik wyłącza artykuł z losowania, zachowując historię odpowiedzi               | S-04, S-05    | FR-006                      | done |
| S-08 | account-model-api-key             | użytkownik zapisuje w ustawieniach własny klucz OpenAI, którym generowane są pytania z jego artykułów | S-02 | FR-012, FR-001, FR-007, FR-003 | done |

## Streams

Pomoc w nawigacji — grupuje pozycje o wspólnym łańcuchu zależności. Kanoniczna kolejność nadal żyje w grafie zależności poniżej; ta tabela to proponowana kolejność czytania równoległych torów.

| Stream | Theme                   | Chain                                  | Note                                                                                  |
| ------ | ----------------------- | -------------------------------------- | ------------------------------------------------------------------------------------- |
| A      | Konta i generowanie     | `F-03` + `F-02` → `S-01` → `S-02` → `S-03` | Ścieżka do gwiazdy przewodniej; przy celu `speed` idzie pierwsza i bez objazdów. `F-03` i `F-02` można robić równolegle. |
| B      | Sesja przekrojowa       | `S-05` → `S-06`                        | Dołącza do toru A w `S-03`; realizuje kryterium główne (powroty, malejące błędy).     |
| C      | Biblioteka              | `S-04` → `S-07`                        | Dołącza do toru A w `S-03`; `S-07` czeka dodatkowo na `S-05` z toru B.                |
| D      | Wdrożenie               | `F-01`                                 | **Faza końcowa** (decyzja 2026-09-28): praca na komputerze firmowym, więc nic nie wychodzi na zewnątrz, dopóki cały przepływ nie działa lokalnie. Przed wdrożeniem powrót na .NET 10. |

## Baseline

Co jest już w kodzie na dzień `2026-09-23` (sprawdzone automatycznie + potwierdzone przez użytkownika).
Fundamenty poniżej zakładają ten stan i NIE stawiają tych warstw od nowa.

- **Frontend:** absent — brak katalogu frontendu i `package.json`; tech-stack.md zapowiada osobny frontend dodawany jedną komendą oficjalnego CLI.
- **Backend / API:** partial — minimal API z jedynym endpointem `/health` (`Program.cs:29`); grupa `/api` z autoryzacją jeszcze nie istnieje.
- **Data:** absent — brak warstwy dostępu do bazy, dostawcy Postgresa i migracji (`rewise.csproj` ma wyłącznie pakiet OpenApi).
- **Auth:** absent — brak schematu uwierzytelniania; obecne jest tylko `UseForwardedHeaders` przygotowane pod ciasteczka (`Program.cs:10`).
- **Deploy / infra:** partial — `Dockerfile` i pre-flight lokalny gotowe (od 2026-09-28 na `sdk:8.0`/`aspnet:8.0`); wdrożenie na Azure wstrzymane do fazy końcowej (`context/deployment/deploy-plan.md`); brak CI i repozytorium git; brak lokalnego Postgresa w Dockerze (zakres F-03).
- **Aktualizacja 2026-09-28:** faza tylko lokalna (komputer firmowy, bez `git push` i publikacji); Visual Studio 2022, więc chwilowo .NET 8; baza docelowo na Neon Free; Azure z istniejącego konta autora, bez oferty powitalnej. Szczegóły: `context/foundation/infrastructure.md`, sekcja „Aktualizacja 2026-09-28”.
- **Observability:** absent — tylko domyślne logowanie frameworka; brak śledzenia błędów i metryk.

## Foundations

### F-01: Pierwsze wdrożenie API

- **Outcome:** (foundation) obraz API działa pod publicznym adresem, łączy się z bazą na Neon, przeszedł przegląd weryfikacyjny i ma zmierzony czas zimnego startu.
- **Change ID:** api-first-deploy
- **PRD refs:** Otwarte pytanie 5, NFR 3
- **Unlocks:** publiczny adres potrzebny, żeby miesiąc używania z kryterium głównego w ogóle mógł się zacząć; pomiar zimnego startu (kontener + wybudzenie bazy Neon), który rozstrzyga niewiadomą wydajności w S-05.
- **Prerequisites:** cały przepływ S-01…S-08 działa lokalnie (faza końcowa).
- **Parallel with:** —
- **Blockers:**
  - Decyzja autora z 2026-09-28: nic nie jest publikowane z komputera firmowego przed fazą końcową.
  - Powrót z .NET 8 na .NET 10 (koniec wsparcia .NET 8: 2026-11-10) — wymaga VS 2026 albo innego IDE.
  - Krok 0 z `deploy-plan.md` na **istniejącej** subskrypcji autora — budżet z alertami, Azure CLI, `az login`, grupa zasobów, środowisko, token do rejestru obrazów — plus projekt na Neon Free. Operacje wyłącznie ręczne.
- **Unknowns:**
  - Czy wybudzenie bazy Neon (usypia po 5 min) razem z zimnym startem kontenera mieści się w „bez zauważalnej zwłoki”? — Owner: autor. Block: no (rozstrzyga pomiar w tym kroku).
- **Z S-02 (do planu F-01):** generowanie pytań działa dziś jako `GenerationWorker` (`BackgroundService`) w procesie API; F-01 dodaje punkt wejścia Container Apps Job, który woła ten sam `GenerationProcessor` (i wyłącza worker w API przez `Generation:WorkerEnabled=false`). ~~Klucz modelu wchodzi jako sekret Container Apps `OpenAI__ApiKey` (`secretref`) razem z pierwszą rewizją — bez niego API z generatorem OpenAI nie startuje, a `Generation:Generator=Sample` jest poza Development odrzucany.~~ **Nieaktualne od S-08 (2026-10-07):** nie ma globalnego klucza modelu ani sekretu `OpenAI__ApiKey` — API startuje bez klucza, a każde konto zapisuje własny klucz w ustawieniach (FR-012); `Generation:Generator=Sample` nadal jest poza Development odrzucany. Zamiast tego F-01 wymaga trwałości tabeli `data_protection_keys` na Neonie (pierścień Data Protection szyfruje zapisane klucze kont i chroni tokeny bearer — jego utrata wylogowuje wszystkich i unieważnia wszystkie klucze) oraz migracji `AddAccountApiKeys` wykonanej osobnym krokiem przed pierwszą rewizją; Job generujący (osobny proces) musi czytać ten sam pierścień — ta sama baza i `SetApplicationName("rewise")` — inaczej nie odszyfruje kluczy kont.
- **Z S-02 impl-review (F6, przed publicznym adresem):** `GET /api/articles` nie ma paginacji ani limitu — dodać limit albo kursor, skoro rejestracja jest otwarta; `GenerationWorker` przy niedostępnej bazie loguje `LogError` z pełnym stosem co `PollIntervalSeconds` — dodać backoff albo dławienie powtarzanych błędów, zanim logi trafią do Log Analytics (próg 5 GB/mc).
- **Risk:** Plan istnieje w `deploy-plan.md`, ale w chwili wdrożenia wymaga aktualizacji pod Neon i .NET 10. Przesunięcie na koniec oznacza, że problemy platformy (prywatny pakiet obrazu, pętla przekierowań, zimny start) wyjdą dopiero po zbudowaniu całego przepływu — mitygacją jest profil `full` w Compose z F-03, który uruchamia ten sam obraz lokalnie.
- **Status:** deferred

### F-02: Szkielet frontendu

- **Outcome:** (foundation) frontend w osobnym katalogu z własnym manifestem pakietów uruchamia się lokalnie i odpytuje `/health` API przez HTTP.
- **Change ID:** frontend-shell
- **PRD refs:** Access Control
- **Unlocks:** S-01 (ekrany rejestracji i logowania); ścieżka weryfikacji granicy dwóch runtime'ów (HTTP + token bearer), bez której nie da się sprawdzić żadnego plasterka od interfejsu do bazy.
- **Prerequisites:** —
- **Parallel with:** F-03
- **Blockers:** —
- **Unknowns:** —
- **Risk:** Wydzielony, bo koszt dwóch runtime'ów został w tech-stack.md nazwany wprost i przy ryzyku `time` lepiej zapłacić go osobno, niż dokładać do plasterka z kontami; świadomie minimalny — bez ekranów domenowych, bez hostingu produkcyjnego, bez współdzielonego projektu DTO.
- **Status:** done

### F-03: Lokalne środowisko deweloperskie

- **Outcome:** (foundation) projekt celuje w .NET 8 i buduje się w Visual Studio 2022; `docker compose up -d` stawia lokalnego Postgresa; API uruchomione z VS łączy się z nim przez Npgsql, a `dotnet ef database update` przechodzi na pustej bazie.
- **Change ID:** local-dev-environment
- **PRD refs:** FR-003 (warstwa danych, na której stanie bariera izolacji), NFR 3
- **Unlocks:** S-01 (pierwsza tabela, konta, grupa `/api`); lokalny odpowiednik ścieżki wdrożenia (ten sam obraz w profilu Compose `full`).
- **Prerequisites:** —
- **Parallel with:** F-02
- **Blockers:** —
- **Unknowns:**
  - ~~Wersja Postgresa w Compose — dopasować do domyślnej w Neon (potwierdzić przy planowaniu).~~ **Rozstrzygnięte przy planowaniu:** Postgres 18 — domyślna wersja nowych projektów Neon od 2026-06-05; ten sam obraz `postgres:18` w Compose i w Testcontainers. — Owner: autor. Block: no.
  - ~~Lokalny `git init` bez remote'a — przed czy po F-03?~~ **Rozstrzygnięte:** repozytorium już istnieje (lokalne, bez remote'a) — przed F-03. — Owner: autor. Block: no.
- **Scope (ustalone 2026-09-28):**
  - ~~`TargetFramework` → `net8.0`; `Dockerfile` → `sdk:8.0` / `aspnet:8.0`; OpenAPI; `KnownIPNetworks` → `KnownNetworks`; audyt pakietów.~~ **Zrobione 2026-09-28:** `Microsoft.AspNetCore.OpenApi` zastąpiony przez `Swashbuckle.AspNetCore` 10.2.3 (`/swagger` tylko w Development); build bez ostrzeżeń, `dotnet list package --vulnerable --include-transitive` czyste, `/health` → 200 z `dotnet run` i z obrazu `aspnet:8.0` (uid 1654, port 8080).
  - `docker-compose.yml` z usługą `postgres` (nazwany wolumen) i opcjonalnie `pgadmin`; hasło w nieskomitowanym `.env`; profil `full` uruchamiający API z `Dockerfile`.
  - Connection string i prawdziwy klucz modelu w `dotnet user-secrets`. **Zmiana przy planowaniu:** w F-03 tylko connection string (`ConnectionStrings:Rewise`); klucz modelu przesunięty do S-02, bo dostawca modelu jest nierozstrzygnięty (otwarte pytanie 11). *Od S-08 (2026-10-07) klucza modelu nie ma w `user-secrets` — każde konto wpisuje własny w ustawieniach.*
  - Npgsql + EF Core, `dotnet-ef` jako narzędzie lokalne; bez `Database.Migrate()` w `Program.cs`.
- **Risk:** Wydzielony, bo zmiana wersji .NET i pierwsze podpięcie bazy dotykają każdego kolejnego plasterka. .NET 8 traci wsparcie 2026-11-10, więc kod nie może sięgać po API z .NET 9+ — wtedy powrót na .NET 10 to sama zmiana `TargetFramework` i obrazów.
- **Status:** done

## Slices

### S-01: Konto, logowanie i pusta biblioteka

- **Outcome:** użytkownik zakłada konto, loguje się, wylogowuje i po zalogowaniu widzi swoją (pustą) bibliotekę.
- **Change ID:** account-registration-and-login
- **PRD refs:** FR-001, FR-002, FR-003
- **Prerequisites:** F-02, F-03
- **Parallel with:** —
- **Blockers:** —
- **Unknowns:**
  - Własna obsługa tożsamości w API czy zewnętrzny dostawca tożsamości? — Owner: autor. Block: no.
  - Czy już tu wprowadzić limit artykułów na konto na dobę (rejestr ryzyk: otwarta rejestracja jako wektor kosztowy)? — Owner: autor. Block: no.
- **Risk:** Pierwszy plasterek wprowadza bazę, uwierzytelnianie i grupę `/api` z filtrem dostarczającym id konta — to tu bariera izolacji kont (FR-003) musi powstać jako mechanizm, nie konwencja, bo każde późniejsze zapytanie z niej korzysta.
- **Status:** done

### S-02: Wklejenie artykułu i wygenerowanie pytań

- **Outcome:** użytkownik wkleja treść artykułu, widzi postęp generowania (także po powrocie do ekranu) i dostaje zestaw pytań jednokrotnego wyboru opartych na tym tekście; nieudane generowanie zostawia zapisany artykuł.
- **Change ID:** article-paste-question-generation
- **PRD refs:** US-01, FR-004, FR-007, FR-003
- **Prerequisites:** S-01
- **Parallel with:** —
- **Blockers:** —
- **Unknowns:**
  - ~~Który dostawca modelu językowego i jaki koszt wywołań dla FR-007?~~ **Rozstrzygnięte w S-02:** OpenAI (`OpenAI:Model` = `gpt-4o-mini` w `appsettings.json`, ~~klucz wyłącznie w `dotnet user-secrets`~~ — *nieaktualne od S-08 (2026-10-07): klucz jest danymi konta, wpisywanym przez użytkownika w ustawieniach*), najwyżej 2 próby na zlecenie, bez ponawiania wbudowanego w klienta. — Owner: autor. Block: no.
  - ~~Co z artykułem za długim na jedno przetworzenie (Otwarte pytanie 6)?~~ **Rozstrzygnięte w S-02:** odmowa — treść poza zakresem 500–60 000 znaków (`Articles:*`) dostaje 400 i nie jest zapisywana; bez dzielenia i bez pytań z fragmentu. — Owner: autor. Block: no.
- **Odstępstwo od planu (decyzja autora 2026-09-30)** — *nieaktualne od S-08 (2026-10-07) w części o kluczu: globalny `OpenAI:ApiKey` i jego wpis w `dotnet user-secrets` zniknęły, profil `full` nie potrzebuje klucza w `.env`, a lokalnie autor wpisuje klucz w ustawieniach swojego konta; `Sample` w Development zostaje. Tekst poniżej to zapis historyczny:* autor nie ma jeszcze klucza OpenAI, więc lokalnie `appsettings.Development.json` ustawia `Generation:Generator` = `Sample` — `SampleQuestionGenerator` zwraca te same 5 stałych pytań dla każdego artykułu po ok. 3 s, bez klucza. Poza Development API z `Sample` nie wystartuje (dlatego profil Compose `full` wymaga prawdziwego klucza w `.env`). Do czasu klucza lokalny przepływ działa na generatorze przykładowym, a ręczne sprawdzenia 3.4–3.6 (jakość pytań z prawdziwym kluczem, zły klucz → `Failed`, restart w trakcie `Generating`) czekają. Po otrzymaniu klucza: `dotnet user-secrets set "OpenAI:ApiKey" "<klucz>"` i przełączenie `Generation:Generator` na `OpenAI`.
- **Risk:** Najryzykowniejsze miejsce produktu — jeśli pytania wychodzą z wiedzy ogólnej zamiast z tekstu, reszta roadmapy traci sens; do tego trzy twarde reguły naraz: artykuł zapisany przed wywołaniem modelu, generowanie w tle bez ingressu (postęp przez tabelę stanu), klucz modelu z konfiguracji (od S-08: klucz konta, nie konfiguracji).
- **Status:** done

### S-03: Test do artykułu zaraz po dodaniu

- **Outcome:** użytkownik zaraz po wygenerowaniu pytań przechodzi test do tego artykułu i widzi wynik, a jego odpowiedzi są zapisane jako niezasilające doboru pytań.
- **Change ID:** post-add-article-test
- **PRD refs:** US-01, FR-008
- **Prerequisites:** S-02
- **Parallel with:** —
- **Blockers:** —
- **Unknowns:** —
- **Risk:** Pierwsza migracja tabeli odpowiedzi musi od razu nieść rozróżnienie odpowiedzi „po dodaniu” (`is_post_add`) — nie da się go odtworzyć później, a rollback obrazu nie cofa schematu; dlatego ten plasterek poprzedza wszystko, co zapisuje odpowiedzi.
- **Uwaga z S-02 (impl-review F5):** `GET /api/articles/{id}` zwraca pytania razem z `correctOptionIndex` — to podgląd po wygenerowaniu. Pytania do testu muszą iść osobnym DTO bez poprawnej odpowiedzi, a odpowiedź jest oceniana po stronie serwera; nie używać ponownie endpointu szczegółów artykułu, bo poprawna odpowiedź trafi do przeglądarki przed udzieleniem odpowiedzi.
- **Status:** done

### S-04: Lista artykułów i test do wybranego

- **Outcome:** użytkownik przegląda listę swoich artykułów i uruchamia test złożony z pytań do wybranego artykułu.
- **Change ID:** article-library-list
- **PRD refs:** FR-005, FR-008
- **Prerequisites:** S-03
- **Parallel with:** S-05, S-06
- **Blockers:** —
- **Unknowns:** —
- **Risk:** Mały, ale potrzebny: bez listy nie da się wskazać artykułu do testu ani wyłączyć go z losowania (uzasadnienie FR-005); odpowiedzi z tego testu, w odróżnieniu od S-03, zasilają historię.
- **Uwaga z S-02:** minimalna lista już istnieje — biblioteka pokazuje artykuły z `GET /api/articles` (tytuł jako link do `/articles/:id` + status, od najnowszych). S-04 dokłada uruchamianie testu do wybranego artykułu i to, czego lista jeszcze nie ma, zamiast stawiać ją od nowa.
- **Uwaga z S-02 (impl-review F9):** ekran `/articles/:id` czyta id raz z `snapshot`; jeśli S-04 doda nawigację z artykułu do artykułu, przejść na `paramMap` jako observable, bo Angular użyje ponownie komponentu i pokaże poprzedni artykuł.
- **Status:** done

### S-05: Sesja przekrojowa jednym przyciskiem

- **Outcome:** użytkownik jednym przyciskiem uruchamia sesję o stałej liczbie pytań z całej biblioteki (albo dostaje komunikat, ile materiału brakuje) i po zakończeniu widzi liczbę odpowiedzi poprawnych i błędnych.
- **Change ID:** cross-library-session
- **PRD refs:** FR-009, FR-010
- **Prerequisites:** S-03
- **Parallel with:** S-04
- **Blockers:** —
- **Unknowns:**
  - Liczba pytań w sesji i próg wejścia (Otwarte pytania 2 i 10) — Owner: autor. Block: no (plan może przyjąć wartości konfigurowalne i wpisać je przy implementacji).
  - Czy zimny start przy wejściu do sesji mieści się w „bez zauważalnej zwłoki”? Rozstrzyga pomiar z F-01. — Owner: autor. Block: no.
- **Risk:** Dobór na tym etapie jest losowy — celowo, żeby przepływ kroków 5–7 zadziałał przed regułą; reguła z historii dochodzi w S-06 i podmienia tylko sposób wyboru pytań, nie sesję.
- **Uwaga z S-02 (impl-review F5):** pytania sesji — jak w S-03 — bez `correctOptionIndex` w odpowiedzi API; ocena po stronie serwera.
- **Status:** done

### S-06: Dobór pytań według historii odpowiedzi

- **Outcome:** użytkownik w kolejnej sesji dostaje częściej pytania, na które odpowiadał błędnie i które dawno nie padły, uzupełnione losową próbką pytań opanowanych.
- **Change ID:** adaptive-question-selection
- **PRD refs:** FR-011
- **Prerequisites:** S-05
- **Parallel with:** S-04
- **Blockers:** —
- **Unknowns:**
  - ~~Proporcja miejsc dla pytań słabszych i opanowanych (Otwarte pytanie 2)~~ **Rozstrzygnięte w S-06:** 7 z 10 miejsc dla pytań słabszych, 3 dla opanowanych (`Sessions:WeakQuestionShare` = 0,7, konfigurowalne); wzór wag w planie `context/changes/adaptive-question-selection/plan.md`. — Owner: autor. Block: —.
- **Risk:** Rdzeń logiki biznesowej; każde zapytanie zasilające dobór filtruje odpowiedzi „po dodaniu” — pominięcie filtra nie rzuca błędu, tylko po cichu psuje sygnał, więc wymaga testu, nie przeglądu.
- **Uwaga z S-03 (impl-review F3):** `is_post_add = true` oznacza **pierwszy test artykułu**, niezależnie od tego, kiedy go zrobiono (decyzja autora z planu S-03) — pierwszy test zrobiony tydzień po dodaniu też nie zasila doboru. Dobór w S-06 filtruje `answers.is_post_add = false` i przyjmuje tę definicję; zmiana na okno czasowe byłaby nową decyzją, a nie odtworzeniem wartości dla zapisanych już odpowiedzi.
- **Uwaga z S-05:** pula sesji obejmuje wyłącznie pytania artykułów `Ready` z **ukończonym** testem post-add — świeżo dodany artykuł wchodzi do sesji dopiero po pierwszym teście. Punktem podmiany jest `ISessionQuestionSelector` (`Sessions/`; w S-05 `RandomSessionQuestionSelector`, od S-06 `WeightedSessionQuestionSelector`): S-06 dostarcza nową implementację, a start sesji, próg (`Sessions:QuestionCount`) i zapis pytań na pozycjach w kolejności selektora zostają bez zmian.
- **Uwaga z S-05 impl-review (F3):** start sesji wczytywał w S-05 wszystkie id pytań z puli do pamięci i losuje w C# (`Api/TestSessionEndpoints.cs`) — przy skali MVP to dziesiątki–setki wierszy. Plan S-06 rozstrzyga, czy dobór z historią odpowiedzi zejdzie do SQL, czy zostanie w pamięci z jednym zapytaniem agregującym historię po pytaniu. **Rozstrzygnięte w S-06:** historia w SQL (jedno zapytanie `SessionPool.LoadAsync` z filtrem `is_post_add = false` w każdym podzapytaniu), dobór w pamięci (`WeightedSessionQuestionSelector`).
- **Status:** done

### S-07: Wyłączenie artykułu z losowania

- **Outcome:** użytkownik wyłącza artykuł z losowania pytań (i może go przywrócić), a historia odpowiedzi do tego artykułu zostaje zachowana.
- **Change ID:** exclude-article-from-draw
- **PRD refs:** FR-006
- **Prerequisites:** S-04, S-05
- **Parallel with:** S-06
- **Blockers:** —
- **Unknowns:** —
- **Risk:** Na końcu, bo wyłączenie ma sens dopiero wtedy, gdy istnieje lista (S-04) i losowanie (S-05); zastępuje trwałe usuwanie, więc nie może kasować żadnych wierszy.
- **Status:** done

### S-08: Własny klucz modelu na koncie (BYOK)

- **Outcome:** użytkownik zapisuje w ustawieniach własny klucz OpenAI (sprawdzany u dostawcy przed zapisem, widoczny tylko jako maska `sk-…abcd`), zastępuje go albo usuwa; pytania z jego artykułów są generowane wyłącznie tym kluczem, a bez klucza dodanie artykułu i „Try again” są wstrzymane z komunikatem prowadzącym do ustawień.
- **Change ID:** account-model-api-key
- **PRD refs:** FR-012, FR-001, FR-007, FR-003
- **Prerequisites:** S-02
- **Parallel with:** —
- **Blockers:** —
- **Unknowns:**
  - Szyfrowanie samego pierścienia Data Protection (certyfikat, Key Vault) — dziś pierścień leży w `data_protection_keys` niezaszyfrowany, więc pełny zrzut bazy zawiera szyfrogram i pierścień; świadomie przyjęte, do rewizji w F-01. — Owner: autor. Block: no.
- **Risk:** Zamyka wektor kosztowy otwartej rejestracji (FR-001): aplikacja nie ma globalnego klucza ani rezerwy na klucz autora, więc żadne konto nie wydaje jego pieniędzy. Klucz to sekret użytkownika przechowywany przez aplikację — szyfrogram Data Protection pod barierą kont (`account_api_keys`, `IAccountOwned`), nigdy w odpowiedzi API ani w logu; pierścień w Postgresie sprawia przy okazji, że tokeny bearer przeżywają restart i redeploy. Utrata wierszy `data_protection_keys` (albo cofnięcie migracji `AddAccountApiKeys`) wylogowuje wszystkich i unieważnia wszystkie zapisane klucze.
- **Status:** done

## Backlog Handoff

| Roadmap ID | Change ID                         | Suggested issue title                                        | Ready for `/10x-plan` | Notes |
| ---------- | --------------------------------- | ------------------------------------------------------------ | --------------------- | ----- |
| F-03       | local-dev-environment             | Lokalne środowisko: .NET 8, Postgres w Dockerze, Npgsql      | yes                   | Run `/10x-new local-dev-environment`, potem `/10x-plan` |
| F-01       | api-first-deploy                  | Pierwsze wdrożenie API pod publicznym adresem                | no                    | Faza końcowa; `deploy-plan.md` do aktualizacji pod Neon i .NET 10 |
| F-02       | frontend-shell                    | Szkielet frontendu rozmawiający z API przez HTTP             | yes                   | Run `/10x-plan frontend-shell` |
| S-01       | account-registration-and-login    | Rejestracja, logowanie, wylogowanie i izolacja kont          | no                    | Czeka na F-02 i F-03 |
| S-02       | article-paste-question-generation | Wklejenie artykułu i generowanie pytań w tle                 | no                    | W toku; dostawca rozstrzygnięty (OpenAI), lokalnie generator przykładowy do czasu klucza |
| S-03       | post-add-article-test             | Test do artykułu zaraz po dodaniu (odpowiedzi poza doborem)  | no                    | Czeka na S-02 |
| S-04       | article-library-list              | Lista artykułów i test do wybranego                          | no                    | Czeka na S-03 |
| S-05       | cross-library-session             | Sesja przekrojowa jednym przyciskiem z licznikiem wyników    | no                    | Czeka na S-03 |
| S-06       | adaptive-question-selection       | Dobór pytań według historii odpowiedzi                       | no                    | Czeka na S-05 |
| S-07       | exclude-article-from-draw         | Wyłączenie artykułu z losowania                              | no                    | Czeka na S-04 i S-05 |
| S-08       | account-model-api-key             | Własny klucz modelu na koncie (BYOK) zamiast globalnego klucza | no                  | W toku (plan `context/changes/account-model-api-key/plan.md`); zależy od S-02 |

## Open Roadmap Questions

1. **Przypomnienia o sesji** — nie są ani wymaganiem, ani jawną granicą zakresu. Produkt obiecuje okresowe sprawdzanie się, ale nic nie inicjuje tego momentu poza decyzją użytkownika. — Owner: autor. Block: roadmap-wide (nie blokuje planowania, ale wprost dotyka kryterium głównego).
2. ~~**Konkretne liczby w regule doboru** — stała liczba pytań w sesji oraz stała proporcja miejsc dla pytań słabszych i opanowanych.~~ **Częściowo rozstrzygnięte w S-05:** sesja ma 10 pytań (`Sessions:QuestionCount`, konfigurowalne). **Rozstrzygnięte w S-06:** 7 miejsc dla pytań słabszych i 3 dla opanowanych (`Sessions:WeakQuestionShare` = 0,7, konfigurowalne); wagi według odsetka błędów i czasu od ostatniej liczonej odpowiedzi. — Owner: autor. Block: —.
3. **Trwałe usuwanie artykułu** — MVP oferuje wyłącznie wyłączenie z losowania. Czy i kiedy potrzebne jest twarde usunięcie danych. — Owner: autor. Block: —.
4. **Wskazanie błędnych pytań po sesji** — świadomie odłożone; podsumowanie w v1 to sam licznik. Do rewizji po pierwszym miesiącu używania. — Owner: autor. Block: —.
5. **Wdrożenie pod publicznym adresem** — rozstrzygnięte w `context/foundation/infrastructure.md` (Azure Container Apps na istniejącej subskrypcji autora, baza na Neon Free — aktualizacja 2026-09-28); odłożone do fazy końcowej. Zostaje na liście do czasu aktualizacji PRD. — Owner: autor. Block: F-01 (tylko wykonanie).
6. ~~**Limit długości wklejanego tekstu** — odmowa, podział czy pytania z fragmentu z jawnym komunikatem.~~ **Rozstrzygnięte w S-02:** odmowa — 400 poza zakresem 500–60 000 znaków (`Articles:MinContentLength`/`MaxContentLength`), tekst nie jest zapisywany. — Owner: autor. Block: —.
7. **Granica skalowania reguły** — przy bardzo dużej bibliotece pytania opanowane wracałyby zbyt rzadko. Obserwacja, nie decyzja. — Owner: autor. Block: —.
8. **Brak historyjki dla sesji przekrojowej** — kroki 5–7 mają FR-009 / FR-010 / FR-011, ale nie mają historyjki z blokiem Given/When/Then. — Owner: autor. Block: S-05, S-06 (nieblokujące; warto domknąć przed ich planowaniem).
9. **Mierzalne progi dla wymagań niefunkcjonalnych** — „oznaka postępu” i „bez zauważalnej zwłoki” są jakościowe. — Owner: autor, do ustalenia przy implementacji. Block: S-02, S-05 (nieblokujące).
10. ~~**Próg wejścia do sesji przekrojowej** — minimalna liczba pytań uprawniająca do sesji.~~ **Rozstrzygnięte w S-05:** próg = wielkość sesji = 10 pytań (`Sessions:QuestionCount`, konfigurowalne; brak drugiej wartości progu); poniżej progu `POST /api/sessions` zwraca 409 z liczbą brakujących pytań i artykułów czekających na pierwszy test. — Owner: autor. Block: —.
11. ~~**Dostawca modelu językowego dla FR-007**~~ **Rozstrzygnięte w S-02:** OpenAI (`gpt-4o-mini`), za interfejsem `IQuestionGenerator`; do czasu klucza lokalnie generator przykładowy (`Generation:Generator=Sample`, tylko Development). **Od S-08 (2026-10-07):** klucz OpenAI podaje każde konto we własnych ustawieniach (FR-012) — nie ma klucza aplikacji; `Sample` w Development zostaje, bo nie wymaga klucza. — Owner: autor. Block: —.
12. ~~**Limit generowania na konto**~~ **Rozstrzygnięte w S-02:** 20 zleceń generowania (dodanie albo ponowienie) na konto w ciągu 24 h (`Articles:DailyGenerationLimit`); ponad limit 429, zanim cokolwiek zostanie zapisane. Rate limiting per IP na `/api/auth/*` zostaje w F-01. **Od S-08:** koszt modelu ponosi właściciel klucza, więc limit chroni już jego rachunek, nie autora; S-08 dodaje osobny limit 10 zapisów klucza na godzinę na konto (`PUT /api/settings/api-key`). — Owner: autor. Block: —.
13. **Powrót na .NET 10** — projekt chwilowo na .NET 8 (VS 2022, decyzja 2026-09-28); wsparcie .NET 8 kończy się 2026-11-10. Kiedy i w jakim IDE wracamy? — Owner: autor. Block: F-01.

## Parked

- **Nazwane grupy i kolekcje artykułów** — Why parked: PRD §Poza zakresem; sesja przekrojowa czerpie z całości.
- **Dodawanie artykułu przez adres lub wtyczkę do przeglądarki** — Why parked: PRD §Poza zakresem; MVP przyjmuje wyłącznie wklejony tekst.
- **Odpowiedzi własnymi słowami oceniane przez system** — Why parked: PRD §Poza zakresem; ocena swobodnej odpowiedzi jest zawodna i kosztowna.
- **Zarządzanie kontami przez administratora** — Why parked: PRD §Poza zakresem; model ról w v1 jest płaski.
- **Współdzielenie zestawów pytań między kontami** — Why parked: PRD §Poza zakresem.
- **Źródła inne niż tekst (PDF, nagrania, wideo)** — Why parked: PRD §Poza zakresem.
- **Trwałe usuwanie artykułu** — Why parked: PRD §Poza zakresem; zastąpione przez FR-006.
- **Wskazanie błędnych pytań po zakończonej sesji** — Why parked: PRD §Poza zakresem; v1 to sam licznik (FR-010).
- **Działanie bez połączenia z siecią** — Why parked: PRD §Poza zakresem (niefunkcjonalne).
- **CI z wdrożeniem na OIDC (krok 8 infrastructure.md)** — Why parked: cel `speed` i ryzyko `time`; wdrożenia ręczne według `deploy-plan.md` wystarczą dla jednego użytkownika, a projekt nie jest jeszcze repozytorium git.

## Milestone History

## Done
- **F-03: (foundation) projekt celuje w .NET 8 i buduje się w Visual Studio 2022; `docker compose up -d` stawia lokalnego Postgresa; API uruchomione z VS łączy się z nim przez Npgsql, a `dotnet ef database update` przechodzi na pustej bazie.** — Archived 2026-09-29 → `context/archive/2026-09-29-local-dev-environment/`. Lesson: —.
- **F-02: (foundation) frontend w osobnym katalogu z własnym manifestem pakietów uruchamia się lokalnie i odpytuje `/health` API przez HTTP.** — Archived 2026-09-29 → `context/archive/2026-09-29-frontend-shell/`. Lesson: —.
- **S-01: użytkownik zakłada konto, loguje się, wylogowuje i po zalogowaniu widzi swoją (pustą) bibliotekę.** — Archived 2026-09-29 → `context/archive/2026-09-29-account-registration-and-login/`. Lesson: Bypassing the account barrier needs a written justification (`context/foundation/lessons.md`).
- **S-03: użytkownik zaraz po wygenerowaniu pytań przechodzi test do tego artykułu i widzi wynik, a jego odpowiedzi są zapisane jako niezasilające doboru pytań.** — Archived 2026-09-30 → `context/archive/2026-09-30-post-add-article-test/`. Lesson: —.
- **S-04: użytkownik przegląda listę swoich artykułów i uruchamia test złożony z pytań do wybranego artykułu.** — Archived 2026-09-30 → `context/archive/2026-09-30-article-library-list/`. Lesson: —.
- **S-05: użytkownik jednym przyciskiem uruchamia sesję o stałej liczbie pytań z całej biblioteki (albo dostaje komunikat, ile materiału brakuje) i po zakończeniu widzi liczbę odpowiedzi poprawnych i błędnych.** — Archived 2026-09-30 → `context/archive/2026-09-30-cross-library-session/`. Lesson: —.
- **S-06: użytkownik w kolejnej sesji dostaje częściej pytania, na które odpowiadał błędnie i które dawno nie padły, uzupełnione losową próbką pytań opanowanych.** — Archived 2026-09-30 → `context/archive/2026-09-30-adaptive-question-selection/`. Lesson: —.
- **S-07: użytkownik wyłącza artykuł z losowania pytań (i może go przywrócić), a historia odpowiedzi do tego artykułu zostaje zachowana.** — Archived 2026-10-01 → `context/archive/2026-09-30-exclude-article-from-draw/`. Lesson: —.
- **S-02: użytkownik wkleja treść artykułu, widzi postęp generowania (także po powrocie do ekranu) i dostaje zestaw pytań jednokrotnego wyboru opartych na tym tekście; nieudane generowanie zostawia zapisany artykuł.** — Archived 2026-10-07 → `context/archive/2026-09-29-article-paste-question-generation/`. Lesson: —.
- **S-08: użytkownik zapisuje w ustawieniach własny klucz OpenAI (sprawdzany u dostawcy przed zapisem, widoczny tylko jako maska `sk-…abcd`), zastępuje go albo usuwa; pytania z jego artykułów są generowane wyłącznie tym kluczem, a bez klucza dodanie artykułu i „Try again” są wstrzymane z komunikatem prowadzącym do ustawień.** — Archived 2026-10-07 → `context/archive/2026-10-06-account-model-api-key/`. Lesson: —.
