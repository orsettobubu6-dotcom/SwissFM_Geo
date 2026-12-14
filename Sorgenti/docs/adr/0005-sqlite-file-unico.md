# SQLite come banca dati, un file per ogni scopo

Tutti i dati del gestionale stanno in un file SQLite accanto al programma (`data/swissfm.sqlite`), con migrazioni nel codice e copia di sicurezza come copia del file. Scelto per un'installazione senza server di banca dati su Windows, copiabile su una chiavetta. Accanto ci sono due file di sola consultazione: il GeoPackage del registro degli edifici (sola lettura) e l'indice di ricerca, ricostruibile. Il programma esporta GeoJSON e CSV per QGIS; non scrive GeoPackage.
