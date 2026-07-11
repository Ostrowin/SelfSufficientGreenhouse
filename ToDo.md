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

1. **Kontrakt schematu** — napraw rozjazd `reading`/`sensor` → relacja metryka↔urządzenie
   w `docs/twin-schema.md` → złoty test kontraktu (Python + .NET). *Blokuje:* dashboard na
   realnych danych, reguły freeze/overheat Strażnika, sensowną Fazę 4.
2. **Bramki repo** — GitHub Actions (edge `unittest` + `dotnet test` + test kontraktu z pkt 1),
   `.gitattributes`; **LICENSE** niezależnie i od ręki.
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
- [ ] 🐛 **Napraw rozjazd schematu odczytów** (przegląd architektury 2026-07, szczegóły: `docs/reviews/archive/2026-07-11-architecture-review.md` §9.1) — kontrakt/krawędź mówią `reading`+`payload.sensor`, reszta dryfuje; z realną krawędzią selektor metryk/wykres/renderer odczytów są puste. Kroki:
  - [ ] `SeedData` + `SensorSimulator`: emitują kontraktowe `reading`+`sensor` (najlepiej przez tę samą ścieżkę DTO, którą waliduje ingest)
  - [ ] Dashboard `Twin.razor` + `EventRow` + klucze resx (`EventType.sensor_reading` → `reading`): czytają `reading`+`payload.sensor`
  - [ ] `TimeSeriesQueryService`: klucz `sensor_id` → kontraktowy `sensor` (albo od razu usunięcie — patrz „naprawić albo usunąć" w Fazie 1)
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
- [ ] GitHub Actions: build + testy edge (`python -m unittest`) i serwera (`dotnet test`) na push/PR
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
- [~] Test kontraktu schematu: to samo zdarzenie parsuje się identycznie po stronie Python i .NET (command wyrównany do `domain`/`command_type`; kontrakt spisany w `docs/twin-schema.md`, brak jeszcze automatycznego testu cross-language) — **priorytet podniesiony po odkryciu rozjazdu schematu** (patrz sekcja Bliźniaka wyżej): jeden złoty plik JSON konsumowany przez `unittest` i xUnit; seed/symulator emitują przez tę samą ścieżkę DTO co ingest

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
- [ ] Walidacja `config.json` przy starcie: brakujący/błędny klucz = czytelny błąd zamiast `KeyError` w trakcie pracy (pod systemd inaczej grozi cichy crash-loop)
- [ ] `run.py`: nie kasować `twin.db` na starcie poza trybem symulacji (dziś kasuje zawsze — na realnym Pi to utrata całej historii)
- [ ] Dyscyplina zegara: Pi bez RTC, a porządek zdarzeń, reset dziennego limitu wody i staleness zależą od zegara — zdefiniuj zachowanie przy braku NTP
- [ ] Filtr wiarygodności odczytów przed decyzją: zakres fizyczny + mediana/„k kolejnych" odczytów — pojedynczy zakłócony pomiar nie może otworzyć zaworu (dziś decyzja zapada na jednym odczycie; uzupełnia wykrywanie dryfu z Fazy 2)
- [ ] Logowanie na krawędzi: `logging` zamiast `print` (poziomy, rotacja, błędy transportu/sterownika do pliku) — bez tego diagnostyka po awarii na Pi jest niemożliwa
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
- [ ] Zdefiniowany stan bezpieczny przy utracie czujnika (jakość `fault` → zawory zamknięte) — pętla dziś **ignoruje** `quality` (`_moisture()` w `loop.py`); konkretnie: pełna awaria sondy daje `soil_moisture=0.0 (fault)`, reguła widzi 0.0 < próg i **chce podlewać** — ratuje dopiero no-rise po ~15 min lania wody
- [ ] Zdefiniowane zachowanie przy utracie zasilania (zawór normalnie-zamknięty / watchdog) + jednostka systemd (auto-restart procesu po crashu)
- [ ] Zatrzask usterki + wymóg interwencji człowieka (jak w symulacji), zapis `safety_event` — **zatrzask musi przetrwać restart** (dziś `fault_latched` żyje tylko w pamięci procesu; reboot po cichu kasuje wymóg interwencji)
- [~] Walidacja komend po stronie serwera przed persystencją (`SafetyGuardianService` — weto/allow)
- [ ] `_verdict` poza payloadem zdarzenia (osobna kolumna/zdarzenie) — ingest nie może wzbogacać historycznego payloadu; append-only znaczy append-only
- [ ] Zakres serwerowej walidacji: dziś „wetuje" komendy z telemetrii, czyli akcje **już wykonane** przez krawędź (bez efektu fizycznego, myli liczniki accepted/vetoed) — docelowo pre-walidacja komend **serwer→edge** (W-control), a dla telemetrii tylko obserwacja/alerty
- [ ] Silnik reguł DB Strażnika rozumie tylko `allowed_commands`; warunek `maxTemp` seedowanej reguły jest po cichu ignorowany, a dashboard pokazuje ją jako egzekwowaną — zaimplementować albo usunąć
- [ ] **Bezpieczny start (safe boot):** po restarcie stan fizyczny aktuatorów nieznany — na starcie wymuś zamknięcie wszystkich; odtwórz `volume_today_l` z Twina (dziś licznik dzienny żyje w pamięci → pętla crash-restart mogłaby omijać dzienny limit); zatrzask usterki — patrz wyżej
- [ ] Crash-safety pętli: nieobsłużony wyjątek w `tick()` nie może zostawić otwartego zaworu — `try/finally` z force-close przy padnięciu procesu sterowania
- [ ] Interlock odwrotny: wilgotność rośnie (albo przepływ > 0) przy zaworze **zamkniętym** ⇒ zespawany przekaźnik / zaklinowany zawór → alarm; no-rise łapie dziś tylko kierunek „otwarty bez efektu"
- [ ] Weryfikacja skutku komendy na sprzęcie: `command_result.ok` jest dziś zawsze `true` — readback stanu GPIO/przepływu zamiast optymizmu (roadmapa Fazy 1: „confirm command effect via telemetry")
- [ ] Sprzętowy watchdog Pi: `/dev/watchdog` + systemd `WatchdogSec` z heartbeatem z pętli — restart także przy zawieszeniu (samo systemd łapie tylko crash procesu)
- [x] 🐛 FIX: `SafetyGuardianService` wetował każdą komendę przez nieprzetłumaczalne zapytanie EF (`GetStaleSensorsAsync`, `DateTimeOffset <`). Porównanie dat przeniesione do pamięci; zweryfikowane e2e (`_verdict: allowed:true`).
- [x] 🐛 FIX: `GetLatestSensorReadingAsync` porównywał ID czujnika z całym JSON-em payloadu (`sensorIds.Contains(e.Payload)`) → reguły freeze/overheat nigdy nie odpalały. Teraz skanuje ostatnie odczyty od najnowszych i dopasowuje `payload.sensor` w pamięci (SQLite/EF nie tłumaczy tego zapytania). Build zielony.

### Łączność Edge ↔ Server (telemetria)
- [x] Publisher REST + wzorzec outbox (watermark) na krawędzi: `run.py --publish`, transport wymienialny (`sync/transport.py`)
- [x] Bufor offline + retry na krawędzi: watermark stoi przy błędzie, ponawia; pętla sterowania działa niezależnie
- [x] Przenieś publikację poza wątek pętli sterowania (`BackgroundPublisher` — osobny wątek + osobne połączenie SQLite; zweryfikowane: martwy serwer → 0 wysłanych, wszystko zbuforowane, pętla dokończona)
- [ ] Ujednolić port edge↔serwer: `config.json` krawędzi zakłada `5080`, serwer startuje na `5192` (launchSettings) — świeży klon z `run.py --publish` nie trafi w serwer bez ręcznego `--urls`
- [ ] Postaw broker MQTT (Mosquitto) — lokalnie w sieci szklarni
- [ ] Zaimplementuj `MqttTransport` (`paho-mqtt`) — ten sam publisher, tolerancja przerywanej łączności
- [ ] Subskrybent MQTT na serwerze (`MQTTnet`) lejący do tej samej ścieżki persystencji co REST ingest
- [ ] Idempotencja ingestu (dedup po id/`ts`) → dostarczenie exactly-once (dziś at-least-once) — uwaga: przy sondzie wielometrykowej `ts` z dokładnością do sekundy koliduje; klucz musi zawierać też metrykę (`payload.sensor`) albo id zdarzenia nadany na krawędzi
- [ ] Kwarantanna zdarzeń odrzuconych przy ingest: walidacja robi dziś `continue`, krawędź widzi 200 i przesuwa watermark → zdarzenie znika bez śladu po obu stronach; do tego ostrzeżenie publishera, gdy `accepted+vetoed` < liczby wysłanych
- [ ] Wątek publishera: łap **wszystkie** wyjątki (dziś wyjątek inny niż `TransportError` — np. błąd SQLite — zabija wątek po cichu: pętla działa dalej, a zaległość rośnie bez żadnego sygnału); metryka zaległości + alarm przy narastaniu
- [ ] TLS + uwierzytelnianie na brokerze (nie zostawiaj otwartego MQTT)

### Server DB / API
- [x] Rejestr czujników (`SensorRegistryService`) — CRUD, przypisania, zdrowie/kalibracja przez API
- [~] Zapytania czasowe po historii (`TimeSeriesQueryService`) — kod istnieje, ale jest niewystawiony i z błędami; patrz „naprawić albo usunąć" niżej
- [x] Endpoint statusu urządzenia/łączności (kiedy krawędź ostatnio się odezwała) — `/api/health/status` zwraca `database.lastEventReceivedUtc`; dashboard surfacuje to jako wskaźnik Online/Edge cichy/Offline (`ConnectionStatus`, próg 5 min) — zweryfikowane na żywo
- [ ] Aktualizuj `SensorMetadata.LastReadingUtc` przy ingest — bez tego stale/health czujników odzwierciedla tylko seed (a reguła 4 Strażnika i `/api/sensors/stale` to fikcja na realnych danych)
- [ ] `summary.LatestMoisture` filtruje po `payload.sensor == "soil_moisture"` (dziś ostatni **dowolny** odczyt — po RS485 potrafi zwrócić pH/EC; luka §7.3 planu); przy okazji `lastSafetyReason` czyta `reason`, a serwerowe safety_eventy piszą `reasons[]`
- [ ] `TimeSeriesQueryService`: naprawić albo usunąć **przed** wystawieniem endpointu — kubełki liczone w złych jednostkach (ticks ÷ ms → 10 000× za małe, rekonstrukcja startu przepełnia `DateTime`), `GroupBy` po lokalnej metodzie nieprzetłumaczalne przez EF (wyjątek połknięty przez `catch` → cicho pusty wynik), klucz `sensor_id` niezgodny z kontraktem
- [ ] Testy ścieżki, którą uderzy sprzęt: ingest/walidacja, `SafetyGuardianService`, rejestr czujników (dziś testy serwera kryją głównie dashboard)
- [ ] Procedura backup/restore serwerowego `twin.db` — kopia serwera to jedyna pełna historia (krytyczne, zanim włączymy retencję lokalnego Twina na krawędzi)
- [ ] Puste `catch {}` w `SafetyGuardianService`/`TimeSeriesQueryService`: błąd parsowania loguj i traktuj fail-safe (jak `fault`), nie jako „brak danych → reguła przechodzi"
- [ ] Limit rozmiaru batcha na `POST /api/telemetry/events` — dziś walidowane jest tylko „niepusty"; dowolnie duża tablica na otwartym ingest to darmowy wektor DoS (edge i tak wysyła po 200)
- [ ] `GET /api/cultivations` — lista upraw (destylowana z eventów); dashboard ma dziś uprawę na sztywno z `Dashboard:DefaultCultivationId` (luka §7 planu), a mapa rządków z DEC-006 bez listy nie powstanie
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
- [ ] Prosty kanał powiadomień do użytkownika (e-mail/push/webhook) przy `safety_event`/alarmie — w tym przy przedłużającej się ciszy krawędzi (edge nie raportuje > X min)
- [ ] Endpoint/API listy aktywnych alarmów dla przyszłej mobilki

### QA / Testy — Faza 2
- [ ] Test Arbitra: symuluj konflikt nawadnianie↔klimat → potwierdź brak oscylacji i poprawny priorytet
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
