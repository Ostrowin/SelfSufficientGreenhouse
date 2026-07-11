# SSGreenhouse

> ⚠️ Mirror PL może być nieaktualny — wiążąca jest wersja angielska w katalogu głównym (ostatnie zmiany: przegląd architektury 2026-07 + DEC-007, patrz `ToDo.md`).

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
