---
change_id: testing-local-quality-gates
title: Lokalne bramki jakości — hook po edycji i pre-commit (faza 5 planu testów)
status: archived
created: 2026-10-05
updated: 2026-10-07
archived_at: 2026-10-07T10:19:21Z
---

## Notes

Open a change folder for rollout Phase 5 of context/foundation/test-plan.md: "Bramki jakości lokalnie".
Risks covered: przekrojowo (#1–#8 — bramki chronią istniejące testy przed pominięciem, nie dodają nowych scenariuszy). Test types planned: hook po edycji + pre-commit.
Risk response intent: zablokować regresję w chwili edycji i przed commitem — edycja psująca build/lint/nullowalność albo test kontraktu (#1), bariery (#5) czy flagi post-add (#2) ma dać sygnał agentowi w pętli, zanim zmiana trafi do commita; bramki z §5 (build + lint, `dotnet test rewise.sln`, `npm test -- --watch=false`, kontrakt) muszą faktycznie pękać na celowo zepsutym pliku. Ograniczenia: faza lokalna (bez CI, bez push), `dotnet test` wymaga Dockera (Testcontainers) i jest wolny — dobrać bramkę do momentu (koszt × sygnał); `UPDATE_CONTRACT_FIXTURES` nigdy ustawione w hooku.
After creating the folder, follow the downstream continuation rule.
