---
change_id: testing-selection-signal-integrity
title: Testy integralności sygnału doboru — post-add i klucz odpowiedzi (Phase 2)
status: archived
created: 2026-10-05
updated: 2026-10-05
archived_at: 2026-10-05T08:55:43Z
---

## Notes

Open a change folder for rollout Phase 2 of context/foundation/test-plan.md: "Integralność sygnału doboru". Risks covered: #2 (odpowiedzi z testu post-add po cichu zasilają dobór FR-011 albo flaga post-add jest ustawiana źle — z żądania, przy niepierwszym teście, w sesji), #6 (poprawna opcja trafia do przeglądarki przed udzieleniem odpowiedzi). Test types planned: integracja (Testcontainers). Risk response intent: - #2: odpowiedzi post-add nie zmieniają ani klasyfikacji słabe/opanowane, ani wag; serwer ignoruje flagę post-add z żądania; tylko pierwszy test artykułu jest post-add, sesja nigdy — oczekiwania z reguły PRD/CLAUDE.md, nie z logiki selektora. - #6: żadna odpowiedź zawierająca pytanie przed udzieleniem odpowiedzi (szczegóły artykułu, test, sesja, wznowienie) nie niesie poprawnej opcji — sprawdzany cały kształt odpowiedzi, nie jedna nazwa pola. After creating the folder, follow the downstream continuation rule.
