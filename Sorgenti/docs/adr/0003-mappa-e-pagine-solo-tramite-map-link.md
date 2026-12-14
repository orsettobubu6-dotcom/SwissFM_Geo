# Mappa e pagine si parlano solo tramite `map-link.ts`

`web/src/map-link.ts` è l'unico punto di contatto: la mappa registra ciò che sa fare, le pagine ciò che vogliono sapere, e nessun lato importa i file dell'altro. Serviva per costruire mappa e pagine in parallelo senza conflitti, e tiene separato il codice MapLibre dal codice delle pagine.
