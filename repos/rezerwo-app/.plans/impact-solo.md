# REZ-101: analiza wpływu zmiany (praca solo)

Podstawa: `.plans/REZ-101-with-lsp.md` (plan zweryfikowany z kodem). Analiza statyczna, w jednym wątku, bez podagentów. Nic nie uruchamiałem ani nie zmieniałem w kodzie. Dla `FinanceWeek` opieram się na wynikach sondy z planu; sam jej nie powtarzałem.

## Wniosek

Zmiana w kodzie dotyka tylko `rezerwo-app/api` (2 pliki + 1 nowy test). Poza tym są trzy rzeczy, których plan nie rozstrzyga:

1. **Konflikt definicji tygodnia** między planem (pn 06:00) a `rezerwo-reports` (pn 00:00).
2. **Konflikt nazwy pola** między planem (`weekly_booking_count`) a `rezerwo-reports/definicje.md` (`bookings_in_week`).
3. **Test kontraktowy e2e zostanie zepsuty**, a CI go nie wykryje.

Punkty 1 i 2 wymagają decyzji uczestnika przed implementacją.

## 1. rezerwo-app

### Miejsca wymagające zmian

| Plik | Zmiana |
|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | konstruktor `(Db db, TimeProvider time)`; `JOIN offices` dla `time_zone`; rozszerzenie `file sealed record RoomRow`; granice tygodnia na strefę; jedno zapytanie `GROUP BY room_id` na strefę; mapowanie do `Room` |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | nowe pole w `Room` (ostatni parametr) |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | nowy plik |

### Zależności i promień rażenia

- `Room` jest używany wyłącznie przez `RoomsController.List`; konstruktor `new Room(` występuje raz. Dodanie pola nie dotyka tras administracyjnych ani `Availability`.
- `TimeProvider` jest singletonem (`Program.cs:10`), w testach podmieniany na `ApiFactory.Clock`. Dla `RoomsController` to nowa zależność, ale DI rozwiąże ją bez zmian w rejestracji.
- `FinanceWeek` pochodzi z binarnej `api/lib/Rezerwo.Finance.Weeks.dll`. `RoomsController.Availability` już z niego korzysta, więc to zależność współdzielona. Nie zmieniaj semantyki użycia w `Availability`.
- **Nie używać** `OccupancyWindow.ForOffice` (pn 00:00, nieużywany w kodzie produkcyjnym, ma własny test `OccupancyWindowTests`). Tak samo `Maintenance/OccupancyCacheKey` (klucz tygodnia od 2025-01-06, bez godziny 06:00) i `Billing/BookingExportKey` (tydzień ISO). Trzy różne definicje „tygodnia” już istnieją w kodzie; ta zmiana będzie czwartą. Wybór nie może się z nimi nieświadomie mieszać.
- `/rooms` zwraca teraz wynik zależny od czasu. Brak cache'u po stronie API (`OccupancyCacheKey` nie jest podpięty do `/rooms`), więc nie ma ryzyka nieaktualnych wartości. Warto to potwierdzić grepem przy implementacji.

### Frontend (`web/`): bez zmian wymaganych, ale sprawdzony

- `web/packages/api-client/src/index.ts`: `mapRoom` buduje obiekt jawnie z wybranych pól, więc nowy klucz JSON jest ignorowany. Typ `ApiRoom` nie zawiera nowego pola. Nic się nie psuje.
- `api-client/src/index.test.ts` używa `toEqual` na wyniku `mapRoom`. Skoro `mapRoom` nie przepuszcza nowego pola, test pozostaje zielony. Jeśli ktoś później doda pole do `Room`, ten test trzeba będzie zmienić.
- Panel admina (`AdminPage.tsx`) i `BookingPage.tsx` pracują na `Room` z api-clienta; kolumn „Liczba rezerwacji” nie ma i ticket wyłącza UI z zakresu.
- Uwaga: `AGENTS.md` zabrania diagnozowania przygotowanych usterek frontendu przed W5. Tej analizy nie rozszerzałem na ich szukanie.

## 2. rezerwo-e2e

### Miejsca wymagające zmian

- `tests/api-rooms.spec.ts` asertuje **dokładny** zestaw 7 kluczy `Room`. Po zmianie test padnie z powodu nowego klucza. Trzeba dopisać nowe pole do listy (po sortowaniu alfabetycznym trafi na koniec listy, po `office_id`, jeśli nazwa to `weekly_booking_count`; przy `bookings_in_week` trafi na początek, przed `capacity`).
- `AGENTS.md` e2e: „nie implementuj zmian domenowych w tym repo”. Aktualizacja kontraktu to nie logika domenowa, ale decyzja należy do uczestnika.
- `README.md` e2e, sekcja „API contract”, mówi o „exact field set”; opis nadal prawdziwy, nie wymaga zmiany.

### Luki w testach e2e

- **Test `api` jest wyłączony domyślnie.** `playwright.config.ts` dodaje projekt `api` tylko przy ustawionym `REZERWO_API_URL`. Dlatego zerwany kontrakt nie zostanie wykryty bez ręcznego uruchomienia.
- **Workflow `.github/workflows/rooms-ci.yml` uruchamia tylko `vitest` (web) i Playwright e2e.** Nie uruchamia `dotnet test` ani `pytest`, nie ustawia `REZERWO_API_URL`. W efekcie ani nowe testy C#, ani zaktualizowany kontrakt API nie są sprawdzane w CI forka. Zielone CI nie mówi nic o REZ-101. To najważniejsza luka procesowa.
- Brak jakiegokolwiek e2e dla wartości licznika (granice, strefy); sam kontrakt sprawdza tylko nazwy kluczy.
- `tests/fixtures/occupancy-response.ts` zawiera `bookings_in_week` i granicę `2026-12-13T23:00:00Z` (północ w Warszawie, pn 00:00). Nic go nie importuje (grep po `rezerwo-e2e` zwraca tylko definicję), więc nie psuje testów, ale pokazuje, że wcześniej przyjęto nazwę `bookings_in_week` i granicę 00:00. Przy granicy 06:00 ta fixtura byłaby błędna. Nie zmieniać bez decyzji; to martwy kod, ale wprowadza w błąd.
- `fixtures/admin-kpi.json` (tygodnie `2026-P53`, start `2027-01-04T00:00`) to kolejna definicja tygodnia (00:00). Niezwiązana z `/rooms`, ale potwierdza, że w ekosystemie dominuje 00:00.

## 3. rezerwo-reports

Brak zależności od kodu: raport czyta bazę SQLite bezpośrednio (`raport_tygodniowy.py`) i nie woła API. Zmiana w API **nie zepsuje** żadnego testu `pytest`. Ryzyko jest semantyczne.

### Konflikt definicji

`definicje.md` mówi: „Other systems that show these same figures should give the same results” i definiuje tydzień jako **pn 00:00 – koniec niedzieli** w strefie biura. Pole ma nazywać się **`bookings_in_week`**. Plan REZ-101 (z OpenWiki `week-policy.md`, sekcja `finance-week`) przyjmuje **pn 06:00 – pn 06:00 (koniec wyłączny)** i `weekly_booking_count`.

Skutek, gdy zostaną obie definicje:

- Raport i API dadzą **różne liczby dla tej samej sali**, gdy rezerwacja zaczyna się w pn 00:00–05:59 lokalnie albo w następnym pn 00:00–05:59 (rezerwacja o 03:00 w poniedziałek: raport liczy ją do nowego tygodnia, API do poprzedniego).
- Nazwa pola API i JSON raportu się rozjeżdżają, wbrew zapisowi w `definicje.md`.
- Dodatkowa różnica dla bieżącego tygodnia: raport w „bieżącym” dniu lokalnym pn 00:30 pokazuje już nowy tydzień (test `test_report_shows_new_week_at_0030_on_monday_office_time`), API w tej samej chwili — stary.

Czego **nie wiem**: która definicja jest nadrzędna. OpenWiki (jedyne dopuszczone źródło polityki tygodnia) mówi 06:00, a `definicje.md` mówi 00:00. Nie rozstrzygam tego sam; to pytanie do uczestnika (i ewentualnie do właściciela raportów).

### Miejsca, które trzeba będzie zmienić, zależnie od decyzji

- Wariant A (API ma być zgodne z OpenWiki, 06:00): `definicje.md` i `raport_tygodniowy.py` (`_week_bounds`: `time.min` → 06:00 oraz warunek „przed 06:00 w pn = poprzedni tydzień”) oraz testy `test_raport.py` z granicami północy. To jest zmiana poza zakresem REZ-101 i poza `rezerwo-app`; `AGENTS.md` wymaga tylko, żeby zmieniać kod aplikacji w cyklu W5, więc tutaj tylko zgłosić.
- Wariant B (zgodność z raportem, 00:00): plan trzeba przepisać; `Bounds` z `FinanceWeek` (06:00) odpada, a `OccupancyWindow.ForOffice` zaczyna pasować (z poprawką na `FinanceWeek`-niezależną konwersję).
- Wariant C (zostawić dwie definicje): dopisać do `definicje.md`, że API stosuje 06:00 i nazwać pole inaczej (tak jak w planie), z jawnym ostrzeżeniem o rozbieżności.

### Inne pliki w `rezerwo-reports` (bez wpływu)

- `sql/room_history.sql`, `sql/manager_digest.sql`, `sql/*` odwołują się do nieistniejących tu tabel (`room_occupancy_day`, `booking_fact`, `room_source`); to osobne definicje tygodnia (`%W`, `date_trunc('week')`, „ostatnie 7 dni”), niezwiązane z API.
- `exports/finance_partition.py` i `rolling_activity.py` — kolejne niezależne definicje okresu (epoka 2025-01-06, okno kroczące).
- Raport filtruje `is_active = 1`, tak jak `GET /rooms`, więc zestaw sal jest zgodny.
- Raport liczy w Pythonie po parsowaniu `starts_at_utc`; API będzie porównywać tekstowo w SQLite. Formaty zapisu w aplikacji są spójne (`DateTime.UtcDateTime`), ale raport akceptuje też format ze spacją i `T`. Jeśli kiedyś trafi do bazy inny format, wyniki mogą się różnić. Plan tego nie testuje.

## Potencjalne luki w testach (podsumowanie)

1. CI forka nie uruchamia testów API ani raportów; zmiana nie będzie pokryta przez Rooms CI.
2. Projekt `api` w e2e jest domyślnie wyłączony, więc kontrakt `GET /rooms` nie jest chroniony w CI.
3. Brak testu zgodności liczb między API a raportem (ta sama baza, ten sam moment). Przy różnych definicjach tygodnia byłby czerwony — i dobrze, bo ujawniłby konflikt.
4. Plan testów C# jest dobry, ale warto dopisać:
   - rezerwację o 03:00 lokalnie w poniedziałek (rozdziela definicje 00:00 i 06:00);
   - zegar dokładnie na granicy 06:00 (wynik `now == start` ma należeć do nowego tygodnia);
   - biuro bez sal w odpowiedzi po filtrze `officeId` (pusta lista, bez błędu);
   - nieaktywną salę z rezerwacjami (nadal nie na liście);
   - sale z `equipment` null/pustym i filtr `equipment`;
   - strefę nieznaną w bazie (`FindSystemTimeZoneById` rzuci wyjątek → 500; zdecydować, czy to akceptowalne). Seed ma tylko dwie strefy, więc to ryzyko niskie.
5. Plan opiera zachowanie `FinanceWeek.Bounds` na sondzie z dwóch miesięcy; test jednostkowy z fikcyjnym zegarem musi objąć też przejście DST (plan to ma) i **tydzień przełomu roku**.
6. `HttpSmokeTests` sprawdza tylko status 200 dla `/rooms`; nie wykryje zmiany kształtu odpowiedzi.

## Decyzje do podjęcia przed implementacją

1. Która definicja tygodnia obowiązuje dla API: 06:00 (OpenWiki) czy 00:00 (`definicje.md`)? Czy zgłaszamy rozbieżność właścicielowi raportów?
2. Nazwa pola: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, JSON raportu)?
3. Czy wolno zaktualizować `rezerwo-e2e/tests/api-rooms.spec.ts` (kontrakt kluczy)?
4. Czy dodać do Rooms CI kroki `dotnet test` i `REZERWO_API_URL`? To zmiana workflow poza kodem aplikacji, więc wymaga zgody; bez niej weryfikacja ograniczy się do `./check.sh api` lokalnie.
