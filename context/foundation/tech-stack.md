---
starter_id: dotnet
package_manager: dotnet
project_name: rewise
hints:
  language_family: multi
  team_size: solo
  deployment_target: azure-app-service
  ci_provider: github-actions
  ci_default_flow: auto-deploy-on-merge
  bootstrapper_confidence: verified
  path_taken: custom
  quality_override: false
  self_check_answers:
    typed: true
    from_official_starter: true
    conventions: true
    docs_current: true
    can_judge_agent: false
  has_auth: true
  has_payments: false
  has_realtime: false
  has_ai: true
  has_background_jobs: true
---

## Why this stack

Solowy autor buduje po godzinach trzytygodniowe MVP z kontami, generowaniem
pytań przez LLM i długim przetwarzaniem w tle. Wybór .NET + Angular pochodzi od
autora, nie z domyślnych ustawień rejestru: ASP.NET Core webapi jest sprawdzoną
domyślną kartą dla web + .NET i przechodzi wszystkie cztery bramki przyjazności
dla agentów, Angular przechodzi je tak samo. Wiodącym szkieletem jest backend,
bo mieszka w nim wszystko nośne — izolacja danych między kontami (FR-003),
wołanie modelu (FR-007) i reguła doboru pytań z historii odpowiedzi. Angular
dokładany jest osobno jedną komendą oficjalnego CLI. Koszt tej decyzji został
nazwany wprost: dwa runtime'y, dwa szkielety i przekazywanie tokenu przez
granicę, zanim powstanie pierwszy widoczny przepływ — autor przyjął go
świadomie. Cel wdrożenia to pierwsza domyślna wartość karty, bo rozstrzygnięcie
odłożono; zamyka to otwarte pytanie nr 5 z PRD. Preferencja Postgresa oznacza
podmianę dostawcy EF Core na Npgsql przy pierwszym podpięciu bazy. W samoocenie
autor zaznaczył, że nie rozpozna jeszcze, kiedy agent odchodzi od praktyki tego
stacku — to luka do pokrycia plikiem instrukcji projektu.

## Aktualizacja 2026-09-28

Decyzja autora: projekt chwilowo celuje w **.NET 8** zamiast .NET 10, bo praca odbywa się
w Visual Studio 2022, które oficjalnie nie wspiera .NET 10. Wsparcie .NET 8 kończy się
2026-11-10, więc powrót na .NET 10 jest warunkiem pierwszego wdrożenia. Baza: lokalnie
Postgres w Dockerze, docelowo Neon Free (Npgsql bez zmian). Hint `deployment_target`
powyżej pozostaje nieaktualny — decyzję niesie `context/foundation/infrastructure.md`,
sekcja „Aktualizacja 2026-09-28”.
