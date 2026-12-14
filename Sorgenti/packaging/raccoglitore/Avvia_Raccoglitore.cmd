@echo off
rem Raccoglitore dei sensori v0.4.44.24 - avvia il programma su questo computer.
rem Funziona anche senza SwissFM Geo. Non e' mai stato provato su Windows (vedere LEGGIMI.txt).
rem Dalla v0.4.35 il primo avvio non si ferma piu': senza file di configurazione il programma parte lo stesso
rem e apre da solo la pagina "Primi passi" nel browser; il file data\sensori.json lo scrive la pagina.
cd /d "%~dp0"
if not exist "data" mkdir "data"
if not exist "data\sensori.json" goto avvia
SwissFm.Raccoglitore.exe --controlla
if errorlevel 1 goto errore

:avvia
echo.
echo Avvio del Raccoglitore dei sensori.
echo La pagina si apre da sola nel browser. Se non si apre, scrivere nel browser:  http://localhost:8766/
echo Per fermare il programma chiudere questa finestra oppure premere Ctrl+C.
echo.
SwissFm.Raccoglitore.exe
set "ST=%errorlevel%"
echo.
echo Il Raccoglitore si e' fermato, codice %ST%. Le righe scritte sopra dicono perche'.
pause
exit /b %ST%

:errore
echo.
echo Il file data\sensori.json non e' a posto: le righe scritte sopra dicono che cosa correggere.
echo Si puo' correggere con il Blocco note, oppure rimettere una copia dalla cartella data\copie.
pause
exit /b 2
