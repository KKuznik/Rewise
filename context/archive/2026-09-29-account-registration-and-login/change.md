---
change_id: account-registration-and-login
title: Account registration and login
status: archived
created: 2026-09-29
updated: 2026-09-29
archived_at: 2026-09-29T13:25:25Z
---

## Notes

- 2026-09-29, Phase 1 (decyzja autora): Identity nadaje tabelom i indeksom `EmailIndex`/`UserNameIndex` nazwy jawnie, a `UseSnakeCaseNamingConvention()` jawnych nazw nie nadpisuje. `RewiseDbContext.OnModelCreating` przepisuje więc ręcznie 4 tabele i 2 indeksy na snake_case (plan zakładał, że zrobi to konwencja).
- 2026-09-29, Phase 1: `AddAuthentication()` bez schematu jest rejestrowane już w fazie 1 (wymaga go DI `SignInManager`); faza 2 dopina schemat bearer do tego wywołania zamiast dodawać drugie.
- 2026-09-29, Phase 3 (decyzja autora): bariera zapisu szersza niż kontrakt planu. `Modified`/`Deleted` bez bieżącego konta albo dla wiersza, którego oryginalne `AccountId` nie jest bieżącym kontem, rzuca wyjątek; `AccountId` jest concurrency tokenem, więc `UPDATE`/`DELETE` dopasowuje też `account_id` (podrobiony właściciel przy `Attach` nie trafia w żaden wiersz). Testy: `Updating_/Deleting_another_accounts_probe_throws`, `Taking_over_another_accounts_probe_throws`, `..._with_a_forged_owner_touches_nothing`.
- 2026-09-29, Phase 2: `AllowAnonymous()` na każdym anonimowym endpoincie, nie na podgrupie `/auth` — w .NET 8 metadane `IAllowAnonymous` wygrywają z `RequireAuthorization()`, więc logout w podgrupie anonimowej nie wymagałby tokenu.
- 2026-09-29, Phase 3 (prośba autora, poza planem): Swagger (tylko Development) ma schemat `bearer` i przycisk „Authorize” — wklejasz `accessToken` z `POST /api/auth/login`, żeby wołać endpointy wymagające logowania.
- 2026-09-29, Phase 4: logout po 401 też odświeża token i ponawia wywołanie (bez tego wygasły access token blokowałby unieważnienie refresh tokenu na serwerze); `guestGuard` przekierowuje zalogowanych z `/login` i `/register` na `/`; błąd zapisu do `localStorage` zostawia sesję w pamięci karty (błąd odczytu = wylogowany).
- 2026-09-29, drobne dodatki poza planem (impl-review F9): serwerowa walidacja formatu e-maila w register (400 `InvalidEmail`, test `Invalid_email_returns_400_InvalidEmail`), test `Me_without_a_token_returns_401`, stan błędu „Could not load your account.” w bibliotece, mapowanie `DuplicateEmail`/`InvalidEmail`/`InvalidUserName` w rejestracji, wspólne style formularzy w `web/src/styles.css`.
