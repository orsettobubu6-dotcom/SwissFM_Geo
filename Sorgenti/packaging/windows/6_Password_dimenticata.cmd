@echo off
rem SwissFM Geo v0.4.44.24 - imposta una nuova password per un utente. Chiude le sue sessioni aperte.
rem Si puo' eseguire anche mentre il programma e' in funzione.
rem Il programma controlla che l'utente esista PRIMA di chiedere la password (--reset-user): niente password chieste per niente.
cd /d "%~dp0"
SwissFm.Api.exe --status
set "ST=%errorlevel%"
if "%ST%"=="3" goto assente
if "%ST%"=="4" goto vecchia
if "%ST%"=="5" goto danneggiata
if "%ST%"=="8" goto sololettura
if not "%ST%"=="0" goto sconosciuto
echo.
echo Utenti - il primo numero di ogni riga e' il numero dell'utente:
SwissFm.Api.exe --list-users
echo.
set "N="
set /p N=Numero dell'utente (invio per uscire): 
if not defined N exit /b 0
set "N=%N:"=%"
if not defined N exit /b 0
SwissFm.Api.exe --user-exists "%N%" > "%TEMP%\swissfm_utente.txt" 2>&1
set "EX=%errorlevel%"
if "%EX%"=="0" goto password
type "%TEMP%\swissfm_utente.txt"
del "%TEMP%\swissfm_utente.txt" >nul 2>&1
echo Password non cambiata: il motivo e' scritto qui sopra.
pause
exit /b 1

:password
del "%TEMP%\swissfm_utente.txt" >nul 2>&1
echo.
echo Nuova password: da 12 a 128 caratteri, viene chiesta due volte.
echo Mentre si scrive NON compare nulla, nemmeno gli asterischi: e' normale.
SwissFm.Api.exe --reset-user "%N%"
if errorlevel 1 goto errore
echo.
echo Fatto: la nuova password e' attiva.
pause
exit /b 0

:errore
echo Password non cambiata: il motivo e' scritto qui sopra.
pause
exit /b 1

:assente
echo.
echo La banca dati manca oppure e' vuota: eseguire prima 1_Primo_avvio.cmd.
pause
exit /b 1

:vecchia
echo.
echo La banca dati e' di una versione precedente: eseguire prima 3_Aggiorna_database.cmd.
pause
exit /b 1

:danneggiata
echo.
echo La banca dati data\swissfm.sqlite e' danneggiata: copiare al suo posto l'ultima copia di sicurezza, nella cartella copie.
pause
exit /b 1

:sconosciuto
echo.
echo Non e' stato possibile controllare la banca dati: il motivo e' scritto qui sopra, codice %ST%.
pause
exit /b 1

:sololettura
echo.
echo Il programma non puo' scrivere nella banca dati: il motivo e' scritto qui sopra. La banca dati non e' danneggiata.
echo Togliere "Sola lettura" dalle proprieta' di questa cartella e della cartella data, oppure spostare
echo tutta la cartella del programma in un posto dove si puo' scrivere, per esempio Documenti. Poi rieseguire questo file.
pause
exit /b 1
