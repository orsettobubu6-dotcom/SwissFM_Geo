@echo off
rem SwissFM Geo v0.4.44.24 - porta alla versione attuale un database di una versione precedente (dalla v0.3.3 in poi).
rem Lavora SEMPRE su una nuova copia: il database attuale non viene modificato.
rem Guarda prima lo stato (--status): assente o vuota -> 1_Primo_avvio.cmd; danneggiata -> si ferma; altrimenti --prepare.
cd /d "%~dp0"
SwissFm.Api.exe --status
set "ST=%errorlevel%"
if "%ST%"=="3" goto assente
if "%ST%"=="5" goto danneggiata
if "%ST%"=="8" goto sololettura
if not "%ST%"=="0" if not "%ST%"=="4" goto sconosciuto
SwissFm.Api.exe --prepare
if errorlevel 1 ( echo Aggiornamento non riuscito: il database attuale e' invariato. & pause & exit /b 1 )
echo.
echo Se sopra e' indicata una "Copia aggiornata", per usarla:
echo   1. chiudere il programma;
echo   2. rinominare data\swissfm.sqlite (per esempio in swissfm-prima.sqlite);
echo   3. rinominare la copia aggiornata in swissfm.sqlite.
echo Il programma non lo fa da solo, cosi' il database originale resta sempre recuperabile.
pause
exit /b 0

:assente
echo.
echo La banca dati manca oppure e' vuota: non c'e' nulla da aggiornare. Eseguire 1_Primo_avvio.cmd.
pause
exit /b 1

:danneggiata
echo.
echo La banca dati data\swissfm.sqlite e' danneggiata: non si puo' aggiornare.
echo Copiare al suo posto l'ultima copia di sicurezza, nella cartella copie, e rieseguire questo file.
pause
exit /b 1

:sololettura
echo.
echo Il programma non puo' scrivere nella banca dati: il motivo e' scritto qui sopra. La banca dati non e' danneggiata.
echo Togliere "Sola lettura" dalle proprieta' di questa cartella e della cartella data, oppure spostare
echo tutta la cartella del programma in un posto dove si puo' scrivere, per esempio Documenti. Poi rieseguire questo file.
pause
exit /b 1

:sconosciuto
echo.
echo Non e' stato possibile controllare la banca dati: il motivo e' scritto qui sopra, codice %ST%.
echo Il programma SwissFm.Api.exe deve stare in questa cartella.
pause
exit /b 1
