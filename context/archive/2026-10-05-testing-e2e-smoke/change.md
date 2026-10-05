---
change_id: testing-e2e-smoke
title: Smoke e2e minimalnego przepływu (rollout Phase 6, ryzyko #8)
status: archived
created: 2026-10-05
updated: 2026-10-05
archived_at: 2026-10-05T13:41:08Z
---

## Notes

Open a change folder for rollout Phase 6 of context/foundation/test-plan.md: "Smoke e2e minimalnego przepływu". Risks covered: #8. Test types planned: e2e (jeden test). Risk response intent: #8 — nowy użytkownik w prawdziwej przeglądarce, na prawdziwym API i bazie (generator `Sample`), bez mocków HTTP: zakłada konto, wkleja artykuł, widzi `Ready` z liczbą pytań, odpowiada na wszystkie pytania testu post-add i widzi wynik, w którym poprawne + błędne = liczba pytań, z dopiskiem post-add; artykuł jest na liście biblioteki. Unikać: dublowania macierzy stanów z #3 w e2e, stałych `sleep`, wyroczni z generatora `Sample`, zależności od danych z poprzednich przebiegów; unikalne konto na przebieg. After creating the folder, follow the downstream continuation rule.
