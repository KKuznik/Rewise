---
change_id: main-page-ui
title: Main page ui
status: archived
created: 2026-10-01
updated: 2026-10-01
archived_at: 2026-10-01T09:59:30Z
---

## Notes

Decyzje autora (2026-10-01, po research):

- **Motyw / źródło tokenów:** shadcn/ui **Neutral** — słownik ról (`background`, `foreground`,
  `primary`, `primary-foreground`, `muted`, `muted-foreground`, `border`, `destructive`, `ring`,
  `radius`) i wartości presetu, przepisane do `:root` w `web/src/styles.css`. Kopiujemy wartości,
  nie instalujemy shadcn (brak Tailwinda; plain CSS zostaje).
- **Motyw jasny jako domyślny, tryb ciemny jako drugi zestaw wartości** — wyłącznie na warstwie tokenów.
- **Zakres:** fundament + 2 widoki — tokeny (jasny i ciemny), współdzielone prymitywy (przycisk,
  przycisk główny, link w roli przycisku, focus, komunikaty), powłoka (`app.html`: nagłówek,
  nawigacja, wylogowanie, status API) i biblioteka `/`. Pozostałe ekrany dostają tokeny przez style
  globalne; ich szlif w kolejnych zmianach.
- **Zależności:** dozwolone (np. font webowy), każda nazwana w planie jako dodanie do stacku.
- **Bramka wizualna:** strona „kitchen sink” ze stanami biblioteki + ręczny zrzut (desktop i jedna
  szerokość mobilna).
