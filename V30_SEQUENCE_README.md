# BEAR V3.0 TEST
Bază V2.9 (W177 + W907). Expert > Secvențe UDS / TXT + LIVE. Adaugă, duplică, șterge, mută, import/export TXT, timeout și delay, prefix RX, repetări, oprire, jurnal TX/RX la fiecare schimb și CSV cu pachetul TXT alăturat în Documents/BearDoIP/inregistrari. Exclusiv citire, KTS/J2534. Fără comenzi active, autentificare sau replay arbitrar; validare integrală înaintea oricărei transmisii. 1–200 pași, maximum 1000 cereri. STOP nu întrerupe apelul driverului deja în curs. Timeout poate fi extins de transport pentru ResponsePending. Datele live sunt payload-uri UDS, nu toate cadrele CAN, iar Recorder CAN brut existent folosește alt canal și nu rulează simultan pe același KTS. Pentru CAN pasiv simultan este necesar un al doilea adaptor.
Exemplu TXT:
```
BEAR-UDS-READ/1
600/580|22 F1 00|250|1000|62 F1 00|Identificare ușă
7E0/7E8|22 F1 00|250|1000|62 F1 00|Identificare motor
```
