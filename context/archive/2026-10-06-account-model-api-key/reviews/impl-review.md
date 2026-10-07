<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Klucz modelu podawany przez konto (BYOK)

- **Plan**: context/changes/account-model-api-key/plan.md
- **Scope**: Full plan (fazy 1–5)
- **Reviewed phases**: 1, 2, 3, 4, 5
- **Date**: 2026-10-07
- **Verdict**: APPROVED
- **Findings**: 0 critical, 2 warnings, 5 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | PASS |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Zgodność z planem: wszystkie pozycje „Changes Required” z faz 1–5 są wykonane zgodnie z planem, nic nie odbiega od planu ani nie zostało pominięte. Granice z „What We're NOT Doing” są zachowane:
- brak wyboru modelu przez użytkownika;
- brak rezerwy na klucz autora;
- limit dzienny 20 bez zmian;
- E2E bez zmian;
- limit zapisu wyłącznie na `PUT /api/settings/api-key`.

Dodatki są drobne i zgodne z zatwierdzonymi adaptacjami:
- przycisk „Cancel” i komunikat „Key saved.” na ekranie ustawień;
- zdanie z linkiem przy komunikacie `Failed`;
- notatka o jednorazowym ponownym logowaniu w `deploy-plan.md`;
- dodatkowe testy kontraktu.

Kryteria automatyczne uruchomione ponownie 2026-10-07 na `446b7a7`:
- build bez ostrzeżeń;
- brak podatnych pakietów;
- model EF bez zaległych zmian;
- `dotnet test` 329/329;
- frontend: testy 292/292, lint i build przechodzą.

Sprawdzone bez uwag:
- **Klucz nie wycieka:**
  - stałe komunikaty błędów;
  - logi tylko ze statusem i nazwą typu;
  - allow-lista kodów błędów;
  - formularz czyszczony po zapisie;
  - test LEAK-MARKER obejmuje każdy wynik.
- **Bariera kont:**
  - `IAccountOwned`;
  - brak nowego `IgnoreQueryFilters`;
  - procesor ustawia konto przed rozwiązaniem serwisu;
  - test `Each_article_is_generated_with_its_owners_key`.
- **Wyścigi:**
  - unikalny indeks rozpoznawany po nazwie;
  - `DbUpdateConcurrencyException` daje 409;
  - klucz usunięty po sprawdzeniu w endpoincie daje `ApiKeyMissing` bez wywołania modelu.
- **Klienci tworzeni per wywołanie** (`ChatClient`, `OpenAIModelClient`) używają współdzielonego `HttpClientPipelineTransport.Shared`, więc nie ma ryzyka wyczerpania gniazd.
- **Partycje limitera** wygasają po bezczynności, a pusta partycja jest nieosiągalna, bo autoryzacja działa wcześniej.

## Findings

### F1 — Pierścień kluczy leży jawnie w tej samej bazie co szyfrogramy

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Program.cs:129-131
- **Detail**: `PersistKeysToDbContext` zapisuje XML kluczy głównych bez szyfrowania w `data_protection_keys`, obok `account_api_keys.protected_key`.
  - Każdy, kto może odczytać bazę, odszyfruje klucze OpenAI wszystkich kont: pg_dump, branch lub backup Neona, pgAdmin albo wyciek connection stringa.
  - Ten sam pierścień chroni tokeny bearer, więc odczyt bazy pozwala też podrabiać sesje.
  - Ryzyko zostało przyjęte przy planowaniu, ale dokumenty (CLAUDE.md, `deploy-plan.md`) opisują je jako ostrzeżenie startowe „do rewizji”. Nie mówią wprost, że odczyt bazy ujawnia wszystkie klucze i pozwala podrobić token.
- **Fix A ⭐ Recommended**: Doprecyzować dokumenty teraz i dopisać do F-01 wymóg `ProtectKeysWithCertificate`/`ProtectKeysWithAzureKeyVault` przed pierwszym publicznym wdrożeniem
  - Strength: Przyjęty kompromis zostaje (lokalnie nie ma publicznego dostępu do bazy), a F-01 dostaje konkretny warunek zamiast ogólnej „rewizji”.
  - Tradeoff: Do wdrożenia pierścień pozostaje jawny w bazie lokalnej.
  - Confidence: HIGH — dokumentowane zachowanie Data Protection; w fazie lokalnej baza jest tylko na `127.0.0.1`.
  - Blind spot: Wybór certyfikat vs Key Vault i jego koszt na istniejącej subskrypcji nie jest sprawdzony.
- **Fix B**: Zaszyfrować pierścień już teraz certyfikatem z user-secrets/sekretu Compose
  - Strength: Zrzut bazy przestaje wystarczać od razu.
  - Tradeoff: Nowy sekret główny do przechowywania i rotacji; jego utrata unieważnia wszystkie klucze i tokeny; więcej konfiguracji lokalnej i w testach.
  - Confidence: MED — wymaga obsługi certyfikatu w kontenerze i w Testcontainers.
  - Blind spot: Wpływ na `--profile full` i E2E.
- **Decision**: FIXED (Fix A) — doprecyzowane ryzyko i twardy warunek F-01 (`ProtectKeysWithCertificate`/`ProtectKeysWithAzureKeyVault`) w `deploy-plan.md` (baner) i CLAUDE.md (`--profile full`)

### F2 — Limit na konto da się obejść, zakładając kolejne konta

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Program.cs:142-151, Api/SettingsEndpoints.cs:19-23
- **Detail**: Limiter dzieli limit po `NameIdentifier`, a rejestracja jest otwarta i nie ma żadnego limitu.
  - Atakujący dostaje 10 sprawdzeń klucza na godzinę z każdego założonego konta, więc „sprawdzarka skradzionych kluczy” jest tylko spowolniona, nie zamknięta.
  - Limiter działa w pamięci, więc każda replika liczy osobno.
- **Fix A ⭐ Recommended**: Dopisać do listy F8 w `deploy-plan.md` limit per IP (z `X-Forwarded-For`) na `PUT /api/settings/api-key` i `/api/auth/register`, łańcuchowo z limitem na konto
  - Strength: Trafia w miejsce, gdzie i tak powstaje rate limiting `/api/auth/*` (F-01). Lokalnie wektor nie istnieje.
  - Tradeoff: Do F-01 ochrona zostaje niepełna.
  - Confidence: HIGH — `UseForwardedHeaders` już jest skonfigurowane.
  - Blind spot: Współdzielone IP (NAT, sieć firmowa) mogą zablokować legalnych użytkowników.
- **Fix B**: Dodać partycję per IP już teraz
  - Strength: Zamyka obejście natychmiast.
  - Tradeoff: Lokalnie wszystko ma IP `127.0.0.1`, więc testy i ręczne sprawdzanie dzielą jeden limit; więcej kodu w fazie lokalnej.
  - Confidence: MED — wymaga osobnych testów partycji.
  - Blind spot: Zachowanie za proxy Container Apps przed F-01 nie jest sprawdzone.
- **Decision**: FIXED (Fix A) — punkt „Limit per IP na `PUT /api/settings/api-key` i `/api/auth/register`” dopisany do listy F8 w `deploy-plan.md`

### F3 — Klucz, którego nie da się odszyfrować, wygląda w ustawieniach na poprawny

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Generation/GenerationProcessor.cs:85-90, Settings/AccountApiKeys.cs:33-42
- **Detail**: Po `CryptographicException` artykuł kończy jako `ApiKeyMissing` („No OpenAI API key is set”), ale `GetStatusAsync` dalej zwraca `configured: true` z `last4`. Endpointy przyjmują więc dodania bez 409, a każde kończy się `Failed`. W logu jest ten sam powód co przy braku klucza, a żaden test nie pokrywa tej ścieżki.
- **Fix**: Logować osobny powód („stored key cannot be decrypted”, bez treści wyjątku) i dodać test procesora z uszkodzonym szyfrogramem.
- **Decision**: FIXED — osobny powód „the account's stored API key cannot be decrypted” w `GenerationProcessor`; `ApiFactory.CorruptApiKeyAsync`; test `GenerationLoggingTests.An_undecryptable_account_key_is_api_key_missing_with_its_own_reason` (zaczerwienił się po cofnięciu powodu). Status w ustawieniach nadal pokazuje klucz jako zapisany — świadomie bez zmian.

### F4 — Nieudane sprawdzenia zużywają limit prób

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/SettingsEndpoints.cs:79-84, Program.cs:139
- **Detail**: Odpowiedzi 503 (OpenAI niedostępne) i 409 (konflikt) liczą się do limitu 10 na godzinę. Przy chwilowej awarii OpenAI użytkownik, który ponawia zapis, może zablokować się na godzinę, choć żaden klucz nie został oceniony.
- **Fix**: Opisać to zachowanie w komentarzu endpointu jako zamierzone (każda próba to potencjalne wywołanie OpenAI).
- **Decision**: FIXED — komentarz przy polityce limitu w `Api/SettingsEndpoints.cs`: każda próba (także 400/409/503) liczy się celowo

### F5 — Przeglądarka może zaproponować zapisanie klucza jako hasła

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/settings/settings.html (pole klucza)
- **Detail**: Chrome i Edge ignorują `autocomplete="off"` przy `type="password"`. Po udanym zapisie mogą zaproponować zapisanie `sk-…` jako hasła do strony, a to może nadpisać zapisane hasło logowania.
- **Fix**: Ustawić `autocomplete="new-password"` oraz `data-lpignore="true"` i `data-1p-ignore` na polu klucza.
- **Decision**: FIXED — pole klucza: `autocomplete="new-password"`, `data-lpignore="true"`, `data-1p-ignore`; asercje w `settings.spec.ts`

### F6 — Rollback do obrazu sprzed S-08 nie wystartuje

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: context/deployment/deploy-plan.md (sekcja Rollback)
- **Detail**: Obraz sprzed tej zmiany wymaga globalnego `OpenAI:ApiKey`, którego w Container Apps już nie będzie, więc taka rewizja nie dostanie ruchu. Dziś to nie ma znaczenia, bo nic nie jest wdrożone, a pierwszy obraz w F-01 będzie już po S-08. Mimo to sekcja Rollback powinna to mówić.
- **Fix**: Dopisać w sekcji Rollback, że rewizje sprzed S-08 nie są celem rollbacku.
- **Decision**: FIXED — akapit w sekcji Rollback `deploy-plan.md`: rewizje sprzed S-08 nie są celem rollbacku

### F7 — Kroki ręczne potwierdzone zbiorczo

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Success Criteria
- **Location**: context/changes/account-model-api-key/plan.md (Progress, 1.5–5.2)
- **Detail**: Autor potwierdził wszystkie 11 kroków ręcznych jednym zdaniem w commicie zamykającym (`446b7a7`), bez śladu w repo. Dotyczy to też kroków wymagających osobnego przebiegu: 3.4 (`--profile full` z buildem obrazu), 4.7 (pełny przepływ z prawdziwym kluczem) i 4.8 (dwa motywy i szerokość telefonu). To informacja, nie zarzut.
- **Fix**: Brak działania, chyba że autor chce powtórzyć 3.4 albo 4.7 przed archiwizacją.
- **Decision**: ACCEPTED — autor potwierdza, że kroki ręczne zostały sprawdzone
