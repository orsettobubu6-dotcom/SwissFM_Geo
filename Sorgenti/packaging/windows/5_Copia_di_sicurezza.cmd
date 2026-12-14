@echo off
rem SwissFM Geo v0.4.44.24 - copia di sicurezza della banca dati. Si puo' eseguire anche mentre il programma e' in funzione.
rem Guarda prima lo stato (--status): assente o vuota -> niente da copiare; danneggiata -> non copia (non sarebbe una copia buona).
cd /d "%~dp0"
SwissFm.Api.exe --status
set "ST=%errorlevel%"
if "%ST%"=="3" goto assente
if "%ST%"=="5" goto danneggiata
if not "%ST%"=="0" if not "%ST%"=="4" if not "%ST%"=="8" goto sconosciuto
if not exist "copie" mkdir "copie"
set "STAMP="
for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "STAMP=%%i"
if "%STAMP%"=="" set "STAMP=%RANDOM%%RANDOM%"
set "DEST=copie\swissfm-%STAMP%.sqlite"
SwissFm.Api.exe --backup "%DEST%"
if errorlevel 1 ( echo Copia non riuscita: il motivo e' scritto qui sopra. Nessuna copia parziale e' stata lasciata. & pause & exit /b 1 )
echo.
echo Copia salvata in %DEST%
echo Conservarne una anche fuori da questo computer (chiavetta, disco di rete).
echo Per ripristinare: chiudere il programma e copiare il file al posto di data\swissfm.sqlite.
pause
exit /b 0

:assente
echo Banca dati assente o vuota: niente da copiare.
pause
exit /b 1

:danneggiata
echo La banca dati data\swissfm.sqlite e' danneggiata: non la copio, perche' non sarebbe una copia di sicurezza buona.
echo Copiare al suo posto l'ultima copia di sicurezza, nella cartella copie.
pause
exit /b 1

:sconosciuto
echo.
echo Non e' stato possibile controllare la banca dati: il motivo e' scritto qui sopra, codice %ST%.
echo Il programma SwissFm.Api.exe deve stare in questa cartella.
pause
exit /b 1
