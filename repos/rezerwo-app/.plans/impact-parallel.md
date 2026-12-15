# REZ-101: wspólna mapa wpływu zmiany (analiza równoległa)

Podstawa: `.plans/REZ-101-with-lsp.md`. Trzej podagenci (tylko odczyt) przeanalizowali osobno `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`. Wyniki zebrano bez czytania wcześniejszej analizy (`REZ-101-impact.md`). Nic nie zaimplementowano ani nie uruchomiono (bez pytestu, Playwrighta i `./check.sh`).

Zmiana: `GET /rooms` zwraca dodatkowe pole `int weekly_booking_count`. To liczba potwierdzonych rezerwacji sali w bieżącym tygodniu finansowym: poniedziałek 06:00 czasu lokalnego biura, koniec wyłączny, wg `starts_at_utc`.

Oznaczenia: **(INF)** to wniosek, którego nie zweryfikowano w kodzie. Reguła tygodnia 06:00 nie jest zweryfikowana ze źródłem (OpenWiki), podobnie jak zachowanie `FinanceWeek.Bounds`, które agent przejął z planu.

## Najważniejszy wniosek: konflikt definicji tygodnia

| | Nowe pole API (plan) | `rezerwo-reports` (`definicje.md:5-11`, `raport_tygodniowy.py:20-25`) |
|---|---|---|
| Start tygodnia | poniedziałek **06:00** lokalnie | poniedziałek **00:00** lokalnie |
| Koniec | następny poniedziałek 06:00, wyłączny | następny poniedziałek 00:00, wyłączny |
| Strefa | strefa biura | strefa biura |
| Status | `confirmed` | `confirmed` |
| Kolumna czasu | `starts_at_utc` | start rezerwacji |
| Nazwa metryki | `weekly_booking_count` | `bookings_in_week` |

- Rezerwacja startująca w poniedziałek 00:00–05:59 lokalnie wpada do bieżącego tygodnia raportu, ale do poprzedniego tygodnia pola API. To samo dotyczy następnego poniedziałku w odwrotną stronę. Liczby dla tej samej sali i tygodnia mogą się więc różnić.
- `definicje.md:21-23` wymaga nazwy `bookings_in_week` dla tej metryki w innych systemach, a `definicje.md:3` oczekuje zgodnych wyników. `weekly_booking_count` z 06:00 łamie obie reguły.
- Decyzja dla właściciela produktu: (a) wyrównać pole do 00:00 i nazwy `bookings_in_week`, albo (b) zostawić 06:00 jako odrębną metrykę „tydzień finansowy” z własną nazwą i wpisem w `definicje.md`. Bez tej decyzji nie ma jednej poprawnej wersji.

## rezerwo-app

### Zależności
- `Room`: `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11`. Jedyny konstruktor: `RoomsController.cs:35`, w `List` (linie 14-44).
- `RoomRow` (`file sealed`, `RoomsController.cs:78`) nie ma `time_zone`. SQL (linia 21) czyta tylko `rooms`. Kontroler nie ma `TimeProvider` (`RoomsController(Db db)`, linia 11).
- `Availability` (linie 46-75) już łączy `offices.time_zone` i używa `FinanceWeek`. To wzorzec stylu, nie zmiana.
- `AdminRoomsController` i `api/tools/DbAdmin` nie używają `Room`.
- Web: `web/packages/api-client/src/index.ts`: typ `Room` (linia 1), `ApiRoom`/`mapRoom` (48-53), `getRooms` (76), `sampleRooms` (7). `mapRoom` buduje obiekt jawnie, więc nowe pole zostanie po cichu pominięte. Web się nie zepsuje, ale też go nie zobaczy. Konsumenci: `BookingPage.tsx`, `AdminPage.tsx`. UI panelu jest poza zakresem ticketu.
- Brak OpenAPI/swaggera. `context/foundation/*` nie opisuje kontraktu `/rooms` ani reguły tygodnia.

### Miejsca wymagające zmian
1. `RoomsController.cs:11`: wstrzyknąć `TimeProvider`.
2. `RoomsController.cs:21-22`: `JOIN offices`, pobrać `o.time_zone`.
3. `RoomsController.cs:78`: dodać `time_zone` do `RoomRow`.
4. `RoomsController.cs:35-43`: wyznaczyć granice raz na strefę, policzyć zapytaniem z `GROUP BY room_id`, przekazać wynik do `new Room(...)`.
5. `RoomModels.cs:3-11`: dodać `int weekly_booking_count` jako ostatni parametr.
6. `api/tests/.../WeeklyRoomCountTests.cs`: nowy plik (patrz luki).
7. Opcjonalnie web: mapowanie pola w `mapRoom`, `Room`, `sampleRooms`. Ticket wyłącza UI, więc można pominąć.

Nie zmieniać: `OccupancyWindow` (tydzień od 00:00, własny test), `Availability`, `Billing`, tras administracyjnych.

### Luki w testach
- Nie jest testowane nic z nowego zachowania: liczenie, granice pon. 06:00 / koniec wyłączny, `cancelled`, licznik 0, strefy Warszawa/Lizbona, poniedziałek przed 06:00, tydzień ze zmianą czasu.
- Brak testów filtrów `equipment` i `officeId` na `/rooms`.
- `HttpSmokeTests.cs:16` i `:36` czytają pojedyncze właściwości z `JsonElement`, więc nie powinny się zepsuć (INF).
- `web/packages/api-client/src/index.test.ts:19-26` (`toEqual`) zepsuje się tylko wtedy, gdy zmienimy `mapRoom`.
- `ApiFactory` z fałszywym zegarem umożliwia nowe testy (wg planu, INF).

### Ryzyka
- Kontrakt e2e zepsuje się natychmiast (patrz niżej).
- `FinanceWeek.Bounds` zwraca czas lokalny `Unspecified`. Trzeba go przeliczyć na UTC, a poniedziałek przed 06:00 wymaga poprzedniego tygodnia (z planu, INF).
- `starts_at_utc` to TEXT. Porównanie zależy od spójnego formatu UTC, jak w `Availability`.
- Istniejąca wada web: `mapRoom` używa `officeNames[raw.officeId ?? 0]` i ignoruje `office_id`. Test w `index.test.ts:22` oczekuje „Warszawa” przy `office_id: 1`. Nie uruchamiano go, więc nie wiadomo, czy przechodzi.
- Zgodnie z `api/AGENTS.md` zmiana kontraktu wymaga testu HTTP. Przed oddaniem uruchomić `./check.sh api`.

## rezerwo-e2e

### Zależności
- `tests/api-rooms.spec.ts:3-23`: jedyny test wołający `/rooms` (nagłówek `X-User-Id: 1`). Asertuje dokładnie 7 kluczy (linie 14-22): `capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`.
- Projekt `api` jest rejestrowany tylko przy ustawionym `REZERWO_API_URL` (`playwright.config.ts:23-25`). Domyślnie `npm test` go nie uruchamia.
- `tests/admin-rooms.spec.ts:8-28` i `tests/booking.spec.ts:3-26` renderują listy sal z danych przykładowych frontendu, bez API (README linia 5). Zostają zielone (INF z README).
- Fixtures w `tests/fixtures/` nie są importowane przez żaden spec. `occupancy-response.ts` ma `bookings_in_week: 1` i granice 22:59:59Z / 23:00:00Z (północ w Warszawie, nie 06:00).

### Zmiany
- Dodać `"weekly_booking_count"` do posortowanej tablicy w `api-rooms.spec.ts:14-22`, po `"office_id"`. Opcjonalnie sprawdzić typ liczbowy, całkowitość i `>= 0`. Opcjonalnie dopisać pole w README linia 44.
- `AGENTS.md` e2e zabrania zmian domenowych. Zmiana oczekiwanego zestawu kluczy to aktualizacja kontraktu, nie logika domenowa (interpretacja agenta). Wymaga potwierdzenia z uczestnikiem, zgodnie z planem. Liczenia tygodnia w teście nie dodawać.

### Luki
- Brak asercji wartości `weekly_booking_count`, tylko zbiór kluczy.
- Brak testów granic 06:00, stref Warszawa/Lizbona, DST, wykluczania nieaktywnych sal, `cancelled` i filtrów.
- Test API zależy od prawdziwego zegara i seeda, więc dokładne liczby byłyby niestabilne. Sensowne są asercje typu i zakresu albo zegar sterowany po stronie API (INF, nic takiego nie istnieje).
- CI może w ogóle nie uruchamiać projektu `api`, jeśli zmienna nie jest ustawiona.
- Nic nie sprawdza, że UI ignoruje nowe pole.

## rezerwo-reports

### Zależności
- Nic nie konsumuje odpowiedzi `GET /rooms`. `raport_tygodniowy.py:43-54` czyta SQLite bezpośrednio, a `AGENTS.md:3-4` zabrania zależności od aplikacji.
- Definicje: `definicje.md:5-11` (tydzień i rezerwacje w tygodniu), kod: `raport_tygodniowy.py:20-25` (`_week_bounds`) i `:53` (filtr statusu).
- Inne definicje „tygodnia” w repo, niezgodne z powyższą i z polem API:
  - `sql/manager_digest.sql:1-8`: tydzień dnia lokalnego od poniedziałku.
  - `sql/room_history.sql:4`: `strftime %W`.
  - `sql/office_utilization.sql`: `date_trunc('week')`.
  - `sql/data_freshness.sql`, `exports/rolling_activity.py`: kroczące 7 dni.
  - `exports/finance_partition.py:4-9`: partycje 7-dniowe od epoki 2025-01-06, na poziomie daty.
- Tabele w SQL (`room_occupancy_day`, `booking_fact`, `room_source`) nie występują w testach, więc ich schematu nie zweryfikowano (INF).

### Zmiany
- Reguły repo pozwalają zmieniać `definicje.md`, kod i testy, ale nie importować z aplikacji ani czytać baz produkcyjnych.
- Zależnie od decyzji z sekcji konfliktu: dopisać definicję tygodnia finansowego i nazwę metryki do `definicje.md`, albo zmienić pole API na `bookings_in_week` z 00:00.
- `AGENTS.md:15` wymaga sprawdzenia testów w `../rezerwo-e2e` przy zmianach widocznych dla użytkownika.

### Luki w testach (`tests/test_raport.py`, `tests/test_export_contract.py`)
- Pokryte: `cancelled` i aktywna sala z zerem (`:36`), przejście poniedziałek 00:30 (`:43`), start vs `created_at` (`:57`), granica niedziela/poniedziałek i tydzień DST 2026-03-23 w Warszawie (`:65`), pusty raport (`:78`), klucz JSON `bookings_in_week` (`:91`).
- Niepokryte: Europe/Lisbon (seed tylko Warszawa), granica 06:00, jesienna zmiana czasu, mieszane strefy w jednym przebiegu, porównanie raportu z wynikiem API, statusy inne niż `confirmed`/`cancelled`, pliki `.sql` (brak testów), `exports/finance_partition.py` (jeden test święta, `test_export_contract.py:6-8`).

## Zależności między projektami

```
rezerwo-app  GET /rooms  --(+weekly_booking_count)-->  rezerwo-e2e api-rooms.spec.ts  (łamie dokładny zestaw kluczy)
rezerwo-app  GET /rooms  --(bez bezpośredniego użycia)-->  rezerwo-reports            (osobne źródło: SQLite)
rezerwo-reports  definicje.md "bookings_in_week", tydzień 00:00  <-- KONFLIKT -->  pole API, tydzień 06:00
rezerwo-app web api-client  mapRoom  --(pomija nowe pole)-->  UI (bez zmian)
```

## Kolejność i punkty do decyzji

1. Decyzja produktowa: tydzień 06:00 (finansowy) czy 00:00 oraz nazwa pola. Zweryfikować regułę w OpenWiki po podłączeniu MCP.
2. `rezerwo-app`: implementacja i `WeeklyRoomCountTests` wg `REZ-101-with-lsp.md`. `./check.sh api`.
3. `rezerwo-e2e`: aktualizacja listy kluczy po zgodzie uczestnika.
4. `rezerwo-reports`: dokumentacja lub wyrównanie definicji, dopiero po decyzji z punktu 1. Dodać test Lizbony i granicy, jeśli definicja się zmieni.
5. Web: bez zmian, chyba że ticket zostanie rozszerzony.

## Ograniczenia analizy

- Tylko odczyt. Testów nie uruchamiano.
- Zachowanie `FinanceWeek.dll` i reguła 06:00 pochodzą z planu, nie z ponownej weryfikacji.
- Agenci pominęli `.env*`, `*.db` i `backup/`.
