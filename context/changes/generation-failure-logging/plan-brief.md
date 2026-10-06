# Logi porażek generowania pytań — skrót planu

> Pełny plan: `context/changes/generation-failure-logging/plan.md`
> Źródło: `context/audits/observability/2026-10-05_article-generation-test-session-accounts.md` (G1, G2, G3, G6)

## Co i po co

Logi są jedynym sygnałem z produkcji, a porażki generowania pytań (FR-007) nigdy nie dochodzą w nich do Error i tracą przyczynę. Martwy klucz OpenAI może więc na stałe wyłączyć generowanie, a w logach będą wyłącznie ostrzeżenia bez powodu. Zmiana daje każdej porażce jedną linię z właściwym poziomem i przyczyną, bez łamania zasady „żadnej treści artykułu ani klucza w logach”.

## Punkt wyjścia

- `GenerationProcessor` loguje każdą porażkę jako Warning z samą kategorią (`:178`). Komunikat `QuestionGenerationException` przepada (`:87-90`), a nieoczekiwany wyjątek zostawia tylko nazwę typu (`:96`).
- `OpenAiQuestionGenerator` dubluje to własnym Warningiem bez id artykułu. Wyczerpaną kwotę (`429 insufficient_quota`) traktuje jako błąd przejściowy (`Transient`).
- Dowód runtime z audytu: P6 (martwy klucz) i P7 (zero pytań) dają same `warn:`, bez przyczyny.

## Stan docelowy

- Każda porażka daje jedną linię w procesorze z ArticleId, kategorią, próbą i przyczyną (status, kod błędu OpenAI, komunikat walidatora).
- Końcowe `Failed` to Error, ponowienie to Warning.
- Bug w generatorze to Error z łańcuchem typów i stosem, bez komunikatów.
- Linie mają stałe `EventId`, pod alerty.
- Ponowny `probe/suite.sh`: P6 daje Error z `invalid_api_key`, P7 daje Warning, potem Error z „Expected 5-10 questions, got 0”.

## Podjęte decyzje

| Decyzja | Wybór | Uzasadnienie (1 zdanie) | Źródło |
|---|---|---|---|
| Poziom wyniku | `Failed` = Error, ponowienie = Warning | Error znaczy „użytkownik zobaczył błąd”; martwy klucz (Permanent) alarmuje już przy pierwszym artykule. | Plan |
| Bug w generatorze | Error przy każdym wystąpieniu: typy + stos, bez `Message` | Bug da się zlokalizować, a komunikat, który mógłby cytować odpowiedź modelu, nie trafia do logu. | Plan |
| `429 insufficient_quota` | `Permanent` | Brak drugiego, skazanego wywołania; od razu `Failed` i Error. | Plan |
| Linia generatora | Usunięta; przyczyna w komunikacie wyjątku, log raz w procesorze | Jedna linia na porażkę z id artykułu zamiast dwóch łączonych po czasie. | Plan |
| Kod błędu OpenAI | `error.code`/`error.type` przez białą listę, bez `error.message` | Komunikat OpenAI potrafi zawierać fragment klucza. | Audyt / Plan |
| Testy logów | Własny przechwytujący `ILoggerProvider` w hoście testowym | Ten sam wzorzec co `CollectingLogger`, bez nowej zależności. | Plan |

## Zakres

**W zakresie:**
- komunikaty i klasyfikacja w `OpenAiQuestionGenerator`, usunięcie jego logowania;
- polityka poziomów, przyczyna i `EventId` w `GenerationProcessor`, w tym gałąź „próby wyczerpane przez porzucone przebiegi”;
- testy: generator (bez Dockera) i nowe `GenerationLoggingTests` (Docker);
- opis testów w CLAUDE.md;
- dowód przed i po w worktree prób.

**Poza zakresem:**
- przyczyna na artykule i w API (G7);
- logi dzierżawy i workera (G4, G5);
- konfiguracja logów, EF i pipeline (P1–P3);
- frontend.

## Podejście

Przyczyna podróżuje w wyjątku, a log powstaje w jednym miejscu: w procesorze, który zna artykuł i wie, czy to ponowienie, czy koniec. Generator wpisuje do `QuestionGenerationException.Message` wyłącznie wartości bezpieczne (status, kod i typ z białej listy, liczby, nazwy). Procesor nigdy nie loguje wyjątków wewnętrznych ani `ToString()`. Dla nieoczekiwanego wyjątku buduje opis z samych typów i `StackTrace`.

## Fazy w skrócie

| Faza | Co dostarcza | Główne ryzyko |
|---|---|---|
| 1. Generator: przyczyna w wyjątku | Komunikaty z kodem, typem, limitem i `HttpRequestError`; `insufficient_quota` → Permanent; generator bez logów | Body błędu w nieoczekiwanym kształcie; parsowanie nie może rzucić |
| 2. Procesor: poziomy i przyczyna | Warning/Error wg wyniku, Error dla buga (typy + stos), `EventId`, `GenerationLoggingTests` | Przypadkowe przekazanie `ex` do loggera (wypisałby `Message`) |
| 3. Dowód przed i po | P6/P7 z audytu na nowym kodzie | Worktree prób trzeba zsynchronizować z wstrzyknięciami |

**Warunki wstępne:** Docker (testy integracyjne, `rewise-probe-pg`), worktree prób z audytu.
**Szacowany nakład:** ok. 1 sesja, 3 krótkie fazy.

## Otwarte ryzyka i założenia

- Zakładam, że `ClientResultException.GetRawResponse()` w OpenAI SDK 2.14 daje zbuforowane body. Weryfikuje to test z fałszywym handlerem w fazie 1.
- Linie Error zaczną alarmować dopiero po założeniu reguł w Log Analytics (F-01). Ta zmiana daje tylko sygnał, nie alert.

## Kryteria sukcesu (skrót)

- Martwy klucz albo wyczerpana kwota dają Error z kodem błędu przy pierwszym dotkniętym artykule.
- Każde `Failed` ma w logu przyczynę, a bug w generatorze ma stos.
- Żaden log nie zawiera treści artykułu, odpowiedzi modelu ani klucza, co potwierdzają testy z `LEAK-MARKER`.
