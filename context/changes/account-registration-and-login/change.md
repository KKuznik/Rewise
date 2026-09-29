---
change_id: account-registration-and-login
title: Account registration and login
status: implementing
created: 2026-09-29
updated: 2026-09-29
archived_at: null
---

## Notes

- 2026-09-29, Phase 1 (decyzja autora): Identity nadaje tabelom i indeksom `EmailIndex`/`UserNameIndex` nazwy jawnie, a `UseSnakeCaseNamingConvention()` jawnych nazw nie nadpisuje. `RewiseDbContext.OnModelCreating` przepisuje więc ręcznie 4 tabele i 2 indeksy na snake_case (plan zakładał, że zrobi to konwencja).
- 2026-09-29, Phase 1: `AddAuthentication()` bez schematu jest rejestrowane już w fazie 1 (wymaga go DI `SignInManager`); faza 2 dopina schemat bearer do tego wywołania zamiast dodawać drugie.
