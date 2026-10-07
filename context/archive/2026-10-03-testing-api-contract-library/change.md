---
change_id: testing-api-contract-library
title: Testy kontraktu frontend↔API i macierzy stanów wiersza biblioteki (faza 1 planu testów)
status: archived
created: 2026-10-03
updated: 2026-10-07
archived_at: 2026-10-07T10:18:11Z
---

## Notes

Open a change folder for rollout Phase 1 of
  context/foundation/test-plan.md: "Kontrakt frontend↔API i stany biblioteki".
  Risks covered: #1 (rozjazd kształtu odpowiedzi frontend↔API), #3 (zły stan/akcja wiersza biblioteki). Test
  types planned: kontrakt + komponent.
  Risk response intent:
  - #1: zmiana nazwy, typu albo obecności pola w prawdziwej odpowiedzi API wywraca test frontendu, zanim ekran
  przestanie pokazywać stan; fikstury pochodzą z prawdziwego API, nie z ręcznych mocków.
  - #3: każda kombinacja stanu wiersza (status × otwarty test × wykluczenie × błąd 404/409/inny) daje właściwą
  akcję, etykietę i komunikat, a błąd zostaje w swoim wierszu.
  Pisz po polsku. After creating the folder, follow the downstream continuation rule.
