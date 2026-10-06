---
type: observability-audit
date: 2026-10-05 15:44
mode: audit
commit: 62483ba
branch: main
dirty_tree: false
areas: [article-generation, test-session, accounts]
area_source: foundation
runtime_proof: partial
error_tracker: none (console logger only; planned stdout → Log Analytics)
previous_report: null
findings: { critical: 3, high: 10, medium: 17, low: 6 }
---

# Audyt observability: generowanie pytań, test i sesja, konta (2026-10-05)

Pierwszy przebieg audytu. Aplikacja nie jest jeszcze wdrożona (faza lokalna). Autor potwierdził, że w produkcji **jedynym sygnałem będą logi konsolowe** (stdout, docelowo Log Analytics w Container Apps). W kodzie nie ma trackera błędów. „Przechwycony” znaczy więc w tym raporcie: linia `fail:`/`crit:` z obiektem wyjątku. `warn:` i `info:` da się tylko wyszukać, nie da się na nich sensownie alarmować.

## 1. TL;DR

- **Żadna porażka domenowa nie dochodzi do poziomu Error.** Martwy klucz OpenAI, wyczerpany limit albo błędna odpowiedź modelu kończą każdy artykuł statusem `Failed`, a w logu zostają same `warn:`. Sprawdzone w runtime (P6, P7): przy alarmach na Error funkcja FR-007 może leżeć całkowicie i nikt się o tym nie dowie.
- **Prywatność wycięła przyczynę razem z treścią.** Zakaz logowania treści artykułu zrealizowano przez wyrzucenie obiektu wyjątku i komunikatu w całości. Przepadają przy tym rzeczy bezpieczne: komunikaty walidatora („0 questions”), kod błędu OpenAI (`invalid_api_key`), stos wywołań.
- **Pipeline żądań nie ma granicy.** Brakuje `UseExceptionHandler`, ProblemDetails, logowania żądań i zakresów (scopes). Nieobsłużony wyjątek daje 500 z pustym body, a linia w logu ma stos, ale nie ma ścieżki, konta ani traceId (P1). Każde 4xx, w tym 409 i 401, nie zostawia żadnego śladu (P2, P3, P5).
- **Konfiguracja logów odwraca sygnał.** Poziom `Default: Information` przepuszcza „Executed DbCommand” z EF, co stanowi 84% wpisów w przebiegu prób. Obsłużony wyścig na unikalnym indeksie loguje 2× `fail:` ze stosem (P4). Jedno żądanie przy niedostępnej bazie daje 3 linie Error (P8). Z kolei `Microsoft.AspNetCore: Warning` wycisza wszystkie sygnały uwierzytelniania.
- **Najważniejsza konsekwencja:** utrata pierścienia kluczy Data Protection albo zimny start dłuższy niż 10 s przy odświeżaniu tokenu wyloguje użytkowników, a serwer nie zapisze o tym ani jednej linii.

## 2. Model przechwytywania

**Runtime.** API: ASP.NET Core 8 minimal API, jeden proces (`Program.cs`), port 8080. Praca w tle: `GenerationWorker` (`BackgroundService`) w tym samym procesie (`Program.cs:112-115`). W F-01 zastąpi go Container Apps Job wołający ten sam `GenerationProcessor`. Frontend: SPA Angular 21 w `web/`.

**Tracker błędów:** brak, zarówno w `rewise.csproj`, jak i w `web/package.json`.

**Granice przechwytywania po stronie serwera**

- Pipeline (`Program.cs:176-197`): `UseForwardedHeaders` → (Swagger tylko w Development) → `UseAuthentication` → `UseAuthorization` → endpointy.
- Nie ma `UseExceptionHandler`, `AddProblemDetails`, `UseHttpLogging` ani `BeginScope`.
- Nieobsłużony wyjątek trafia do Kestrela. Klient dostaje `500` z `Content-Length: 0`. W logu pojawia się `fail: Microsoft.AspNetCore.Server.Kestrel[13]` ze stosem i „Request id” Kestrela, bez ścieżki i konta. Obserwowane w P1.
- Grupa `/api` ma `CurrentAccountFilter` (`Api/CurrentAccountFilter.cs:21-24`), który przy tokenie bez id konta zwraca cichy 401.
- Endpointy w `Api/` nie przyjmują `ILogger`. Loggera używają tylko trzy pliki w `Generation/`.

**Praca w tle**

- `GenerationWorker.cs:26-31` łapie wszystko i loguje `LogError(ex, "Generation job failed unexpectedly")` bez id artykułu. To jedyny `LogError` w całym kodzie aplikacji.
- `GenerationProcessor.cs:87-98` i `:178` oraz `OpenAiQuestionGenerator.cs:106-126` logują wyłącznie `LogWarning` i nigdy nie przekazują obiektu wyjątku.
- Zachowanie hosta: `ExecuteAsync` nie wypuszcza wyjątków poza anulowaniem, więc `BackgroundServiceExceptionBehavior.StopHost` w praktyce nie zadziała.

**Logowanie**

- Domyślny formatter konsolowy: wielowierszowy, `IncludeScopes` wyłączone.
- `appsettings.json:2-6`: `Default: Information`, `Microsoft.AspNetCore: Warning`.
- Nie ma osobnej konfiguracji logów dla Production.
- Logi nie niosą wersji ani tagu wydania.

**Scrubbing.** Celowy zakaz logowania treści artykułu i odpowiedzi modelu: komentarz `GenerationProcessor.cs:95`, test `tests/rewise.Tests/OpenAiQuestionGeneratorTests.cs:157-176`. Test pilnuje tylko prywatności. Żaden test nie sprawdza, czy porażka w ogóle zostaje zalogowana.

**Klient**

- `provideBrowserGlobalErrorListeners()` (`web/src/app/app.config.ts:10`) przekazuje błędy do domyślnego `ErrorHandler`, czyli tylko do `console.error` w przeglądarce. Bootstrap: `web/src/main.ts:6`.
- Nic nie wysyła błędów z przeglądarki na serwer.
- `authInterceptor` (`web/src/app/auth/auth.interceptor.ts:37-48`) po 401 robi jeden refresh i ponawia żądanie. Każda porażka refreshu czyści tokeny.

**Założenia (poza repo, nie są ustaleniami)**

| Założenie | Status |
|---|---|
| stdout/stderr z Container Apps trafia do Log Analytics | potwierdzone przez autora jako docelowa ścieżka |
| Reguły alertów będą kluczowane na liniach Error/Critical (`fail:`/`crit:`) | niepotwierdzone, dziś nie ma żadnych |
| Nazwa rewizji lub tag obrazu będą w metadanych platformy | niepotwierdzone |
| Container Apps automatycznie konfiguruje Data Protection (stałe klucze między replikami i restartami) | niepotwierdzone, opisane w deploy-plan.md |
| Metryki HTTP Container Apps (liczniki statusów) częściowo pokryją brak logowania żądań | niepotwierdzone |
| Każdy wiersz wielowierszowego wpisu może stać się osobnym wierszem w Log Analytics | niepotwierdzone |

## 3. Co trafia do logów: dowód runtime

Środowisko prób:

- izolowany worktree, build Release, `ASPNETCORE_ENVIRONMENT=Production`;
- osobny kontener `postgres:18` na `127.0.0.1:55432`, poza bazą deweloperską;
- fałszywy endpoint OpenAI na `:9877` z atrapą klucza, więc żadne wywołanie nie wyszło poza maszynę.

Szczegóły i komenda ponownego uruchomienia są w sekcji 8.

| Próba | Kształt awarii | Odpowiedź | Logi (stdout) | Werdykt | |
|---|---|---|---|---|---|
| P1 | wyjątek w handlerze (`GET /api/me`) | `500`, `Content-Length: 0` | 1× `fail: Kestrel[13]` ze stosem i Request id Kestrela; **bez ścieżki, konta i traceId** | słaby: widoczny, nie da się go powiązać ze zgłoszeniem | obserwowane |
| P2 | nieczytelny token bearer (tak wygląda utrata pierścienia kluczy) | `401` | **nic** (poza `info` EF z innego żądania) | pominięty | obserwowane |
| P3 | refresh z nieczytelnym tokenem | `401` | **nic** | pominięty | obserwowane |
| P5 | oczekiwane 409 (test do artykułu, który nie jest `Ready`) | `409` | nic poza 4× `info` EF | OK dla stanu oczekiwanego; ta sama ścieżka ukrywa 409 będące błędem (T2, T3) | obserwowane |
| P6 | model zwraca 401 (martwy klucz) | artykuł `Failed`/`Permanent` | `warn: OpenAiQuestionGenerator` „status 401 (Permanent)” + `warn: GenerationProcessor` „generation failed”; **żadnego Error**, brak kodu `invalid_api_key` | pominięty przy alertach na Error | obserwowane |
| P7 | model zwraca 0 pytań (InvalidOutput) | artykuł `Failed`/`InvalidOutput` po 2 próbach (2 płatne wywołania) | 2× `warn:` z samą kategorią; **powód („0 questions”) nigdzie** | pominięty, nie do zdiagnozowania | obserwowane |
| P4 | obsłużony wyścig: 6 równoległych odpowiedzi na to samo pytanie | `409` dla przegranych | **4× `fail:`** (`EntityFrameworkCore.Database.Command[20102]` + `EntityFrameworkCore.Update[10000]`, `23505 ix_answers_test_session_id_question_id`) ze stosem | szum: oczekiwane zachowanie wygląda jak awaria bazy | obserwowane |
| P8 | baza niedostępna 45 s (`docker pause`) | `500` po 45 s | 3× `fail:` dla **jednego** żądania (EF Command, EF Query, Kestrel); worker przez 45 s **milczał** (zapytanie wisiało) | widoczny, ale potrojony; zawieszenie bazy jest dla workera niewidoczne | obserwowane |
| — | baza odrzuca połączenia (worker co 2 s) | — | wg kodu: `fail:` ze stosem co `PollIntervalSeconds`, ok. 1800/h | zalew | wywnioskowane, nie uruchomione |
| — | wyjątek w generatorze spoza domeny (bug) | artykuł `Failed`/`Transient` | wg kodu: `warn:` z samą nazwą typu | pominięty | wywnioskowane |
| — | błędy klienta (szablon, chunk-load po deployu) | martwy klik | tylko konsola przeglądarki | pominięty | wywnioskowane, bez przeglądarki |

Wolumen: w ok. 90 s przebiegu 92 ze 109 wpisów (84%) to `info: Microsoft.EntityFrameworkCore.Database.Command` „Executed DbCommand”. Sam worker generuje jeden taki wpis na każde odpytanie co 2 s, czyli ok. 43 tys. dziennie przy bezczynnej aplikacji.

## 4. Systemowe przyczyny źródłowe

1. **Poziom logu wynika z miejsca złapania wyjątku, nie z wpływu na użytkownika.**
   - Każda porażka domenowa trafia do `LogWarning`: `GenerationProcessor.cs:96`, `GenerationProcessor.cs:178`, `OpenAiQuestionGenerator.cs:114,120,125`.
   - Jedyny `LogError` to catch-all w `GenerationWorker.cs:29`.
   - Endpointy testu, sesji i kont nie logują nic, nawet przy naruszeniu niezmiennika.
   - Skąd się to wzięło: rozsądna lokalna decyzja „to tylko błąd zewnętrznej usługi”.
   - Wyjaśnia: G1, G3, G4, T1, T2, T3, A3, A4. Udowodnione w P6 i P7.
2. **„Nie loguj treści” zamieniło się w „nie loguj przyczyny”.**
   - `GenerationProcessor.cs:87-90` łapie `QuestionGenerationException` i loguje tylko kategorię.
   - `GenerationProcessor.cs:92-96` loguje tylko `ex.GetType().Name`.
   - `OpenAiQuestionGenerator.cs:106-126` loguje status bez kodu błędu z body.
   - Żadne z 8 wywołań `LogWarning` w kodzie nie przekazuje obiektu wyjątku.
   - Komunikaty walidatora są wg komentarza w `QuestionSetValidator.cs` bezpieczne do logowania, a mimo to przepadają.
   - Wyjaśnia: G2, G3, G6. Udowodnione w P7.
3. **Brak granicy żądania w pipeline.**
   - `Program.cs:176-197` nie ma handlera wyjątków, ProblemDetails, logowania żądań ani zakresu z kontem lub trasą.
   - 500 to pusty body z domyślną linią Kestrela. 4xx nie zostawia nic.
   - Nic nie łączy linii logu z użytkownikiem ani ze zgłoszeniem.
   - Wyjaśnia: P1, P4, T5, T6, A6, P6. Udowodnione w P1, P2, P3 i P5.
4. **Jedna tępa konfiguracja logów** (`appsettings.json:2-6`).
   - `Default: Information` włącza SQL-owy szum EF.
   - Obsłużone wyścigi są logowane przez EF jako Error, zanim kod aplikacji je złapie (`TestSessionEndpoints.cs:128,224,355`, `AuthEndpoints.cs:54`).
   - `Microsoft.AspNetCore: Warning` wycisza wyniki uwierzytelniania.
   - Formatter bez zakresów, nieustrukturyzowany.
   - Wyjaśnia: P2, P3, A1. Udowodnione w P4 i P8.
5. **Klient decyduje „sesja skończona” albo „przeładuj” i niczego nie raportuje.**
   - `auth.interceptor.ts:43-48` czyści tokeny przy każdej porażce refreshu (timeout, 5xx, sieć).
   - `auth.ts:115` ustawia timeout 10 s.
   - `test.ts:79-81` przy każdym 409 przeładowuje stan bez komunikatu.
   - `app.config.ts:10` nie ma ujścia dla błędów poza konsolą.
   - Wyjaśnia: A2, T1, T9, P5, G8.

## 5. Ustalenia według obszarów

### Generowanie pytań (FR-007)

| # | Lokalizacja | Kategoria | Waga | Co się dzieje w produkcji | Kierunek naprawy |
|---|---|---|---|---|---|
| G1 | `Generation/OpenAiQuestionGenerator.cs:106-115`, `Generation/GenerationProcessor.cs:178` | logged-not-captured | **critical** | Martwy klucz (401), usunięty model (404), zły request (400) albo wyczerpany limit: każdy artykuł kończy się `Failed`. Użytkownik widzi „nie udało się wygenerować”. Responder dostaje dwa `warn:` na artykuł i zero Error (P6). Funkcja może leżeć bez końca. | Końcowe `Failed` i każde `Permanent` logować na Error z ArticleId i kategorią; osobny Error dla przyczyn obejmujących całe konto (401/403/404/quota). |
| G2 | `Generation/GenerationProcessor.cs:87-90`, `Generation/QuestionSetValidator.cs` | identity-lost | high | Przy InvalidOutput (finish reason `Length` lub `ContentFilter`, zły JSON, „Expected 5-10 questions, got 0”) logowana jest tylko kategoria (P7). Zbyt długiego artykułu (otwarte pytanie 6 w PRD) nie da się odróżnić od zmiany schematu. Przy tym 2 płatne wywołania. | Logować `ex.Message` (komunikaty są własne i bezpieczne) oraz `FinishReason`; rozszerzyć test wycieku o ten przypadek. |
| G3 | `Generation/GenerationProcessor.cs:92-98` | identity-lost | high | Bug w naszym kodzie albo w SDK (NRE, błąd deserializacji) daje `warn:` z nazwą typu, bez stosu i bez id artykułu, potem kategorię `Transient`, ponowienie (drugie płatne wywołanie) i komunikat „generator could not be reached”, który jest fałszywy. | Error ze stosem i łańcuchem typów wyjątków wewnętrznych (bez `Message`, jeśli prywatność tego wymaga) plus ArticleId. |
| G4 | `Generation/GenerationProcessor.cs:36-38,57-78`; `Program.cs:112`; `web/src/app/articles/articles.ts:147-156` | coverage-gap | high | Przejęcie wygasłej dzierżawy (crash, restart w trakcie wywołania): brak logu. Gałąź „próby wyczerpane przez dzierżawę” wygląda w logu jak zwykłe 429. Wyłączony worker (`WorkerEnabled=false`) albo Job F-01, który nie wystartuje: artykuły wiszą w `Queued` bez śladu, a frontend odpytuje co 2 s bez końca. | Warning przy przejęciu dzierżawy, Error przy wyczerpaniu prób przez dzierżawę, log stanu workera przy starcie, okresowy log wieku najstarszego `Queued`. |
| G5 | `Generation/GenerationWorker.cs:26-37` | missing-context | medium | Błąd zapisu `Ready` lub porażki (constraint, zerwane połączenie) daje Error bez ArticleId, AccountId i etapu. Artykuł wisi w `Generating` do końca dzierżawy (10 min), a opłacona odpowiedź przepada. Przy odrzucanych połączeniach z bazą: Error ze stosem co 2 s (wywnioskowane). Przy zawieszonej bazie: cisza (P8). | `BeginScope` z ArticleId/AccountId/Attempt w `ProcessNextAsync`, nazwany etap, backoff i log „pierwszy + co N-ty + odzyskano”. |
| G6 | `Generation/OpenAiQuestionGenerator.cs:106-126` | identity-lost | medium | Logowany jest tylko status HTTP. Przepadają `error.code` (`insufficient_quota`, `invalid_api_key`, `model_not_found`) i `HttpRequestError`. Wyczerpana kwota (429) idzie do `Transient`: ponowienie i komunikat „unreachable”. | Parsować `error.code`/`type` z `GetRawResponse()` (bez treści artykułu); `insufficient_quota` traktować jako `Permanent` i logować na Error. |
| G7 | `Api/ArticleEndpoints.cs:200,251`; `web/src/app/article/article.ts:11-15` | flattened-response | medium | `Transient` pokrywa limit zapytań, timeout, sieć, bug i wyczerpaną dzierżawę. Użytkownik zawsze widzi „could not be reached”, więc zgłoszenia nie da się zmapować na przyczynę. | Zapisywać wewnętrzny kod przyczyny obok kategorii (dla logów i wsparcia), kategoria dla UI bez zmian. |
| G8 | `web/src/app/articles/articles.ts:102-108`, `web/src/app/article-new/article-new.ts:91-92` | flattened-response | medium | POST trwający ponad 10 s (blokada advisory, zimny start Neona): przeglądarka pokazuje „Could not add… Try again”, a serwer zapisał artykuł i nic nie zalogował. Ponowienie daje duplikat i zużywa 2 z 20 dziennych żądań. | Rozróżnić timeout od błędu (odesłać do biblioteki); po stronie serwera logować wolne dodanie. |
| G9 | `Api/ArticleEndpoints.cs:106-110,285-288` | coverage-gap | low | 429 z dziennego limitu to sygnał nadużycia kosztowego z rejestru ryzyk, a nie zostawia żadnego logu. | Information z AccountId przy odmowie. |
| G10 | `Generation/GenerationWorker.cs:21-24` | coverage-gap | low | Zamknięcie hosta w trakcie generowania (każdy scale-in albo zmiana rewizji) zostawia artykuł w `Generating` ze zużytą próbą i bez logu. | Information/Warning z ArticleId przy anulowaniu w trakcie zadania. |

### Test do artykułu i sesja przekrojowa (FR-008..FR-011)

| # | Lokalizacja | Kategoria | Waga | Co się dzieje w produkcji | Kierunek naprawy |
|---|---|---|---|---|---|
| T1 | `Api/TestSessionEndpoints.cs:348-354` + `web/src/app/test/test.ts:79-81` | flattened-response | high | Każdy `DbUpdateConcurrencyException` przy odpowiedzi daje 409. Klient bez komunikatu przeładowuje stan i wraca do tego samego pytania. Komentarz uzasadnia to drugą kartą, ale trwały konflikt (zepsute mapowanie `xmin`, niezgodny token `AccountId` z `RewiseDbContext.cs:179-181`) oznacza pętlę bez końca i zero logów na obu końcach (P5 pokazuje, że 409 nie zostawia nic). | Warning z TestId/AccountId na serwerze; po drugim 409 z rzędu komunikat w kliencie zamiast cichego przeładowania. |
| T2 | `Api/TestSessionEndpoints.cs:96-101` | missing-throw | high | Artykuł `Ready` z zerem pytań to złamany niezmiennik (pytania i `Ready` zapisują się jednym `SaveChanges`). Endpoint zwraca zwykłe 409, klient pokazuje „could not start right now”, a artykułu nie da się testować. Nikt się nie dowie. | Error z ArticleId/AccountId: to naruszenie niezmiennika, nie stan użytkownika. |
| T3 | `Api/TestSessionEndpoints.cs:128-140,224-236` | flattened-response | high | Naruszenie `ix_test_sessions_article_id_post_add` bez otwartego testu-zwycięzcy oznacza błędny odczyt `isPostAdd` (bug), a nie wyścig. Skutek: ciche 409, artykuł być może nigdy więcej nie testowalny. Ta sama struktura dla sesji. | Warning przy każdym złapanym naruszeniu, Error, gdy nie ma zwycięzcy. |
| T5 | `web/src/app/tests/tests.ts:57-59` (używane w `library.ts:100`, `article.ts:111`) | flattened-response | medium | Cztery różne 409 (nie `Ready`, brak pytań, wyścig bez zwycięzcy, wyścig sesji) dają jeden komunikat, a `detail` jest odrzucany. Rutyny nie da się odróżnić od buga. | Pole `type` lub kod per przyczyna 409; logować na serwerze te nierutynowe. |
| T6 | `Api/TestSessionEndpoints.cs:294-308` + `web/src/app/test/test.ts:85-86` | coverage-gap | medium | 400 „question not part of this test” albo „option out of range” może wynikać tylko z rozjazdu klient–serwer. Brak logu, ogólny komunikat, a ponowne kliknięcie powtarza 400 bez końca. | Warning z TestId/QuestionId; pokazać faktyczny powód. |
| T7 | `Api/TestSessionEndpoints.cs:196`, `Sessions/WeightedSessionQuestionSelector.cs:33-71` | missing-context | medium | Wielkość puli, liczba słabych i opanowanych pytań oraz dopełnienia nie są nigdzie zapisane. Zgłoszenia „ciągle te same pytania” (główne kryterium sukcesu, FR-011) nie da się sprawdzić po fakcie. | Jedna linia Information na start sesji: SessionId, rozmiar puli, słabe/opanowane, miejsca per grupa. |
| T8 | `Data/RewiseDbContext.cs:128-141` | missing-throw | medium | Zgodność `answers.is_post_add` z testem zapewnia tylko kod (`TestSessionEndpoints.cs:333`), a `SessionPool.LoadAsync` ufa kolumnie. Przyszła ścieżka zapisu lub backfill może po cichu wpuścić odpowiedzi post-add do FR-011, czyli dokładnie to, czego nie da się później odtworzyć. | Złożony FK `(test_session_id, is_post_add)` → unikalny klucz `test_sessions(id, is_post_add)`. |
| T9 | `web/src/app/library/library.ts:55-58,101-103` | swallowed | medium | Błąd `GET /api/sessions/open` (500, timeout) wygląda jak „brak otwartej sesji”. Uzasadnione komentarzem, ale bez śladu. 404 przy starcie testu po cichu przeładowuje listę, a jeśli wiersz zostaje, klik nic nie robi. | Co najmniej `console.warn`; komunikat, gdy wiersz przetrwał przeładowanie. Właściwa naprawa to P1/P4. |
| T10 | `Api/TestSessionEndpoints.cs:196-217,365-378` | missing-context | low | `SingleOrDefaultAsync` przy dwóch otwartych wierszach rzuca „Sequence contains more than one element” bez ArticleId i AccountId. Zapisywany wynik selektora nie jest sprawdzany pod kątem liczby i unikalności. | Zakres z id; asercja `questionIds.Count == required`. |

### Konta i uwierzytelnianie (FR-001..FR-003)

| # | Lokalizacja | Kategoria | Waga | Co się dzieje w produkcji | Kierunek naprawy |
|---|---|---|---|---|---|
| A1 | `Api/AuthEndpoints.cs:90-99`, `Program.cs:119-121`, `appsettings.json:5` | coverage-gap | **critical** | Wszystkie te przypadki dają ten sam goły 401 i **zero linii logu** (P2, P3): nieczytelny token (utrata lub rotacja pierścienia kluczy Data Protection, nowe środowisko), wygaśnięcie, cofnięty stamp, sfałszowany token. Wylogowanie wszystkich naraz jest dla respondera niewidoczne. | W `RefreshAsync` Warning rozróżniający „unprotect failed”, „expired” i „stamp invalid” (bez treści tokenu); podnieść `Microsoft.AspNetCore.Authentication` do Information albo licznik porażek uwierzytelniania. |
| A2 | `web/src/app/auth/auth.interceptor.ts:43-48`, `web/src/app/auth/auth.ts:115` | flattened-response | **critical** | Powrót po ponad godzinie: refresh trafia na zimny start Container Apps i wybudzanie Neona (oba w rejestrze ryzyk) i przekracza 10 s. Klient czyści tokeny i przenosi na `/login`, choć refresh token był ważny 14 dni. Serwer kończy refresh poprawnie i nic nie loguje. To samo przy 5xx refreshu (np. blip bazy). Najczęstsza przyszła skarga, bez żadnego śladu. | Kończyć sesję tylko na 401/400 z refreshu; przy timeoucie, sieci lub 5xx zachować tokeny i pokazać „serwer niedostępny”. |
| A3 | `Api/AuthEndpoints.cs:115`; `web/src/app/auth/auth.ts:136` | missing-throw | high | `UpdateSecurityStampAsync` zwraca `IdentityResult`, który jest ignorowany. Konflikt `ConcurrencyStamp` daje 204 bez unieważnienia refresh tokenów na 14 dni. Klient połyka błąd wylogowania. Jedyny mechanizm unieważnienia jest ślepy. | Sprawdzać `Succeeded`, przy porażce Error z kodami i 500 (albo jedna ponowna próba). |
| A4 | `Api/AuthEndpoints.cs:73-76` | coverage-gap | high | `SignInResult` (złe hasło, `IsLockedOut`, `IsNotAllowed`) jest spłaszczany do 401 bez logu, a logi Identity są na poziomie Debug. Brute force i blokowanie znanego e-maila (ryzyka przyjęte w deploy-plan.md) są niewidoczne. Regresja konfiguracji (`RequireConfirmedAccount`) wygląda jak „złe hasło”. | Warning z rodzajem wyniku, hashem e-maila i IP klienta; bez hasła i bez pełnego e-maila. |
| A5 | `Api/CurrentAccountFilter.cs:21-24`, `Api/MeEndpoints.cs:21-33` | flattened-response | medium | Ważny token bez id konta albo konto bez wiersza to bug, a wygląda jak wygaśnięcie: cichy 401, refresh, znowu 401, każde `/api` podwojone, biblioteka „could not load”. | Error z listą typów claimów (bez wartości) przed 401; w filtrze rozważyć 500. |
| A6 | `Data/RewiseDbContext.cs:209-231` | missing-context | medium | Naruszenie bariery FR-003 trafia do logu jako zwykłe 500 Kestrela z nazwą encji. Nie ma id konta, właściciela ani klucza, a samo zdarzenie nie jest wyróżnione. | Dedykowany wyjątek bariery z id kont i kluczem, logowany jako Critical z własnym EventId. |
| A7 | `Program.cs:154-174,189`; `web/src/app/health/health.ts:17-22` | coverage-gap | medium | `/health` nie dotyka bazy, więc przy awarii bazy nagłówek pokazuje „API ok”, a logowanie się nie udaje. Startowy test bazy jest tylko w Development i loguje `ex.Message` bez wyjątku. Zły connection string do Neona daje „zdrową” rewizję do pierwszego logowania. | Osobny `/health/ready` z bazą (`/health` zostaje liveness); startowy test bazy w każdym środowisku z obiektem wyjątku. |
| A8 | `web/src/app/auth/auth.ts:83-87`, `web/src/app/register/register.ts:72-75` | swallowed | low | 401 tuż po udanej rejestracji (bug konfiguracji) wygląda jak „konto założone, zaloguj się”, a przyczyna z `LoginAfterRegisterError` jest odrzucana. | `console.error(error.cause)`, osobny komunikat dla 401. |
| A9 | `Api/AuthEndpoints.cs:54-58` | noise | low | Każde naruszenie unikalności w `asp_net_users` jest mapowane na „konto istnieje”. Przyszły indeks dałby mylący komunikat. | Dopasować `ConstraintName`, w pozostałych przypadkach rzucać dalej. |

### Warstwa wspólna (pipeline, logger, klient)

| # | Lokalizacja | Kategoria | Waga | Co się dzieje w produkcji | Kierunek naprawy |
|---|---|---|---|---|---|
| P1 | `Program.cs:176-197` | identity-lost | high | Nieobsłużony wyjątek daje 500 z pustym body (P1). Użytkownik nie ma czego zacytować. Linia Kestrela ma stos, ale nie ma ścieżki, metody, konta ani W3C traceId. Trasę można tylko zgadywać z ramki stosu. | `AddProblemDetails()` + `UseExceptionHandler()` (traceId w odpowiedzi); `IncludeScopes` albo JSON console; AccountId w zakresie z `CurrentAccountFilter`. |
| P2 | `appsettings.json:2-6` (+ catch'e `TestSessionEndpoints.cs:128,224,355`, `AuthEndpoints.cs:54`, `GenerationProcessor.cs:142`) | noise | high | Obsłużony wyścig (dwuklik, druga karta) daje 2× `fail:` ze stosem na każde przegrane żądanie (P4: 4 Errory przy 409). Jedna awaria bazy w żądaniu daje 3× `fail:` (P8). Alert na Error będzie strzelał na normalne zachowanie i nauczy ignorować prawdziwe błędy bazy. | Kategorie EF `Database.Command` i `Update` powyżej Error, a prawdziwe porażki niech loguje aplikacja; alternatywnie filtr tych EventId. |
| P3 | `appsettings.json:4` | noise | medium | „Executed DbCommand” dla każdego SQL stanowi 84% wpisów. Odpytywanie workera to ok. 43 tys. wpisów dziennie bez ruchu. Zakopuje to kilka linii aplikacji i zjada próg 5 GB w Log Analytics. | `"Microsoft.EntityFrameworkCore": "Warning"` (razem z P2). |
| P4 | `Program.cs` (brak logowania żądań) | coverage-gap | medium | Żadne 4xx nie zostawia śladu (P2, P3, P5): pętle 409, odmowy 429, 400 z rozjazdu kontraktu, fale 401. Po incydencie nie da się ich policzyć. | Jedna linia na żądanie: metoda, szablon trasy, status, czas; bez nagłówków i body (tokeny). |
| P5 | `web/src/app/app.config.ts:10`, `web/src/main.ts:6`, `web/src/app/app.routes.ts` | coverage-gap | medium | Błędy klienta (szablon po zmianie kształtu odpowiedzi, chunk-load 404 po redeployu SWA) zostają w konsoli przeglądarki. Po deployu użytkownik trafia na martwy klik. | `withNavigationErrorHandler` z przeładowaniem przy błędzie chunka; opcjonalnie minimalny `ErrorHandler` wysyłający typ, komunikat i trasę (bez PII). |
| P6 | `web/src/app/login/login.ts:39-46`, `web/src/app/register/register.ts:14-15`, `web/src/app/library/library.ts:51,149` | identity-lost | medium | Handlery `error:` odrzucają obiekt błędu bez `console.error`. Zgłoszenia „nie mogę się zalogować” nie da się powiązać z linią serwera. | Po P1 pokazywać traceId z ProblemDetails w komunikacie błędu. |
| P8 | Kestrel + `RequestAborted` przekazywany do EF | noise | medium | Przerwane przez klienta żądanie (timeout 10 s, nawigacja) może się zalogować jako `fail: Kestrel[13]` z `OperationCanceledException` (do weryfikacji). | `UseExceptionHandler` z .NET 8 obniża to do Debug (zamyka razem z P1). |
| P7 | `Program.cs` | missing-context | low | Logi nie niosą wersji ani commitu, więc dwóch rewizji nie da się odróżnić z poziomu kodu. | Logować `AssemblyInformationalVersion` przy starcie i w zakresie. |

## 6. Rekomendowana kolejność napraw

1. **Poziomy i przyczyny w generowaniu.** Zamyka G1, G2, G3, G6 i częściowo G4. Koszt: kilka linii w `GenerationProcessor` i `OpenAiQuestionGenerator`.
   - `Failed` i `Permanent` logować na Error.
   - Logować `ex.Message` z `QuestionGenerationException`, `FinishReason` i kod błędu OpenAI.
   - Catch-all na Error ze stosem.
   - Ograniczenie: rozszerzyć test wycieku w `OpenAiQuestionGeneratorTests` tak, żeby nadal dowodził braku treści artykułu i klucza w logach.
2. **Konfiguracja logów** (`appsettings.json`, ewentualnie `appsettings.Production.json`). Zamyka P2, P3 i część A1/A4.
   - `Microsoft.EntityFrameworkCore` na Warning, a `Database.Command` i `Update` wyżej.
   - `Microsoft.AspNetCore.Authentication` na Information.
   - JSON console z `IncludeScopes`.
   - Ograniczenie: sprawdzić, że prawdziwe błędy bazy nadal dają Error (Kestrel lub aplikacja) po wyciszeniu EF.
3. **Granica żądania.** Zamyka P1, P4, P6, P8, A6 i kontekst w T*.
   - `AddProblemDetails()` + `UseExceptionHandler()`.
   - Linia na żądanie (metoda, szablon trasy, status, czas).
   - `BeginScope` z AccountId w `CurrentAccountFilter`.
   - Ograniczenie: nigdy nagłówków ani body (token bearer, treść artykułu).
4. **Interceptor auth.** Zamyka A2 i część A1. Sesja kończy się tylko po 401/400 z refreshu. Drobna zmiana z dużym efektem przed F-01 (dwa zimne starty naraz).
5. **Niezmienniki jako Error** (T2, T3, T1, A3, A5): logi w miejscach, gdzie dziś 409/401/204 ukrywa buga. Dla T1 dodatkowo przerwanie cichej pętli przeładowań w `test.ts`.
6. **Cisza „nic się nie dzieje”** (G4, G5, G10): log przejęcia dzierżawy, stan workera przy starcie, backoff przy awarii bazy, `BeginScope` z ArticleId. Szczególnie istotne przy przejściu na Container Apps Job w F-01.
7. Pozostałe: T7 (log doboru sesji), T8 (FK `is_post_add`), A7 (`/health/ready`), P5 (chunk-load), G7, G8, G9, P7.

## 7. Zmiany od ostatniego audytu

Pierwszy przebieg, brak poprzedniego raportu.

## 8. Metoda i ograniczenia

**Agenci.** Cztery równoległe, tylko do odczytu: trzy obszarowe (generowanie, test i sesja, konta) oraz jeden dla warstwy wspólnej.

**Sprawdzone ręcznie**
- `GenerationProcessor.cs:87-98,170-180`, `OpenAiQuestionGenerator.cs:100-127`, `TestSessionEndpoints.cs:340-360`, `test.ts:70-90`, `auth.interceptor.ts:30-50`, `AuthEndpoints.cs:108-118`.
- Wszystkie tezy potwierdzone.
- Obniżone: T1 z critical na high (komentarz uzasadnia przypadek drugiej karty, trwała pętla wymaga buga), A5 z high na medium (scenariusz mało prawdopodobny).
- Odrzucone: „bare catch” w `ArticleEndpoints.cs:402` (zwalnia transakcję i rzuca dalej); zgon workera przez `StopHost` (`ExecuteAsync` nie wypuszcza wyjątków).

**Dowód runtime: częściowy**
- Środowisko:
  - worktree `C:\Users\KONRAD~1.KUZ\AppData\Local\Temp\claude\C--Testowe-Projekty-10xDevs-4-0\26e3bba7-7a4e-431e-851b-888c2132e2ee\scratchpad\probe-wt` (detached HEAD 62483ba);
  - build Release, Production;
  - kontener `rewise-probe-pg` (`postgres:18`, `127.0.0.1:55432`, uruchomiony z `--rm`, zmigrowany);
  - fałszywy OpenAI `probe/fake-openai.mjs` na `:9877`, atrapa klucza.
- Zmienione pliki w worktree:
  - `Api/MeEndpoints.cs` (wyzwalacz `?probe=throw`);
  - `Generation/OpenAiQuestionGenerator.cs` (endpoint z `OPENAI_PROBE_ENDPOINT`);
  - nowe `probe/fake-openai.mjs`, `probe/suite.sh`.
- Ponowne uruchomienie: `cd <worktree> && dotnet build rewise.csproj -c Release && bash probe/suite.sh`. Wynik trafia do `probe/out/{api.log,markers.txt,responses.txt}`; `markers.txt` podaje numer linii logu na początku każdej próby.
- Nieuruchomione:
  - zalew workera przy odrzucanych połączeniach (`docker pause` daje zawieszenie, nie odmowę; zastąpienie `docker stop` usunęłoby kontener `--rm`);
  - wyjątek spoza domeny w generatorze;
  - błędy po stronie przeglądarki (brak przeglądarki w suite);
  - `OperationCanceledException` przy przerwanym żądaniu (P8 w tabeli ustaleń).
- Niesprawdzalne lokalnie: jak Log Analytics rozbija wielowierszowe wpisy, alerty, metryki HTTP Container Apps, zachowanie Data Protection na platformie.

**Przegląd całego repo (bez testów i migracji)**
- Serwer: ok. 18 bloków `catch`. Z nich 7 to wyścigi zwracające 4xx bez logu, 1 catch-all z Error, 1 catch-all z samą nazwą typu.
- 1× `LogError`, 0× `LogCritical`, 8× `LogWarning`, wszystkie bez obiektu wyjątku.
- Ok. 17 `throw new` w miejscu powstania błędu (bez przyczyny do łańcuchowania); 4 opakowujące zachowują wyjątek wewnętrzny.
- Klient: 2× `catchError(() => of(...))` (`health.ts:21`, `auth.ts:136`), 1× `console.error` (`main.ts:6`), ok. 16 handlerów `error:` mapujących na komunikaty UI.
