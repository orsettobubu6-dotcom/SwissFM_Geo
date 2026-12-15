Target amd64-unicode
Unicode true
ManifestSupportedOS all
RequestExecutionLevel user
SetCompressor /SOLID lzma
SetCompressorDictSize 64
CRCCheck force
SetDatablockOptimize on
SetOverwrite off
!include "MUI2.nsh"
!include "LogicLib.nsh"
Name "SwissFM Geo 0.4.44.24 DEV"
Caption "SwissFM Geo · Windows x64"
BrandingText "SwissFM Geo   ·   0.4.44.24 DEV   ·   R0 REV11"
OutFile "SwissFM_Geo_0.4.44.24_DEV_R0_REV11_Windows_x64.exe"
InstallDir "$PROFILE\SwissFM-Geo-0.4.44.24-DEV-R0-REV11"
VIProductVersion "0.4.44.24"
VIFileVersion "0.4.44.24"
VIAddVersionKey "FileDescription" "SwissFM Geo e Raccoglitore · Pacchetto portatile Windows x64"
VIAddVersionKey "FileVersion" "0.4.44.24"
VIAddVersionKey "ProductName" "SwissFM Geo"
VIAddVersionKey "ProductVersion" "0.4.44.24 DEV R0 REV11"
VIAddVersionKey "LegalCopyright" "SwissFM Geo · Edizione di collaudo"
ShowInstDetails nevershow
!define MUI_ICON "${NSISDIR}\Contrib\Graphics\Icons\modern-install-blue.ico"
!define MUI_ABORTWARNING
!define MUI_WELCOMEPAGE_TITLE "SwissFM Geo e Raccoglitore"
!define MUI_WELCOMEPAGE_TEXT "Versione di collaudo per Windows x64, con .NET 10 incluso.$\r$\n$\r$\nLa procedura estrae i programmi e l'interfaccia web in una cartella nuova. Non servono privilegi di amministratore.$\r$\n$\r$\nUsa solo dati di prova. Il GeoPackage del Ticino non è incluso. Il collaudo su Windows è ancora aperto.$\r$\n$\r$\nPremi Avanti per scegliere la cartella."
!define MUI_WELCOMEPAGE_TITLE_3LINES
!insertmacro MUI_PAGE_WELCOME
!define MUI_DIRECTORYPAGE_TEXT_TOP "Scegli una cartella locale nuova in cui puoi scrivere. Conserva i dati di eventuali versioni precedenti separatamente. Per l'uso quotidiano apri la cartella estratta."
!define MUI_DIRECTORYPAGE_TEXT_DESTINATION "Cartella di SwissFM Geo"
!define MUI_PAGE_CUSTOMFUNCTION_LEAVE ControllaCartella
!define MUI_PAGE_HEADER_TEXT "Estrai SwissFM Geo"
!define MUI_PAGE_HEADER_SUBTEXT "Scegli dove salvare i programmi e i dati di prova."
!define MUI_DIRECTORYPAGE_TEXT_VERIFY "Controllo della cartella"
!insertmacro MUI_PAGE_DIRECTORY
!define MUI_PAGE_HEADER_TEXT "Estrazione dei programmi"
!define MUI_PAGE_HEADER_SUBTEXT "Attendi il completamento della copia."
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Pacchetto estratto"
!define MUI_FINISHPAGE_TEXT "Per iniziare apri 1_Primo_avvio.cmd e crea l'utente amministratore.$\r$\n$\r$\nPoi apri 2_Avvia_SwissFM.cmd per avviare SwissFM Geo nel browser.$\r$\n$\r$\nIl programma per i sensori si trova nella cartella Raccoglitore. Le istruzioni sono in 0_INIZIA_QUI.txt."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "Apri la cartella di SwissFM Geo"
!define MUI_FINISHPAGE_RUN_FUNCTION ApriCartella
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_LANGUAGE "Italian"
InstallButtonText "Estrai"

Function ControllaCartella
  IfFileExists "$INSTDIR\*.*" esiste
  IfFileExists "$INSTDIR" esiste
  Return
  esiste:
  MessageBox MB_ICONEXCLAMATION|MB_OK "La cartella esiste già. Scegli un nuovo nome per mantenere separati gli archivi." /SD IDOK
  Abort
FunctionEnd

Function ApriCartella
  ExecShell "open" "$INSTDIR"
FunctionEnd

Section "SwissFM Geo e Raccoglitore"
  Call ControllaCartella
  ClearErrors
  SetOutPath "$INSTDIR"
  IfErrors errore
  File /r "contenuto\*"
  IfErrors errore
  IfFileExists "$INSTDIR\SwissFm.Api.exe" +2
  Goto errore
  IfFileExists "$INSTDIR\Raccoglitore\SwissFm.Raccoglitore.exe" +2
  Goto errore
  IfFileExists "$INSTDIR\web\dist\index.html" +2
  Goto errore
  IfFileExists "$INSTDIR\SHA256.txt" fine
  errore:
  MessageBox MB_ICONSTOP|MB_OK "Estrazione incompleta. Verifica lo spazio disponibile e scegli una nuova cartella con accesso in scrittura." /SD IDOK
  SetErrorLevel 1
  Abort
  fine:
SectionEnd
