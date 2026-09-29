<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Account registration and login (S-01)

- **Plan**: context/changes/account-registration-and-login/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3, 4
- **Date**: 2026-09-29
- **Verdict**: NEEDS ATTENTION
- **Findings**: 0 critical, 4 warnings, 6 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | WARNING |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | WARNING |
| Success Criteria | PASS |

Success criteria: `dotnet build rewise.sln` 0 ostrzeżeń (Debug i Release), `dotnet test rewise.sln` 22/22, test dryfu migracji zielony, brak podatnych pakietów, `npm test -- --watch=false` 64/64, `npm run lint` i `npm run build` zielone. Wszystkie wiersze Manual w Progress zostały potwierdzone przez autora w trakcie implementacji. Wszystkie adaptacje z `change.md` są wdrożone zgodnie z opisem; zakazy z „What We're NOT Doing” są przestrzegane.

## Findings

### F1 — Operacje masowe i surowy SQL omijają barierę zapisu

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Data/RewiseDbContext.cs (EnforceAccountBarrier)
- **Detail**: Bariera zapisu działa tylko w `SaveChanges` dla śledzonych encji. `ExecuteUpdate`/`ExecuteDelete` (EF 7+) nie przechodzą przez `SaveChanges`: filtr zapytań ogranicza je do własnych wierszy, ale `SetProperty(x => x.AccountId, innyId)` przeniesie własne wiersze do cudzego konta. `ExecuteSql*` i `IgnoreQueryFilters()` omijają barierę całkowicie. Dziś nie ma encji `IAccountOwned`, więc nie ma wycieku — problem zaczyna się od S-02.
- **Fix A ⭐ Recommended**: Test-strażnik w `rewise.Tests` (przeszukuje źródła: `IgnoreQueryFilters`, `ExecuteSql`, `SetProperty(` z `AccountId` poza allow-listą) + reguła w `lessons.md`
  - Strength: Tani, deterministyczny, łapie problem w CI, zanim trafi do przeglądu; pasuje do reguły „barrier, not a filter”.
  - Tradeoff: Test na tekście źródła — obejście przez aliasy lub refleksję wciąż możliwe.
  - Confidence: MED — prosty mechanizm, ale heurystyczny.
  - Blind spot: Nie pokrywa raw SQL w migracjach (który jest tam uprawniony — musi być na allow-liście).
- **Fix B**: Interceptor EF (`IDbCommandInterceptor`) odrzucający `UPDATE`/`DELETE` tabel owned bez warunku na `account_id`
  - Strength: Egzekwowane w runtime, niezależnie od składni wywołania.
  - Tradeoff: Parsowanie SQL w interceptorze jest kruche i trudne do testowania.
  - Confidence: LOW — łatwo o fałszywe alarmy.
  - Blind spot: Nieznany kształt SQL generowanego przez przyszłe zapytania.
- **Decision**: FIXED + ACCEPTED-AS-RULE: Bypassing the account barrier needs a written justification (Fix A — tests/rewise.Tests/BarrierGuardTests.cs; context/foundation/lessons.md)

### F2 — Typ pochodny implementujący `IAccountOwned` jest po cichu pomijany

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Data/RewiseDbContext.cs:53-60
- **Detail**: Pętla bariery bierze tylko typy z `BaseType is null`. Jeśli typ pochodny (TPH/TPT) implementuje `IAccountOwned`, a jego korzeń nie, nie dostaje filtra, FK ani concurrency tokenu — bez błędu. Bariera powinna failować głośno.
- **Fix**: W `OnModelCreating` rzucić `InvalidOperationException`, gdy typ niekorzeniowy implementuje `IAccountOwned`, a jego korzeń nie.
- **Decision**: FIXED (wyjątek w `RewiseDbContext.OnModelCreating` + test `An_owned_type_under_an_unowned_root_fails_the_model`)

### F3 — Interceptor rozpoznaje tylko względne URL-e `/api` (pułapka na F-01)

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Architecture
- **Location**: web/src/app/auth/auth.interceptor.ts:11-16, 29
- **Detail**: `pathOf`/`isApi` rozpoznają tylko względne `/api…`. `deploy-plan.md` zapowiada w F-01 interceptor doklejający bezwzględny adres bazowy API. Jeśli zadziała przed `authInterceptor`, żadne żądanie nie dostanie tokenu, a 401 nie zostanie obsłużone. Dziś nic nie psuje, a zawężenie do względnych URL-i jest dobre dla bezpieczeństwa (token nie trafia do obcego originu).
- **Fix A ⭐ Recommended**: Dopisać do banera `deploy-plan.md` (punkt o adresie bazowym), że interceptor adresu bazowego musi stać po `authInterceptor` w `withInterceptors([...])`, albo auth musi rozpoznawać skonfigurowany origin
  - Strength: Zero kodu teraz; decyzja trafia tam, gdzie F-01 i tak będzie projektowane.
  - Tradeoff: Opiera się na tym, że ktoś przeczyta baner.
  - Confidence: HIGH — F-01 i tak musi ten baner przejść.
  - Blind spot: Kształt konfiguracji adresu bazowego nie jest jeszcze znany.
- **Fix B**: Już teraz wspólny helper `apiUrl()` + dopasowanie po originie API w interceptorze i spec dla bezwzględnych URL-i
  - Strength: Pułapka znika w kodzie.
  - Tradeoff: Projektuje konfigurację F-01 przed jej planem.
  - Confidence: MED — ryzyko przeróbki w F-01.
  - Blind spot: Czy F-01 wybierze plik environment czy runtime `config.json`.
- **Decision**: FIXED (Fix A — uwaga w banerze `context/deployment/deploy-plan.md`, punkt „Adres bazowy API”)

### F4 — Równoczesna rejestracja tego samego e-maila kończy się 500; niezgodne znaki w e-mailu

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: Api/AuthEndpoints.cs (RegisterAsync); Migrations/20260929120218_AddAccounts.cs:111-120
- **Detail**: Unikalny jest tylko `normalized_user_name` (UserName = e-mail). Dwie równoczesne rejestracje przechodzą sprawdzenie w `UserManager`, druga trafia w unikalny indeks, `DbUpdateException` nie jest obsłużony, więc zwracane jest 500 zamiast 400 `DuplicateUserName`. Dodatkowo `EmailAddressAttribute` i `Validators.email` akceptują znaki (`'`, `!`, `#`…), których domyślne `AllowedUserNameCharacters` nie przepuszcza, więc poprawny adres dostaje „Enter a valid email address.”.
- **Fix**: `options.User.AllowedUserNameCharacters = null` (UserName i tak jest e-mailem walidowanym osobno) + w register łapać naruszenie unikalności (Npgsql `23505`) i zwracać 400 `DuplicateUserName`; test na znak `'` w adresie.
- **Decision**: FIXED (`AllowedUserNameCharacters = string.Empty`; `23505` → 400 `DuplicateUserName`; testy `Concurrent_registrations_of_one_email_…` i `Email_with_characters_outside_the_default_username_set_can_register`)

### F5 — Spóźniona odpowiedź refresh może „wskrzesić” sesję po logout

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/auth/auth.ts:82-110
- **Detail**: `refresh()` zapisuje tokeny w `tap(store)` bez sprawdzenia, czy sesja nadal istnieje. Jeśli refresh jest w locie, a logout zakończy się i wywoła `clear()`, spóźniona odpowiedź zapisze tokeny z powrotem; wydany przed rotacją stampu refresh token może pozostać ważny.
- **Fix**: Licznik generacji sesji: `clear()` go zwiększa, a `store()` z refreshu rozpoczętego w starszej generacji jest ignorowany; spec na ten przeplot.
- **Decision**: FIXED (licznik `generation` w `Auth`; spóźniony refresh kończy się błędem zamiast zapisu; spec `a refresh that answers after logout does not restore the session`)

### F6 — Wywołania auth i `/api/me` nie mają timeoutu (odstępstwo od wzorca `Health`)

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: web/src/app/auth/auth.ts; web/src/app/library/library.ts
- **Detail**: `Health.check()` chroni się `timeout(HEALTH_TIMEOUT_MS)` przed zawieszonym API. Login, register, refresh i `/api/me` tego nie robią, więc przy wiszącym API przycisk zostaje na „Logging in…”.
- **Fix**: Dodać `timeout(...)` w `Auth` (i w wywołaniu `/api/me`) według wzorca `Health`, ze specem z `vi` fake timers.
- **Decision**: FIXED (`API_TIMEOUT_MS = 10000` na register/login/refresh/logout i `/api/me`; spec `login fails when the API does not answer in time`)

### F7 — Rejestracja udana, a logowanie po niej nieudane, pokazuje „Could not create the account”

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: web/src/app/auth/auth.ts:66-70; web/src/app/register/register.ts:70-73
- **Detail**: `register()` łączy się z `login` przez `switchMap`. Gdy konto powstało, ale logowanie padło (sieć, 5xx), użytkownik widzi „Could not create the account. Try again.”, a ponowna próba zwraca „already exists”.
- **Fix**: Rozróżnić etapy: po udanej rejestracji i nieudanym logowaniu przekierować na `/login` z komunikatem „Account created — log in”.
- **Decision**: FIXED (`LoginAfterRegisterError` w `Auth.register`; Register → `/login?registered=1`; Login pokazuje „Your account was created. Log in to continue.”; 3 speki)

### F8 — Utwardzenie auth przed publicznym adresem (enumeracja, lockout DoS, brak rate limitingu, refresh bez rotacji)

- **Severity**: 💬 OBSERVATION
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Api/AuthEndpoints.cs:18-19, 66-90; Program.cs:80-83
- **Detail**: Po pierwsze, komentarz twierdzi, że login nie ujawnia istnienia kont, ale `/register` zwraca `DuplicateUserName`, a `PasswordSignInAsync` dla nieznanego użytkownika odpowiada szybciej (bez hashowania), więc enumeracja jest możliwa. Po drugie, lockout 5/5 min pozwala komuś trzymać znany e-mail stale zablokowany, a na `/api/auth/*` nie ma rate limitingu (rejestr ryzyk nazywa otwartą rejestrację wektorem kosztowym). Po trzecie, refresh token nie jest rotowany ani jednorazowy (14 dni, jak w `MapIdentityApi`). Plan świadomie odłożył limity, a dziś wszystko jest lokalne.
- **Fix**: Poprawić komentarz o enumeracji (stan faktyczny) + dopisać do banera `deploy-plan.md` wymaganie F-01: rate limiting per IP na `/api/auth/*` (wbudowany w .NET 8), decyzja o rotacji lub skróceniu refresh tokenu i o lockoutcie.
  - Strength: Nie rozszerza S-01, a wymaganie trafia do fazy, w której ryzyko staje się realne.
  - Tradeoff: Do F-01 ryzyka zostają (akceptowalne lokalnie).
  - Confidence: HIGH — spójne z decyzją planu „limity w S-02 / nic publicznego do F-01”.
  - Blind spot: Czy S-02 doda własny limit na konto, który częściowo to pokryje.
- **Decision**: FIXED (komentarz o enumeracji w `AuthEndpoints.cs` i `login.ts` poprawiony; wymagania F-01 w banerze `context/deployment/deploy-plan.md`)

### F9 — Drobne nieudokumentowane dodatki poza planem

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Scope Discipline
- **Location**: Api/AuthEndpoints.cs:176-179; tests/rewise.Tests/AuthTests.cs; web/src/app/library/*; web/src/styles.css
- **Detail**: Poza planem i poza notatkami `change.md`: serwerowa walidacja formatu e-maila (400 `InvalidEmail`) z testem `Invalid_email_returns_400_InvalidEmail`, test `Me_without_a_token_returns_401`, stan błędu „Could not load your account.” w bibliotece, mapowanie `DuplicateEmail`/`InvalidEmail` w rejestracji i wspólne globalne style formularzy. Wszystkie są nieszkodliwe i zgodne z duchem planu.
- **Fix**: Dopisać jedną linię do Notes w `change.md`, żeby źródło prawdy było kompletne.
- **Decision**: FIXED (linia w Notes `change.md`)

### F10 — `IsolationTests` uruchamia dwa kontenery Postgresa

- **Severity**: 💬 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Pattern Consistency
- **Location**: tests/rewise.Tests/IsolationTests.cs:33-34; tests/rewise.Tests/ApiFactory.cs
- **Detail**: Klasa używa jednocześnie `PostgresFixture` i `ApiFactory`, więc startuje dwa kontenery; `ApiFactory.CreateContext` duplikuje `PostgresFixture.CreateContext`. Koszt: czas, nie poprawność.
- **Fix**: `ApiFactory` udostępnia `GetConnectionString(database)`, a `IsolationTests` rezygnuje z `PostgresFixture`.
- **Decision**: FIXED (`ApiFactory.GetConnectionString(database)`; `IsolationTests` na jednym kontenerze; nieużywany helper usunięty z `PostgresFixture`)

## Triage summary (2026-09-29)

- Fixed: F2, F3 (Fix A), F4, F5, F6, F7, F8, F9, F10
- Fixed + rule: F1 (Fix A) — „Bypassing the account barrier needs a written justification” w `context/foundation/lessons.md`
- Po poprawkach: `dotnet test rewise.sln` 26/26, `npm test -- --watch=false` 69/69, lint i build zielone; każda nowa asercja przeszła celowe zepsucie (czerwona na zepsutym kodzie).
