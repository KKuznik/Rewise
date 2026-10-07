# Klucz modelu podawany przez konto (BYOK) — Plan Brief

> Full plan: `context/changes/account-model-api-key/plan.md`

## What & Why

Każde konto wpisuje na ekranie ustawień własny klucz OpenAI, a pytania do jego artykułów generuje wyłącznie ten klucz. Globalny klucz autora znika z aplikacji, więc publiczna wersja nie ma skąd go wziąć. To zamyka ryzyko kosztowe otwartej rejestracji z FR-001, które było świadomie odłożone.

## Starting Point

Dziś jeden klucz z konfiguracji (`OpenAI:ApiKey`) siedzi w singletonie `OpenAiQuestionGenerator`, a jego brak zatrzymuje start API. Worker (`GenerationProcessor`) ma już scope z kontem właściciela artykułu. Data Protection nie jest skonfigurowane, więc pierścień kluczy ginie przy restarcie, a z nim tokeny bearer.

## Desired End State

- Link „Settings” w nagłówku prowadzi do ekranu z maską klucza („sk-…abcd · saved …”), zamianą klucza i usuwaniem.
- Klucz jest sprawdzany w OpenAI przed zapisem i trzymany w bazie wyłącznie jako szyfrogram. Nigdy nie wraca z API ani nie trafia do logów.
- Bez klucza dodanie artykułu i „Try again” są odrzucane, zanim cokolwiek zostanie zapisane. Wklejony tekst zostaje w formularzu, a komunikat zawiera link do ustawień.
- API startuje bez żadnego klucza modelu, a `Sample` w Development działa jak dotąd.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Brak klucza konta | Tylko klucz konta; globalny klucz znika wszędzie, także w Development | Publiczna wersja fizycznie nie może wydać pieniędzy autora. |
| Przechowywanie | Data Protection (purpose `Rewise.AccountApiKey.v1`), pierścień w Postgresie (`data_protection_keys`) | Idiomatyczne; przy okazji tokeny bearer przeżywają restart i redeploy. |
| Weryfikacja przy zapisie | `GET /v1/models/{OpenAI:Model}`; 401 → 400, 403/404 → 400 „brak dostępu do modelu”, sieć/5xx → 503 | Literówka i brak dostępu do `gpt-4o-mini` wychodzą od razu, a nie jako `Failed`. |
| Odrzucony klucz | 400, nigdy 401 | `authInterceptor` traktuje 401 jako wygasłą sesję. |
| Brak klucza przy dodaniu i ponowieniu | 409 `code: api-key-required`, przed zapisem i przed limitem dziennym | Żaden artykuł nie powstaje bez szans na generowanie i nie zużywa limitu. |
| Widok ustawień | Maska `last4` + data, zamiana, usunięcie z potwierdzeniem drugim kliknięciem | Wiadomo, który klucz jest ustawiony, bez jego ujawniania. |
| Porażki generowania | Nowe `ApiKeyMissing` / `ApiKeyRejected`, bez automatycznego ponowienia; ponawiane tylko `Transient` i `InvalidOutput` | Brak płatnych ponowień i jasny komunikat z linkiem do ustawień. |
| Limit prób zapisu | 10 `PUT` na godzinę na konto (`AddRateLimiter`) | Endpoint nie staje się darmową sprawdzarką skradzionych kluczy. |
| Limit dzienny | Bez zmian (20 zleceń na 24 h) | Chroni darmowy grant i jedynego workera. |
| Model | Globalny `OpenAI:Model`, bez wyboru przez użytkownika | Prompt i structured outputs są sprawdzone na jednym modelu. |
| Dokumenty | PRD FR-012, roadmapa S-08, CLAUDE.md, `deploy-plan.md`, `infrastructure.md` | Dokumenty mówią prawdę o tym, kto płaci za model. |

## Scope

**In scope:**
- encja `AccountApiKey` pod barierą kont, migracja `AddAccountApiKeys` (z tabelą pierścienia);
- trasy `GET`, `PUT` i `DELETE /api/settings/api-key` z weryfikatorem i limitem prób;
- generator z kluczem przy każdym wywołaniu, procesor czytający klucz właściciela, 409 w dodaniu i ponowieniu;
- usunięcie globalnego klucza z opcji, startu, Compose, `.env.example` i testów;
- ekran `/settings`, link w nagłówku, komunikaty w formularzu i na ekranie artykułu, fixtures kontraktu;
- aktualizacja CLAUDE.md, PRD, roadmapy i dokumentów wdrożeniowych.

**Out of scope:**
- wybór modelu przez użytkownika i inni dostawcy;
- rezerwa na klucz autora;
- zmiana limitu dziennego;
- artykuły czekające na klucz;
- szyfrowanie samego pierścienia (certyfikat, Key Vault), które zostaje do F-01;
- rate limiting reszty API (F-01) i zmiany E2E smoke.

## Architecture / Approach

Ścieżka klucza przy zapisie:
1. `PUT /api/settings/api-key` sprawdza format klucza.
2. `IApiKeyVerifier` (OpenAI) potwierdza klucz w OpenAI.
3. `AccountApiKeys` szyfruje go `IDataProtector` i zapisuje w `account_api_keys` (unikalne `account_id`, filtr bariery).

Ścieżka klucza przy generowaniu:
1. `GenerationProcessor` w scope konta właściciela odszyfrowuje klucz.
2. Przekazuje go do `IQuestionGenerator.GenerateAsync(apiKey, …)`, który tworzy `ChatClient` na to jedno wywołanie.

`Sample` deklaruje `RequiresApiKey = false`, więc E2E i lokalna praca bez klucza się nie zmieniają.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Magazyn klucza | Data Protection w bazie, encja pod barierą, migracja, testy szyfrogramu, izolacji i restartu | Pierścień poza bazą = klucze nieczytelne po redeployu |
| 2. API ustawień klucza | `GET`/`PUT`/`DELETE`, weryfikator, limit 10/h, rejestr tras, fixtures | Wyciek klucza w odpowiedzi, komunikacie lub logu |
| 3. Generowanie kluczem konta | Nowy kontrakt generatora, klucz właściciela, `ApiKeyMissing`/`ApiKeyRejected`, 409, usunięcie globalnego klucza | Klucz innego konta albo nowe kategorie wpadające w ponowienia |
| 4. Frontend | `/settings`, link w nagłówku, komunikaty z linkiem, akcesory kontraktu | Utrata wklejonego tekstu przy 409 |
| 5. Dokumenty | CLAUDE.md, PRD FR-012, roadmapa S-08, `deploy-plan.md`, `infrastructure.md` | Reguły agenta dalej każą trzymać klucz w user-secrets |

**Prerequisites:**
- S-02 ma wykonane kroki ręczne 3.4–3.6 i 4.8 i jest zarchiwizowane przed fazą 3, która usuwa globalny klucz.
- Docker do testów.
- Prawdziwy klucz OpenAI do weryfikacji ręcznej.

**Estimated effort:** ~3–4 sesje, 5 faz.

## Open Risks & Assumptions

- Pełny zrzut bazy zawiera szyfrogram i pierścień, więc kradzież całej bazy ujawnia klucze. Przyjęte świadomie; szyfrowanie pierścienia rozstrzyga F-01.
- Limit prób zapisu żyje w pamięci jednej instancji. Przy wielu replikach w F-01 każda liczy osobno.
- Pierwszy start po migracji tworzy nowy pierścień, więc wcześniej wydane tokeny tracą ważność (jednorazowe ponowne logowanie).
- Przy `Generation:Generator=OpenAI` autor też musi raz wpisać swój klucz w ustawieniach.
- Dokładną wersję `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` 8.0.x trzeba potwierdzić przy dodaniu pakietu.

## Success Criteria (Summary)

- Obce konto nie może wygenerować ani jednego pytania na koszt autora, bo aplikacja nie ma klucza autora.
- Użytkownik wpisuje klucz raz i od razu wie, czy działa. Brak lub odrzucenie klucza nigdy nie zabiera wklejonego tekstu.
- Żaden klucz nie pojawia się w odpowiedzi API, logu ani w bazie w jawnej postaci, co potwierdzają testy.
