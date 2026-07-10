# ToDo — SSGreenhouse

> Developerska checklista wykonawcza. Kolejność: **Faza 0 → 2** rozpisane szczegółowo,
> dalsze fazy jako placeholdery. Odznaczaj `[x]` po ukończeniu **i** przejściu QA.
> Źródła prawdy: [`project.md`](project.md), [`roadmap.md`](roadmap.md), [`architecture.md`](architecture.md).

---

## 🌱 Główne Zasady (czytaj przed każdą zmianą)

**Złota Zasada.** Przed każdym zadaniem zapytaj: *czy to zmniejsza pracę wymaganą od użytkownika?*
Jeśli nie — przemyśl ponownie. Automatyzacja > zdalne sterowanie. Użytkownik ma tylko: sadzić,
zbierać, uzupełniać, przeglądać raporty.

**Edge vs Server — DEC-004 (nie łam tej granicy).**

```
  Raspberry Pi 4 (Python) — KRAWĘDŹ          |   Serwer .NET 10 + SQL — PAMIĘĆ/MÓZG
  --------------------------------------------|--------------------------------------
  • czyta czujniki, steruje aktuatorami       |   • przechowuje Cyfrowego Bliźniaka
  • pętla sterowania + STRAŻNIK BEZPIECZEŃSTWA |   • historia, raporty, API
  • DZIAŁA DALEJ gdy sieć/serwer padną  <──────┼── telemetria MQTT (w górę)
  • ostateczna władza nad bezpieczeństwem      |   • komendy/config (REST, w dół, best-effort)
```

- Pętla i bezpieczeństwo **zawsze** na Pi. Serwer nigdy nie trzyma odruchów.
- Krawędź musi zawodzić bezpiecznie: przy utracie łączności działa lokalnie, nie zalewa/zasusza.
- Każdy nowy komponent → logi/metryki + próg bezpieczeństwa + jego test.

**Legenda:** `[x]` zrobione i zweryfikowane · `[~]` w toku · `[ ]` do zrobienia.
Komponenty w nagłówkach `###` odpowiadają podsystemom z `architecture.md`.

---

## Faza 0 — Fundament

> Cel: szkielet danych + łączność. Nic agronomicznego jeszcze nieautomatyzowane.
> Najdroższa decyzja tej fazy: **schemat Bliźniaka** (droga do zmiany później).

### Cyfrowy Bliźniak — schemat danych (Data & History)
- [x] Zdefiniuj typy zdarzeń append-only: `reading` / `decision` / `command` / `command_result` / `safety_event` / `cultivation_started`
- [x] Każde zdarzenie: `ts`, `cultivation_id`, `type`, `payload` (JSON), (serwer) `received_at_utc`
- [x] Krawędź: magazyn zdarzeń na SQLite (`twin/event_log.py`), tylko dopisywanie (bez UPDATE/DELETE)
- [x] Serwer: encja `TwinEvent` + `TwinDbContext` (EF Core) z tym samym schematem
- [x] Spisz kontrakt schematu w jednym miejscu (`docs/twin-schema.md`), żeby krawędź i serwer się nie rozjechały

### Device Gateway — szwy (krawędź, na razie symulacja)
- [x] Interfejs `Sensor` (ABC) + `SimMoistureSensor`
- [x] Interfejs `Actuator` (ABC) + `SimValve` (z wstrzykiwaniem usterki `stuck`)
- [x] Symulator gleby (`sim/soil_model.py`) jako środowisko testowe
- [x] Pętla tikowa `read → decide → safety → act → log`

### Server DB / API (serwer .NET 10)
- [x] Szkielet ASP.NET Core Minimal API (`net10.0`)
- [x] `POST /api/telemetry/events` — ingest batcha zdarzeń z krawędzi
- [x] `GET /api/cultivations/{id}/events` — historia (filtr `type`, `limit`)
- [x] `GET /api/cultivations/{id}/summary` — stan uprawy na skróty
- [x] `GET /health` + dokument OpenAPI
- [x] Ustrukturyzowane logowanie (Serilog) + globalny handler wyjątków
- [x] Walidacja wejścia (`ValidationHelpers`, ustandaryzowane błędy API)
- [ ] Zamień `EnsureCreated()` na migracje EF Core (przed pierwszą bazą, którą chcesz zachować)

### Repo / DevOps
- [x] `git init`, gałąź `main`, push na GitHub
- [x] Root `.gitignore` (Python, `bin/obj`, `*.db`, ustawienia lokalne)
- [x] Rozwiązanie/udokumentowanie podatności NU1903 (pin SQLite; OpenApi opisany)
- [ ] GitHub Actions: build + testy edge (`python -m unittest`) i serwera (`dotnet test`) na push/PR
- [ ] `.gitattributes` (`* text=auto`) — normalizacja końców linii (CRLF/LF)

### QA / Testy — Faza 0
- [x] Testy jednostkowe Strażnika (blokady: brak wzrostu wilgotności, maks. czas, limit dzienny)
- [x] Uruchomienie symulacji 7 dni (scenariusz `normal` i `stuck-valve`) + weryfikacja logu Bliźniaka
- [x] Smoke test serwera (POST → summary → events przez `curl`)
- [x] Test integracyjny: krawędź publikuje → serwer ingest → `summary` zgadza się z lokalnym logiem (4073/4073, live)
- [~] Test kontraktu schematu: to samo zdarzenie parsuje się identycznie po stronie Python i .NET (command wyrównany do `domain`/`command_type`; kontrakt spisany w `docs/twin-schema.md`, brak jeszcze automatycznego testu cross-language)

---

## Faza 1 — Podstawowe sterowanie szklarnią

> Cel: niezawodne, bezpieczne sterowanie na prawdziwym Pi + telemetria do serwera.
> Krawędź przechodzi z symulacji na sprzęt, ale logika (interfejsy) bez zmian.

### Device Gateway — prawdziwy sprzęt (Raspberry Pi 4)
> Sprzęt: **cyfrowy czujnik glebowy RS485 (Modbus RTU) 7-w-1** — wilgotność,
> temperatura, pH, EC, NPK. Bez ADC (patrz DEC-005). Podłączenie przez adapter
> USB-RS485 albo MAX485/HAT RS485 na UART Pi.
- [ ] Skonfiguruj Raspberry Pi OS Bookworm; włącz UART (jeśli HAT RS485) lub podłącz adapter USB-RS485 (`/dev/ttyUSB0`)
- [ ] Dodaj zależności krawędzi: `pyserial` + `minimalmodbus`/`pymodbus` (świadome złamanie „tylko stdlib", DEC-005) — zapisz w `requirements.txt`
- [ ] Ustal mapę rejestrów Modbus czujnika (adres slave, rejestry, skalowanie) z dokumentacji urządzenia → do `config`
- [x] Napisz `ModbusSoilSensor` implementujący interfejs `Sensor`; jeden odczyt urządzenia → **wiele metryk** (moisture/temp/pH/EC/N/P/K) — bez sprzętu, przez wstrzykiwany `reader` (fake w testach); realny `reader` (minimalmodbus) dojdzie ze sprzętem
- [x] Rozszerz seam `Sensor`/schemat na wiele metryk z jednego źródła (`read()` zwraca listę `Reading`; pętla wybiera `soil_moisture`) — patrz kontrakt schematu w Fazie 0
- [ ] Kalibracja: sprawdź odczyty wobec znanej referencji (mokra/sucha gleba, roztwory pH/EC), zapisz ewentualne offsety w `config`
- [ ] Napisz `GpioValve`/`GpioPump` (sterowanie przekaźnikiem/MOSFET GPIO) implementujący `Actuator`
- [~] Oznacz jakość odczytu (`ok`/`stale`/`fault`) — `ModbusSoilSensor` taguje `fault` przy błędzie odczytu/braku metryki; zostaje `stale` po wieku próbki i sanity-check zakresu
- [ ] Warstwa konfiguracji: port/prędkość szeregowa, adres Modbus, mapa rejestrów, piny GPIO aktuatorów w jednym pliku (`config.json`)

### Irrigation System — pętla nawadniania na sprzęcie
- [ ] Uruchom istniejącą pętlę progową na prawdziwym czujniku i zaworze
- [ ] Dodaj czujnik przepływu (np. YF-S201) do pomiaru realnie dostarczonej objętości
- [ ] Dodaj czujnik/pływak poziomu wody w zbiorniku
- [ ] Wyślij zdarzenia `reading`/`decision`/`command`/`command_result` do lokalnego Bliźniaka

### Safety Guardian — blokady programowe i sprzętowe
- [x] Blokady programowe: maks. czas ciągłej pracy, brak wzrostu wilgotności, limit dzienny (z Fazy 0)
- [ ] Przenieś Strażnika na sprzęt: force-close realnie zamyka zawór/pompę
- [ ] **Sprzętowy interlock odcinający pompkę przy braku wody** (pływak/poziom → fizyczne odcięcie zasilania pompy, niezależne od software'u)
- [ ] Zdefiniowany stan bezpieczny przy utracie czujnika (jakość `fault` → zawory zamknięte)
- [ ] Zdefiniowane zachowanie przy utracie zasilania (zawór normalnie-zamknięty / watchdog)
- [ ] Zatrzask usterki + wymóg interwencji człowieka (jak w symulacji), zapis `safety_event`
- [~] Walidacja komend po stronie serwera przed persystencją (`SafetyGuardianService` — weto/allow)
- [x] 🐛 FIX: `SafetyGuardianService` wetował każdą komendę przez nieprzetłumaczalne zapytanie EF (`GetStaleSensorsAsync`, `DateTimeOffset <`). Porównanie dat przeniesione do pamięci; zweryfikowane e2e (`_verdict: allowed:true`).
- [x] 🐛 FIX: `GetLatestSensorReadingAsync` porównywał ID czujnika z całym JSON-em payloadu (`sensorIds.Contains(e.Payload)`) → reguły freeze/overheat nigdy nie odpalały. Teraz skanuje ostatnie odczyty od najnowszych i dopasowuje `payload.sensor` w pamięci (SQLite/EF nie tłumaczy tego zapytania). Build zielony.

### Łączność Edge ↔ Server (telemetria)
- [x] Publisher REST + wzorzec outbox (watermark) na krawędzi: `run.py --publish`, transport wymienialny (`sync/transport.py`)
- [x] Bufor offline + retry na krawędzi: watermark stoi przy błędzie, ponawia; pętla sterowania działa niezależnie
- [x] Przenieś publikację poza wątek pętli sterowania (`BackgroundPublisher` — osobny wątek + osobne połączenie SQLite; zweryfikowane: martwy serwer → 0 wysłanych, wszystko zbuforowane, pętla dokończona)
- [ ] Postaw broker MQTT (Mosquitto) — lokalnie w sieci szklarni
- [ ] Zaimplementuj `MqttTransport` (`paho-mqtt`) — ten sam publisher, tolerancja przerywanej łączności
- [ ] Subskrybent MQTT na serwerze (`MQTTnet`) lejący do tej samej ścieżki persystencji co REST ingest
- [ ] Idempotencja ingestu (dedup po id/`ts`) → dostarczenie exactly-once (dziś at-least-once)
- [ ] TLS + uwierzytelnianie na brokerze (nie zostawiaj otwartego MQTT)

### Server DB / API
- [x] Rejestr czujników (`SensorRegistryService`) `[~ zaczęte]`
- [x] Zapytania czasowe po historii (`TimeSeriesQueryService`) `[~ zaczęte]`
- [x] Endpoint statusu urządzenia/łączności (kiedy krawędź ostatnio się odezwała) — `/api/health/status` zwraca `database.lastEventReceivedUtc`; dashboard surfacuje to jako wskaźnik Online/Edge cichy/Offline (`ConnectionStatus`, próg 5 min) — zweryfikowane na żywo
- [ ] Idempotencja ingestu (deduplikacja po id zdarzenia/`ts`), by retry nie dublował danych

### QA / Testy — Faza 1
- [ ] Test hardware-in-the-loop: realny czujnik + zawór wykonują pełny cykl nawodnienia
- [ ] Test interlocku sprzętowego: odetnij wodę → potwierdź, że pompa fizycznie gaśnie (niezależnie od software'u)
- [x] Test utraty łączności (jednostkowo): błąd transportu → watermark stoi, zdarzenia buforowane, po powrocie dostarczone (`test_publisher.py`)
- [ ] Test utraty czujnika: odłącz czujnik → system wchodzi w stan bezpieczny (zawory zamknięte)
- [ ] Test integracyjny MQTT: publikacja z krawędzi → serwer zapisuje identyczne zdarzenia
- [ ] Test walidacji komend: komenda naruszająca limit → serwer/krawędź ją wetuje i loguje `safety_event`

---

## Faza 2 — Automatyzacja sterowana czujnikami

> Cel: utrzymywanie warunków względem progów w wielu domenach. Pierwsza realna redukcja pracy.
> Uwaga: pojawia się **druga pętla** → potrzebny Arbiter (koordynacja konfliktów).

### Sensor Network Layer — rozbudowa czujników
> Uwaga: temperatura/pH/EC/NPK gleby przychodzą już z czujnika RS485 w Fazie 1
> (DEC-005). Tu zostaje głównie **środowisko powietrza** i wykrywanie awarii.
- [ ] Dodaj czujnik temperatury/wilgotności powietrza (np. DHT22 / SHT31 przez I2C)
- [ ] (Opcjonalnie) czujnik CO₂ i natężenia światła
- [ ] Wykorzystaj glebowe pH/EC/NPK (z Fazy 1) jako wejście dla Nutrient Management — wcześniej niż zakładała roadmapa
- [ ] Wykrywanie dryfu/awarii czujnika: sanity-check zakresu, wiek próbki, flaga jakości

### Climate Control System — druga pętla (chłodzenie ≥ grzanie)
- [ ] `Climate` domain controller: utrzymanie temperatury/wilgotności względem progów
- [ ] Sterowanie wentylatorem/wietrznikiem (przekaźnik GPIO)
- [ ] **Automatyczne cieniowanie** (rolety / siatki cieniujące): aktuator + reguła progowa (temp/nasłonecznienie)
- [ ] **Wymuszona wentylacja jako aktywne chłodzenie** (nie tylko wietrzenie) — na równi z grzaniem, obrona przed falą upałów
- [ ] Histereza, by uniknąć oscylacji (jak w regule nawadniania)

### Control Orchestration / Arbiter — koordynator (NOWY, pojawia się przy 2. pętli)
- [ ] Wprowadź Arbitra między Inteligencję a kontrolery domenowe
- [ ] Reguła konfliktu: nawadnianie podnosi wilgotność vs klimat osusza — rozstrzyganie priorytetu
- [ ] Sekwencjonowanie działań (nie odpalaj sprzecznych aktuatorów naraz)
- [ ] Egzekwowanie prostego budżetu energii jako polityki (bez osobnego podsystemu Energii jeszcze)

### Crop Intelligence Layer — reguły progowe (na razie deterministyczne)
- [ ] Wynieś progi do konfiguracji per uprawa (jeszcze bez Profili Uprawy)
- [ ] Progi zależne od pory dnia (np. inne nawadnianie w nocy)
- [ ] Zapisuj `decision` z jawnym powodem (wyjaśnialność od początku)

### Alerting / User Interaction Layer
- [ ] Wykrywanie warunków poza zakresem → zdarzenie alarmu w Bliźniaku
- [ ] Prosty kanał powiadomień do użytkownika (e-mail/push/webhook) przy `safety_event`/alarmie
- [ ] Endpoint/API listy aktywnych alarmów dla przyszłej mobilki

### QA / Testy — Faza 2
- [ ] Test Arbitra: symuluj konflikt nawadnianie↔klimat → potwierdź brak oscylacji i poprawny priorytet
- [ ] Test progów dobowych: zmiana pory → zmiana zachowania sterowania
- [ ] Test wykrywania awarii czujnika: wstrzyknij dryf/zakres poza normę → flaga jakości + alarm
- [ ] Test end-to-end wielu pętli przez kilka symulowanych dni bez fałszywych alarmów
- [ ] Test powiadomień: wywołaj `safety_event` → użytkownik dostaje alert

---

## Przyszłe Fazy (placeholdery — rozpisać gdy Faza 2 dojrzeje)

### Faza 3 — System Profili Uprawy (Crop Profile Management)
- [ ] Encja/magazyn Profili Uprawy (wersjonowanie, provenance) `[~ CropProfileService zaczęte na serwerze]`
- [ ] Wybór profilu i celu optymalizacji przez użytkownika
- [ ] Etapy wzrostu przesuwające wartości zadane automatycznie
- [ ] (szczegóły do rozpisania)

### Faza 4 — Cyfrowy Bliźniak + optymalizacja
- [ ] Pełna historia per uprawa: zdjęcia, zdarzenia, wyniki zbiorów
- [ ] Rejestrowanie wyników/jakości zbiorów (prawda źródłowa do uczenia)
- [ ] Rekomendacje ulepszeń profilu (doradcze), korelacja działania → wynik
- [ ] **Predykcyjne chłodzenie ewaporacyjne (Faza 4/5):** przewiduj fale upałów z Bliźniaka + prognozy pogody i podlewaj wyprzedzająco, zanim słońce spali liście (Faza 4 = rekomendacja, Faza 5 = działanie autonomiczne + cieniowanie/wentylacja)
- [ ] (szczegóły do rozpisania)

### Faza 5 — Pół-autonomiczne decyzje
- [ ] Decyzje z progami pewności (wysoka → działaj, niska → pytaj)
- [ ] Wykrywanie chorób/niedoborów z obrazów
- [ ] Wyjaśnienia decyzji dla użytkownika
- [ ] (szczegóły do rozpisania)

### Faza 6 — Pełna autonomia
- [ ] Pełny cykl uprawy autonomicznie, eskalacja tylko prawdziwych wyjątków
- [ ] Zarządzanie zasobami (woda/energia/składniki), Energy Management jako pełny podsystem
- [ ] Generalizacja na hydroponikę/akwaponikę/wertykalną
- [ ] (szczegóły do rozpisania)
