# SSGreenhouse

> ⚠️ Mirror PL może być nieaktualny — wiążąca jest wersja angielska w katalogu głównym (ostatnie zmiany: przegląd architektury 2026-07 + DEC-008 „RS485 standardem", patrz `ToDo.md`).

Wersja: 0.2

---

# Wytyczne dla współtwórców AI

Ten dokument jest jedynym źródłem prawdy dla projektu.

Każdy współtwórca AI powinien kierować się następującymi zasadami:

* Kwestionuj założenia zamiast wdrażać je bezrefleksyjnie.
* Preferuj prostsze rozwiązania, gdy osiągają ten sam efekt.
* Optymalizuj pod wartość dla użytkownika, nie pod elegancję techniczną.
* Nie wprowadzaj zbędnej złożoności.
* Utrzymuj projekt modularnym i łatwym do rozwoju.
* Gdy wymagania są niejasne, zadawaj pytania przed wdrożeniem.
* Proponuj alternatywne rozwiązania, gdy to zasadne.
* Każda ważna decyzja architektoniczna powinna mieć jasne uzasadnienie.
* Każda funkcja powinna wspierać misję projektu.
* Długoterminowa utrzymywalność jest ważna, ale unikaj rozwiązywania problemów, które jeszcze nie istnieją.

---

# Cel

SSGreenhouse to platforma do autonomicznego zarządzania szklarnią.

Jej celem jest maksymalizacja produkcji zdrowej żywności przy minimalizacji wysiłku człowieka.

Długoterminowa wizja zakłada, że użytkownik musi jedynie:

* Sadzić
* Zbierać
* Uzupełniać materiały eksploatacyjne
* Przeglądać raporty
* Podejmować decyzje wysokiego poziomu

Wszystko pozostałe powinno być zautomatyzowane, gdy tylko to możliwe.

---

# Misja

Stworzyć najlepszą na świecie platformę do autonomicznej uprawy.

Projekt nie polega na sterowaniu sprzętem.

Projekt polega na przejęciu odpowiedzialności za uprawę.

---

# Filozofia podstawowa

* Za uprawę odpowiada system.
* Użytkownik nie powinien potrzebować wiedzy rolniczej, by osiągać znakomite rezultaty.
* Automatyzacja jest cenniejsza niż zdalne sterowanie.
* Każda funkcja powinna zmniejszać obciążenie pracą użytkownika.
* System powinien wyjaśniać ważne decyzje, gdy tylko to możliwe.
* Wiedza jest cenniejsza niż sprzęt.
* Prostota jest preferowana nad złożonością.
* Buduj tylko to, co daje mierzalną wartość.

---

# Kryteria sukcesu

Udana szklarnia powinna:

* Produkować zdrowe plony.
* Wymagać minimalnej pracy ręcznej.
* Nieustannie optymalizować uprawę.
* Uczyć się z poprzednich upraw.
* Pomagać niedoświadczonym użytkownikom osiągać rezultaty na poziomie eksperta.

---

# Kluczowe koncepcje

## Profil Uprawy (Crop Profile)

Profil Uprawy to główna encja platformy.

Jeden gatunek rośliny może mieć wiele Profili Uprawy w zależności od strategii uprawy.

Przykłady:

* Maksymalny plon
* Uprawa organiczna
* Minimalne zużycie wody
* Maksymalny smak
* Szybki wzrost

Każdy Profil Uprawy może definiować:

* Cele środowiskowe
* Strategię nawadniania
* Strategię odżywiania
* Strategię oświetlenia
* Etapy wzrostu
* Cele optymalizacji
* Rekomendacje AI

---

## Cyfrowy Bliźniak (Digital Twin)

Każda uprawa ma własnego Cyfrowego Bliźniaka.

Cyfrowy Bliźniak przechowuje pełną historię uprawy, w tym:

* Historię czujników
* Zdjęcia
* Zmiany środowiskowe
* Obserwacje AI
* Interwencje użytkownika
* Wyniki zbiorów
* Predykcje

Jego celem jest ciągła optymalizacja i uczenie się.

---

# Cele optymalizacji

Profil Uprawy może optymalizować jeden lub więcej celów:

* Maksymalny plon
* Maksymalny smak
* Uprawa organiczna
* Minimalne zużycie wody
* Minimalne zużycie energii
* Maksymalna rentowność
* Minimalna interwencja użytkownika

---

# Zakres produktu

Platforma powinna docelowo wspierać:

* Szklarnie
* Hydroponikę
* Akwaponikę
* Uprawę wertykalną

Kolejne metody uprawy mogą być wprowadzane z czasem.

---

# Sztuczna inteligencja

AI wspiera użytkownika poprzez:

* Monitorowanie uprawy
* Analizę danych z czujników
* Analizę obrazów
* Wykrywanie anomalii
* Przewidywanie przyszłych problemów
* Wyjaśnianie rekomendacji
* Ulepszanie Profili Uprawy w czasie

AI powinno pozostawać wyjaśnialne, gdy tylko to możliwe.

---

# Odporność na fale upałów

Fale upałów się nasilają. Chłodzenie szklarni jest równie ważne jak jej ogrzewanie — czasem ważniejsze.

- **Aktywne chłodzenie jest pierwszorzędne.** Automatyczne cieniowanie (rolety / siatki cieniujące) i wymuszona wentylacja stoją na równi z grzaniem, nie poniżej.
- **Predykcyjne wstępne chłodzenie.** Od Fazy 4/5 nawadnianie powinno przewidywać fale upałów z Cyfrowego Bliźniaka i prognozy pogody oraz podlewać wyprzedzająco (chłodzenie ewaporacyjne), zanim słońce spali liście — a nie reagować dopiero po skoku temperatury.

---

# Złota zasada

Przed wprowadzeniem jakiejkolwiek nowej funkcji zawsze zapytaj:

> Czy to zmniejsza ilość pracy wymaganej od użytkownika?

Jeśli odpowiedź brzmi „nie", rozważ funkcję ponownie.

---

# Bieżące decyzje

## DEC-001

Za uprawę odpowiada system.

Status: Zaakceptowana

---

## DEC-002

Profil Uprawy jest główną encją platformy.

Status: Zaakceptowana

---

## DEC-003

Każda uprawa ma własnego Cyfrowego Bliźniaka.

Status: Zaakceptowana

---

## DEC-004

Podział odpowiedzialności między autonomiczną krawędź a centralny serwer.

- **Krawędź** (Raspberry Pi, Python) posiada zamkniętą pętlę sterowania i
  Strażnika Bezpieczeństwa. Czyta czujniki, steruje aktuatorami i egzekwuje
  twarde blokady. Musi działać bezpiecznie nawet, gdy sieć lub serwer są
  niedostępne.
- **Serwer** (.NET + SQL) to pamięć i mózg: przechowuje Cyfrowego Bliźniaka,
  serwuje historię/raporty, a później hostuje inteligencję i backend aplikacji
  mobilnej. Nigdy nie trzyma odruchów szklarni.
- Transport: telemetria płynie krawędź → serwer przez MQTT (odporne na
  przerywaną łączność); żądanie/odpowiedź (zapytania, komendy, mobilka) przez REST.

Uzasadnienie: system fizyczny bez nadzoru musi zawodzić bezpiecznie. Gdyby
decyzje mieszkały na serwerze, blip sieci zatrzymałby działanie szklarni. To
odwzorowuje granicę Bramka Urządzeń / krawędź kontra Cyfrowy Bliźniak +
Inteligencja z `architecture.md`.

Status: Zaakceptowana

---

## DEC-005

Analiza gleby przez pojedynczy cyfrowy czujnik RS485 (Modbus RTU), a nie zestaw
sond analogowych za ADC.

- Jedno urządzenie 7-w-1 dostarcza **wilgotność, temperaturę, pH, EC i NPK
  (azot / fosfor / potas)** po RS485 / Modbus RTU (adapter USB-RS485 albo MAX485 /
  HAT RS485 na UART Pi).
- Konsekwencje:
  1. **Brak potrzeby ADC (ADS1115)** — czujnik jest cyfrowy.
  2. **Jedno fizyczne urządzenie → wiele odczytów na tik.** Szew `Sensor` i schemat
     Bliźniaka muszą obsłużyć wiele metryk z jednego źródła.
  3. **Dane odżywcze (pH/EC/NPK) pojawiają się już w Fazie 1**, wcześniej niż
     zakładała roadmapa. Schemat Bliźniaka musi je pomieścić od początku.
  4. Transport szeregowy/Modbus wymaga bibliotek zewnętrznych (`pyserial` +
     `minimalmodbus`/`pymodbus`), co **łamie dotychczasową właściwość „tylko biblioteka
     standardowa"**. Zaakceptowane świadomie — wartość dla użytkownika ponad czystość.

Uzasadnienie: wszystko-w-jednym cyfrowa sonda jest prostsza do podłączenia i
kalibracji niż kilka sond analogowych plus ADC, a przyciąga bogate w wiedzę sygnały
chemii gleby małym kosztem.

Status: Zaakceptowana (kierunek docelowy; sprzęt w drodze)

---

## DEC-006

Model przestrzenny: szklarnia zawiera rządki, a **rządek TO uprawa (cultivation)**.

- Hierarchia: **Szklarnia** (wymiary) → **Rządek = Uprawa** (wymiary/pozycja, jedna
  roślina, własny Profil Uprawy, własny Bliźniak, własny czujnik). Jedno warzywo =
  jeden rządek = jedna uprawa = wszystkie jej dane w jednym miejscu.
- Reużywa istniejący model, nie tworzy równoległego: uprawa już ma Bliźniaka
  (DEC-003) i przypina profil, a `SensorMetadata.LocationCultivationId` już wiąże
  czujnik z uprawą.
- Zakres (prosto): najpierw **strukturalnie, nie geometria pikselowa**. Wymiary jako
  opcjonalne metadane — nic ich jeszcze nie automatyzuje. Model + API na serwerze
  najpierw, bogaty edytor wizualny później.

Uzasadnienie: czujniki/aktuatory są fizyczne i umiejscowione; uprawy per rządek
czynią naturalnym „przypisz roślinę + profil + czujnik do miejsca".

Status: Zaakceptowana — krok 1 wdrożony 2026-07-12 (model serwera `Greenhouse` +
`Cultivation`, REST API, przypięcie profil↔uprawa). Mapa statusu i bogaty edytor
wizualny później, wg zakresu „strukturalnie przed geometrią pikselową".

---

## DEC-007

Uwierzytelnianie odłożone do **W-control** — pierwszej ścieżki komend serwer→krawędź.
Dopóki dashboard tylko czyta, a system działa lokalnie (LAN) w dev, dashboard i
ingest zostają otwarte; proste logowanie (login + hasło, jedno konto) plus HTTPS i
uwierzytelniony ingest wchodzą razem z endpointem komend — bo wydawanie poleceń, a nie
czytanie historii, jest realną granicą bezpieczeństwa.

Pełne uzasadnienie i cztery wyzwalacze unieważniające (ekspozycja poza LAN, endpoint
komend, prawdziwy sprzęt zasilający dane uczące, niekontrolowane urządzenia w sieci):
`web-dashboard-plan.md` §13.

Status: Zaakceptowana

---

## DEC-008

**RS485 / Modbus RTU jest standardową magistralą czujników projektu.** Nowe czujniki
środowiskowe domyślnie idą po RS485 / Modbus RTU, chyba że jest konkretny powód, by
zrobić inaczej.

- Uogólnia DEC-005 (który wybrał sondę glebową RS485) z jednorazowego wyboru na
  domyślny. Pierwsze zastosowanie poza glebą: **czujnik temperatury i wilgotności
  powietrza RS485** (IP67, np. XY-MD02), wejście klimatu Fazy 2 — kupiony, by wisieć
  na *tej samej* magistrali co sonda glebowa, a nie na osobnej I2C (DHT22/SHT31 było
  wcześniejszym założeniem Fazy 2; zastąpione tutaj).
- Dlaczego to standard, a nie tylko powtórzony wybór:
  1. **Jedna magistrala, wiele urządzeń.** RS485 jest wielopunktowy — każdy czujnik
     dzieli jeden adapter USB-RS485 / HAT MAX485 na UART Pi, każdy na własnym adresie
     slave. Brak nowego szwu sprzętowego i pinów GPIO per czujnik.
  2. **Jeden szew sterownika.** `ModbusSensor` (`greenhouse/devices/`) jest już
     bezsprzętowy: `reader` (callable) → `{metryka: wartość}`, potem skalowanie i tag
     `quality`. Nowy czujnik to ta sama klasa z inną mapą rejestrów + adresem slave.
  3. **Koszt „tylko stdlib" już zapłacony.** DEC-005 świadomie przyjął `pyserial` +
     `minimalmodbus`; standaryzacja na RS485 nie dokłada zależności.
- Konsekwencje / strażniki:
  - Każde urządzenie potrzebuje **odrębnego, konfigurowalnego adresu slave** i mapy
    rejestrów w `config.json` (patrz ToDo Faza 1).
  - Czujniki I2C / GPIO nie są zakazane — to wyjątek, brany tylko gdy nie ma
    odpowiedniej części RS485, i musi być uzasadniony wobec tej decyzji.
  - Wielometrykowy schemat `reading` (konsekwencja #2 DEC-005) już obejmuje wiele
    czujników; dodanie urządzenia na magistrali nie wymaga zmiany schematu.

Uzasadnienie: jeden standard okablowania trzyma Bramkę Urządzeń prostą, testowalną i
tanią w rozbudowie — dodanie czujnika staje się „nowy adres + mapa rejestrów + config",
a nie „nowy interfejs".

Status: Zaakceptowana
