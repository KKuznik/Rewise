# Wklejenie artykułu i generowanie pytań (S-02) — Plan Brief

> Full plan: `context/changes/article-paste-question-generation/plan.md`

## What & Why

Użytkownik wkleja treść artykułu i dostaje wygenerowany z niej zestaw pytań jednokrotnego wyboru, a generowanie działa w tle z widocznym postępem. To gwiazda przewodnia roadmapy: jeśli pytania nie odnoszą się do wklejonego tekstu, reszta produktu traci sens. Zmiana zdejmuje też blokadę S-02 (wybór dostawcy modelu).

## Starting Point

Istnieją konta, bearer i bariera kont (`IAccountOwned` + filtr `/api` ustawiający `CurrentAccount`), ale nie ma żadnej encji domenowej, pakietu LLM ani przetwarzania w tle. Bariera działa tylko w żądaniu HTTP, więc worker bez konta nie widzi żadnych danych. Biblioteka we frontendzie to statyczne „No articles yet”.

## Desired End State

Z biblioteki użytkownik przechodzi do „Add article”, wkleja tekst i trafia na stronę artykułu z etapem generowania (`Queued` → `Generating` → `Ready`/`Failed`). Może odejść i wrócić przez listę w bibliotece. Po zakończeniu widzi 5–10 pytań po 4 warianty z zaznaczoną poprawną odpowiedzią. Po porażce artykuł zostaje, a przycisk „Try again” ponawia generowanie.

## Key Decisions Made

| Decision | Choice | Why (1 sentence) |
| --- | --- | --- |
| Dostawca modelu | OpenAI (pakiet `OpenAI` 2.x, structured outputs) za `IQuestionGenerator` | Decyzja autora; interfejs izoluje dostawcę i daje fałszywy generator w testach. |
| Gdzie działa generowanie | `BackgroundService` w procesie API; logika w `GenerationProcessor` | Działa z F5 w VS; F-01 wywoła ten sam procesor z Container Apps Job. |
| Worker a bariera FR-003 | Jedno zapytanie `IgnoreQueryFilters()` z `// barrier-exception:` zwraca tylko `(id, account_id)`, reszta w scope z ustawionym kontem | Wyłom ma jedną linię, czyta same identyfikatory i pilnuje go `BarrierGuardTests`. |
| Stan generowania | Kolumna statusu na `articles` + odpytywanie co 2 s | Job nie ma ingressu (infrastructure.md); etapy są uczciwe, bo model nie raportuje procentów. |
| Widok po generowaniu | Pytania z wariantami i zaznaczoną poprawną odpowiedzią | Pozwala ocenić, czy pytania trzymają się tekstu; S-03 zastąpi ten widok testem. |
| Długi tekst (OQ 6) | Odmowa przy wklejeniu (400), limit 60 000 znaków; minimum 500 | Jedno wywołanie modelu, przewidywalny koszt, bez ukrytego obcinania. |
| Kształt zestawu | 5–10 pytań zależnie od materiału, 4 warianty, 1 poprawna; walidacja i tasowanie po stronie serwera | Krótki tekst nie wymusza pytań z wiedzy ogólnej. |
| Limit na konto (OQ 12) | 20 zleceń generowania (dodania + ponowienia) na konto na 24 h, 429 ponad limit | Zamyka wektor kosztowy otwartej rejestracji tam, gdzie powstaje koszt modelu. |
| Porażka generowania | 1 automatyczne ponowienie, potem `Failed` + ręczne „Try again”; wbudowane ponawianie klienta OpenAI wyłączone | Ograniczona liczba płatnych wywołań, artykuł nigdy nie ginie. |
| Powrót do artykułu | Minimalna lista (tytuł + status) w bibliotece | NFR „może wrócić po gotowe pytania” działa naprawdę; S-04 rozbuduje listę. |
| Testy | Fałszywy generator w `dotnet test`, prawdziwe OpenAI tylko ręcznie | Testy nic nie kosztują i nie wymagają klucza. |

## Scope

**In scope:**
- encje `Article`, `Question`, `GenerationRequest` pod barierą, migracja `AddArticles`, testy izolacji;
- `POST/GET /api/articles`, `GET /api/articles/{id}`, `POST /api/articles/{id}/retry` z limitami z konfiguracji;
- generator OpenAI, walidator wyniku, worker z lease dla zawieszonych zadań;
- ekrany `/articles/new`, `/articles/:id`, lista w bibliotece;
- aktualizacja CLAUDE.md, `.env.example`, profilu Compose `full` i roadmapy.

**Out of scope:** test do artykułu i `is_post_add` (S-03), pełna lista i test do wybranego (S-04), dzielenie długich tekstów, streaming i pasek procentowy, Container Apps Job (F-01), edycja, usuwanie i wyłączanie artykułów, test na żywo z OpenAI w CI, rate limiting auth (F-01).

## Architecture / Approach

`POST /api/articles` zapisuje artykuł (`Queued`) i wpis `GenerationRequest` przed jakimkolwiek wywołaniem modelu. `GenerationWorker` co 2 s woła `GenerationProcessor.ProcessNextAsync`, a ten wykonuje kolejno:
1. jednym wyjątkiem od bariery wybiera `(id, account_id)` najstarszego zadania `Queued` albo zawieszonego `Generating` (starszego niż lease);
2. w nowym scope z `CurrentAccount.Id = account_id` ustawia `Generating`;
3. woła `IQuestionGenerator` (OpenAI), waliduje i tasuje wynik;
4. zapisuje pytania i `Ready` w jednym `SaveChanges`, a przy porażce ponawia raz albo ustawia `Failed`.

Frontend `Articles.watch(id)` odpytuje `GET /api/articles/{id}` do stanu końcowego.

## Phases at a Glance

| Phase | What it delivers | Key risk |
| --- | --- | --- |
| 1. Model danych i migracja | Trzy encje pod barierą, migracja, testy izolacji | Encja poza `IAccountOwned` = wyciek danych |
| 2. Endpointy artykułów | Dodanie z limitami, lista, szczegóły, ponowienie | Limit dzienny liczony z niewłaściwego źródła |
| 3. Generowanie w tle przez OpenAI | Generator, walidator, worker z ponawianiem i lease | Wyjątek od bariery szerszy niż (id, account_id); pytania z wiedzy ogólnej |
| 4. Frontend i dokumentacja | Ekrany dodania i artykułu z odpytywaniem, lista, reguły | Odpytywanie, które nie kończy się po stanie końcowym lub po wyjściu z ekranu |

**Prerequisites:** S-01 gotowe (jest); klucz OpenAI z limitem wydatków ustawionym u dostawcy; wybrany identyfikator modelu (`OpenAI:Model`); Docker do testów.
**Estimated effort:** ~3–4 sesje, 4 fazy.

## Open Risks & Assumptions

- Jakość pytań (trzymanie się tekstu) da się ocenić wyłącznie ręcznie. Prompt może wymagać kilku iteracji w fazie 3.
- Jedna instancja workera to założenie fazy lokalnej. Przy wielu replikach zapytanie wyboru zadania wymaga blokady, co rozstrzyga F-01 razem z Jobem.
- Domyślne limity (500 / 60 000 znaków, 20 na dobę, lease 10 min) to wartości startowe z konfiguracji, do korekty po użyciu.
- Nazwa API do wyłączenia wbudowanego ponawiania w `OpenAI` 2.x trzeba potwierdzić w wybranej wersji pakietu.

## Success Criteria (Summary)

- Autor wkleja artykuł i bez pilnowania ekranu dostaje 5–10 pytań, które dotyczą treści tego tekstu.
- Porażka generowania nigdy nie zabiera zapisanego tekstu, a ponowienie jest jednym kliknięciem.
- Żadne konto, także przez worker, nie widzi ani nie zmienia artykułów i pytań innego konta — co potwierdzają testy.
