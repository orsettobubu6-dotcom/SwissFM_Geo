@echo off
rem SwissFM Geo v0.4.44.24 - aggiunge un utente oppure da' a un utente esistente l'accesso a tutti i portafogli presenti.
rem Si puo' eseguire anche mentre il programma e' in funzione.
rem Prima guarda la banca dati (--status), poi chiede al programma se il nome esiste (--user-exists):
rem   esiste -> accesso a tutti i portafogli; non esiste -> chiede ruolo e password; nome non valido o altro errore -> si ferma.
cd /d "%~dp0"
SwissFm.Api.exe --status
set "ST=%errorlevel%"
if "%ST%"=="3" goto assente
if "%ST%"=="4" goto vecchia
if "%ST%"=="5" goto danneggiata
if "%ST%"=="8" goto sololettura
if not "%ST%"=="0" goto sconosciuto
echo.
echo Utenti attuali:
SwissFm.Api.exe --list-users
echo.
set "U="
echo Nome utente: lettere minuscole senza accenti, cifre, punto o trattino; niente spazi.
set /p U=Nome utente - nuovo o esistente, invio per uscire: 
if not defined U exit /b 0
set "U=%U:"=%"
if not defined U exit /b 0
SwissFm.Api.exe --user-exists "%U%" > "%TEMP%\swissfm_utente.txt" 2>&1
set "EX=%errorlevel%"
if "%EX%"=="6" goto nuovo
if "%EX%"=="0" goto esiste
if "%EX%"=="7" goto esiste
type "%TEMP%\swissfm_utente.txt"
del "%TEMP%\swissfm_utente.txt" >nul 2>&1
echo Nessuna modifica: il motivo e' scritto qui sopra.
pause
exit /b 1

:esiste
if "%EX%"=="7" echo Nota: questo utente e' disattivato, quindi non puo' entrare.
SwissFm.Api.exe --grant-portfolio "%U%" tutti > "%TEMP%\swissfm_utente.txt" 2>&1
set "GR=%errorlevel%"
echo L'utente esiste gia'.
type "%TEMP%\swissfm_utente.txt"
del "%TEMP%\swissfm_utente.txt" >nul 2>&1
if not "%GR%"=="0" goto errore_permessi
echo Fatto: accesso a tutti i portafogli presenti.
pause
exit /b 0

:errore_permessi
echo Permessi non cambiati: il motivo e' scritto qui sopra.
pause
exit /b 1

:nuovo
del "%TEMP%\swissfm_utente.txt" >nul 2>&1
echo Utente nuovo. Ruolo:
echo   1 = MANAGER   lavora e approva (scelta abituale per il secondo utente)
echo   2 = ANALYST   sola lettura
echo   3 = ADMIN     amministratore, vede tutti i portafogli
set "R=1"
set /p R=Scelta [1]: 
if not defined R set "R=1"
set "R=%R:"=%"
if not defined R set "R=1"
set "ROLE=MANAGER"
if "%R%"=="2" set "ROLE=ANALYST"
if "%R%"=="3" set "ROLE=ADMIN"
if not "%R%"=="1" if not "%R%"=="2" if not "%R%"=="3" echo Scelta non riconosciuta: viene usato MANAGER.
echo Password: da 12 a 128 caratteri, viene chiesta due volte.
echo Mentre si scrive NON compare nulla, nemmeno gli asterischi: e' normale.
SwissFm.Api.exe --add-user "%U%" %ROLE% tutti
if errorlevel 1 ( echo Utente non creato: il motivo e' scritto qui sopra. & pause & exit /b 1 )
echo.
echo Fatto. Se in seguito si crea un nuovo portafoglio, rieseguire questo file con lo stesso nome utente.
pause
exit /b 0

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
