# Automatizujeme práci z příkazové řádky

Řadu věcí, které jste v předchozích návodech dělali v editorech, zvládne bez okna aplikace i program
`characterstudio.exe`. V tomto návodu ho nainstalujete, prohlédnete si s ním pandu, dekompilujete ji a znovu
zkompilujete, vyexportujete snímky, zkontrolujete skripty a sestavíte dvojjazyčný balíček. Nakonec celý postup
sestavení balíčku svěříte skriptu PowerShellu `build-pack.ps1`, který můžete spouštět opakovaně nebo v automatickém
sestavení.

Návod zabere přibližně 40 minut. Předpokládá základní znalost PowerShellu: umíte otevřít okno PowerShellu, přejít do
složky a spustit příkaz. Úplný popis všech příkazů a voleb je v [referenci příkazové řádky](reference/cli.md).
Příkazová řádka nemá okna, a proto návod místo snímků obrazovky ukazuje výstupy příkazů jako text.

## Co budete potřebovat

- Počítač s Windows 10 nebo novějším (x64) a Windows PowerShell 5.1, který je součástí Windows, nebo PowerShell 7.
- Archiv `CharacterStudio.Cli-1.0.0-win-x64.zip` a soubor `SHA256SUMS.txt` ze stránky vydání CharacterStudia.
- Ukázkové soubory ze složky [`doc/examples`](../examples/README.md):

  | Soubor | Použití |
  | --- | --- |
  | [`completed/Panda.acs`](../examples/completed/Panda.acs) | postavička pro všechny kroky |
  | [`completed/hello-panda.charscript`](../examples/completed/hello-panda.charscript) | kontrola skriptu (krok 6) |
  | [`completed/two-pandas.charscript`](../examples/completed/two-pandas.charscript) | kontrola skriptu proti balíčku (krok 7) |
  | [`cli/hello-pack`](../examples/cli/hello-pack/) | zdrojová složka balíčku: manifest a anglická a česká varianta skriptu (krok 7) |
  | [`cli/build-pack.ps1`](../examples/cli/build-pack.ps1) | skript pro sestavení balíčku (krok 10) |

Zkopírujte soubory i složku `hello-pack` do pracovní složky. V návodu je to `D:\Tutorial`; všechny příkazy se
spouštějí v ní (`Set-Location D:\Tutorial`). Výpisy v návodu jsou skutečné výstupy programu, místy zkrácené (`…`).

## 1. Instalace

Příkazová řádka je samostatný program: nepotřebuje instalátor ani žádné další běhové prostředí a nezávisí na
aplikaci CharacterStudio.

1. Stáhněte `CharacterStudio.Cli-1.0.0-win-x64.zip` a `SHA256SUMS.txt` do jedné složky a v ní ověřte, že se archiv
   při stahování nepoškodil. Otisk vypsaný příkazem musí být stejný jako na řádku archivu v `SHA256SUMS.txt`:

   ```powershell
   (Get-FileHash .\CharacterStudio.Cli-1.0.0-win-x64.zip -Algorithm SHA256).Hash.ToLower()
   Select-String CharacterStudio.Cli SHA256SUMS.txt
   ```

2. Odblokujte stažený archiv a rozbalte ho do vlastní složky, například `C:\Tools\CharacterStudio.Cli`:

   ```powershell
   Unblock-File .\CharacterStudio.Cli-1.0.0-win-x64.zip
   Expand-Archive .\CharacterStudio.Cli-1.0.0-win-x64.zip C:\Tools\CharacterStudio.Cli
   ```

   Ve složce je `characterstudio.exe`, knihovny, které potřebuje, a licenční soubory (`THIRD-PARTY-NOTICES.txt`,
   složka `licenses`). Soubory nepřesouvejte jednotlivě; program potřebuje celou složku.

3. Přidejte složku do proměnné `Path`, abyste mohli psát jen `characterstudio`. Pro aktuální okno PowerShellu:

   ```powershell
   $env:Path = "C:\Tools\CharacterStudio.Cli;$env:Path"
   ```

   Natrvalo ji přidáte v nastavení Windows (**Upravit proměnné prostředí pro váš účet** › `Path`). Bez úpravy `Path`
   můžete program spouštět i celou cestou: `& C:\Tools\CharacterStudio.Cli\characterstudio.exe`.

4. Ověřte, že program běží:

   ```
   PS D:\Tutorial> characterstudio --version
   1.0.0
   ```

> **Tip:** Když chcete výstup programu zachytávat do proměnné, nastavte na začátku práce
> `[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)`. Příkazy pro skripty a balíčky píšou v UTF-8
> a bez tohoto nastavení by se česká písmena mohla načíst špatně.

## 2. Nápověda

`characterstudio --help` vypíše seznam všech 19 příkazů, společná pravidla, návratové kódy a chybové kódy:

```
PS D:\Tutorial> characterstudio --help
characterstudio 1.0.0 - CharacterStudio command-line tool

Usage:
  characterstudio <command> <input> [options]
  characterstudio <command> --help        help for one command (stdout, exit code 0)
  characterstudio --help | --version

ACS and project commands (JSON or a summary line on stdout; …):
  inspect <file.acs>
  scan <directory> --json <report.json> [--recursive] [--overwrite]
  export-frames <file.acs> --animation <name> --out <directory> [--overwrite]
  …
```

Nápovědu k jednomu příkazu ukáže `characterstudio <příkaz> --help` nebo `characterstudio help <příkaz>`:

```
PS D:\Tutorial> characterstudio help export-frames
characterstudio export-frames <file.acs> --animation <name> --out <directory> [--overwrite]

Composes every frame of one animation (names are case-sensitive) as a color-key sequential preview and writes frame-0000.png,
…
```

Všechny příkazy mají stejný tvar: název příkazu, jeden vstup (soubor nebo složka) a volby v libovolném pořadí. Překlep
ve volbě se nikdy tiše nepřehlédne – příkaz skončí chybou a nic neudělá.

## 3. Prohlídka souboru ACS

Příkaz `inspect` vypíše celý obsah souboru ACS jako JSON. Výpis je dlouhý, ale PowerShell ho umí převést na objekt
a vybrat z něj, co potřebujete:

```
PS D:\Tutorial> $acs = characterstudio inspect Panda.acs | ConvertFrom-Json
PS D:\Tutorial> $acs.animations | ForEach-Object { '{0}: {1} snímků' -f $_.name, $_.frames.Count }
Idle: 25 snímků
Wave: 33 snímků
Greet: 17 snímků
Goodbye: 27 snímků
PS D:\Tutorial> $acs.states

Showing Hiding    IdlingLevel1
------- ------    ------------
{Greet} {Goodbye} {Idle}
```

Panda má čtyři animace a tři stavy, stejně jako v [prvním návodu](01-character-tutorial.md). `inspect` soubor jen
čte, nic nezapisuje.

## 4. Dekompilace, kompilace a ověření

1. Dekompilujte `Panda.acs` do nového projektu postavičky:

   ```
   PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaProject
   {
     "project": "D:\\Tutorial\\PandaProject",
     "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
     "images": 48,
     "sounds": 0,
     "animations": 4
   }
   ```

   Vznikne stejná složka projektu, jakou vytvoří Character Editor; můžete ji v něm otevřít.

2. Zobrazte souhrn projektu:

   ```
   PS D:\Tutorial> characterstudio project-inspect PandaProject
   {
     "schemaVersion": 1,
     "sourceSha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
     "images": 48,
     "sounds": 0,
     "animations": [
       "Idle",
       "Wave",
       "Greet",
       "Goodbye"
     ],
     "warnings": [ … ]
   }
   ```

   `schemaVersion` zde označuje verzi formátu projektu, ne verzi výstupu příkazu.

3. Zkompilujte projekt do nového souboru ACS a porovnejte výsledek s projektem:

   ```
   PS D:\Tutorial> characterstudio compile-project PandaProject --out PandaRebuilt.acs
   {
     "output": "D:\\Tutorial\\PandaRebuilt.acs",
     "sha256": "8770B75EF0A0FF9B76244D6755E07D5E3630ED87A94A5C6659E2BDBB9504652D",
     "bytes": 1761768,
     …
   }
   PS D:\Tutorial> characterstudio verify-compiled PandaProject --acs PandaRebuilt.acs | Select-Object -First 6
   {
     "acs": {
       "equal": true,
       "differenceCount": 0,
       "differences": [],
       "images": 48,
   PS D:\Tutorial> (Get-FileHash Panda.acs).Hash -eq (Get-FileHash PandaRebuilt.acs).Hash
   True
   ```

   Nezměněný projekt se zkompiloval do bajtově stejného souboru. Kdybyste projekt mezitím upravili, například
   v Character Editoru změnili délku snímku, `verify-compiled` by proti starému ACS vrátil `"equal": false`, seznam
   rozdílů a návratový kód 2.

4. Zkuste dekompilovat znovu do stejné složky:

   ```
   PS D:\Tutorial> characterstudio decompile Panda.acs --out PandaProject
   {
     "error": "output-exists",
     "message": "The output exists: D:\\Tutorial\\PandaProject. This command never replaces existing files or folders; choose a new path."
   }
   PS D:\Tutorial> $LASTEXITCODE
   1
   ```

   `decompile`, `compile-project` a `export-acd` nikdy nic nepřepíší a volbu `--overwrite` nemají. Chybová zpráva jde
   na chybový výstup jako JSON a návratový kód 1 říká, že příkaz nic neudělal.

## 5. Export snímků a sprite sheetu

1. Vyexportujte snímky animace `Wave`:

   ```
   PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Wave --out frames\preview
   Exported 33 frames of Wave; source unchanged=True; D:\Tutorial\frames\preview
   PS D:\Tutorial> (Get-ChildItem frames\preview).Count
   35
   ```

   Ve složce je 33 snímků `frame-0000.png` až `frame-0032.png`, náhledový list `contact-sheet.png` a popis
   `frames.json` s délkou a dalšími údaji každého snímku:

   ```
   PS D:\Tutorial> (Get-Content frames\preview\frames.json -Raw | ConvertFrom-Json).frames | Select-Object -First 3 index, filename, durationMs, opaque

   index filename       durationMs opaque
   ----- --------       ---------- ------
       0 frame-0000.png        150  61635
       1 frame-0001.png         60  62221
       2 frame-0002.png         50  62545
   ```

   Název animace rozlišuje velikost písmen: `--animation wave` skončí chybou `not-found`.

2. Spusťte stejný export znovu. Složka už není prázdná, takže příkaz odmítne do ní zapisovat:

   ```
   PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Wave --out frames\preview
   {
     "error": "destination-not-empty",
     "message": "The destination folder is not empty: D:\\Tutorial\\frames\\preview. Pass --overwrite to replace the files this command writes there (other files are kept)."
   }
   ```

3. Přidejte do složky vlastní soubor a vyexportujte do ní kratší animaci `Greet` s volbou `--overwrite`:

   ```
   PS D:\Tutorial> Set-Content frames\preview\poznamky.txt 'Moje poznámky'
   PS D:\Tutorial> characterstudio export-frames Panda.acs --animation Greet --out frames\preview --overwrite
   Exported 17 frames of Greet; source unchanged=True; D:\Tutorial\frames\preview
   PS D:\Tutorial> Get-ChildItem frames\preview -Name | Select-Object -Last 4
   frame-0015.png
   frame-0016.png
   frames.json
   poznamky.txt
   ```

   S `--overwrite` příkaz nahradil jen své vlastní soubory a snímky `frame-0017.png` až `frame-0032.png`, které zbyly
   z delší animace, smazal. Soubor `poznamky.txt` zůstal. Ostatní soubory příkaz nemění ani nemaže;
   nepotřebné odstraňte sami. Přesná pravidla jsou v [referenci](reference/cli.md#export-frames).

4. Složte animaci `Wave` do jednoho obrázku po osmi snímcích v řádku:

   ```
   PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 8
   Exported 33 frames of Wave: 4096x2560; D:\Tutorial\wave-sheet.png
   PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 11
   {
     "error": "output-exists",
     "message": "The output exists: D:\\Tutorial\\wave-sheet.png. Pass --overwrite to replace it."
   }
   PS D:\Tutorial> characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave-sheet.png --columns 11 --overwrite
   Exported 33 frames of Wave: 5632x1536; D:\Tutorial\wave-sheet.png
   ```

   Existující soubor se nahradí jen s `--overwrite`. Nový obrázek se zapíše nejdřív do dočasného souboru, takže
   přerušený export původní obrázek nepoškodí.

> **Častá chyba:** Překlep ve volbě, například `--colums 11`, skončí chybou použití s návratovým kódem 64
> (`Unknown option --colums for export-sprite-sheet`). Příkaz v takovém případě nic nezapíše.

## 6. Kontrola skriptu

1. Zkontrolujte skript z [druhého návodu](02-script-tutorial.md):

   ```
   PS D:\Tutorial> characterstudio script-validate hello-panda.charscript
   D:\Tutorial\hello-panda.charscript: valid (0 error(s), 0 warning(s))
   ```

2. Vytvořte kopii skriptu s chybou – vynechejte řádek `Next i` – a zkontrolujte ji:

   ```
   PS D:\Tutorial> (Get-Content hello-panda.charscript) | Where-Object { $_ -notmatch 'Next i' } | Set-Content broken.charscript
   PS D:\Tutorial> characterstudio script-validate broken.charscript
   D:\Tutorial\broken.charscript:20:1: error block-mismatch: 'Next' expected.
   D:\Tutorial\broken.charscript: invalid (1 error(s), 0 warning(s))
   PS D:\Tutorial> $LASTEXITCODE
   2
   ```

   Každá chyba má soubor, řádek, sloupec a kód, stejně jako na kartě **Diagnostics** ve Script Editoru. Návratový kód 2
   znamená „vstup je neplatný“; zpráva o tom je na standardním výstupu, ne na chybovém.

3. Prohlédněte si, co o skriptu zjistí statická analýza:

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

Samostatný skript neví, jakou postavičku dostane, takže `script-validate` bez balíčku nekontroluje názvy postaviček
ani animací. To uvidíte v dalším kroku.

## 7. Balíček z příkazové řádky

Složka `hello-pack` obsahuje manifest `characterpack.json` a dvě varianty skriptu `hello`: anglickou
a českou. Manifest uvádí jen to, co vybíráte vy – identifikátor, verzi, názvy, jazyky a cesty k souborům:

```json
"characters": [
  { "id": "panda", "path": "characters/panda.acs" }
],
"scripts": [
  { "id": "hello", "language": "en", "path": "scripts/en/hello.charscript", "title": "Hello" },
  { "id": "hello", "language": "cs", "path": "scripts/cs/hello.charscript", "title": "Pozdrav" }
]
```

Velikosti, otisky SHA-256 a vstupní procedury skriptů doplní `pack-create` sám. Formát manifestu popisuje
[reference CharacterPack](reference/characterpack.md).

1. Zkopírujte pandu do zdrojové složky na místo, které manifest uvádí:

   ```
   PS D:\Tutorial> New-Item -ItemType Directory hello-pack\characters | Out-Null
   PS D:\Tutorial> Copy-Item Panda.acs hello-pack\characters\panda.acs
   ```

2. Sestavte balíček:

   ```
   PS D:\Tutorial> characterstudio pack-create hello-pack --out dist\hello-panda-1.0.0.charpack
   Built D:\Tutorial\dist\hello-panda-1.0.0.charpack: 1 character(s), 2 script(s), 0 resource(s), 1.67 MiB; valid
     digest ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
     derived /scripts/0/entries, /scripts/1/entries, /requires/characterScript
   ```

   Balíček se sestaví do dočasného souboru, zkontroluje na úrovních Structure, Content a Deep a teprve potom se
   uloží. Řádek `digest` je otisk balíčku (package digest): identifikuje obsah balíčku nezávisle na tom, jak je soubor zabalený.
   Řádek `derived` vyjmenovává údaje, které příkaz doplnil do manifestu.

3. Zopakujte příkaz. Existující balíček se bez `--overwrite` nepřepíše (`output-exists`, kód 1); s `--overwrite` se
   nahradí až po úspěšném sestavení.

4. Prohlédněte a zkontrolujte hotový balíček:

   ```
   PS D:\Tutorial> characterstudio pack-inspect dist\hello-panda-1.0.0.charpack
   org.example.hello-panda-cli 1.0.0  "Hello Panda"  (CharacterPack 1.0)
     file     D:\Tutorial\dist\hello-panda-1.0.0.charpack  1.67 MiB
     digest   ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
     languages en, cs; default character panda; default script hello; requires CharacterScript 1.0
     character panda                Acs2 512x512, 4 animations  characters/panda.acs  1761768 B  8770b75e…
     script    hello [en]           entries Main  scripts/en/hello.charscript  281 B  c2dd9866…
     script    hello [cs]           entries Main  scripts/cs/hello.charscript  278 B  40d28f93…
   PS D:\Tutorial> characterstudio pack-validate dist\hello-panda-1.0.0.charpack
   D:\Tutorial\dist\hello-panda-1.0.0.charpack: valid at deep level (0 error(s), 0 warning(s))
   ```

   `pack-validate` kontroluje ve výchozím nastavení na úrovni Deep; `--level structure` nebo `--level content`
   odpovídá úrovním **Structure** a **Content** v Package Editoru.

5. Vyberte variantu skriptu podle jazyka. Bez volby `--language` platí pořadí jazyků balíčku (`en`, `cs`):

   ```
   PS D:\Tutorial> characterstudio script-validate dist\hello-panda-1.0.0.charpack
   D:\Tutorial\dist\hello-panda-1.0.0.charpack!scripts/en/hello.charscript: valid (0 error(s), 0 warning(s), package-aware)
   PS D:\Tutorial> characterstudio script-validate dist\hello-panda-1.0.0.charpack --language cs-CZ
   D:\Tutorial\dist\hello-panda-1.0.0.charpack!scripts/cs/hello.charscript: valid (0 error(s), 0 warning(s), package-aware)
   PS D:\Tutorial> (characterstudio script-validate dist\hello-panda-1.0.0.charpack --language de --json | ConvertFrom-Json).source

   kind     : package
   path     : D:\Tutorial\dist\hello-panda-1.0.0.charpack
   script   : hello
   language : en
   entry    : scripts/en/hello.charscript
   ```

   Pro `cs-CZ` se našla česká varianta podle zkrácené jazykové značky `cs`. Němčinu balíček nemá a neutrální varianta skriptu
   neexistuje, takže se použila varianta v prvním jazyce balíčku. Stejně vybírá variantu hostitel, ve kterém balíček běží; podrobně to
   vysvětluje [8. návod](08-advanced-package-tutorial.md#3-jak-se-vybírá-jazyk).

6. Zkontrolujte samostatné skripty proti balíčku. S volbou `--package` se kontrolují i postavičky a animace:

   ```
   PS D:\Tutorial> characterstudio script-validate hello-panda.charscript --package dist\hello-panda-1.0.0.charpack
   D:\Tutorial\hello-panda.charscript: valid (0 error(s), 0 warning(s), package-aware)
   PS D:\Tutorial> characterstudio script-validate two-pandas.charscript --package dist\hello-panda-1.0.0.charpack
   D:\Tutorial\two-pandas.charscript:8:31: error character-unresolved: There is no character "buddy" (CharacterScript.md §8.1).
   D:\Tutorial\two-pandas.charscript: invalid (1 error(s), 0 warning(s), package-aware)
   ```

   Skript se dvěma pandami potřebuje postavičku `buddy`, kterou balíček nemá.

7. Rozbalte balíček a sestavte ho znovu:

   ```
   PS D:\Tutorial> characterstudio pack-extract dist\hello-panda-1.0.0.charpack --out extracted
   Extracted 4 file(s) to D:\Tutorial\extracted; hashes verified.
   PS D:\Tutorial> $a = characterstudio pack-create hello-pack --out dist\a.charpack --json | ConvertFrom-Json
   PS D:\Tutorial> $b = characterstudio pack-create extracted --out dist\b.charpack --json | ConvertFrom-Json
   PS D:\Tutorial> $a.digest -eq $b.digest
   True
   ```

   `pack-extract` zapisuje jen do nové nebo prázdné složky a nikdy nic nepřepíše. Rozbalená složka je platná zdrojová
   složka pro `pack-create` a nezměněná dá balíček se stejným otiskem.

## 8. Výstup pro programy

Příkazy `script-*` a `pack-*` vypíšou s přepínačem `--json` jeden dokument JSON. Spolu s návratovým kódem z něj
skript pozná výsledek bez čtení textu:

```
PS D:\Tutorial> $report = characterstudio pack-validate dist\hello-panda-1.0.0.charpack --json | ConvertFrom-Json
PS D:\Tutorial> if ($LASTEXITCODE -ne 0) { throw "Balíček není platný: $($report.result)" }
PS D:\Tutorial> '{0} {1}' -f $report.result, $report.digest
valid ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
```

Chyby (kódy 1, 64 a 130) jdou na chybový výstup jako objekt JSON se stálým kódem v členu `error`:

```
PS D:\Tutorial> characterstudio pack-extract dist\hello-panda-1.0.0.charpack --out extracted 2> error.json
PS D:\Tutorial> $LASTEXITCODE
1
PS D:\Tutorial> (Get-Content error.json -Raw | ConvertFrom-Json).error
destination-not-empty
```

Přesměrování `2>` takto funguje v PowerShellu 7. Windows PowerShell 5.1 obalí každý řádek chybového výstupu vlastním
textem chyby, takže soubor už není čistý JSON; v něm chybový výstup čtěte tak, jak to dělá `build-pack.ps1` (krok 10).

Ne každý příkaz má přepínač `--json`. Příkazy pro ACS a projekty píšou JSON vždy (nebo jeden souhrnný řádek)
a u příkazu `scan` je `--json` cesta k souboru se zprávou. Přehled konvencí je v
[referenci](reference/cli.md#výstupy-json).

## 9. Chráněné složky

Do chráněné složky CharacterStudio nikdy nic nezapíše – ani aplikace, ani příkazová řádka. Seznam chráněných složek
upravíte v aplikaci (☰ › **Settings…**) a příkazová řádka ho při každém spuštění načte. Pro jedno okno PowerShellu nebo jeden
automatický běh stačí proměnná prostředí `AGENTSTUDIO_PROTECTED_ROOTS`:

```
PS D:\Tutorial> New-Item -ItemType Directory Approved | Out-Null
PS D:\Tutorial> Copy-Item Panda.acs Approved\
PS D:\Tutorial> $env:AGENTSTUDIO_PROTECTED_ROOTS = "$PWD\Approved"
PS D:\Tutorial> characterstudio export-sprite-sheet Approved\Panda.acs --animation Wave --out Approved\wave.png
{
  "error": "protected-directory",
  "message": "D:\\Tutorial\\Approved\\wave.png is inside a protected directory; nothing was written."
}
PS D:\Tutorial> characterstudio export-sprite-sheet Approved\Panda.acs --animation Wave --out wave-approved.png
Exported 33 frames of Wave: 3072x3072; D:\Tutorial\wave-approved.png
PS D:\Tutorial> Remove-Item Env:\AGENTSTUDIO_PROTECTED_ROOTS
```

Z chráněné složky lze číst, zapisovat do ní ne. Stejně tak žádný příkaz nezapíše výstup přes symbolický odkaz nebo
spojení adresářů (junction) ani do vlastního vstupu. Podrobnosti najdete v kapitolách
[Soubory a nastavení](reference/files-and-settings.md#chráněné-složky) a
[reference příkazové řádky](reference/cli.md#chráněné-složky-odkazy-a-vstupy).

## 10. Sestavení balíčku skriptem

Skript [`build-pack.ps1`](../examples/cli/build-pack.ps1) spojuje předchozí kroky do jednoho opakovatelného postupu:

1. zkontroluje své parametry, zdrojovou složku, manifest a výstupní cestu,
2. zkontroluje každý skript uvedený v manifestu (`script-validate`),
3. sestaví balíček (`pack-create`),
4. zkontroluje hotový soubor na úrovni Deep (`pack-validate --level deep`),
5. vypíše otisk balíčku, velikost a SHA-256 souboru.

Při první chybě skončí. Existující balíček nepřepíše, pokud nezadáte `-Overwrite`. Relativní cesty bere vzhledem
k pracovní složce z parametru `-WorkingDirectory` (výchozí je aktuální složka). Výchozí výstup je
`dist\<název>-<verze>.charpack`, kde název je poslední část identifikátoru balíčku – stejný název nabízí Package
Editor při sestavení (**Build…**). Program `characterstudio.exe` hledá v parametru `-CharacterStudio`, v proměnné
prostředí `CHARACTERSTUDIO_CLI` nebo v `Path`. Skript funguje ve Windows PowerShellu 5.1 i v PowerShellu 7.

1. Spusťte skript ve složce `D:\Tutorial`:

   ```
   PS D:\Tutorial> .\build-pack.ps1 -Source hello-pack
   CharacterStudio CLI 1.0.0: C:\Tools\CharacterStudio.Cli\characterstudio.exe
   Package org.example.hello-panda-cli 1.0.0 from D:\Tutorial\hello-pack\characterpack.json
     script hello [en]       valid (0 error(s), 0 warning(s))
     script hello [cs]       valid (0 error(s), 0 warning(s))
     built   D:\Tutorial\dist\hello-panda-cli-1.0.0.charpack (1 character(s), 2 script(s), 0 resource(s))
     deep    valid (0 error(s), 0 warning(s))
     digest  ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a

   Package : D:\Tutorial\dist\hello-panda-cli-1.0.0.charpack
   Id      : org.example.hello-panda-cli
   Version : 1.0.0
   Result  : valid
   Digest  : ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
   Size    : 1752728
   Sha256  : 246d019ce15413cd4054233ae67173027c17b80c48e8c737ff895f8561465743
   ```

   Na konci skript vrátí objekt s výsledkem, takže ho můžete použít i v dalším skriptu:
   `$r = .\build-pack.ps1 -Source hello-pack -Output dist\next.charpack; $r.Digest`.

   Pokud PowerShell spuštění skriptu odmítne kvůli zásadám spouštění (execution policy), spusťte ho jednorázově takto:
   `powershell -ExecutionPolicy Bypass -File .\build-pack.ps1 -Source hello-pack`. Zásady počítače kvůli tomu měnit
   nemusíte.

2. Spusťte skript znovu. Balíček už existuje, takže skript skončí dřív, než cokoli sestaví:

   ```
   PS D:\Tutorial> .\build-pack.ps1 -Source hello-pack
   build-pack: The output exists: D:\Tutorial\dist\hello-panda-cli-1.0.0.charpack. Use -Overwrite to replace it, or choose another -Output.
   PS D:\Tutorial> $LASTEXITCODE
   1
   ```

   S `-Overwrite` se balíček sestaví znovu a starý soubor se nahradí až po úspěšné kontrole.

3. Vyzkoušejte chybu v obsahu. Zkopírujte zdrojovou složku do `hello-pack-test` a v souboru
   `hello-pack-test\scripts\cs\hello.charscript` změňte ve druhém příkazu `Panda.Play "Wave"` (řádek 12) název animace na `"Dance"`:

   ```
   PS D:\Tutorial> Copy-Item hello-pack hello-pack-test -Recurse
   PS D:\Tutorial> notepad hello-pack-test\scripts\cs\hello.charscript
   PS D:\Tutorial> .\build-pack.ps1 -Source hello-pack-test -Output dist\test.charpack
   CharacterStudio CLI 1.0.0: C:\Tools\CharacterStudio.Cli\characterstudio.exe
   Package org.example.hello-panda-cli 1.0.0 from D:\Tutorial\hello-pack-test\characterpack.json
     script hello [en]       valid (0 error(s), 0 warning(s))
     script hello [cs]       valid (0 error(s), 0 warning(s))
     scripts/cs/hello.charscript:12:16 error script-invalid (unknown-animation): CharacterScript unknown-animation at 12:16: "panda" has no animation "Dance" (CharacterScript.md §8.3).
   build-pack: pack-create refused the package: The package is not valid (see Diagnostics): nothing was written.
   PS D:\Tutorial> $LASTEXITCODE
   2
   PS D:\Tutorial> Test-Path dist\test.charpack
   False
   ```

   Samostatná kontrola skriptu chybu nenašla, protože bez balíčku neví, jaké animace panda má. Odhalila ji až kontrola
   Deep při sestavení a balíček se nezapsal. Chybu ve skriptu samotném (například chybějící `End Sub`) by skript
   zachytil už ve druhém kroku a `pack-create` by vůbec nespustil.

4. Skript lze spustit odkudkoli; pracovní složku určíte parametrem:

   ```
   PS D:\> powershell -NoProfile -ExecutionPolicy Bypass -File D:\Tutorial\build-pack.ps1 -Source hello-pack -WorkingDirectory D:\Tutorial -Output dist\hello-ps51.charpack
   …
     built   D:\Tutorial\dist\hello-ps51.charpack (1 character(s), 2 script(s), 0 resource(s))
     deep    valid (0 error(s), 0 warning(s))
     digest  ee0bd9245880e04c53f680ea4512c83f523a879656eee036c626e7a68054680a
   ```

Návratové kódy skriptu: 0 balíček je sestavený a platný; 1 provozní chyba (chybí program, výstup existuje, soubor
nejde přečíst nebo zapsat, chráněná složka); 2 neplatný skript nebo balíček; 64 chybné parametry skriptu; 130 zrušeno
klávesami Ctrl+C.

## 11. Automatické sestavení a AI agenti

Příkazová řádka je navržená tak, aby ji mohl bezpečně používat program: sestavovací server (CI) i AI agent, který
pracuje s vašimi soubory. Několik pravidel, která se vyplatí dodržet:

- Řiďte se návratovým kódem, ne textem. 0 je úspěch, 2 znamená neplatný vstup (opravit obsah), 1 provozní
  problém (cesta, existující výstup, oprávnění), 64 chybně sestavený příkaz (opravit volání, ne opakovat). Text
  zpráv se může změnit; chybové kódy (`output-exists`, `protected-directory`…) a kódy diagnostik
  (`unknown-animation`…) jsou stálé.
- Čtěte strukturovaný výstup. U `script-*` a `pack-*` používejte `--json`; standardní výstup čtěte při kódech 0,
  2 a 3, chybový výstup jako JSON při kódech 1 a 130 (význam všech kódů je v
  [referenci](reference/cli.md#návratové-kódy)). Nespoléhejte na to, že všechny příkazy mají `--json`.
- Nedávejte `--overwrite` automaticky. Každému běhu dejte novou výstupní složku (například podle čísla sestavení).
  Když výstup existuje, příkaz skončí s `output-exists` a nic nepoškodí. Výstupy se zapisují přes dočasný soubor nebo
  pomocnou složku, takže přerušený běh nezanechá napůl zapsaný soubor.
- Chraňte originály. Složky s hotovými postavičkami a schválenými podklady uveďte v
  `AGENTSTUDIO_PROTECTED_ROOTS` pro proces, ve kterém agent nebo sestavení běží. CharacterStudio do nich pak nic
  nezapíše, ani když dostane špatnou cestu. Je to pojistka pro příkazy CharacterStudia, ne izolace: jiné nástroje
  (kopírování, mazání) ochrana neomezuje.
- Začněte nápovědou a příkazy, které jen čtou. `--help` a nápověda příkazů jdou na standardní výstup
  s kódem 0 a nic nemění. `inspect`, `project-inspect`, `verify-*`, `mouth-anchors`, `script-validate`,
  `script-inspect`, `pack-inspect` a `pack-validate` nic nezapisují a lze je spouštět bez obav.
- Identitu balíčku poznáte podle otisku. Do záznamu o sestavení ukládejte `digest`; ten se nezmění, dokud se
  nezmění obsah, a dva balíčky se stejným otiskem jsou zaměnitelné.
- Program se na nic neptá. Nikdy nečeká na vstup od uživatele; Ctrl+C nebo ukončení úlohy vrátí kód 130 a odstraní
  rozpracovaný výstup.
- Zkontrolujte verzi. Na začátku běhu ověřte `characterstudio --version` a při stahování archivu otisk podle
  `SHA256SUMS.txt`.

Na sestavovacím serveru stačí spustit `build-pack.ps1` jako krok, například
`pwsh -NoProfile -File build-pack.ps1 -Source hello-pack -WorkingDirectory <složka sestavení> -CharacterStudio <cesta k characterstudio.exe>`.
Nenulový návratový kód krok zastaví a diagnostiky jsou ve výpisu.

## Kam dál

- [Reference příkazové řádky](reference/cli.md) – všech 19 příkazů, volby, výstupy a pravidla přepisování.
- [Reference CharacterPack](reference/characterpack.md) – manifest, jazykové varianty, úrovně kontroly a otisk balíčku.
- [Soubory a nastavení](reference/files-and-settings.md) – projekt postavičky, chráněné složky a proměnné prostředí.
- [8. návod](08-advanced-package-tutorial.md) – stejný typ balíčku v Package Editoru, se zdroji, zvuky a údržbou.
