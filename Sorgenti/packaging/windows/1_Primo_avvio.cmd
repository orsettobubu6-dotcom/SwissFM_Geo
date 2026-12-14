@echo off
rem SwissFM Geo v0.4.44.24 - crea la banca dati e il primo amministratore.
rem Si puo' rieseguire. Guarda prima in che stato e' data\swissfm.sqlite (--status):
rem   assente o vuota (0 byte)  -> la crea e chiede il primo amministratore
rem   valida ma senza utenti    -> chiede il primo amministratore
rem   valida con utenti         -> non la tocca
rem   di una versione vecchia   -> si ferma: serve 3_Aggiorna_database.cmd
rem   danneggiata               -> si ferma e spiega come ripristinare una copia
cd /d "%~dp0"
echo Controllo della banca dati...
SwissFm.Api.exe --status
set "ST=%errorlevel%"
if "%ST%"=="3" goto crea
if "%ST%"=="4" goto vecchia
if "%ST%"=="5" goto danneggiata
if "%ST%"=="8" goto sololettura
if not "%ST%"=="0" goto sconosciuto
SwissFm.Api.exe --list-users | findstr /r "." >nul
if errorlevel 1 goto admin
echo.
echo Esiste gia' una banca dati con questi utenti: non viene toccata.
SwissFm.Api.exe --list-users
echo.
echo Per aggiungere un utente: 4_Utenti_e_permessi.cmd
echo Per una password dimenticata: 6_Password_dimenticata.cmd
echo Per una banca dati di una versione precedente: 3_Aggiorna_database.cmd
pause
exit /b 0

:crea
echo.
echo La banca dati manca oppure e' vuota: ne creo una nuova.
SwissFm.Api.exe --prepare
if errorlevel 1 goto errore_db

:admin
echo.
echo Nome utente dell'amministratore: da 3 a 40 caratteri, lettere minuscole senza accenti,
echo cifre, punto o trattino; deve iniziare con una lettera; niente spazi. Esempio: gabriele
set "ADMIN="
set /p ADMIN=Nome utente (invio per uscire): 
if not defined ADMIN goto uscita
set "ADMIN=%ADMIN:"=%"
if not defined ADMIN goto uscita
echo.
echo Password: da 12 a 128 caratteri, viene chiesta due volte.
echo Mentre si scrive NON compare nulla, nemmeno gli asterischi: e' normale. Scrivere e premere Invio.
SwissFm.Api.exe --bootstrap-admin "%ADMIN%"
if errorlevel 1 goto riprova
echo.
echo Fatto. Prossimi passi:
echo   1. avviare 2_Avvia_SwissFM.cmd ed entrare come amministratore;
echo   2. nella scheda "Portafoglio" scrivere un nome e premere "Crea portafoglio";
echo   3. nella scheda "Ricerca" cercare un indirizzo o un EGID, aprire l'edificio
echo      e premere "Aggiungi a ..." - serve internet;
echo   4. eseguire 4_Utenti_e_permessi.cmd per aggiungere almeno un secondo utente:
echo      senza di lui budget, fatture e investimenti non possono essere approvati.
pause
exit /b 0

:riprova
echo.
echo L'amministratore non e' stato creato: il motivo e' scritto qui sopra. Si riprova.
goto admin

:uscita
echo Nessun amministratore creato. Rieseguire questo file quando si vuole: riprende da qui.
pause
exit /b 1

:vecchia
echo.
echo La banca dati data\swissfm.sqlite esiste ma e' di una versione precedente: non serve il primo avvio.
echo Eseguire 3_Aggiorna_database.cmd: prepara una copia aggiornata e lascia intatto l'originale.
pause
exit /b 1

:danneggiata
echo.
echo La banca dati data\swissfm.sqlite e' danneggiata, oppure non e' una banca dati di SwissFM.
echo Questo file NON la tocca e NON la sostituisce.
echo Che cosa fare:
echo   1. chiudere il programma, se e' avviato;
echo   2. copiare al posto di data\swissfm.sqlite l'ultima copia di sicurezza, nella cartella copie;
echo   3. rieseguire questo file.
echo Se non c'e' nulla da salvare: rinominare data\swissfm.sqlite e rieseguire questo file.
pause
exit /b 1

:sconosciuto
echo.
echo Non e' stato possibile controllare la banca dati: il motivo e' scritto qui sopra, codice %ST%.
echo Il programma SwissFm.Api.exe deve stare in questa cartella.
pause
exit /b 1

:errore_db
echo Creazione della banca dati non riuscita: il motivo e' scritto qui sopra.
pause
exit /b 1

:sololettura
echo.
echo Il programma non puo' scrivere nella banca dati: il motivo e' scritto qui sopra. La banca dati non e' danneggiata.
echo Togliere "Sola lettura" dalle proprieta' di questa cartella e della cartella data, oppure spostare
echo tutta la cartella del programma in un posto dove si puo' scrivere, per esempio Documenti. Poi rieseguire questo file.
pause
exit /b 1
