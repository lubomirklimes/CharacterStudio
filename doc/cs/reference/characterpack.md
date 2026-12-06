# CharacterPack

Tato kapitola shrnuje, co potřebujete vědět o formátu CharacterPack při práci v CharacterStudiu a v příkazové řádce.
Závazná pravidla formátu jsou ve specifikaci
[CharacterPack 1.0](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md)
(dále „CP“) v repozitáři CharacterRuntime.Conformance. Pokud se tato kapitola a specifikace v něčem liší, platí
specifikace. Odkazy „CP §n“ vedou na příslušný oddíl.

Praktický postup najdete v návodech [Vytváříme vlastní CharacterPack](../03-package-tutorial.md) a
[Dvojjazyčný balíček s obrázky, zvukem a jeho údržba](../08-advanced-package-tutorial.md); příkazy pro balíčky
v [referenci příkazové řádky](cli.md).

## Formát a identita

Balíček je archiv ZIP s příponou `.charpack`. V kořeni obsahuje popis obsahu, *manifest* `characterpack.json`
(JSON v kódování UTF-8). Každý další soubor v archivu musí být v manifestu uveden, s velikostí a kontrolním součtem
SHA-256. Postavičky jsou nezměněné soubory ACS. Balíček je hotový produkt k předání: nepatří do něj projekty postaviček,
zdrojové obrázky ani jiné pracovní soubory (CP [§1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#1-scope-and-responsibilities)).

Doporučené rozložení archivu, které používá CharacterStudio i příkaz `pack-extract`:

```
characterpack.json
characters/<id>.acs
scripts/[<jazyk>/]<id>.charscript
images/[<jazyk>/]<id>.png | .jpg
audio/[<jazyk>/]<id>.wav | .mp3
docs/[<jazyk>/]<id>.txt | .md
data/[<jazyk>/]<id>.json
```

Cesty v archivu smějí obsahovat jen malá písmena ASCII, číslice, `.`, `_` a `-` (CP
[§6.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#61-entry-paths)).
CharacterStudio je odvozuje z druhu položky, jazyka a identifikátoru; cesty z otevřeného balíčku zachovává, dokud
položku nepřejmenujete nebo nezměníte její jazyk. Skripty ani aplikace se na cesty nikdy neodkazují, jen na
identifikátory.

Identifikátor balíčku (**Package id**) jsou části oddělené tečkami, každá začíná malým písmenem a obsahuje malá
písmena, číslice a pomlčky, celkem nejvýš 128 znaků, například `org.example.panda-tutorial`. Doporučuje se obrácený
název domény. Postavička je mimo balíček jednoznačně určena dvojicí `<id balíčku>/<id postavičky>`.

## Verze

| Verze | Kde ji vidíte | Tvar | Význam |
| --- | --- | --- | --- |
| Formát CharacterPack | **Format** ve vlastnostech balíčku (jen ke čtení) | `1.0` | podle které verze specifikace je manifest zapsán; CharacterStudio zapisuje `1.0` |
| Verze obsahu | **Content version** | SemVer 2.0.0, například `1.1.0` nebo `1.2.0-beta.1` | vydání obsahu balíčku; jen informace, o kompatibilitě nerozhoduje |
| Úroveň jazyka CharacterScript | **CharacterScript** ve vlastnostech balíčku | `hlavní.vedlejší`, například `1.0` | nejvyšší úroveň `Version` skriptů v balíčku; vyplňuje se sama při přidání prvního skriptu |
| Verze CharacterRuntime nebo CharacterStudia | – | – | balíček ji nikdy neuvádí |

Viz CP [§4](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#4-version-concepts).

## Postavičky, skripty a zdroje

| Položka | V Package Editoru | Skript ji načte | Poznámka |
| --- | --- | --- | --- |
| Postavička | **Package id (LoadCharacter)** | `LoadCharacter("panda")` | soubor ACS 2.x nebo ACS 1.5; nezávisí na názvu postavičky uvnitř ACS |
| Skript | **Package id** | – | soubor `.charscript`; manifest uvádí jeho vstupní procedury a požadavky na hostitele |
| Zdroj | **Package id (LoadResource, LoadResString)** | `LoadResource("greeting-voice")`, `LoadResString("greeting-text")` | obrázek, zvuk, text nebo data (viz níže) |

Identifikátor postavičky, skriptu a zdroje má 1 až 64 znaků: malá písmena `a`–`z`, číslice a pomlčky, na začátku
písmeno. Je jedinečný v rámci svého druhu, takže postavička, skript a zdroj mohou mít stejný identifikátor
(CP [§6.2](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#62-identifiers)).

Vlastnosti balíčku se na položky odkazují identifikátory: **Default character**, **Default script**, **Preview**,
**Icon** (obrázkové zdroje), **License text** (textový zdroj); postavička má vlastní **Preview · icon**. Výchozí
postavička a výchozí skript jsou doporučení pro aplikaci, která balíček nabízí.

### Přejmenování a odebrání

- Přejmenování postavičky, skriptu nebo zdroje upraví odkazy ve vlastnostech balíčku a postaviček. Text skriptů se
  nikdy nepřepisuje. CharacterStudio před přejmenováním vyjmenuje skripty, které starý identifikátor používají;
  kontrola **Deep** je pak ohlásí jako `script-reference`.
- Má-li skript nebo zdroj více jazykových variant, CharacterStudio se zeptá, zda přejmenovat všechny (**Yes**), nebo jen
  vybranou variantu (**No**); ta se pak stane variantou nového identifikátoru.
- Odebrání položky (ikona koše, klávesa Delete ve stromu, **Remove**) vyjmenuje skripty, které ji používají, a vyčistí
  vlastnosti, které na ni ukazovaly.
- Úpravu, po které by vznikly dvě varianty se stejným jazykem, dvě postavičky se stejným identifikátorem nebo zdroj
  s variantami různého typu, CharacterStudio odmítne a nic nezmění.

## Jazykové varianty

Skript i zdroj mohou mít *jazykové varianty*: položky se stejným identifikátorem a různým jazykem
(CP [§5.4](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#54-script-entries),
[§5.5](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#55-resource-entries)).

- Každý jazyk může mít nejvýš jednu variantu; nejvýš jedna varianta je *jazykově neutrální* (bez jazyka, pole
  **Language (empty: language-neutral)** prázdné).
- Jazyk varianty musí být mezi jazyky balíčku (**Localization**) a nesmí to být `und`.
- Všechny varianty zdroje mají stejný typ (například všechny MP3).
- Všechny varianty skriptu mají stejné vstupní procedury a stejné požadavky na hostitele. Odlišné parametry procedur se
  stejným názvem jsou jen varování `script-variant-mismatch`.

Jazyky balíčku jsou seřazené podle priority; první je výchozí. Bez uvedených jazyků má balíček jediný jazyk `und`
(neurčený). Jazyky se zapisují jazykovými značkami (BCP 47), například `en`, `cs`, `de-CH`; velikost písmen se při
porovnání nebere v úvahu.

## Lokalizovaná metadata

Název a popis balíčku, zobrazované jméno a popis postavičky, název (**Title**) skriptu a popis zdroje mohou být jeden
text, nebo text pro každý jazyk (zatržítko **Per language**). Lokalizovaný text musí obsahovat první jazyk balíčku
(CP [§5.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#51-encoding)).
Když proto přesunete na první místo jazyk, do kterého některý text přeložený není, nebo když odeberete jazyk, CharacterStudio
nejdřív vypíše, kterých textů se to týká. Manifestové jméno postavičky je jen prezentace v balíčku; soubor ACS nemění.

## Typy zdrojů

| Typ (Media type) | Přípona | K čemu slouží | Ze skriptu |
| --- | --- | --- | --- |
| `image/png` | `.png` | náhled, ikona, obrázky k dokumentaci | nelze |
| `image/jpeg` | `.jpg`, `.jpeg` | náhled | nelze |
| `audio/wav` | `.wav` | nahraná řeč, zvuky | `Speak …, Audio:=LoadResource("id")` |
| `audio/mpeg` | `.mp3` | jen nahraná řeč; povinné `durationMs` | `Speak …, Audio:=LoadResource("id")` |
| `text/plain` | `.txt` | texty pro skripty, licence | `LoadResString("id")` |
| `text/markdown` | `.md` | dokumentace, licence | `LoadResString("id")` |
| `application/json` | `.json` | data pro aplikaci, která balíček používá | nelze |

Jiné typy (HTML, SVG, spustitelné soubory, archivy, jiné zvukové formáty) balíček obsahovat nesmí. Soubory se vkládají
beze změny; kontrola **Content** ověří, že data odpovídají typu (podpis PNG, začátek JPEG, čitelný WAV, rámce MP3, platné
UTF-8 a JSON). WAV musí přečíst dekodér CharacterRuntime. Podrobnosti viz CP
[§8](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#8-resource-types).

### Délka zvuku MP3

Zdroj MP3 musí mít `durationMs` (1 až 600 000 ms). Je to *logická délka řeči*: po tuto dobu postavička mluví,
ukazuje bublinu a hýbe ústy, na každé platformě stejně. Skutečná délka dekódovaného zvuku se nikdy nepoužívá: delší
nahrávka se v tu chvíli utne, kratší doplní ticho, a když platforma MP3 přehrát neumí, řeč proběhne potichu.

CharacterStudio i `pack-create` vyplní `durationMs` odhadem z počtu rámců MP3 (tlačítko **Estimate** odhad zopakuje).
Kontrola **Deep** hlásí varování `audio-duration-mismatch`, když se deklarovaná délka liší od odhadu o víc než
max(500 ms, 5 % deklarované délky). Varování nic nemění; platí vždy `durationMs`. Viz CP
[§8.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#81-mp3-recorded-speech-approved-with-runtime-extension-r3).

U WAV se délka řeči bere ze souboru.

## Výběr jazyka

Aplikace, která balíček používá, zadá seznam preferovaných jazyků (výchozí: jazyky balíčku). Varianta skriptu nebo
zdroje se pak vybere takto (CP
[§9](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#9-language-selection)):

1. Pro každý preferovaný jazyk v pořadí: varianta přesně v tomto jazyce; jinak se jazyk zkracuje o poslední část
   (`de-CH` → `de`) a hledá se znovu.
2. Jinak jazykově neutrální varianta.
3. Jinak varianta v jazyce, který je mezi jazyky balíčku nejvýš.
4. Jinak chyba `unknown-id`.

Zdroje čtené skriptem z balíčku se vybírají podle varianty skriptu, která běží:

- skript v jazyce L používá preferenci `[L]` a nic jiného; když varianta v L chybí, nastupuje neutrální varianta
  a pak první jazyk balíčku,
- jazykově neutrální skript používá preference hostitele, a když žádné nejsou, jazyky balíčku.

Kontrola **Deep** posuzuje každou variantu skriptu proti stejnému výběru zdrojů, takže kontrola a běh se shodují.

Příklad pro balíček s jazyky `en, cs`, zdroj `greeting-text` ve variantách `en` a `cs` a zdroj `bye` jen neutrální:

| Preference | `greeting-text` | `bye` | Proč |
| --- | --- | --- | --- |
| `[cs-CZ]` | `cs` | neutrální | `cs-CZ` zkrácené na `cs`; `bye` nemá jazykové varianty |
| `[de]` | `en` | neutrální | `de` ani neutrální varianta neexistují, použije se první jazyk balíčku |
| `[en, cs]` | `en` | neutrální | první preferovaný jazyk má variantu |
| skript `hello-panda (cs)`, hostitel `[en]` | `cs` | neutrální | skript v jazyce `cs` používá jen `[cs]` |

Neutrální varianta se uplatní až ve 2. kroku, tedy teprve tehdy, když žádný z preferovaných jazyků nemá vlastní
variantu. Má-li zdroj neutrální anglický text a českou variantu, dostane hostitel s preferencemi `[en, cs]` češtinu.
Text v konkrétním jazyce proto označte tímto jazykem a neutrální nechte jen zdroje, které na jazyce nezávisí.

V CharacterStudiu:

- Spustí se vždy varianta skriptu otevřená ve Script Editoru. Variantu podle preferencí vybírá jen hostitel.
- Jazyk náhledu (ikona zeměkoule v Package Editoru) nabízí jazyky balíčku. Jazykově neutrální skript běží s preferencí
  `[jazyk náhledu]`; skript v jazyce L vždy s `[L]`.
- Tabulka **Localization** ukazuje pro každý identifikátor a jazyk buď ✓ (varianta existuje), nebo `→ x`: variantu,
  kterou pro preferenci `[jazyk]` vybere CharacterRuntime. Neutrální položka slouží všem jazykům a jako chybějící
  překlad se nepočítá.
- V příkazové řádce zadáte preferenci parametrem `--language` u `script-validate` a `script-inspect`; výstup jmenuje
  vybranou variantu.

## Požadavky na hostitele

Skript může vyžadovat postavičku hostitele (`HostCharacter("jméno")`) a objekt hostitele
(`HostObject("jméno")` s rozhraním, například `CodeEditor`). Manifest je uvádí u skriptu (`hostCharacters`,
`hostObjects`) a musí přesně odpovídat textu skriptu; CharacterStudio je doplňuje sám (zatržítko **Entries and host
requirements follow the script**). Aplikace, která požadavek nesplní, skript nenabídne.

| | CharacterStudio | Příkazová řádka |
| --- | --- | --- |
| `HostCharacter` | spustí; postavičku propojíte v části **Bindings** Script Editoru | kontrola |
| `HostObject` | nespustí (objekty hostitele neposkytuje); kontrola **Deep** skončí *valid, partly unchecked* s varováním `unchecked-member` | s popisem rozhraní (`--interface popis.json`) úplná kontrola, výsledek `valid` |

Popis rozhraní a pravidla objektů hostitele popisuje [reference jazyka CharacterScript](characterscript.md).

## Kontrola balíčku

| Úroveň | V Package Editoru | V příkazové řádce | Co ověří |
| --- | --- | --- | --- |
| Structure | automaticky po každé úpravě, **Validate ▾ › Structure** | `pack-validate --level structure` | archiv a manifest: tvar, identifikátory, jazyky, varianty, odkazy mezi položkami, existence a velikost souborů |
| Content | **Validate ▾ › Content** | `--level content` | navíc data souborů: kontrolní součty, typy, hlavičky ACS, načtení skriptů, úroveň `Version`, vstupní procedury |
| Deep | **Validate ▾ › Deep** (F7), **Build…** | `--level deep` (výchozí) | navíc úplné načtení postaviček, kontrola skriptů proti balíčku, požadavky na hostitele, varianty skriptů, délky MP3 |

Podrobně CP
[§12.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#121-validation-levels).

Výsledek kontroly:

| Výsledek | V CharacterStudiu | Význam |
| --- | --- | --- |
| `valid` | *valid* | žádná chyba (varování jsou možná) |
| `valid-unchecked` | *valid, partly unchecked* | žádná chyba, ale něco nešlo ověřit, typicky rozhraní objektu hostitele |
| `invalid` | *not valid* | aspoň jedna chyba |

Kontrola vypíše nejvýš 1 000 hlášení a celkový počet; zkrácený seznam CharacterStudio označí *(showing X of Y)*.
Karta **Diagnostics** má sloupce **Level** (úroveň kontroly, u kontrol CharacterStudia `Authoring`), **Code**, **Item**,
**Path · position** a **Message**.

Nejčastější kódy:

| Kód | Úroveň | Co znamená | Co s tím |
| --- | --- | --- | --- |
| `empty-package` | Structure | balíček nemá postavičku ani skript | přidejte postavičku nebo skript |
| `manifest-invalid` | Structure | hodnota v manifestu porušuje pravidla, například lokalizovaný text bez prvního jazyka nebo varianty skriptu s různými procedurami | opravte hodnotu, na kterou ukazuje cesta v manifestu |
| `unknown-id`, `invalid-reference` | Structure | vlastnost balíčku ukazuje na neexistující položku nebo na položku nesprávného typu | vyberte jinou položku |
| `content-type-mismatch` | Content | data neodpovídají typu (například soubor `.png`, který není PNG) | nahraďte soubor |
| `character-invalid` | Content, Deep | soubor ACS nejde přečíst nebo některou animaci nelze připravit | nahraďte postavičku |
| `script-invalid` | Content, Deep | skript má syntaktickou nebo jinou chybu; v závorce kód CharacterScript | dvojklikem otevřete skript na řádku chyby |
| `script-entries` | Content | vstupní procedury v manifestu neodpovídají skriptu | zapněte **Entries and host requirements follow the script** nebo **Take them from the script** |
| `script-reference` | Deep | skript volá neexistující postavičku nebo zdroj, typicky po přejmenování | opravte skript |
| `script-requirements` | Deep | požadavky na hostitele v manifestu neodpovídají skriptu | jako `script-entries` |
| `script-variant-mismatch` | Deep, varování | varianty skriptu mají procedury s různými parametry | sjednoťte parametry |
| `audio-duration-mismatch` | Deep, varování | `durationMs` se výrazně liší od odhadu z MP3 | **Estimate**, nebo hodnotu ponechte záměrně |
| `unchecked-member` | Deep, varování | člen rozhraní objektu hostitele nebyl ověřen | kontrola s popisem rozhraní v příkazové řádce |

CharacterStudio navíc před každou kontrolou a zápisem ověří, že z identifikátorů a jazyků lze sestavit cesty v archivu
(`invalid-id`, `invalid-language`, úroveň `Authoring`). Úplný seznam kódů je v CP
[§15](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#15-diagnostics).

## Otisk balíčku a kontrolní součet souboru

*Otisk balíčku* (package digest) je SHA-256 kanonického zápisu manifestu (CP
[§11.2](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#112-package-digest)).
Manifest obsahuje velikost a SHA-256 každého souboru, takže otisk určuje celý obsah balíčku, ale nezávisí na tom, jak je
archiv ZIP uspořádán a zkomprimován. Dva balíčky se stejným otiskem jsou zaměnitelné.

Kontrolní součet souboru `.charpack` (například `Get-FileHash`) naopak závisí na každém bajtu archivu. Tentýž obsah
zabalený jiným nástrojem nebo s jinou kompresí má jiný kontrolní součet souboru, ale stejný otisk.

CharacterStudio a `pack-create` sestavují archiv deterministicky: stejný obsah dá stejné bajty.
Otisk najdete na kartě **Output** po uložení nebo sestavení a ve výstupu `pack-inspect`, `pack-validate` a `pack-create`.
Otisk se do balíčku neukládá a neprokazuje autora; podpisy balíčků formát 1.0 nemá.

## Uložení a sestavení

V Package Editoru je upravovaným dokumentem přímo soubor `.charpack`; žádný jiný formát projektu neexistuje.

| | **Save** / **Save As…** | **Build…** |
| --- | --- | --- |
| Výstup | soubor dokumentu | zvolený soubor, navržen `<poslední část id>-<verze>.charpack` |
| Kontrola zapsaného souboru | Structure | Structure, Content a Deep |
| Zapíše se, když | struktura je platná (chyby Content a Deep se uloží a ohlásí) | nejsou žádné chyby (varování a *valid, partly unchecked* nevadí) |
| Souhrn v **Diagnostics** | *Saved (structure check of the written file): …* | *Built (structure, content and deep checks): …* |

Oba příkazy zapisují nejdřív do dočasného souboru vedle výstupu, nechají ho zkontrolovat a teprve potom jím nahradí
cílový soubor. Při chybě zůstane existující soubor beze změny (*Not saved* / *Not built*). Zápis odmítne výstup
v chráněné složce (nastavuje se v nabídce ☰ › **Settings…**), soubor, ze kterého byla některá položka přidána, a jinou příponu
než `.charpack`. Sestavení do souboru samotného dokumentu s neuloženými změnami se nejdřív zeptá; po úspěšném sestavení je
dokument uložený.

## Kompatibilita

| Situace | Chování |
| --- | --- |
| Hlavní verze formátu jiná než 1 | balíček nejde otevřít (`unsupported-version`) |
| Novější vedlejší verze (například 1.1) | balíček se otevře; neznámé položky manifestu a neznámé typy zdrojů jsou jen varování a nejsou dostupné. CharacterStudio ho otevře jen pro čtení (v názvu *(read-only)*): lze ho prohlížet, kontrolovat a spouštět, ne uložit ani sestavit |
| Požadovaná úroveň CharacterScript vyšší, než zná CharacterRuntime | postavičky a zdroje fungují; skripty nelze spustit (`script-unsupported`) a kontrola hlásí `script-unchecked` |
| Starší vedlejší verze nebo stejná | neznámá položka manifestu je chyba (překlep) |

Viz CP
[§14](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#14-compatibility).
Pokud se při otevření ukáže, že data některého souboru neodpovídají kontrolnímu součtu v manifestu, CharacterStudio to
uvede na kartě **Output**; při uložení se zapíše skutečný kontrolní součet, proto takovou položku nejdřív zkontrolujte.

## Limity

Balíček smí mít nejvýš 512 MiB, 2 048 souborů, 256 postaviček, 1 024 skriptů a 2 048 zdrojů; jeden soubor nejvýš
128 MiB po rozbalení. Manifest má nejvýš 1 MiB. Aplikace mohou limity snížit. Viz CP
[§13](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#13-limits).
