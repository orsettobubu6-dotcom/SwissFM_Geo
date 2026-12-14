using System.Text;

namespace SwissFm.Collector.Impostazioni;

/// <summary>v0.4.38 (design 20.3) · The few file operations «Avvia con Windows» needs, behind a seam: the checks use a temporary folder on any system.</summary>
public interface IFileAvvio
{
    bool Esiste(string path);
    /// <summary>The bytes of the file, or null when it cannot be read.</summary>
    byte[]? Leggi(string path);
    void Scrivi(string path,byte[] content);
    void Cancella(string path);
}

/// <summary>v0.4.38 · The real files.</summary>
public sealed class FileAvvioVeri:IFileAvvio
{
    public bool Esiste(string path)=>File.Exists(path);
    public byte[]? Leggi(string path)
    {
        try{var f=new FileInfo(path);return f.Exists&&f.Length<=64*1024?File.ReadAllBytes(path):null;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return null;}
    }
    public void Scrivi(string path,byte[] content)=>File.WriteAllBytes(path,content);
    public void Cancella(string path)=>File.Delete(path);
}

/// <summary>v0.4.38 (design 20.3) · What the page is told about the automatic start: whether the switch exists here, whether it is on, and ONE sentence. Never a path.</summary>
public sealed record StatoAvvio(bool Disponibile,bool Attivo,string Frase);

/// <summary>
/// v0.4.38 (design 20.3) · «Avvia con Windows»: a switch in «Impostazioni» that turns the automatic start on and off without the two .cmd files of the package. On: a small file
/// «Raccoglitore dei sensori.cmd» (ASCII, CRLF) is written in the Startup folder of the user; it starts THIS executable, minimised, with --senza-browser, from its own folder. Off: that file
/// is deleted, and so is the shortcut «Raccoglitore dei sensori.lnk» that Avvio_automatico_SI.cmd creates in the same folder, so the state that is shown is true whichever way was used.
/// Nothing comes from the request but on/off: the folder, the names and the executable are decided here. The content of the file, the paths and the decision of the state are PURE
/// functions; the files are reached through <see cref="IFileAvvio"/>. Only on Windows; NEVER tried on Windows (see the docs).
/// </summary>
public sealed class AvvioAutomatico
{
    /// <summary>The file this program writes.</summary>
    public const string NomeFile="Raccoglitore dei sensori.cmd";
    /// <summary>The shortcut created by packaging/raccoglitore/Avvio_automatico_SI.cmd (same folder).</summary>
    public const string NomeCollegamento="Raccoglitore dei sensori.lnk";
    public const string FraseSoloWindows="L'avvio automatico dalla pagina c'è solo su Windows: su questo computer non è disponibile.";
    public const string FraseNonEseguibile="L'avvio automatico dalla pagina non è disponibile perché il programma non è stato avviato dal suo file SwissFm.Raccoglitore.exe.";
    public const string FrasePercorso="L'avvio automatico dalla pagina non è disponibile perché il nome della cartella del programma contiene lettere accentate o segni speciali. Spostare il programma in una cartella con un nome semplice, oppure usare il file «Avvio_automatico_SI.cmd».";
    public const string FraseCartella="Windows non ha indicato la cartella «Esecuzione automatica» di questo utente: l'avvio automatico dalla pagina non è disponibile. Si può usare il file «Avvio_automatico_SI.cmd».";
    public const string FraseAttivo="Attivo: il Raccoglitore parte da solo, ridotto a icona, quando questo utente accede a Windows.";
    public const string FraseAttivoCollegamento="Attivo: il Raccoglitore parte da solo quando questo utente accede a Windows (con il collegamento creato da «Avvio_automatico_SI.cmd»; il programma non può verificare quale cartella avvia).";
    public const string FraseAttivoAltro="Attivo, ma avvia un'altra copia del programma (la cartella è cambiata): spegnere e riaccendere per avviare questa.";
    public const string FraseNonAttivo="Non attivo: il Raccoglitore parte solo quando lo si avvia a mano.";
    public const string FraseNonServizio="Non è un servizio di Windows: parte quando l'utente accede, non a computer acceso senza accesso.";

    private readonly bool windows;
    private readonly string? startup,executable;
    private readonly IFileAvvio files;
    private readonly object gate=new();

    /// <summary>«startupFolder» and «processPath» are what the system says (Environment.GetFolderPath(Startup), Environment.ProcessPath): they never come from a request.</summary>
    public AvvioAutomatico(bool windows,string? startupFolder,string? processPath,IFileAvvio files)
    {
        this.windows=windows;startup=startupFolder;executable=processPath;this.files=files;
    }

    /// <summary>The one of this computer.</summary>
    public static AvvioAutomatico DiQuestoComputer()
    {
        bool win=OperatingSystem.IsWindows();
        return new AvvioAutomatico(win,win?Environment.GetFolderPath(Environment.SpecialFolder.Startup):null,Environment.ProcessPath,new FileAvvioVeri());
    }

    /// <summary>Pure: true when a path can be written in an ASCII .cmd file between quotes: printable ASCII only, no quote.</summary>
    public static bool PercorsoScrivibile(string path)=>path.Length>0&&path.All(ch=>ch is >=' ' and <='~' and not '"');

    /// <summary>Pure: the directory and the file name of a Windows path (the checks run on Linux too, where «\» is not a separator).</summary>
    public static (string Cartella,string Nome) Dividi(string path)
    {
        int cut=Math.Max(path.LastIndexOf('\\'),path.LastIndexOf('/'));
        return cut<0?("",path):(path[..cut],path[(cut+1)..]);
    }

    /// <summary>
    /// Pure: why the switch cannot be offered (null: it can). Not Windows; no executable known, or the program was started by «dotnet» and not by its own executable; a path that cannot
    /// be written safely in an ASCII .cmd file; no Startup folder.
    /// </summary>
    public static string? NonDisponibile(bool windows,string? startupFolder,string? processPath)
    {
        if(!windows)return FraseSoloWindows;
        if(string.IsNullOrWhiteSpace(processPath))return FraseNonEseguibile;
        var (folder,name)=Dividi(processPath);
        if(folder.Length==0||name.ToLowerInvariant() is "dotnet.exe" or "dotnet")return FraseNonEseguibile;
        if(!PercorsoScrivibile(processPath))return FrasePercorso;
        if(string.IsNullOrWhiteSpace(startupFolder))return FraseCartella;
        return null;
    }

    /// <summary>
    /// Pure: the text of the file, ASCII with CRLF. Four lines: no echo, a remark, «cd /d» to the folder of the program, «start» of the executable, minimised, with --senza-browser.
    /// The paths are between quotes and every «%» is doubled (a single one would be read as a variable in a .cmd file). The caller checks <see cref="PercorsoScrivibile"/> first.
    /// </summary>
    public static string Contenuto(string processPath)
    {
        if(!PercorsoScrivibile(processPath))throw new ArgumentException("The path cannot be written in an ASCII .cmd file.",nameof(processPath));
        var (folder,_)=Dividi(processPath);
        static string Q(string p)=>"\""+p.Replace("%","%%",StringComparison.Ordinal)+"\"";
        return "@echo off\r\n"
            +"rem Raccoglitore dei sensori - avvio automatico, scritto dalla pagina del programma (Impostazioni). Si toglie dalla pagina o cancellando questo file.\r\n"
            +"cd /d "+Q(folder)+"\r\n"
            +"start \"Raccoglitore dei sensori\" /min "+Q(processPath)+" --senza-browser\r\n";
    }

    /// <summary>Pure: the two files looked at in the Startup folder: the one this program writes and the shortcut of Avvio_automatico_SI.cmd. The separator is the one of the folder given.</summary>
    public static (string File,string Collegamento) Percorsi(string startupFolder)
    {
        char sep=startupFolder.Contains('\\')?'\\':Path.DirectorySeparatorChar;
        string dir=startupFolder.TrimEnd('\\','/');
        return (dir+sep+NomeFile,dir+sep+NomeCollegamento);
    }

    /// <summary>Pure: the state from what is in the Startup folder: «fileUguale» says whether the .cmd file is exactly what this program would write now.</summary>
    public static StatoAvvio Decidi(bool fileEsiste,bool fileUguale,bool collegamentoEsiste)
    {
        if(fileEsiste)return new StatoAvvio(true,true,fileUguale?FraseAttivo:FraseAttivoAltro);
        if(collegamentoEsiste)return new StatoAvvio(true,true,FraseAttivoCollegamento);
        return new StatoAvvio(true,false,FraseNonAttivo);
    }

    /// <summary>The state of this moment, read from the disk.</summary>
    public StatoAvvio Stato()
    {
        string? no=NonDisponibile(windows,startup,executable);
        if(no is not null)return new StatoAvvio(false,false,no);
        lock(gate)return Leggi();
    }

    private StatoAvvio Leggi()
    {
        var (file,link)=Percorsi(startup!);
        try
        {
            bool has=files.Esiste(file);
            bool same=has&&files.Leggi(file) is byte[] b&&b.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(Contenuto(executable!)));
            return Decidi(has,same,files.Esiste(link));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new StatoAvvio(true,false,"La cartella «Esecuzione automatica» non si lascia leggere: non si sa se l'avvio automatico è attivo.");
        }
    }

    /// <summary>
    /// Turns the automatic start on or off. On: writes the file (nothing when the shortcut of Avvio_automatico_SI.cmd is already there: it would be a second start). Off: deletes the file
    /// AND the shortcut, only those two names, only in the Startup folder. «Riuscita» false: nothing or not everything was done, «Frase» says why and what to do; the state is read again
    /// from the disk either way.
    /// </summary>
    public (bool Riuscita,StatoAvvio Stato,string? Frase) Imposta(bool on)
    {
        string? no=NonDisponibile(windows,startup,executable);
        if(no is not null)return (false,new StatoAvvio(false,false,no),no);
        lock(gate)
        {
            var (file,link)=Percorsi(startup!);
            try
            {
                if(on)
                {
                    var now=Leggi();
                    if(!(now.Attivo&&now.Frase is FraseAttivo or FraseAttivoCollegamento))files.Scrivi(file,Encoding.ASCII.GetBytes(Contenuto(executable!)));
                }
                else
                {
                    if(files.Esiste(file))files.Cancella(file);
                    if(files.Esiste(link))files.Cancella(link);
                }
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
            {
                string why=on
                    ?"L'avvio automatico non si è potuto attivare: Windows non lascia scrivere nella cartella «Esecuzione automatica» (permessi, oppure un programma di protezione). Si può usare il file «Avvio_automatico_SI.cmd»."
                    :"L'avvio automatico non si è potuto togliere del tutto: Windows non lascia cancellare dalla cartella «Esecuzione automatica». Si può usare il file «Avvio_automatico_NO.cmd».";
                return (false,Leggi(),why);
            }
            var after=Leggi();
            if(after.Attivo!=on)return (false,after,on?"L'avvio automatico non risulta attivo dopo la scrittura: riprovare, oppure usare il file «Avvio_automatico_SI.cmd».":"L'avvio automatico risulta ancora attivo: riprovare, oppure usare il file «Avvio_automatico_NO.cmd».");
            return (true,after,null);
        }
    }
}
