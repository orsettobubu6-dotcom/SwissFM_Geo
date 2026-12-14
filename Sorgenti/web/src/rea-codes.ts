/** Federal Register of Buildings and Dwellings (REA): code lists in Italian.
 *  Source: UST, «Catalogo delle caratteristiche», versione 4.1. The code ranges do not overlap,
 *  so one table serves every coded attribute. Codes stay visible next to the text: they are the official key. */
export const REA_LABELS:Readonly<Record<number,string>>={
  // GSTAT · stato dell'edificio
  1001:'In progetto',1002:'Autorizzato',1003:'In costruzione',1004:'Esistente',1005:'Non utilizzabile',1007:'Demolito',1008:'Non realizzato',
  // GKAT · categoria di edificio
  1010:'Abitazioni provvisorie',1020:'Edifici ad uso esclusivamente abitativo',
  1030:'Altri edifici abitativi (edifici abitativi con utilizzazione accessoria)',1040:'Edifici ad uso parzialmente abitativo',
  1060:'Edifici ad uso non abitativo',1080:'Costruzioni speciali',
  // GKLAS · classe di edificio
  1110:'Case unifamiliari',1121:'Edifici a due abitazioni',1122:'Edifici a tre e più abitazioni',1130:'Residenze per collettività',
  1211:'Alberghi',1212:'Altri edifici per abitazione di breve durata',1220:'Fabbricati per uffici',
  1230:'Fabbricati per il commercio all’ingrosso e al dettaglio',1231:'Ristoranti e bar in edifici non residenziali',
  1241:'Stazioni, terminal, centrali telefoniche',1242:'Fabbricati per garage',1251:'Fabbricati industriali',1252:'Serbatoi, silos e depositi',
  1261:'Edifici destinati ad attività ricreative o culturali',1262:'Musei e biblioteche',
  1263:'Edifici scolastici, universitari ed edifici di ricerca',1264:'Edifici per fini ospedalieri e di assistenza sociale',1265:'Sale sportive',
  1271:'Fabbricati rurali non residenziali',1272:'Edifici utilizzati come luoghi di culto e per attività religiose',
  1273:'Monumenti storici o protetti',1274:'Altri edifici, n.c.a.',1275:'Altri edifici che ospitano collettività',
  1276:'Edifici per la tenuta di animali',1277:'Edifici per le colture vegetali',1278:'Altri fabbricati rurali non residenziali',
  // GBAUP · epoca di costruzione
  8011:'Prima del 1919',8012:'Dal 1919 al 1945',8013:'Dal 1946 al 1960',8014:'Dal 1961 al 1970',8015:'Dal 1971 al 1980',
  8016:'Dal 1981 al 1985',8017:'Dal 1986 al 1990',8018:'Dal 1991 al 1995',8019:'Dal 1996 al 2000',8020:'Dal 2001 al 2005',
  8021:'Dal 2006 al 2010',8022:'Dal 2011 al 2015',8023:'Dal 2016',
  // GWAERZH · generatore di calore per il riscaldamento
  7400:'Senza generatore di calore',7410:'Pompa di calore per un solo edificio',7411:'Pompa di calore per più edifici',
  7420:'Impianto solare termico per un solo edificio',7421:'Impianto solare termico per più edifici',
  7430:'Caldaia (generica) per un solo edificio',7431:'Caldaia (generica) per più edifici',
  7432:'Caldaia standard per un solo edificio',7433:'Caldaia standard per più edifici',
  7434:'Caldaia a condensazione per un solo edificio',7435:'Caldaia a condensazione per più edifici',7436:'Stufa',
  7440:'Impianto di cogenerazione per un solo edificio',7441:'Impianto di cogenerazione per più edifici',
  7450:'Riscaldamento centrale elettrico per un solo edificio',7451:'Riscaldamento centrale elettrico per più edifici',
  7452:'Radiatori elettrici (compresi quelli a infrarossi)',
  7460:'Scambiatore di calore per teleriscaldamento per un solo edificio',7461:'Scambiatore di calore per teleriscaldamento per più edifici',7499:'Altro',
  // GENH / GENW · fonte di energia o di calore
  7500:'Nessuna',7501:'Aria',7510:'Geotermia (generica)',7511:'Sonda geotermica',7512:'Serpentina geotermica',
  7513:'Acqua (falda freatica, acque di superficie, acque residue)',7520:'Gas',7530:'Olio da riscaldamento',
  7540:'Legna (generica)',7541:'Legna (ceppi)',7542:'Legna (pellet)',7543:'Legna (cippato, trucioli)',
  7550:'Scarichi termici (nell’edificio)',7560:'Elettricità',7570:'Sole (termico)',
  7580:'Calore a distanza (generico)',7581:'Calore a distanza (alta temperatura)',7582:'Calore a distanza (bassa temperatura)',
  7598:'Indeterminata',7599:'Altro',
  // GWAERZW · generatore di calore per l'acqua calda
  7600:'Senza generatore di calore',7610:'Pompa di calore',7620:'Impianto solare termico',7630:'Caldaia (generica)',7632:'Caldaia standard',
  7634:'Caldaia a condensazione',7640:'Impianto di cogenerazione',7650:'Boiler centrale elettrico',7651:'Piccolo boiler',
  7660:'Scambiatore di calore per teleriscaldamento',7699:'Altro',
  // GWAERSCEH / GWAERSCEW · fonte d'informazione
  852:'Secondo la stima ufficiale',853:'Secondo l’assicurazione immobiliare',855:'Secondo il controllo degli impianti di riscaldamento',
  857:'Secondo il proprietario o gerente dell’edificio',858:'Secondo il Certificato energetico cantonale degli edifici (CECE)',
  859:'Altra fonte d’informazione',860:'Secondo il censimento 2000',864:'Secondo dati cantonali',865:'Secondo dati comunali',
  869:'Secondo la licenza di costruzione',870:'Secondo l’impresa di erogazione (gas, calore a distanza)',871:'Secondo Minergie'};

/** Short wording of the building categories, for legends and filters where space is tight. */
export const GKAT_SHORT:Readonly<Record<number,string>>={
  1010:'Abitazione provvisoria',1020:'Solo abitativo',1030:'Abitativo con uso accessorio',1040:'Parzialmente abitativo',
  1060:'Non abitativo',1080:'Costruzione speciale'};

const toCode=(code:number|string|null|undefined):number|null=>{
  if(code===null||code===undefined||code==='')return null;
  const n=Number(code);return Number.isInteger(n)?n:null;
};
/** Italian text of an REA code, or null when the code is not in the catalogue. */
export function reaText(code:number|string|null|undefined):string|null{
  const n=toCode(code);return n===null?null:REA_LABELS[n]??null;
}
/** Text with the code after it ("Gas · 7520"); an unknown code is shown as such, never guessed. */
export function reaWithCode(code:number|string|null|undefined,serverLabel?:string|null):string{
  const n=toCode(code);
  if(n===null)return 'Non disponibile';
  const textValue=serverLabel?.trim()||REA_LABELS[n];
  return textValue?`${textValue} · ${n}`:`Codice ${n} (non presente nel catalogo)`;
}
/** Building category for legends and filters: short wording when known. */
export function categoryShort(code:number|string|null|undefined):string{
  const n=toCode(code);
  if(n===null)return 'Senza categoria';
  return GKAT_SHORT[n]??REA_LABELS[n]??`Categoria ${n}`;
}
