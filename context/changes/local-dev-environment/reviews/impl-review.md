<!-- IMPL-REVIEW-REPORT -->
# Implementation Review: Local Dev Environment (F-03)

- **Plan**: context/changes/local-dev-environment/plan.md
- **Scope**: Full plan
- **Reviewed phases**: 1, 2, 3, 4, 5
- **Date**: 2026-09-29
- **Verdict**: APPROVED
- **Findings**: 0 critical, 2 warnings, 5 observations

## Verdicts

| Dimension | Verdict |
|-----------|---------|
| Plan Adherence | PASS |
| Scope Discipline | WARNING |
| Safety & Quality | WARNING |
| Architecture | PASS |
| Pattern Consistency | PASS |
| Success Criteria | PASS |

Kryteria automatyczne uruchomione ponownie przy przeglądzie: 1.1–1.4, 2.1, 2.5–2.7, 3.2–3.4, 4.1, 4.2, 5.1, 5.2 — wszystkie PASS. Nie powtarzano: 2.2–2.4, 2.3/4.3 (audyt pakietów), 3.1, 3.5, 4.4, 4.5 (przeszły przy implementacji tej samej sesji). Punkty ręczne 1.5–5.3 potwierdzone przez autora w trakcie implementacji.

## Findings

### F1 — Brak connection stringa wywraca start; runbook deployu tego nie uwzględnia

- **Severity**: ⚠️ WARNING
- **Impact**: 🔎 MEDIUM — real tradeoff; pause to reason through it
- **Dimension**: Safety & Quality
- **Location**: Program.cs:24-31, context/deployment/deploy-plan.md (pre-flight, Krok 2)
- **Detail**: Zgodnie z planem aplikacja rzuca `InvalidOperationException` w każdym środowisku, gdy brak `ConnectionStrings:Rewise`. `deploy-plan.md` nadal opisuje pre-flight „`docker run` obrazu → `/health` 200” i `az containerapp up` bez sekretu — goły kontener i pierwsza rewizja bez sekretu teraz nie wstaną.
- **Fix**: Dopisać w nagłówku „Wstrzymane do fazy końcowej” w `deploy-plan.md` punkt: od F-03 obraz wymaga `ConnectionStrings__Rewise` (sekret Container Apps ustawiony razem z pierwszą rewizją; pre-flight przez profil Compose `full`).
  - Strength: Zachowuje fail-fast z planu; runbook jest i tak do przepisania przed F-01.
  - Tradeoff: Jedna notatka w dokumencie wstrzymanym — łatwo ją przeoczyć, jeśli F-01 nie zacznie od lektury nagłówka.
  - Confidence: HIGH — zachowanie potwierdzone kryterium 3.5.
  - Blind spot: Czy Container Apps probes TCP przed startem aplikacji nie maskują crash-loopu w logach.
- **Decision**: FIXED — deploy-plan.md: punkt w nagłówku „Wstrzymane” (sekret razem z pierwszą rewizją, pre-flight przez profil `full`)

### F2 — Healthcheck Postgresa przez socket, nie TCP

- **Severity**: ⚠️ WARNING
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: docker-compose.yml:17
- **Detail**: `pg_isready` bez `-h` sprawdza socket Unix. Przy pierwszej inicjalizacji entrypoint obrazu uruchamia tymczasowy serwer tylko na sockecie, więc kontener może zgłosić `healthy`, zanim TCP przyjmuje połączenia — `depends_on: service_healthy` puszcza `api`/`pgadmin` za wcześnie.
- **Fix**: `pg_isready -h 127.0.0.1 -U $$POSTGRES_USER -d $$POSTGRES_DB`.
- **Decision**: FIXED — `pg_isready -h 127.0.0.1` + komentarz

### F3 — `launchSettings.json` zmieniony poza planem

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Scope Discipline
- **Location**: Properties/launchSettings.json
- **Detail**: W 0a88173 (p3) `launchBrowser: true` + `launchUrl: swagger` w profilach `http`/`https` — na prośbę autora, odnotowane w commicie, działa tylko w Development. Nieszkodliwe.
- **Fix**: Zaakceptować; ewentualnie wzmianka w notatkach `change.md`.
- **Decision**: ACCEPTED — odnotowane w notatkach change.md

### F4 — Nieaktualna linia zakresu F-03 w roadmapie (klucz modelu)

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Plan Adherence
- **Location**: context/foundation/roadmap.md (F-03, Scope: „Connection string i prawdziwy klucz modelu w `dotnet user-secrets`”)
- **Detail**: Plan świadomie wyłączył klucz modelu (przeniesiony do S-02); linia zakresu dalej go obiecuje.
- **Fix**: Dopisać przy tej linii, że klucz modelu przesunięty do S-02 (dostawca nierozstrzygnięty).
- **Decision**: FIXED — adnotacja w linii zakresu F-03 (klucz modelu → S-02)

### F5 — Kontener testowy per test; brak wykrywania niewygenerowanych migracji

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: tests/rewise.Tests/MigrationTests.cs:9-16
- **Detail**: `IAsyncLifetime` na klasie testowej = nowy Postgres na każdy `[Fact]`; przy S-01 (testy izolacji FR-003) zrobi się wolno. Test nie łapie też zmiany modelu bez migracji (`HasPendingModelChanges()` dopiero w EF 9).
- **Fix**: Przy drugim teście DB przenieść kontener do `IClassFixture<>`/collection fixture; w S-01 rozważyć porównanie snapshotu z modelem przez `IMigrationsModelDiffer`.
- **Decision**: FIXED — `PostgresFixture` jako `IClassFixture<>`; nowy test `Model_has_no_changes_missing_a_migration` (snapshot vs model przez `IMigrationsModelDiffer`), sprawdzony celowym zepsuciem

### F6 — Puste hasło przy braku `.env` wychodzi późno

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: docker-compose.yml:5-9, 26-27
- **Detail**: Bez `.env` zmienne rozwijają się do pustych napisów z samym ostrzeżeniem Compose; Postgres odmawia startu dopiero po chwili.
- **Fix**: `${POSTGRES_PASSWORD:?set it in .env}` (analogicznie user i hasło pgAdmin).
- **Decision**: FIXED — `${VAR:?set it in .env}` dla użytkownika, hasła i bazy Postgresa oraz loginu pgAdmin

### F7 — `dpage/pgadmin4` bez wersji

- **Severity**: 💡 OBSERVATION
- **Impact**: 🏃 LOW — quick decision; fix is obvious and narrowly scoped
- **Dimension**: Safety & Quality
- **Location**: docker-compose.yml:22
- **Detail**: Obraz pgAdmin na `latest`; `postgres:18` pływa tylko po minorach (zgodnie z Testcontainers).
- **Fix**: Przypiąć pgAdmin do wersji głównej (np. `dpage/pgadmin4:9`).
- **Decision**: FIXED — `dpage/pgadmin4:9` (zainstalowana 9.14)
