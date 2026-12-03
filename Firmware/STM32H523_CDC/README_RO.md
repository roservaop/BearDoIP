# Integrare de banc
1. În STM32CubeMX/CubeIDE alege STM32H523CET6. Configurează USB FS device CDC ACM (middleware disponibil în pachetul H5 folosit, de exemplu USBX CDC ACM), ceas USB 48 MHz conform configurației ST, VDDUSB și pinii USB din datasheet.
2. Adaugă bear_cdc_bench.c/.h. În taskul CDC RX livrează datele către bear_cdc_feed, cu emit care transmite integral răspunsul prin middleware și tratează busy. Nu apela din întrerupere. Reset la deconectare.
3. Nu activa FDCAN pentru acest firmware. Conectează numai USB la PC. În BEAR selectează STM32 USB CDC, port COM, profil explicit Generic CAN11, Conectează. VIN și datele sunt sintetice.
4. Următoarea etapă: driver FDCAN și ISO-TP validat separat pe banc; canal 2, captură silent, ADC tensiune și CAN FD vor necesita extindere protocol. Nu se instalează cheia EZS și nu se folosesc rutine de service active în firmware-ul de banc.
