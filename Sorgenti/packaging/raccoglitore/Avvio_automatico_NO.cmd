@echo off
rem Raccoglitore dei sensori v0.4.44.24 - toglie l'avvio automatico messo da Avvio_automatico_SI.cmd.
rem Toglie il collegamento "Raccoglitore dei sensori" dalla cartella Esecuzione automatica dell'utente (shell:startup).
rem Non serve essere amministratore. Non ferma il programma se e' gia' acceso e non cancella i dati.
rem Non e' mai stato provato su Windows (vedere LEGGIMI.txt).
setlocal
powershell -NoProfile -Command "try { $d=[Environment]::GetFolderPath('Startup'); $l=Join-Path $d 'Raccoglitore dei sensori.lnk'; if (Test-Path -LiteralPath $l) { Remove-Item -LiteralPath $l -ErrorAction Stop; Write-Output 'TOLTO'; exit 0 } else { Write-Output 'ASSENTE'; exit 3 } } catch { Write-Output ('Errore: ' + $_.Exception.Message); exit 1 }"
set "ST=%errorlevel%"
echo.
if "%ST%"=="0" goto tolto
if "%ST%"=="3" goto assente
echo Il collegamento non si e' potuto togliere: le righe scritte sopra dicono perche'.
echo.
pause
exit /b 1

:tolto
echo Fatto. Il Raccoglitore dei sensori non partira' piu' da solo all'accesso a Windows.
echo Se e' acceso adesso, resta acceso fino a quando si chiude la sua finestra. I dati non sono stati toccati.
echo.
pause
exit /b 0

:assente
echo L'avvio automatico non era attivo: non c'era nessun collegamento da togliere.
echo.
pause
exit /b 0
