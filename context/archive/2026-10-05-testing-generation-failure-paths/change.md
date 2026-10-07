---
change_id: testing-generation-failure-paths
title: Test rollout phase 4 — generation failure paths never lose or strand an article
status: archived
created: 2026-10-05
updated: 2026-10-07
archived_at: 2026-10-07T10:18:48Z
---

## Notes

Open a change folder for rollout Phase 4 of context/foundation/test-plan.md: "Ścieżki awarii generowania".
Risks covered: #4 (nieudane generowanie gubi artykuł albo zostawia go na zawsze w Queued/Generating — zły klucz, timeout, restart w trakcie lease, ponowienie). Test types planned: integracja z fałszywym generatorem (wyjątek, timeout) + ręczny smoke z kluczem.
Risk response intent: #4 — po każdej awarii modelu artykuł istnieje z treścią i kończy w Failed albo Ready; nic nie wisi po upływie lease; ponowienie nie dubluje pytań; challenge „201 przy dodaniu znaczy, że treść jest bezpieczna”; avoid test tylko szczęśliwej ścieżki fałszywego generatora.
After creating the folder, follow the downstream continuation rule.
