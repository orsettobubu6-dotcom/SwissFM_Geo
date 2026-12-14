@echo off
rem Raccoglitore dei sensori v0.4.44.24 - fa partire il programma da solo quando questo utente accede a Windows.
rem Mette un collegamento "Raccoglitore dei sensori" nella cartella Esecuzione automatica dell'utente
rem (shell:startup). Non serve essere amministratore e non installa nessun servizio.
rem Non e' mai stato provato su Windows (vedere LEGGIMI.txt).
setlocal
cd /d "%~dp0"
if not exist "SwissFm.Raccoglitore.exe" goto manca
set "CARTELLA=%~dp0"
powershell -NoProfile -Command "try { $d=[Environment]::GetFolderPath('Startup'); $l=Join-Path $d 'Raccoglitore dei sensori.lnk'; $s=(New-Object -ComObject WScript.Shell).CreateShortcut($l); $s.TargetPath=Join-Path $env:CARTELLA 'SwissFm.Raccoglitore.exe'; $s.Arguments='--senza-browser'; $s.WorkingDirectory=$env:CARTELLA; $s.WindowStyle=7; $s.Description='Raccoglitore dei sensori'; $s.Save(); Write-Output ('Collegamento scritto in: ' + $l); exit 0 } catch { Write-Output ('Errore: ' + $_.Exception.Message); exit 1 }"
if errorlevel 1 goto errore
echo.
echo Fatto. Il Raccoglitore dei sensori partira' da solo, ridotto a icona, la prossima volta che questo utente accede a Windows.
echo Non e' un servizio di Windows: parte all'accesso dell'utente, non a computer acceso senza accesso.
echo Per far partire il programma adesso, fare doppio clic su Avvia_Raccoglitore.cmd.
echo Per togliere l'avvio automatico: Avvio_automatico_NO.cmd.
echo.
pause
exit /b 0

:manca
echo.
echo Non trovo SwissFm.Raccoglitore.exe in questa cartella. Questo file va lasciato accanto al programma.
echo.
pause
exit /b 2

:errore
echo.
echo Il collegamento non si e' potuto scrivere: le righe scritte sopra dicono perche'.
echo.
pause
exit /b 1
