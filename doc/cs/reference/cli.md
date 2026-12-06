# Příkazová řádka (CLI)

Program `characterstudio.exe` zpřístupňuje část funkcí CharacterStudia na příkazové řádce a ve skriptech: prohlíží
a dekompiluje soubory ACS, kompiluje a ověřuje projekty postaviček, exportuje snímky, kontroluje skripty a sestavuje,
kontroluje a rozbaluje balíčky. Tato kapitola popisuje všech 19 příkazů a společná pravidla. Instalaci a praktický
postup krok za krokem najdete v [9. návodu](../09-cli-tutorial.md).

Popis odpovídá verzi 1.0.0 (`characterstudio --version`). Cesty v ukázkách jsou relativní k pracovní složce
`D:\Tutorial`; výstupy jsou zkrácené (`…`).

## Spuštění a nápověda

```
characterstudio <příkaz> <vstup> [volby]
characterstudio <příkaz> --help
characterstudio help <příkaz>
characterstudio --help
characterstudio --version
```

- `--help` (nebo `-h`) vypíše nápovědu na standardní výstup a skončí s kódem 0. U příkazu funguje kdekoli za názvem
  příkazu, i když je zbytek řádku chybný: `characterstudio pack-create work --out x.charpack --help` jen ukáže nápovědu.
- `--version` vypíše jen číslo verze, například `1.0.0`.
- Spuštění bez argumentů nebo s neznámým příkazem je chyba použití (kód 64): na chybový výstup se vypíše chybový JSON
  a seznam příkazů.

## Pravidla příkazové řádky

Pravidla jsou stejná pro všechny příkazy. Až na výjimky uvedené u jednotlivých příkazů se kontrolují dřív, než příkaz
otevře jakýkoli soubor:

- Každý příkaz má právě jeden vstup (soubor nebo složku), zadaný bez názvu volby.
- Volby mohou být v libovolném pořadí za názvem příkazu, před vstupem i za ním.
- `--` ukončí volby: každý další argument je vstup, i když začíná pomlčkou.
- Chybou použití (kód 64, chybový kód `usage`) je: neznámá volba (i překlep, například `--colums`), volba jiného
  příkazu, chybějící povinná volba, chybějící hodnota volby, hodnota začínající `--`, opakovaná volba (kromě
  opakovatelné `--interface`), neplatná hodnota (`--columns 0`, `--level full`, `--shape 3`), chybějící vstup
  a nadbytečný argument.
- Výstupní soubor se špatnou příponou je také chyba použití: `--out` u `compile-project` musí končit `.acs`,
  u exportů PNG `.png` a u `pack-create` `.charpack`.

> **PowerShell:** Argument, který začíná pomlčkou, dejte do uvozovek a před něj `'--'`:
> `characterstudio script-validate '--' '-test.charscript'`. Bez uvozovek ho PowerShell rozdělí na dva argumenty.

## Standardní a chybový výstup

| Kanál | Co obsahuje |
| --- | --- |
| standardní výstup (stdout) | výsledek: dokument JSON, text nebo jeden souhrnný řádek; u kódů 2 a 3 zpráva o problému |
| chybový výstup (stderr) | u kódů 1, 64 a 130 jeden objekt JSON `{"error": <kód>, "message": <text>}`; při kódu 64 za ním následuje řádek `Usage: …` a odkaz na nápovědu |

Při kódu 1 a 130 je standardní výstup prázdný a chybový výstup obsahuje jen objekt JSON, takže ho lze přímo
zpracovat. Výjimkou je varování o nečitelném seznamu chráněných složek (viz [Chráněné složky](#chráněné-složky-odkazy-a-vstupy)),
které se vypíše jako první řádek chybového výstupu před čímkoli jiným.

```
PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaProject
{
  "error": "output-exists",
  "message": "The output exists: D:\\Tutorial\\PandaProject. This command never replaces existing files or folders; choose a new path."
}
```

Kódování výstupu se liší podle skupiny příkazů:

- Příkazy `script-*` a `pack-*` píšou text i JSON v UTF-8 bez escapování, takže čeština zůstává čitelná.
- Příkazy pro ACS a projekty píšou JSON jen se znaky ASCII; ostatní znaky jsou zapsané jako `\uXXXX` (například
  `\u0022` místo uvozovek ve zprávě). Po načtení parserem JSON je text správný.
- Chybový JSON je vždy jen ASCII.
- Otisky SHA-256 píšou příkazy pro ACS a projekty velkými písmeny, příkazy pro balíčky malými. Při porovnávání proto
  nerozlišujte velikost písmen.

Při zachytávání výstupu v PowerShellu nastavte předem `[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)`,
jinak se český text z příkazů `script-*` a `pack-*` může načíst ve špatném kódování.

## Návratové kódy

| Kód | Význam | Kde je zpráva |
| --- | --- | --- |
| 0 | úspěch: hotovo, platné, shodné | stdout |
| 1 | provozní chyba: vstup nelze přečíst, výstup už existuje nebo je v chráněné složce, chyba čtení ACS, chyba disku | stderr (JSON), stdout je prázdný |
| 2 | neplatný obsah nebo neúspěšné ověření: neplatný skript nebo balíček, rozdíl při ověření, `scan` s neúspěšnými soubory, zdroj změněný během `export-frames` | stdout (zpráva nebo dokument JSON) |
| 3 | poškozený soubor ACS 1.5 by se importoval jen částečně (`decompile`, `export-acd`); nic se nezapsalo, zopakujte příkaz s `--allow-partial` | stdout (JSON) |
| 64 | chyba použití (chybně zadaný příkaz) | stderr (JSON + nápověda) |
| 130 | zrušeno klávesami Ctrl+C; rozpracovaný výstup se odstranil a nic se nezveřejnilo | stderr (JSON) |

## Chybové kódy

Člen `error` chybového JSON má jednu z těchto stálých hodnot:

| Kód | Kdy |
| --- | --- |
| `usage` | chybně zadaný příkaz (kód 64) |
| `not-found` | vstup neexistuje, je to složka místo souboru (nebo naopak), animace se zadaným názvem neexistuje (názvy rozlišují velikost písmen), snímek neexistuje, balíček nemá zadaný skript nebo nemá žádný skript, ve složce chybí `characterpack.json` |
| `access-denied` | systém odepřel přístup k souboru |
| `output-exists` | výstup už existuje a příkaz ho nesmí nebo bez `--overwrite` nemůže nahradit; nebo má výstup jméno existující složky (souboru) |
| `destination-not-empty` | cílová složka `export-frames` (bez `--overwrite`) nebo `pack-extract` není prázdná |
| `protected-directory` | výstup by ležel v chráněné složce |
| `invalid-destination` | výstup vede přes symbolický odkaz nebo spojení adresářů, je to vstupní soubor, leží uvnitř vstupní složky nebo by přepsal vstup |
| `invalid-argument` | neplatná hodnota zjištěná až při zpracování |
| `invalid-json` | neplatný soubor JSON (například projekt) |
| `not-supported` | operace pro daný vstup není možná, například snímek bez překrytí úst pro zadaný tvar nebo kotvy úst u souboru ACS 1.5 |
| `io-error` | chyba čtení nebo zápisu |
| `cancelled` | zrušeno (kód 130) |
| `internal-error` | neočekávaná chyba programu |

Chyby čtení souboru ACS mají vlastní kód čtečky ACS, například `signature` (soubor není ACS) nebo `animation-limit`.
Kód je vždy krátký stálý řetězec, nezávislý na textu zprávy.

## Výstupy JSON

Každá skupina příkazů má vlastní konvenci. Nepředpokládejte, že všechny příkazy přijímají stejnou volbu `--json`.

Příkazy pro ACS a projekty (`inspect`, `export-mouth`, `verify-compiled`, `compile-project`, `decompile`,
`export-acd`, `project-inspect`, `verify-project`, `mouth-anchors`) píšou JSON vždy a volbu `--json` nemají (je to
chyba použití). Výčtové hodnoty jsou čísla. Příkazy `scan`, `export-frames`, `export-sprite-sheet`
a `project-export-sprite-sheet` píšou na standardní výstup jen jeden souhrnný řádek; podrobnosti `scan`
a `export-frames` zapisují do souboru JSON.

Příkazy `script-*` a `pack-*` píšou bez volby text a s přepínačem `--json` jeden dokument JSON. Dokument má vždy
členy `schemaVersion` (hodnota 1) a `command` (název příkazu). Členy se nikdy nevynechávají: chybějící hodnota je
`null`, takže sada klíčů je stálá. Názvy členů jsou camelCase, výčtové hodnoty kebab-case (`valid-unchecked`,
`deep`).

Zvláštní případy:

- `scan --json <report.json>`: u příkazu `scan` není `--json` přepínač, ale cesta k souboru se zprávou. Stejnou volbu
  lze napsat i jako `--out <report.json>`; obě najednou jsou chyba použití. Zpráva má `schemaVersion` 2.
- `export-frames` zapisuje `frames.json` se `schemaVersion` 1.
- `project-inspect` vypisuje `schemaVersion` formátu projektu (`agentstudio.project.json`), ne verzi výstupu.
  Ostatní JSON příkazů pro ACS a projekty `schemaVersion` nemají.

## Výstupní soubory a přepisování

Žádný příkaz nepřepíše existující výstup bez výslovného souhlasu a žádný nezapisuje do svého vstupu.

| Příkaz | Výstup | Existující výstup |
| --- | --- | --- |
| `export-sprite-sheet`, `project-export-sprite-sheet`, `export-mouth` | soubor PNG | nahradí jen s `--overwrite` |
| `scan` | soubor JSON se zprávou | nahradí jen s `--overwrite` |
| `pack-create` | soubor `.charpack` | nahradí jen s `--overwrite`, a to až po úspěšném sestavení a kontrole |
| `export-frames` | složka se snímky | nová nebo prázdná složka; do neprázdné jen s `--overwrite` (viz [export-frames](#export-frames)) |
| `compile-project` | nový soubor `.acs` | nikdy nenahradí, volbu `--overwrite` nemá |
| `decompile`, `export-acd` | nová složka | nikdy nenahradí, volbu `--overwrite` nemá |
| `pack-extract` | nová nebo prázdná složka | do neprázdné složky nikdy nezapíše |

Soubory se zapisují nejdřív do dočasného souboru `.characterstudio-<id>.tmp` ve stejné složce a na místo se přesunou
až hotové. Složky se připraví v sousední pomocné složce `.characterstudio-staging-<id>` a zveřejní se až celé. Když
příkaz selže nebo ho zrušíte, dočasný soubor i pomocná složka zmizí a dřívější výstup zůstane beze změny. Chybějící
nadřazené složky výstupu se vytvoří.

## Chráněné složky, odkazy a vstupy

Do chráněné složky ani jejích podsložek žádný příkaz nic nezapíše (chyba `protected-directory`, kód 1). Číst z ní
lze. Chráněné jsou:

- složky z proměnné prostředí `AGENTSTUDIO_PROTECTED_ROOTS` (více složek oddělte středníkem),
- složka z proměnné prostředí `AGENTSTUDIO_CORPUS`,
- složky ze seznamu, který upravíte v aplikaci v nabídce ☰ › **Settings…** a který je uložený
  v `%LOCALAPPDATA%\CharacterStudio\protected-directories.json`.

Bez nastavení není chráněná žádná složka. Příkazová řádka načte seznam při každém spuštění. Když soubor se seznamem nelze přečíst,
vypíše na chybový výstup řádek `Warning: … Only folders from environment variables are protected.` a pokračuje jen
s ochranou z proměnných prostředí; návratový kód se tím nemění. Podrobnosti o nastavení jsou v kapitole
[Soubory a nastavení](files-and-settings.md#chráněné-složky).

Proměnnou prostředí lze nastavit jen pro jeden proces (jedno okno PowerShellu nebo jeden automatický běh); ukázku
najdete v [9. návodu](../09-cli-tutorial.md#9-chráněné-složky).

Další pravidla platí pro všechny výstupy:

- Cesta k výstupu nesmí vést přes symbolický odkaz ani spojení adresářů (junction) – ani přes žádnou nadřazenou
  složku. Takový výstup skončí chybou `invalid-destination`, protože odkaz by mohl vést do chráněné složky.
  `pack-create` stejně odmítne vstupní soubory, které leží za odkazem (diagnostika `symlink`).
- Výstup nesmí být vstupní soubor a nesmí ležet uvnitř vstupní složky (projektu u `compile-project`,
  `project-export-sprite-sheet` a `export-acd`, skenované složky u `scan`).

## Přehled příkazů

| Příkaz | K čemu slouží | Zapisuje |
| --- | --- | --- |
| [`inspect`](#inspect) | obsah souboru ACS jako JSON | nic |
| [`scan`](#scan) | kontrola všech souborů ACS ve složce | zprávu JSON |
| [`export-frames`](#export-frames) | snímky jedné animace jako PNG | složku |
| [`export-sprite-sheet`](#export-sprite-sheet) | animace jako jeden sprite sheet | PNG |
| [`export-mouth`](#export-mouth) | snímek s překrytím úst | PNG |
| [`verify-compiled`](#verify-compiled) | porovnání projektu se zkompilovaným ACS | nic |
| [`compile-project`](#compile-project) | kompilace projektu do nového ACS | ACS |
| [`decompile`](#decompile) | dekompilace ACS do nového projektu | složku |
| [`export-acd`](#export-acd) | zdroje pro Microsoft Agent Character Editor | složku |
| [`project-inspect`](#project-inspect) | souhrn projektu postavičky | nic |
| [`project-export-sprite-sheet`](#project-export-sprite-sheet) | sprite sheet z projektu bez kompilace | PNG |
| [`verify-project`](#verify-project) | porovnání ACS s projektem | nic |
| [`mouth-anchors`](#mouth-anchors) | diagnostika kotev úst | nic |
| [`script-validate`](#script-validate) | kontrola skriptu | nic |
| [`script-inspect`](#script-inspect) | statický popis skriptu | nic |
| [`pack-create`](#pack-create) | sestavení balíčku | `.charpack` |
| [`pack-inspect`](#pack-inspect) | obsah balíčku | nic |
| [`pack-validate`](#pack-validate) | kontrola balíčku | nic |
| [`pack-extract`](#pack-extract) | rozbalení balíčku | složku |

Příkazy pro ACS (`inspect`, `scan`, `decompile`, `export-acd`, `export-frames`, `export-sprite-sheet`,
`export-mouth`, `verify-project`) poznají i starší soubory ACS 1.5 podle jejich podpisu.

## Příkazy pro soubory ACS a projekty

### `inspect`

Vypíše obsah souboru ACS jako JSON. Nic nezapisuje.

```
characterstudio inspect <file.acs>
```

- Výstup: u ACS 2.x model ze čtečky ACS – hlavička (`major`, `minor`, `id`, `width`, `height`,
  `transparentIndex`), lokalizované názvy (`names`), paleta, stavy (`states`), animace se snímky, umístění obrázků
  a zvuků a varování (`warnings`). U ACS 1.5 objekt s `"format": "acs15"`, verzí, popisem kontejneru, hlavičkou,
  příznakem `isPartial`, seznamem nedostupných (poškozených) animací `unavailable`, nálezy `findings`, konvencemi
  `conventions` a převedenou postavičkou `character`.
- Návratové kódy: 0, 1 (soubor nelze přečíst nebo to není ACS; kód čtečky, například `signature`), 64.

```
PS D:\Tutorial> characterstudio inspect Panda.acs | ConvertFrom-Json | Select-Object major, minor, width, height, transparentIndex

major            : 2
minor            : 1
width            : 512
height           : 512
transparentIndex : 0
```

### `scan`

Zkontroluje všechny soubory `*.acs` ve složce a zapíše zprávu JSON. Obrázky a zvuky nedekóduje; hodí se k rychlé
kontrole větší sbírky postaviček.

```
characterstudio scan <directory> --json <report.json> [--recursive] [--overwrite]
characterstudio scan <directory> --out <report.json> [--recursive] [--overwrite]
```

- Volby: `--json` nebo `--out` – cesta ke zprávě (povinná, jen jednou); `--recursive` – i podsložky;
  `--overwrite` – nahradí existující zprávu.
- Výstup: na stdout jeden řádek `total=N parsed=N unsupported=N failed=N`. Zpráva má `schemaVersion` 2, součty
  `total`, `parsed`, `unsupported`, `failed` a pole `files`, pro každý soubor: `path` (relativní), `size`, `sha256`,
  `signature`, `candidateVersion`, `major`, `minor`, `outcome` (`parsed`, `unsupported` nebo `failed`), `reason`
  (u chyby ve tvaru `<kód>: <zpráva>`), `warnings` (u ACS 1.5 i poškozené animace), `animationCount`, `frameCount`,
  `scope` a `parsed`.
- Návratové kódy: 0 (vše přečteno nebo nepodporovaná verze), 2 (aspoň jeden soubor selhal; zpráva je zapsaná),
  1 (`output-exists`, `protected-directory`, `invalid-destination`, `not-found`), 64, 130.
- Přepisování: zpráva nesmí ležet ve skenované složce ani jejích podsložkách; existující zprávu nahradí jen
  s `--overwrite`.

```
PS D:\Tutorial> characterstudio scan . --recursive --out ..\Reports\scan.json
total=7 parsed=7 unsupported=0 failed=0
```

### `export-frames`

Vykreslí každý snímek jedné animace do samostatného PNG a připojí náhledový list a popis `frames.json`. Hodí se ke
kontrole animace v jiném programu nebo k porovnání dvou verzí.

```
characterstudio export-frames <file.acs> --animation <name> --out <directory> [--overwrite]
```

- Volby: `--animation` – název animace (rozlišuje velikost písmen); `--out` – cílová složka; `--overwrite` – viz
  níže.
- Výstup: soubory `frame-0000.png`, `frame-0001.png`, …, `contact-sheet.png` (až 12 rovnoměrně vybraných snímků
  ve čtyřech sloupcích) a `frames.json` (`schemaVersion` 1: `source`, `sourceSha256Before`, `sourceSha256After`,
  `sourceUnchanged`, `animation`, `scope`, `warnings` a `frames` s `index`, `filename`, `durationMs`, `width`,
  `height`, `sha256` pixelů RGBA, počtem neprůhledných pixelů `opaque` a ohraničením `bounds`). Na stdout jeden řádek
  `Exported N frames of <name>; source unchanged=True; <složka>`. Snímky jsou náhled s průhledností podle barevného
  klíče; větve snímků, návraty, zvuky ani překrytí úst se nepoužijí.
- Návratové kódy: 0; 2 (export proběhl, ale zdrojový soubor se během něj změnil – `sourceUnchanged` je `false`);
  1 (`not-found`, `output-exists`, `destination-not-empty`, `protected-directory`, `invalid-destination`, kódy
  čtečky ACS); 64; 130 (nic se nezveřejnilo).

Pravidla pro cílovou složku:

1. Nová složka nebo existující prázdná složka se použije přímo.
2. Do neprázdné složky příkaz bez `--overwrite` nezapíše (`destination-not-empty`).
3. S `--overwrite` nahradí jen soubory, které sám zapisuje: `frame-NNNN.png` (čtyři a více číslic), `contact-sheet.png`
   a `frames.json`. Soubory `frame-NNNN.png`, které zbyly z delšího dřívějšího exportu, smaže. Všechny ostatní soubory
   a podsložky ponechá; nic nemaže rekurzivně.
4. Soubor, jehož název odpovídá vzoru `frame-NNNN.png`, považuje příkaz za svůj, i když jste ho vytvořili vy. Ostatní
   soubory příkaz nemění ani nemaže; nepotřebné odstraňte sami.
5. Podsložka s názvem výstupního souboru nebo vstupní soubor uložený v cílové složce pod takovým názvem vedou
   k chybě `invalid-destination`.
6. Snímky se připraví v pomocné složce vedle cílové a zveřejní se až po dokončení; `frames.json` se zapíše jako
   poslední. Složka, ve které je `frames.json`, je proto vždy úplná.

```
PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Idle --out frames\idle
Exported 25 frames of Idle; source unchanged=True; D:\Tutorial\frames\idle
```

### `export-sprite-sheet`

Složí všechny snímky jedné animace do jednoho obrázku PNG (sprite sheet).

```
characterstudio export-sprite-sheet <file.acs> --animation <name> --out <file.png> [--columns <1-1024>] [--overwrite]
```

- Volby: `--animation` (rozlišuje velikost písmen); `--out` (musí končit `.png`); `--columns` – počet snímků
  v řádku, celé číslo 1–1024, výchozí 6; `--overwrite`.
- Výstup: na stdout `Exported N frames of <name>: ŠxV; <soubor>`.
- Návratové kódy: 0, 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`, kódy čtečky
  ACS), 64.
- Přepisování: existující PNG nahradí jen s `--overwrite`, přes dočasný soubor.

```
PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 8
Exported 33 frames of Wave: 4096x2560; D:\Tutorial\wave-sheet.png
```

### `export-mouth`

Vykreslí jeden snímek s překrytím úst pro zadaný tvar úst.

```
characterstudio export-mouth <file.acs> --animation <name> --frame <index> --shape <shape> --out <file.png> [--overwrite]
```

- Volby: `--animation`; `--frame` – index snímku od 0; `--shape` – `Closed`, `Wide1`, `Wide2`, `Wide3`, `Wide4`,
  `Medium` nebo `Narrow` (velikost písmen nerozhoduje, čísla se nepřijímají); `--out` (`.png`); `--overwrite`.
- Výstup: JSON `{animation, frame, shape, output, warnings}`.
- Návratové kódy: 0; 1 (`not-found` pro neznámou animaci nebo snímek, `not-supported`, když snímek nemá pro tvar
  právě jedno vykreslitelné překrytí, `output-exists`, `protected-directory`, `invalid-destination`, kódy čtečky
  ACS); 64.
- Přepisování: jako `export-sprite-sheet`. Soubory ACS 1.5 překrytí úst neukládají.

Ukázková `Panda.acs` překrytí úst nemá, takže příkaz s ní skončí chybou `not-supported`. Postavička
`Panda-talk.acs` z [6. návodu](../06-character-behavior-tutorial.md) má překrytí úst v animaci `Speak`:

```
PS D:\Tutorial> characterstudio export-mouth Panda-talk.acs --animation Speak --frame 0 --shape Wide2 --out speak-wide2.png
{
  "animation": "Speak",
  "frame": 0,
  "shape": "Wide2",
  "output": "D:\\Tutorial\\speak-wide2.png",
  "warnings": [
    "Auxiliary image regions/masks are not applied; preview uses palette color-key transparency only (fidelity unverified)."
  ]
}
```

### `verify-compiled`

Porovná zkompilovaný soubor ACS s projektem, ze kterého vznikl, a volitelně i s projektem, který byl z tohoto ACS znovu
načten. Nic nezapisuje.

```
characterstudio verify-compiled <project-directory> --acs <file.acs> [--reloaded-project <directory>]
```

- Výstup: JSON `{acs, reloadedProject}`. Každá část má `equal`, `differenceCount` a `differences` (seznam
  `{path, detail}`, například `character.animations[0].frames[0].durationTicks`) a počty porovnaných položek;
  `reloadedProject` je `null`, když jste projekt nezadali.
- Návratové kódy: 0 (shoda), 2 (rozdíl; zpráva je na stdout), 1 (`not-found`, kódy čtečky ACS), 64.

```
PS D:\Tutorial> characterstudio verify-compiled PandaProject --acs PandaRebuilt.acs
{
  "acs": {
    "equal": true,
    "differenceCount": 0,
    "differences": [],
    "images": 48,
    …
  },
  "reloadedProject": null
}
```

### `compile-project`

Zkontroluje projekt postavičky a zkompiluje ho do nového souboru ACS 2.x. Výsledek se zapíše do dočasného souboru,
přečte čtečkou ACS a teprve potom přesune na místo.

```
characterstudio compile-project <project-directory> --out <new-file.acs>
```

- Výstup: JSON `{output, sha256, bytes, images, sounds, animations, notices}`.
- Návratové kódy: 0; 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`, chyby projektu
  a čtečky ACS); 64 (také když `--out` nekončí `.acs`); 130.
- Přepisování: existující soubor nikdy nenahradí, volbu `--overwrite` nemá. Výstup nesmí ležet ve složce projektu.

```
PS D:\Tutorial> characterstudio compile-project PandaProject --out PandaRebuilt.acs
{
  "output": "D:\\Tutorial\\PandaRebuilt.acs",
  "sha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
  "bytes": 1761768,
  "images": 48,
  "sounds": 0,
  "animations": 4,
  "notices": [ … ]
}
```

### `decompile`

Převede soubor ACS na nový projekt postavičky, který otevřete v Character Editoru.

```
characterstudio decompile <file.acs> --out <new-directory> [--allow-partial]
```

- Volby: `--out` – nová složka projektu; `--allow-partial` – u poškozeného souboru ACS 1.5 importuje jen
  nepoškozené animace.
- Výstup: JSON `{project, sourceSha256, images, sounds, animations}`; u ACS 1.5 navíc `sourceFormat` a zprávu
  o importu `report`.
- Návratové kódy: 0; 3 (soubor ACS 1.5 obsahuje poškozené animace a `--allow-partial` chybí: na stdout je
  `{"error": "legacy-partial", "message", "report"}` se seznamem importovatelných a vynechaných animací, nic se
  nezapsalo); 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`, kódy čtečky ACS); 64; 130.
- Přepisování: existující složku nikdy nepoužije. Projekt se připraví stranou a zveřejní se celý.

```
PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaCopy
{
  "project": "D:\\Tutorial\\PandaCopy",
  "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
  "images": 48,
  "sounds": 0,
  "animations": 4
}
```

### `export-acd`

Vytvoří zdroje pro Microsoft Agent Character Editor: soubor `<název>.acd` a obrázky a zvuky, na které odkazuje
(obrázky ve složce `Images` jako BMP). Vstupem je projekt nebo soubor ACS; soubor ACS se nejdřív dekompiluje do
dočasného projektu, který se potom smaže.

```
characterstudio export-acd <project-directory | file.acs> --out <new-directory> [--name <stem>] [--allow-partial]
```

- Volby: `--out` – nová složka; `--name` – název souboru `.acd` bez přípony (výchozí je název postavičky; znaky,
  které nesmí být v názvu souboru, se nahradí podtržítkem); `--allow-partial` – jako u `decompile`.
- Výstup: JSON `{source, result}`; `result` obsahuje `format`, `directory`, `acd`, `sha256`, počty a seznam
  zapsaných souborů `files`.
- Návratové kódy: 0, 3 (jako `decompile`), 1 (`not-found`, `output-exists`, `protected-directory`,
  `invalid-destination`, `invalid-argument`, kódy čtečky ACS), 64, 130.
- Přepisování: cílová složka musí být nová a nesmí ležet ve vstupním projektu.

```
PS D:\Tutorial> characterstudio export-acd Panda.acs --out PandaAcd --name panda
{
  "source": "D:\\Tutorial\\Panda.acs",
  "result": {
    "format": "Microsoft Agent Character Description 2.1",
    "directory": "D:\\Tutorial\\PandaAcd",
    "acd": "D:\\Tutorial\\PandaAcd\\panda.acd",
    …
```

### `project-inspect`

Otevře projekt postavičky a vypíše jeho souhrn. Nic nezapisuje.

```
characterstudio project-inspect <project-directory>
```

- Výstup: JSON `{schemaVersion, sourceSha256, images, sounds, animations, warnings}`. `schemaVersion` je verze
  formátu projektu (`agentstudio.project.json`), ne verze tohoto výstupu; `animations` je seznam názvů.
- Návratové kódy: 0, 1 (`not-found`, chyby projektu), 64.

```
PS D:\Tutorial> characterstudio project-inspect PandaProject
{
  "schemaVersion": 1,
  "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
  "images": 48,
  "sounds": 0,
  "animations": [ "Idle", "Wave", "Greet", "Goodbye" ],
  "warnings": [ … ]
}
```

### `project-export-sprite-sheet`

Složí animaci projektu do sprite sheetu bez kompilace do ACS. Hodí se ke kontrole rozpracovaného projektu.

```
characterstudio project-export-sprite-sheet <project-directory> --animation <name> --out <file.png> [--columns <1-1024>] [--overwrite]
```

- Volby a přepisování: jako `export-sprite-sheet`; výstup navíc nesmí ležet ve složce projektu.
- Výstup: na stdout `Exported N project frames without ACS access.`
- Návratové kódy: 0, 1 (`not-found`, `output-exists`, `protected-directory`, `invalid-destination`), 64.

```
PS D:\Tutorial> characterstudio project-export-sprite-sheet PandaProject --animation Greet --out greet-sheet.png
Exported 17 project frames without ACS access.
```

### `verify-project`

Porovná soubor ACS s projektem postavičky, typicky s projektem z něj dekompilovaným. Nic nezapisuje.

```
characterstudio verify-project <file.acs> --project <directory>
```

- Výstup: JSON `{equal, differenceCount, differences, imageCount, soundCount, animationCount, comparedFrames,
  comparedMouths, traceCount, sourceSha256}`.
- Návratové kódy: 0 (shoda), 2 (rozdíl), 1 (`not-found`, kódy čtečky ACS), 64.

```
PS D:\Tutorial> characterstudio verify-project Panda.acs --project PandaProject
{
  "equal": true,
  "differenceCount": 0,
  "differences": [],
  …
  "comparedFrames": 102,
  …
}
```

### `mouth-anchors`

Diagnostika uložených kotev úst: pro každý snímek s překrytím úst porovná uložené souřadnice se středem neprůhledných
pixelů překrytí. Výsledek je jen orientační odhad. Nic nezapisuje.

```
characterstudio mouth-anchors <file.acs | project-directory>
```

- Výstup: JSON se souhrnem (`frames`, `zero`, `stored`, `consistentAcrossShapes`, `inside`, `within1px`,
  `within3px`, `maxAbsDelta`) a měřením pro každý snímek (`measurements`).
- Návratové kódy: 0, 1 (`not-found`; `not-supported` u ACS 1.5 – dekompilujte ho a zkontrolujte projekt), 64.

```
PS D:\Tutorial> characterstudio mouth-anchors Panda-talk.acs
{
  "scope": "stored mouth anchor words vs the geometric center … read-only",
  "frames": 1,
  "zero": 1,
  "stored": 0,
  …
  "measurements": [
    {
      "animationName": "Speak",
      "frame": 0,
      "stored": [ 0, 0 ],
      "center": [ 257.5, 242.5 ],
      …
}
```

## Příkazy pro CharacterScript

Oba příkazy analyzují skript jen staticky podle pravidel CharacterScript 1.0: nic nespouštějí a nic nezapisují. Vstupem je
samostatný skript `.charscript`, nebo balíček `.charpack`, ze kterého se vybere jedna varianta skriptu.

| Volba | Význam |
| --- | --- |
| `--package <file.charpack>` | jen pro samostatný skript: zkontroluje i identifikátory postaviček a zdrojů (`LoadCharacter`, `LoadResource`, `LoadResString`) a názvy animací a stavů proti zadanému balíčku |
| `--script <id>` | jen pro balíček: který skript; výchozí je `defaultScript` balíčku, nebo jeho jediný skript |
| `--language <tag>` | jen pro balíček: jazyková značka upřednostňovaného jazyka, podle které se vybere varianta skriptu (viz níže) |
| `--interface <description.json>` | popis rozhraní objektu hostitele (`HostObject`); lze zadat vícekrát |
| `--json` | výstup jako jeden dokument JSON |

Bez `--package` se názvy postaviček, zdrojů, animací a stavů nekontrolují, protože skript neví, s jakou postavičkou
poběží. Skript uvnitř balíčku se kontroluje vždy proti vlastnímu balíčku. Bez `--interface` se členy objektů hostitele
nekontrolují a hlásí se jako varování `unchecked-member`.

Variantu skriptu příkaz vybírá stejně jako hostitel, ve kterém balíček běží: varianta v zadaném jazyce, jinak
v jazyce se zkrácenou jazykovou značkou (`cs-CZ` → `cs`), jinak jazykově neutrální varianta, jinak varianta v prvním jazyce balíčku. Bez `--language` platí
pořadí jazyků balíčku. Výstup vždy uvádí jazyk vybrané varianty (`null` znamená neutrální variantu). Pravidla
výběru jazyka podrobně popisuje [reference CharacterPack](characterpack.md#výběr-jazyka).

### `script-validate`

Zkontroluje syntaxi a statickou sémantiku skriptu.

```
characterstudio script-validate <file.charscript> [--package <file.charpack>] [--interface <description.json>]... [--json]
characterstudio script-validate <file.charpack> [--script <id>] [--language <tag>] [--interface <description.json>]... [--json]
```

- Textový výstup: pro každou diagnostiku řádek `<soubor>:<řádek>:<sloupec>: <error|warning> <kód>: <zpráva>`,
  na konci souhrn `<soubor>: valid|invalid (N error(s), M warning(s)[, package-aware])`. Skript z balíčku se označuje
  `<balíček>!<cesta v balíčku>`.
- JSON: `schemaVersion`, `command`, `source` (`kind` – `file` nebo `package`, `path`, `script`, `language`,
  `entry`), `packageAware`, `valid`, `errors`, `warnings`, `packageError` (balíček nejde otevřít) a `diagnostics`
  (`code`, `category`, `severity`, `message`, `line`, `column`, `endLine`, `endColumn`).
- Návratové kódy: 0 (bez chyb, varování jsou povolena), 2 (skript má chyby), 1 (`not-found`: chybějící soubor,
  neznámé `--script`, balíček bez skriptů), 64 (také `--script` nebo `--language` u `.charscript`, `--package`
  u `.charpack` a balíček s více skripty bez `defaultScript`, když chybí `--script`).

```
PS D:\Tutorial> characterstudio script-validate two-pandas.charscript --package dist\hello-panda-1.0.0.charpack
D:\Tutorial\two-pandas.charscript:8:31: error character-unresolved: There is no character "buddy" (CharacterScript.md §8.1).
D:\Tutorial\two-pandas.charscript: invalid (1 error(s), 0 warning(s), package-aware)
PS D:\Tutorial> characterstudio script-validate dist\hello-panda-1.0.0.charpack --language cs-CZ
D:\Tutorial\dist\hello-panda-1.0.0.charpack!scripts/cs/hello.charscript: valid (0 error(s), 0 warning(s), package-aware)
```

Popis rozhraní hostitele je soubor JSON podle specifikace CharacterScript (§10.2). Ukázka je ve složce
[`examples/cli/host-object`](../../examples/cli/host-object/):

```
PS D:\Tutorial> characterstudio script-validate host-object\editor-hint.charscript
D:\Tutorial\host-object\editor-hint.charscript:8:12: warning unchecked-member: The interface 'CodeEditor' is not described: 'HighlightLine' is not checked (CharacterScript.md §10.2).
…
D:\Tutorial\host-object\editor-hint.charscript: valid (0 error(s), 3 warning(s))
PS D:\Tutorial> characterstudio script-validate host-object\editor-hint.charscript --interface host-object\code-editor.json
D:\Tutorial\host-object\editor-hint.charscript: valid (0 error(s), 0 warning(s))
```

### `script-inspect`

Vypíše, co o skriptu ví statická analýza: verzi, vstupní procedury, procedury a funkce s jejich signaturami, proměnné
modulu, konstanty, uživatelské typy, pole, události, požadované postavičky a objekty hostitele a postavičky a zdroje,
na které skript odkazuje.

```
characterstudio script-inspect <file.charscript | file.charpack> [stejné volby jako script-validate]
```

- Výstup: text, nebo s `--json` dokument se členy `sha256`, `size`, `version` (`declared`, `supported`),
  `complete` (`false`, když skript nejde celý rozebrat), `valid`, `entryPoints`, `procedures`, `variables`,
  `constants`, `types`, `events`, `observedEvents`, `host` (`characters`, `objects`), `references` (`characters`,
  `resources` s příznakem `resolved` – `null` bez balíčku – a `dynamic` pro názvy počítané až za běhu) a `diagnostics`.
- Návratové kódy: 0 (i když skript obsahuje chyby – viz `valid` a `diagnostics`), 1 (`not-found`), 64 (jako
  `script-validate`).

```
PS D:\Tutorial> characterstudio script-inspect hello-panda.charscript
D:\Tutorial\hello-panda.charscript
  version 1.0 (SDK supports 1.0); complete; valid
  entry  Main()
  public  Sub Main()
  private Sub WaveTimes(ByVal count As Long)
  dim    Panda As Character
  LoadCharacter("panda")
```

## Příkazy pro CharacterPack

### `pack-create`

Sestaví balíček z manifestu `characterpack.json` a souborů, které manifest jmenuje. Vstupem je manifest, nebo složka,
ve které leží. Cesty položek v manifestu jsou relativní ke složce manifestu, oddělené `/` (stejné rozložení zapisuje
`pack-extract`).

```
characterstudio pack-create <characterpack.json | source-folder> --out <file.charpack> [--overwrite] [--interface <description.json>]... [--json]
```

- Co se doplní: `size` a `sha256` se vždy spočítají ze souborů. Když je manifest neuvádí, doplní se `entries`,
  `hostCharacters` a `hostObjects` skriptů, `durationMs` zdrojů MP3 a `requires.characterScript`. Soubory, které
  manifest nejmenuje, se do balíčku nedostanou. Vstupní soubory se jen čtou.
- Kontrola: balíček se zapíše do dočasného souboru vedle výstupu a nahradí výstup, jen když projde kontrolou
  Structure, Content i Deep. Ze stejného vstupu vznikne stejnou verzí programu bajtově stejný soubor.
- Textový výstup: diagnostiky, řádek `Built <soubor>: … ; valid`, otisk balíčku `digest` a seznam doplněných členů
  `derived`.
- JSON: po úspěchu `manifest`, `output`, `built: true`, `size`, `sha256` (souboru), `digest` (otisk balíčku),
  `result`, počty, `derived`, `entries` (`path`, `size`, `sha256`) a `diagnostics`; při odmítnutí `built: false`,
  `failure`, `derived` a `diagnostics` (`code`, `severity`, `check`, `path`, `message`, `detail`, `line`, `column`,
  `item`).
- Návratové kódy: 0; 2 (balíček je neplatný, nic se nezapsalo); 1 (`not-found` – chybí manifest,
  `output-exists`, `protected-directory`, `invalid-destination`, `io-error`); 64 (také když `--out` nekončí
  `.charpack`).
- Přepisování: existující soubor nahradí jen s `--overwrite`, a to až po úspěšné kontrole; neúspěšné sestavení
  ho ponechá beze změny.

```
PS D:\Tutorial> characterstudio pack-create hello-pack --out dist\hello-panda-1.0.0.charpack
Built D:\Tutorial\dist\hello-panda-1.0.0.charpack: 1 character(s), 2 script(s), 0 resource(s), 1.67 MiB; valid
  digest ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
  derived /scripts/0/entries, /scripts/1/entries, /requires/characterScript
```

Formát manifestu a význam jeho členů popisuje [reference CharacterPack](characterpack.md).

### `pack-inspect`

Vypíše identitu balíčku, verzi formátu, otisk balíčku, metadata, postavičky (i s tím, co o nich zjistí čtečka ACS),
skripty se vstupními procedurami, zdroje s typem a velikostí, jazyky a jazykové varianty, požadavky na hostitele
a velikost a SHA-256 každé položky ověřené proti obsahu archivu.

```
characterstudio pack-inspect <file.charpack> [--json]
```

- JSON: mimo jiné `fileSize`, `fileSha256`, `formatVersion`, `newerMinorVersion`, `id`, `version`, `digest`,
  `name`, `description`, `languages`, `characters`, `scripts`, `resources` (u každé položky `entry` s příznakem
  `verified`), `localization`, `hostRequirements` a `warnings`. Balíček, který nejde otevřít, má `opened: false`
  a `error`.
- Návratové kódy: 0, 2 (balíček nejde otevřít; důvod je ve výstupu), 1 (soubor nelze přečíst), 64.

```
PS D:\Tutorial> characterstudio pack-inspect dist\hello-panda-1.0.0.charpack
org.example.hello-panda-cli 1.0.0  "Hello Panda"  (CharacterPack 1.0)
  file     D:\Tutorial\dist\hello-panda-1.0.0.charpack  1.67 MiB
  digest   ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
  languages en, cs; default character panda; default script hello; requires CharacterScript 1.0
  character panda                Acs2 512x512, 4 animations  characters/panda.acs  1761768 B  8770b75e…
  script    hello [en]           entries Main  scripts/en/hello.charscript  281 B  c2dd9866…
  script    hello [cs]           entries Main  scripts/cs/hello.charscript  278 B  40d28f93…
```

### `pack-validate`

Zkontroluje balíček na zvolené úrovni.

```
characterstudio pack-validate <file.charpack> [--level structure|content|deep] [--interface <description.json>]... [--json]
```

- Úrovně: `structure` – archiv a manifest; `content` – navíc bajty položek, otisky, typy médií, postavičky
  a syntaxe skriptů; `deep` (výchozí) – navíc skripty proti balíčku, odkazy, požadavky na hostitele, varianty a délky
  MP3. Odpovídají úrovním **Structure**, **Content** a **Deep** v Package Editoru.
- Výsledek: `valid`, `valid-unchecked` (bez chyb, ale něco nešlo zkontrolovat, například členy objektu hostitele
  bez `--interface`) nebo `invalid`.
- Textový výstup: diagnostiky ve tvaru `<soubor> <cesta položky>:<řádek>:<sloupec>: <závažnost> <kód>
  (<podrobnost>): <zpráva>` a souhrn `<soubor>: valid at deep level (…)`.
- JSON: `path`, `level`, `result`, `digest`, `errors`, `warnings`, `totalDiagnostics`, `truncated`
  a `diagnostics` (`code`, `severity`, `check`, `path` – cesta položky nebo ukazatel JSON do manifestu, `message`,
  `detail`, `line`, `column`, `item` s `kind`, `id`, `path`, `language`).
- Návratové kódy: 0 (`valid` nebo `valid-unchecked`), 2 (`invalid`), 1 (soubor nelze přečíst), 64.

```
PS D:\Tutorial> characterstudio pack-validate dist\hello-panda-1.0.0.charpack
D:\Tutorial\dist\hello-panda-1.0.0.charpack: valid at deep level (0 error(s), 0 warning(s))
PS D:\Tutorial> characterstudio pack-validate Panda.acs --level structure
D:\Tutorial\Panda.acs: error archive-structure: No end-of-central-directory record in the last 65,557 bytes.
D:\Tutorial\Panda.acs: invalid at structure level (1 error(s), 0 warning(s))
```

### `pack-extract`

Rozbalí manifest (`characterpack.json` s původními bajty) a všechny deklarované položky do složky, ze které
`pack-create` balíček znovu sestaví.

```
characterstudio pack-extract <file.charpack> --out <new-folder> [--json]
```

- Kontroly: balíček musí projít kontrolou Structure; otisky položek se ověří před zápisem i po něm. Nebezpečné
  cesty, odkazy a chráněné složky se odmítnou.
- JSON: `path`, `output`, `extracted`, `failure`, `digest`, `manifest`, `entries` (`path`, `size`, `sha256`,
  `verified`) a `diagnostics`.
- Návratové kódy: 0; 2 (neplatný balíček, nic se nezapsalo); 1 (`output-exists` – soubor s názvem cílové složky,
  `destination-not-empty`, `protected-directory`, `io-error`); 64.
- Přepisování: cílová složka nesmí existovat, nebo musí být prázdná; nic se nepřepisuje. Soubory se připraví
  v pomocné složce, která se stane cílovou až po úspěchu.

```
PS D:\Tutorial> characterstudio pack-extract dist\hello-panda-1.0.0.charpack --out work
Extracted 4 file(s) to D:\Tutorial\work; hashes verified.
PS D:\Tutorial> characterstudio pack-create work --out dist\rebuilt.charpack
Built D:\Tutorial\dist\rebuilt.charpack: 1 character(s), 2 script(s), 0 resource(s), 1.67 MiB; valid
  digest ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
```

Nezměněná rozbalená složka se sestaví do balíčku se stejným otiskem `digest`. Bajty souboru se shodují, pokud původní
balíček sestavil CharacterStudio; u balíčku z jiného nástroje se může lišit soubor, ale ne otisk. Pro porovnání
obsahu balíčků proto používejte `digest`, ne SHA-256 souboru.
