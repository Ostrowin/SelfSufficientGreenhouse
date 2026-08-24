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

## 🔝 Kolejność najbliższych prac (priorytety i zależności)

> Zasada: najpierw kontrakt i bramki (tanie dziś, bardzo drogie po Fazie 4), potem trwałość
> danych, potem sprzęt. Szczegóły każdego zadania w sekcjach niżej.

1. **Kontrakt schematu** — ✅ rozjazd naprawiony i ✅ złoty test kontraktu po obu stronach
   (2026-07-11). **Zostaje:** relacja metryka↔urządzenie w `docs/twin-schema.md` — to ona
   odblokowuje reguły freeze/overheat Strażnika (decyzja o kształcie: patrz lista decyzji).
2. **Bramki repo** — GitHub Actions **pominięte decyzją właściciela (2026-07-11)**; zamiast
   tego lokalna bramka `./check.ps1` (edge + serwer + test kontraktu) przed każdym pushem.
   Zostają: `.gitattributes`; **LICENSE** od ręki (wymaga wyboru licencji — lista decyzji).
3. **Trwałość danych na serwerze** — migracje EF zamiast `EnsureCreated`, idempotencja +
   kwarantanna ingestu, `LastReadingUtc` przy ingest, backup/restore `twin.db`, poprawki
   `summary`. *Termin:* zanim realny sprzęt zapisze historię do zachowania (wyzwalacz 3 DEC-007).
4. **Krawędź na sprzęcie** *(czeka na sondę RS485 — DEC-005)* — bring-up (UART/adapter, mapa
   rejestrów, kalibracja, `GpioValve`), potem pakiet niezawodności: safe boot, crash-safety
   pętli, watchdog, `logging`, filtr odczytów, catch-all publishera. Zadania niezawodnościowe
   można zacząć wcześniej na symulacji.
5. **MQTT + TLS/auth brokera** — po stabilnym REST na sprzęcie; ten sam publisher (seam `Transport`).
6. **W-control + auth (DEC-007)** — endpoint komend serwer→edge razem z logowaniem, HTTPS
   i domknięciem ingestu; dopiero po nim Faza 2 (druga pętla → potrzebny Arbiter).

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
- [x] 🐛 **Napraw rozjazd schematu odczytów** (przegląd architektury 2026-07, szczegóły: `docs/reviews/archive/2026-07-11-architecture-review.md` §9.1) — **naprawione 2026-07-11**, cały łańcuch mówi kontraktowym `reading`+`payload.sensor` z kanonicznymi metrykami (`air_temperature`/`air_humidity`/`co2` dopisane do rejestru) i jednostkami (`C`/`%`/`ppm`); testy serwera 69/69 zielone. *Uwaga: stary dev `twin.db` ma jeszcze wiersze w starym dialekcie — skasuj plik, seed odtworzy dane kontraktowo.*
  - [x] `SeedData` + `SensorSimulator`: emitują kontraktowe `reading`+`sensor`+`quality` (payloady budowane typowo przez `JsonSerializer`, nie interpolacją stringów; komendy symulatora też w kształcie kontraktu `domain`/`command_type`/`actuator`/`command`)
  - [x] Dashboard `Twin.razor` + `EventRow` + klucze resx (`EventType.reading`): czytają `reading`+`payload.sensor`; bonus — `EventRow` pokazuje znacznik `[fault]`/`[stale]` przy odczytach o jakości ≠ ok (z testami)
  - [x] `TimeSeriesQueryService`: klucz `sensor_id` → kontraktowy `sensor` (serwis dalej niewystawiony — „naprawić albo usunąć" w Fazie 1 zostaje w mocy)
- [ ] Zdefiniuj w `docs/twin-schema.md` relację **nazwa metryki ↔ id urządzenia** — `reading.sensor` (np. `soil_temperature`) to inna przestrzeń nazw niż `SensorMetadata.SensorId` (np. `temp-01`); serwerowy Strażnik porównuje jedno z drugim, więc reguły freeze/overheat nie odpalą na żadnych danych
- [ ] Ujednolić format znaczników czasu: krawędź wysyła naiwne ISO bez strefy (sekundy), serwer pisze `"O"` z offsetem; `Ts` to TEXT porównywany leksykograficznie — działa tylko przy jednym formacie (docelowo UTC z offsetem)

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
- [ ] Serilog: trwały sink (rolling file / journald) — dziś tylko konsola, logi giną z restartem procesu
- [x] Walidacja wejścia (`ValidationHelpers`, ustandaryzowane błędy API)
- [ ] Zamień `EnsureCreated()` na migracje EF Core (przed pierwszą bazą, którą chcesz zachować)

### Repo / DevOps
- [x] `git init`, gałąź `main`, push na GitHub
- [x] Root `.gitignore` (Python, `bin/obj`, `*.db`, ustawienia lokalne)
- [x] Rozwiązanie/udokumentowanie podatności NU1903 (pin SQLite; OpenApi opisany)
- [x] Lokalna bramka `check.ps1` (root repo): edge `unittest` + serwer `dotnet test` (w tym test kontraktu po obu stronach), czerwona = nie pushuj — zweryfikowana, 31+72 zielone. **GitHub Actions pominięte decyzją właściciela (2026-07-11)** — wrócić do zdalnego CI, jeśli pojawią się kontrybutorzy/PR-y albo maszyn deweloperskich będzie więcej niż jedna
- [ ] `.gitattributes` (`* text=auto`) — normalizacja końców linii (CRLF/LF)
- [ ] **LICENSE** (+ krótki CONTRIBUTING) — bez pliku licencji projekt formalnie nie jest open-source
- [ ] Przywróć `RUNNING_ON_PI.md` (dodany w 7d7ab17, przypadkowo usunięty w 41989fb — odzyskać z historii gita)
- [ ] Przenieś `Other.txt` (notatki o egzotycznych uprawach) do `docs/` pod opisową nazwą
- [ ] Zsynchronizuj mirror `pl/` z wersją EN po zmianach z przeglądu architektury (EN w korzeniu jest wiążący)

### QA / Testy — Faza 0
- [x] Testy jednostkowe Strażnika (blokady: brak wzrostu wilgotności, maks. czas, limit dzienny)
- [x] Uruchomienie symulacji 7 dni (scenariusz `normal` i `stuck-valve`) + weryfikacja logu Bliźniaka
- [x] Smoke test serwera (POST → summary → events przez `curl`)
- [x] Test integracyjny: krawędź publikuje → serwer ingest → `summary` zgadza się z lokalnym logiem (4073/4073, live)
- [x] **Test kontraktu schematu (złoty plik)** — zrobione 2026-07-11: `docs/twin-schema.examples.json` (po jednym zdarzeniu na typ) przypięty testami po obu stronach. Edge: `tests/test_contract.py` — fabryki → `EventLog` → outbox → `_to_wire` musi dać dokładnie złote kształty. Serwer: `SchemaContractTests` — deserializacja do DTO ingestu bez strat + realny pipeline (POST 6/6 accepted, 0 vetoed → GET round-trip, payloady nienaruszone; komendy mogą zyskać tylko `_verdict`). 31 testów edge + 72 serwera zielone. Bramkę uruchamia `./check.ps1` przed każdym pushem (GitHub CI pominięte decyzją — patrz Repo/DevOps)
- [x] Testy jednostkowe `ControlLoop` + `IrrigationRule` (`tests/test_loop.py`): multi-metryki → osobne `reading` per metryka, decyzja z powodem (wyjaśnialność), kontraktowe pola komendy (`domain`/`command_type`), aktuacja tylko przy zmianie stanu, weto Strażnika ostateczne, brak `soil_moisture` → wyjątek; histereza reguły + walidacja progów. 27 testów edge zielonych — siatka pod nadchodzącą przebudowę pętli (quality, crash-safety)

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
- [x] Oznacz jakość odczytu (`ok`/`stale`/`fault`) — zrobione 2026-07-12 w `ModbusSensor`: `stale` = urządzenie milczy, ale mamy świeże dobre wartości (maks. N odczytów; jedna czkawka CRC ≠ alarm), potem `fault`; sanity-check zakresu fizycznego (`valid_range` → `fault`, wartość zapisana ale niezaufana); offset kalibracyjny w `MetricSpec`; testy `test_sensor.py`
- [x] **Symulowana magistrala RS485** (`sim/modbus_bus.py`) — zrobione 2026-07-12: sonda glebowa **i czujnik powietrza** (decyzja: powietrze też po RS485, np. XY-MD02 — jedna magistrala zamiast DHT22/I2C) czytane przez produkcyjny sterownik `ModbusSensor` (uogólniony z `ModbusSoilSensor`) na fake'owej magistrali; scenariusz `--scenario probe-timeout` (stale→fault→stan bezpieczny→powrót, zweryfikowany e2e); szkielet `MinimalModbusReader` (lazy minimalmodbus) — bring-up = port+adresy w `config.json` + potwierdzenie rejestrów z datasheetu
- [ ] Warstwa konfiguracji: port/prędkość szeregowa, adres Modbus, mapa rejestrów, piny GPIO aktuatorów w jednym pliku (`config.json`)
- [x] Walidacja `config.json` przy starcie — zrobione 2026-07-12: `run.py` sprawdza wymagane klucze (lista `REQUIRED_CONFIG`) i kończy czytelnym komunikatem; `rule_from_config` waliduje kształt progów (testy w `test_rule.py`)
- [ ] `run.py`: nie kasować `twin.db` na starcie poza trybem symulacji (dziś kasuje zawsze — na realnym Pi to utrata całej historii)
- [ ] Dyscyplina zegara: Pi bez RTC, a porządek zdarzeń, reset dziennego limitu wody i staleness zależą od zegara — zdefiniuj zachowanie przy braku NTP
- [ ] Filtr wiarygodności odczytów przed decyzją: zakres fizyczny + mediana/„k kolejnych" odczytów — pojedynczy zakłócony pomiar nie może otworzyć zaworu (dziś decyzja zapada na jednym odczycie; uzupełnia wykrywanie dryfu z Fazy 2)
- [x] Logowanie na krawędzi — zrobione 2026-07-12: `logging` z poziomami + opcjonalny `--log-file` (RotatingFileHandler 3×1MB); publisher loguje awarie/odzyskanie **tylko przy zmianie stanu** (długa przerwa = 2 linie, nie tysiące); podsumowanie symulacji celowo zostaje na `print` (raport CLI)
- [ ] Monitoring kondycji Pi: undervoltage/throttling (`vcgencmd get_throttled`), wolne miejsce na karcie, temperatura CPU — logowane do Twina jako zdarzenia diagnostyczne
- [ ] Ochrona karty SD: commit wsadowy na tick zamiast per zdarzenie, rozważ log2ram/overlayfs; spisz procedurę odtworzenia Pi (flash + config + resync z serwera)
- [ ] Retencja lokalnego Twina: po potwierdzonej publikacji (watermark) przycinaj zdarzenia starsze niż N dni — karta się zapełni; lokalny log to bufor, pełna niezmienna historia mieszka na serwerze (wymaga najpierw backupu serwera — patrz Server DB/API)

### Irrigation System — pętla nawadniania na sprzęcie
- [ ] Uruchom istniejącą pętlę progową na prawdziwym czujniku i zaworze
- [ ] Dodaj czujnik przepływu (np. YF-S201) do pomiaru realnie dostarczonej objętości
- [ ] Dodaj czujnik/pływak poziomu wody w zbiorniku
- [ ] Wyślij zdarzenia `reading`/`decision`/`command`/`command_result` do lokalnego Bliźniaka

### Safety Guardian — blokady programowe i sprzętowe
- [x] Blokady programowe: maks. czas ciągłej pracy, brak wzrostu wilgotności, limit dzienny (z Fazy 0)
- [ ] Przenieś Strażnika na sprzęt: force-close realnie zamyka zawór/pompę
- [ ] **Sprzętowy interlock odcinający pompkę przy braku wody** (pływak/poziom → fizyczne odcięcie zasilania pompy, niezależne od software'u)
- [x] Zdefiniowany stan bezpieczny przy utracie czujnika — zrobione 2026-07-12: `quality != ok` (fault **i** stale) → zawór zamknięty, `safety_event(sensor_fault)`, żadnej decyzji na niezaufanych danych; testy `TestSafeState` w `test_loop.py`
- [ ] Zdefiniowane zachowanie przy utracie zasilania (zawór normalnie-zamknięty / watchdog) + jednostka systemd (auto-restart procesu po crashu)
- [x] Zatrzask usterki przetrwa restart — zrobione 2026-07-12: `SafetyGuardian.snapshot()/restore()` + persystencja w `kv_state` po każdym ticku; testy `TestSnapshotRestore` (zatrzask, budżet dzienny, rollover dnia). Na sprzęcie zostaje: force-close realnie zamyka zawór (pozycja wyżej)
- [~] Walidacja komend po stronie serwera przed persystencją (`SafetyGuardianService` — weto/allow)
- [ ] `_verdict` poza payloadem zdarzenia (osobna kolumna/zdarzenie) — ingest nie może wzbogacać historycznego payloadu; append-only znaczy append-only
- [ ] Zakres serwerowej walidacji: dziś „wetuje" komendy z telemetrii, czyli akcje **już wykonane** przez krawędź (bez efektu fizycznego, myli liczniki accepted/vetoed) — docelowo pre-walidacja komend **serwer→edge** (W-control), a dla telemetrii tylko obserwacja/alerty
- [ ] Silnik reguł DB Strażnika rozumie tylko `allowed_commands`; warunek `maxTemp` seedowanej reguły jest po cichu ignorowany, a dashboard pokazuje ją jako egzekwowaną — zaimplementować albo usunąć
- [x] **Bezpieczny start (safe boot)** — zrobione 2026-07-12: `loop.safe_boot()` wymusza zamknięcie aktuatorów na starcie (log tylko gdy coś realnie zamknął); `run.py --resume` odtwarza stan Strażnika (`volume_today_l`, zatrzask, dzień) z tabeli `kv_state` Twina; zweryfikowane e2e — zatrzask ze scenariusza stuck-valve przetrwał restart
- [x] Crash-safety pętli — zrobione 2026-07-12: `tick()` łapie każdy wyjątek → `emergency_close()` (najpierw zawór, potem best-effort log `crash_safety`) → re-raise; test `TestCrashSafety`
- [ ] Interlock odwrotny: wilgotność rośnie (albo przepływ > 0) przy zaworze **zamkniętym** ⇒ zespawany przekaźnik / zaklinowany zawór → alarm; no-rise łapie dziś tylko kierunek „otwarty bez efektu"
- [ ] Weryfikacja skutku komendy na sprzęcie: `command_result.ok` jest dziś zawsze `true` — readback stanu GPIO/przepływu zamiast optymizmu (roadmapa Fazy 1: „confirm command effect via telemetry")
- [ ] Sprzętowy watchdog Pi: `/dev/watchdog` + systemd `WatchdogSec` z heartbeatem z pętli — restart także przy zawieszeniu (samo systemd łapie tylko crash procesu)
- [x] 🐛 FIX: `SafetyGuardianService` wetował każdą komendę przez nieprzetłumaczalne zapytanie EF (`GetStaleSensorsAsync`, `DateTimeOffset <`). Porównanie dat przeniesione do pamięci; zweryfikowane e2e (`_verdict: allowed:true`).
- [x] 🐛 FIX (2026-07-12): `ExtractJsonValue<double?>` porównywał `typeof(T)` z `typeof(double)` — dla nullable to zawsze fałsz, więc reguły **EC cap / pH bounds / duration limit / dry-run nigdy nie wetowały** (weryfikowano tylko ścieżkę allow). Naprawione przez `Nullable.GetUnderlyingType`; wykryte przez nowe `ServerPathTests`, 4 testy parametryzowane pilnują wet
- [x] 🐛 FIX: `GetLatestSensorReadingAsync` porównywał ID czujnika z całym JSON-em payloadu (`sensorIds.Contains(e.Payload)`) → reguły freeze/overheat nigdy nie odpalały. Teraz skanuje ostatnie odczyty od najnowszych i dopasowuje `payload.sensor` w pamięci (SQLite/EF nie tłumaczy tego zapytania). Build zielony.

### Łączność Edge ↔ Server (telemetria)
- [x] Publisher REST + wzorzec outbox (watermark) na krawędzi: `run.py --publish`, transport wymienialny (`sync/transport.py`)
- [x] Bufor offline + retry na krawędzi: watermark stoi przy błędzie, ponawia; pętla sterowania działa niezależnie
- [x] Przenieś publikację poza wątek pętli sterowania (`BackgroundPublisher` — osobny wątek + osobne połączenie SQLite; zweryfikowane: martwy serwer → 0 wysłanych, wszystko zbuforowane, pętla dokończona)
- [ ] Ujednolić port edge↔serwer: `config.json` krawędzi zakłada `5080`, serwer startuje na `5192` (launchSettings) — świeży klon z `run.py --publish` nie trafi w serwer bez ręcznego `--urls`
- [ ] Postaw broker MQTT (Mosquitto) — lokalnie w sieci szklarni
- [x] `MqttTransport` (`paho-mqtt`, QoS 1, lazy import — symulacja zostaje stdlib-only) — zrobione 2026-07-12; `run.py --publish --transport mqtt`; testy z fake-klientem (`test_transport.py`); `requirements.txt` dodany
- [x] Subskrybent MQTT na serwerze — zrobione 2026-07-12: `MqttIngestService` (MQTTnet managed client, sesja trwała `CleanSession=false` → broker kolejkuje przy niedostępności serwera) leje do **tej samej ścieżki** co REST: wspólny `TelemetryIngestService` (walidacja + Strażnik + zapis wyciągnięte z endpointu). Domyślnie `Mqtt:Enabled=false` — próba na żywo czeka na brokera (pozycja wyżej)
- [ ] Idempotencja ingestu (dedup po id/`ts`) → dostarczenie exactly-once (dziś at-least-once) — uwaga: przy sondzie wielometrykowej `ts` z dokładnością do sekundy koliduje; klucz musi zawierać też metrykę (`payload.sensor`) albo id zdarzenia nadany na krawędzi
- [ ] Kwarantanna zdarzeń odrzuconych przy ingest: walidacja robi dziś `continue`, krawędź widzi 200 i przesuwa watermark → zdarzenie znika bez śladu po obu stronach; do tego ostrzeżenie publishera, gdy `accepted+vetoed` < liczby wysłanych
- [x] Wątek publishera: catch-all — zrobione 2026-07-12: cykl w `try/except Exception` z `log.exception`, wątek przeżywa wszystko (test `test_thread_survives_a_non_transport_exception`); zaległość widoczna w logu przy zmianie stanu. Alarm przy narastaniu → razem z kanałem powiadomień (Faza 2)
- [ ] TLS + uwierzytelnianie na brokerze (nie zostawiaj otwartego MQTT)

### Server DB / API
- [x] Rejestr czujników (`SensorRegistryService`) — CRUD, przypisania, zdrowie/kalibracja przez API
- [~] Zapytania czasowe po historii (`TimeSeriesQueryService`) — kod istnieje, ale jest niewystawiony i z błędami; patrz „naprawić albo usunąć" niżej
- [x] Endpoint statusu urządzenia/łączności (kiedy krawędź ostatnio się odezwała) — `/api/health/status` zwraca `database.lastEventReceivedUtc`; dashboard surfacuje to jako wskaźnik Online/Edge cichy/Offline (`ConnectionStatus`, próg 5 min) — zweryfikowane na żywo
- [ ] Aktualizuj `SensorMetadata.LastReadingUtc` przy ingest — bez tego stale/health czujników odzwierciedla tylko seed (a reguła 4 Strażnika i `/api/sensors/stale` to fikcja na realnych danych)
- [x] `summary.LatestMoisture` filtruje po `payload.sensor == "soil_moisture"` + `lastSafetyReason` czyta `reason` **i** `reasons[]` — zrobione 2026-07-12, testy w `ServerPathTests` (scenariusz: nowszy odczyt pH nie podmienia wilgotności)
- [x] `TimeSeriesQueryService` naprawiony (przepisany na ~100 linii): kubełki liczone w ticks (test: avg/min/max/count per kubełek), martwe metody (rollup ×10 000, nieprzetłumaczalne `GroupBy`, anomalie) usunięte; wystawiony `GET /api/cultivations/{id}/series` (metric/from/to/bucketMinutes), dashboard używa go do sparkline'a z fallbackiem na agregację client-side
- [x] Testy ścieżki, którą uderzy sprzęt — zrobione 2026-07-12: `ServerPathTests` (walidacja ingestu, weta i przepuszczenia Strażnika, summary, serie, rejestr czujników, szklarnie/uprawy/profil). **Od razu się opłaciło:** wykryły, że reguły EC/pH/duration/dry-run nigdy nie odpalały (patrz FIX niżej)
- [ ] Procedura backup/restore serwerowego `twin.db` — kopia serwera to jedyna pełna historia (krytyczne, zanim włączymy retencję lokalnego Twina na krawędzi)
- [ ] Puste `catch {}` w `SafetyGuardianService`/`TimeSeriesQueryService`: błąd parsowania loguj i traktuj fail-safe (jak `fault`), nie jako „brak danych → reguła przechodzi"
- [ ] Limit rozmiaru batcha na `POST /api/telemetry/events` — dziś walidowane jest tylko „niepusty"; dowolnie duża tablica na otwartym ingest to darmowy wektor DoS (edge i tak wysyła po 200)
- [x] `GET /api/cultivations` — zrobione 2026-07-12: lista scala zadeklarowane metadane (tabela `cultivations`) z licznikami zdarzeń; do tego `GET /{id}`, `POST /` (rejestracja metadanych), `PUT /{id}/profile` (przypięcie profilu — luka §7 planu domknięta) oraz encje `Greenhouse`/`Cultivation` + `/api/greenhouses` (DEC-006 krok 1). **Uwaga: nowe tabele + `EnsureCreated` = skasuj deweloperski `twin.db` serwera**
- [ ] `ReplacedByProfileId` przy update profilu wskazuje własne `Id` (zero informacji o następcy) — wskazuj `(Id, Version)` nowej wersji albo usuń pole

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
- [~] Czujnik temperatury/wilgotności powietrza **po RS485/Modbus** (np. XY-MD02; decyzja 2026-07-12: wszystkie czujniki na jednej magistrali zamiast DHT22/I2C) — sterownik + mock + specyfikacja metryk gotowe (`ModbusSensor` + `SimModbusBus`), czeka sprzęt
- [ ] (Opcjonalnie) czujnik CO₂ i natężenia światła
- [ ] Wykorzystaj glebowe pH/EC/NPK (z Fazy 1) jako wejście dla Nutrient Management — wcześniej niż zakładała roadmapa
- [ ] Wykrywanie dryfu/awarii czujnika: sanity-check zakresu, wiek próbki, flaga jakości

### Climate Control System — druga pętla (chłodzenie ≥ grzanie)
- [~] `Climate` domain controller — **działa na symulacji** (2026-07-12): `FanRule` (temp + wilgotność, osobna flaga `drying` dla Arbitra), `AirModel` (słońce/noc/wentylator/parowanie z podlewania), `SimAirSensor` emituje kontraktowe `air_temperature`/`air_humidity`; sekcja `climate` w `config.json` włącza drugą pętlę. Zostaje: realny sprzęt
- [ ] Sterowanie wentylatorem/wietrznikiem (przekaźnik GPIO) — software gotowy (`SimFan` za seamem `Actuator`), czeka na sprzęt
- [ ] **Automatyczne cieniowanie** (rolety / siatki cieniujące): aktuator + reguła progowa (temp/nasłonecznienie)
- [ ] **Wymuszona wentylacja jako aktywne chłodzenie** (nie tylko wietrzenie) — na równi z grzaniem, obrona przed falą upałów
- [x] Histereza, by uniknąć oscylacji — zrobione: `FanRule` ma pasma dla temperatury i wilgotności (testy w `test_arbiter.py`)

### Control Orchestration / Arbiter — koordynator (NOWY, pojawia się przy 2. pętli)
- [x] Wprowadź Arbitra — zrobione 2026-07-12: `control/arbiter.py`, polityka v0 celowo malutka; każda ingerencja logowana jako `decision(defer_irrigation)` z powodem (wyjaśnialność)
- [x] Reguła konfliktu: nawadnianie vs klimat-osuszanie — zrobione: fan suszy (`drying`) ⇒ nowe podlewanie odroczone; trwające podlewanie kończy cykl histerezy (cięcie w pół cyklu = oscylacja). Test integracyjny dwóch pętli: konflikt rozwiązany bez thrashu (`TestTwoLoopsWithArbiter`)
- [~] Sekwencjonowanie działań — częściowo: polityka „nie startuj sprzecznych naraz" pokrywa parę nawadnianie↔osuszanie; ogólne sekwencjonowanie dojdzie z kolejnymi aktuatorami (cieniowanie)
- [ ] Egzekwowanie prostego budżetu energii jako polityki (bez osobnego podsystemu Energii jeszcze)

### Crop Intelligence Layer — reguły progowe (na razie deterministyczne)
- [~] Wynieś progi do konfiguracji per uprawa — progi żyją w `config.json` (sekcja `rule`, buduje `rule_from_config`); „per uprawa" w pełni dojdzie przy wielu uprawach na jednym edge
- [x] Progi zależne od pory dnia — zrobione 2026-07-12: `DayNightRule` (dwa zestawy + godziny), aktywny zestaw w powodzie decyzji (`[day]`/`[night]`); testy `test_rule.py`
- [x] Zapisuj `decision` z jawnym powodem — od początku tak działa; teraz również decyzje wentylatora i odroczenia Arbitra niosą powód

### Alerting / User Interaction Layer
- [ ] Wykrywanie warunków poza zakresem → zdarzenie alarmu w Bliźniaku
- [ ] Prosty kanał powiadomień do użytkownika (e-mail/push/webhook) przy `safety_event`/alarmie — w tym przy przedłużającej się ciszy krawędzi (edge nie raportuje > X min)
- [ ] Endpoint/API listy aktywnych alarmów dla przyszłej mobilki

### QA / Testy — Faza 2
- [x] Test Arbitra: konflikt nawadnianie↔klimat → brak oscylacji, poprawny priorytet, odroczenie widoczne w Bliźniaku (`test_arbiter.py::TestTwoLoopsWithArbiter`)
- [ ] Test progów dobowych: zmiana pory → zmiana zachowania sterowania
- [ ] Test wykrywania awarii czujnika: wstrzyknij dryf/zakres poza normę → flaga jakości + alarm
- [ ] Test end-to-end wielu pętli przez kilka symulowanych dni bez fałszywych alarmów
- [ ] Test powiadomień: wywołaj `safety_event` → użytkownik dostaje alert

---

## Dalej (Fazy 3–6)

Długoterminowy plan mieszka w [`roadmap.md`](roadmap.md) — Fazy 3–6 (Profile Uprawy,
Cyfrowy Bliźniak + optymalizacja, pół-autonomia, pełna autonomia) wraz z ryzykami
i wyzwalaczami infrastrukturalnymi (Postgres przy multi-greenhouse, rollupy/retencja
przed analityką Fazy 4). Konkretne zadania pojawią się tutaj, gdy Faza 2 dojrzeje.
Stan zalążków po stronie serwera (CropProfileService, rejestr czujników) — tabela
statusu w [`architecture.md`](architecture.md).
