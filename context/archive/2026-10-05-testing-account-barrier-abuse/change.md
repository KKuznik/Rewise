---
change_id: testing-account-barrier-abuse
title: Testy bariery kont (IDOR) i szczelności dziennego limitu generowania
status: archived
created: 2026-10-05
updated: 2026-10-05
archived_at: 2026-10-05T09:49:12Z
---

## Notes

Open a change folder for rollout Phase 3 of context/foundation/test-plan.md: "Bariera kont i nadużycia".
Risks covered: #5 (IDOR — konto A czyta albo zmienia artykuł, test, sesję lub odpowiedź konta B przez znane id, w nowym endpoincie albo przez obejście bariery), #7 (nadużycie kosztowe — obejście dziennego limitu generowania przez ponowienia lub równoległe żądania). Test types planned: integracja.
Risk response intent:
- #5: każdy endpoint /api wywołany z cudzym id zwraca 404 i nie zmienia żadnego wiersza, także zapisy (nie tylko odczyty); nowy endpoint bez testu dwóch kont jest wykrywany — przegląd po pełnej liście endpointów.
- #7: zlecenie ponad limit w oknie 24 h dostaje 429 i niczego nie zapisuje — także przez ponowienie i przy równoległych żądaniach, nie tylko sekwencyjnie.
After creating the folder, follow the downstream continuation rule.
