@echo off
rem SwissFM Geo v0.4.44.24 - avvia il programma su questo computer (solo localhost, porta 8765).
rem Il browser non viene aperto da questo file: lo apre il programma stesso, quando e' pronto (--open).
rem Prima guarda la banca dati (--status) e non avvia nulla se non e' pronta:
rem   assente o vuota -> 1_Primo_avvio.cmd   da aggiornare -> 3_Aggiorna_database.cmd   danneggiata -> ripristinare una copia
rem   in sola lettura -> togliere "Sola lettura" o spostare la cartella
cd /d "%~dp0"
SwissFm.Api.exe --status
set "ST=%errorlevel%"
if "%ST%"=="0" goto avvia
if "%ST%"=="3" goto assente
if "%ST%"=="4" goto vecchia
if "%ST%"=="5" goto danneggiata
if "%ST%"=="8" goto sololettura
echo.
echo Non e' stato possibile controllare la banca dati: il motivo e' scritto qui sopra, codice %ST%.
echo Il programma SwissFm.Api.exe deve stare in questa cartella.
pause
exit /b 1

:avvia
echo.
echo Avvio di SwissFM Geo. Il browser si apre da solo quando il programma e' pronto.
echo Se non si apre, aprire a mano:  http://localhost:8765/
echo Per fermare il programma chiudere questa finestra oppure premere Ctrl+C
echo ^(se Windows chiede se terminare il processo batch, rispondere S^).
echo Se il programma e' gia' avviato in un'altra finestra, questa apre solo il browser su quello.
echo Le righe che iniziano con ATTENZIONE o "SwissFM non puo' partire" dicono che cosa manca.
echo.
rem v0.4.30: sensori in diretta. Se esiste data\sensori.cmd viene eseguito prima dell'avvio: contiene l'indirizzo
rem del punto di raccolta dei sensori (vedi LEGGIMI.txt, "Sensori in diretta"). Senza quel file il collegamento resta spento.
if exist "data\sensori.cmd" call "data\sensori.cmd"
SwissFm.Api.exe --open
set "RC=%errorlevel%"
pause
exit /b %RC%

:assente
echo.
echo La banca dati manca oppure e' vuota: SwissFM non e' stato avviato.
echo Eseguire prima 1_Primo_avvio.cmd, oppure copiare la propria banca dati in data\swissfm.sqlite.
pause
exit /b 1

:vecchia
echo.
echo La banca dati e' di una versione precedente: SwissFM non e' stato avviato.
echo Eseguire 3_Aggiorna_database.cmd: prepara una copia aggiornata e lascia intatto l'originale.
pause
exit /b 1

:danneggiata
echo.
echo La banca dati data\swissfm.sqlite e' danneggiata: SwissFM non e' stato avviato.
echo Che cosa fare: copiare al posto di data\swissfm.sqlite l'ultima copia di sicurezza, nella cartella copie,
echo poi rieseguire questo file. Se non c'e' nessuna copia, eseguire 1_Primo_avvio.cmd per le istruzioni.
pause
exit /b 1

:sololettura
echo.
echo Il programma non puo' scrivere nella banca dati: il motivo e' scritto qui sopra. La banca dati non e' danneggiata.
echo Togliere "Sola lettura" dalle proprieta' di questa cartella e della cartella data, oppure spostare
echo tutta la cartella del programma in un posto dove si puo' scrivere, per esempio Documenti. Poi rieseguire questo file.
pause
exit /b 1
