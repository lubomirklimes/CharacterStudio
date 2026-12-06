# Soubory a nastavení

Tato kapitola popisuje, s jakými soubory CharacterStudio pracuje, co se kam ukládá a jak se aplikace chová, když
zápis nebo uložení selže. Postupy krok za krokem najdete v [návodech](../README.md).

## Druhy dokumentů

| Dokument | Přípona | Editor | Úpravy |
| --- | --- | --- | --- |
| Zkompilovaná postavička | `.acs` | Character Editor | jen pro čtení; upravit ji můžete po dekompilaci do projektu |
| Projekt postavičky | složka se souborem `agentstudio.project.json` | Character Editor | ano |
| Skript | `.charscript` | Script Editor | ano |
| Balíček | `.charpack` | Package Editor | ano |

Příkaz **Open…** v okně **Start Window** i v nabídce **Open ▾** jednotlivých editorů otevře kterýkoli z těchto dokumentů
ve správném editoru. Projekt otevřete výběrem souboru `agentstudio.project.json` ve složce projektu.

## Soubor ACS

Soubor ACS je hotová postavička ve formátu Microsoft Agent 2.x: obrázky, paleta, animace, stavy, zvuky, údaje pro
bublinu a metadata. Character Editor ho otevře jen pro čtení (stavový řádek ukazuje **Original ACS**). Můžete si ho
prohlížet, přehrávat animace, zkoušet stavy a řeč na kartě **Playback** a exportovat snímky, ale nic v něm neměníte.

Pro úpravy soubor ACS **dekompilujte** (tlačítko **Decompile**) do nové složky projektu. Originál zůstane nezměněný.
Postup ukazuje [4. návod](../04-edit-character-tutorial.md).

### Starší soubory ACS 1.5

Postavičky ve starším formátu ACS 1.5 CharacterStudio rozpozná, otevře a umí je dekompilovat do projektu. Ze
vzniklého projektu se pak kompiluje vždy formát ACS 2.1; soubory ACS 1.5 aplikace nezapisuje. Pokud jsou některé
animace v souboru poškozené, dekompilace by vytvořila neúplnou postavičku. Aplikace to předem ohlásí a projekt
vytvoří jen s vaším souhlasem (na příkazové řádce s volbou `--allow-partial`, viz [reference CLI](cli.md)). Na kartě
**Properties** pak tlačítko **Report…** ukazuje, co se při importu načetlo, vynechalo nebo převedlo.

## Projekt postavičky

Projekt je obyčejná složka. Vytvoříte ho třemi způsoby: novou postavičkou (**New Character…**), dekompilací souboru
ACS (**Decompile**) nebo příkazem **Save As…** z jiného projektu. Typický obsah:

```text
Panda\
    agentstudio.project.json   popis postavičky: metadata, paleta, animace, snímky, stavy, odkazy na soubory
    images\                    obrázky postavičky (indexované bitmapy)
    sounds\                    zvuky (soubory WAV), pokud je postavička má
    opaque\                    beze změny zachované části původního souboru ACS (jen u dekompilovaných projektů)
    decompile-report.json      zpráva o dekompilaci (jen u dekompilovaných projektů)
```

Soubory ve složce projektu neupravujte ručně ani do ní nepřidávejte vlastní soubory. Při ukládání CharacterStudio
kontroluje, že složka obsahuje jen soubory, které k projektu patří. Narazí-li na cizí soubor nebo na změnu provedenou
mimo aplikaci, uložení odmítne a nabídne **Save As** do nové složky. Žádný existující soubor přitom nepřepíše.

Pokud potřebujete projekt zálohovat nebo přenést, zkopírujte celou složku.

### Zdrojové a generované soubory

Do projektu se ukládají jen obrázky ve formátu, se kterým postavička pracuje: indexované bitmapy s paletou postavičky.
Při importu GIFu nebo PNG se barvy převedou do palety a původní soubor se do projektu nekopíruje. Své zdrojové kresby
(GIFy, PNG ve vysokém rozlišení, zvukové nahrávky) proto uchovávejte mimo složku projektu.

Soubor ACS, GIF nebo sprite sheet exportovaný z projektu je výstup, který lze kdykoli vytvořit znovu. Neukládejte ho
do složky projektu.

### Save a Save As

- **Save** (Ctrl+S) uloží provedené úpravy do složky, ze které byl projekt otevřen. Pokud projekt nemá neuložené
  změny, stavový řádek ohlásí *Project is already saved.*
- **Save As…** uloží úplnou kopii projektu do nové složky. Po úspěšném uložení CharacterStudio novou kopii znovu načte
  a zkontroluje (*Saved and standalone-validated: …*) a dál pracujete s ní. Původní složka zůstane beze změny.

Hodnota napsaná do pole se potvrdí klávesou Enter nebo odchodem z pole. Rozpracované změny v částech s tlačítky **Apply**
a **Revert** (například přechody snímku, ústa nebo návratová animace) potvrďte tlačítkem **Apply**, nebo je zahoďte tlačítkem
**Revert**. Dokud to neuděláte, projekt nejde uložit ani zkompilovat.

Při zavření okna s neuloženými změnami se aplikace zeptá: **Yes** uloží, **No** změny zahodí, **Cancel** nechá okno
otevřené.

### Bezpečné ukládání a obnovení

Projekt se neukládá přepisováním souborů na místě. CharacterStudio nejdřív zapíše celou novou verzi vedle projektu,
ověří ji a teprve potom ji vymění za původní. Během ukládání proto ve složce, která projekt obsahuje, krátce uvidíte
pomocné položky začínající `.agentstudio-save-` (připravovaná verze, předchozí verze a záznam o probíhajícím
uložení). Po úspěšném uložení zmizí.

Když ukládání přeruší pád aplikace nebo vypnutí počítače, pomocné položky zůstanou na disku. Při dalším otevření nebo
uložení projektu je CharacterStudio použije a projekt obnoví do poslední úplné verze: buď do právě dokončeného uložení,
nebo do stavu před ním. Co se stalo, ohlásí ve stavovém řádku (například *Restored the previous project after an
interrupted save.*). Pokud se projekt mezitím změnil i jinak a obnovení nelze provést bezpečně, aplikace nic
nepřepíše a ohlásí, kde ponechala obě verze. Takové položky nemažte, dokud si obsah nezkontrolujete.

Podobné krátkodobé položky vznikají i při kompilaci (`.agentstudio-compile-…`), exportu ACD (`.agentstudio-acd-…`)
a dalších exportech. Výsledný soubor se vždy objeví až po úplném zápisu, takže nedokončený výstup nikdy nevypadá jako
hotový soubor.

## Metadata postavičky

Karta **Properties** v Character Editoru ukazuje údaje o celé postavičce:

- **Name** a **Description** – jméno a popis, které vidí aplikace používající postavičku. Postavička může mít jméno
  a popis ve více jazycích; jazyk přidáte tlačítkem **Add language** a vyberete v poli **Language** (číselný kód jazyka,
  například `1029`, nebo jazyková značka, například `cs-CZ`). Ve výchozím stavu se zobrazuje první jazyk.
- **Canvas** – velikost plátna v pixelech. Určuje se při vytvoření postavičky a všechny obrázky se k ní vztahují.
  V existujícím projektu ji změní jen hromadný import (**Import Animations from Folder…**, pole **Canvas**), viz
  [5. návod](../05-animation-repair-tutorial.md).
- **Palette** – paleta postavičky (nejvýše 256 barev). V projektu můžete barvu kliknutím změnit pro všechny obrázky.
- **Speech Balloon** – vzhled bubliny: písmo, barvy, počet řádků a znaků na řádek.
- **Text-to-Speech** – historické nastavení hlasu (SAPI 4) uložené v souboru. CharacterStudio tyto údaje jen zachovává
  a nemění je.

Práci s metadaty ukazuje [4. návod](../04-edit-character-tutorial.md), bublinu a řeč
[6. návod](../06-character-behavior-tutorial.md).

### Paleta a průhledný index

Všechny obrázky postavičky sdílejí jednu paletu. Pixel obrázku neukládá barvu, ale číslo barvy v paletě (index).
Jeden index je průhledný: pixely s tímto indexem se nevykreslují. Který to je, určíte při vytváření postavičky
v poli **Transparent index** (obvykle `0`).

Z toho plyne několik praktických důsledků:

- Změna barvy v paletě se projeví na všech obrázcích, které daný index používají.
- Při importu GIFu nebo PNG se každá barva nahradí nejbližší barvou palety. Dialog importu předem ukáže, kolik pixelů
  se změní.
- Barva, kterou paleta nemá, se do postavičky nedostane, dokud ji do palety nepřidáte nebo nezměníte některou
  stávající barvu.

### Zvuky

Postavička může mít zvuky přiřazené jednotlivým snímkům. Nový zvuk přidáte ze souboru WAV, který splňuje tyto
podmínky:

- kódování 8bitové nebo 16bitové PCM, Microsoft ADPCM nebo IMA ADPCM,
- mono nebo stereo,
- vzorkovací frekvence PCM 8 až 192 kHz a délka nejvýše 60 sekund,
- velikost nejvýše 1 MiB,
- jediný platný obal RIFF (soubor nesmí obsahovat nic za koncem dat WAV).

Jiné formáty (například MP3, A-law, µ-law nebo WAV s plovoucí desetinnou čárkou) aplikace při přidání nebo nahrazení
zvuku odmítne. Zvuky, které už jsou v dekompilovaném souboru ACS, zachová beze změny, i když je neumí přehrát.
Přidání, nahrazení a odebrání zvuku ukazuje [6. návod](../06-character-behavior-tutorial.md).

## Export ACD

Příkaz **Export ACD…** v nabídce **Open ▾** uloží projekt nebo soubor ACS ve formátu ACD, tedy jako textový popis
postavičky s obrázky BMP a zvuky WAV, se kterým pracoval původní Microsoft Agent Character Editor. Export vytvoří
novou složku, nikdy nezapisuje do existující.

ACD neumí zachytit všechno, co soubor ACS obsahuje. Součástí výstupu je proto zpráva `export-report.json`, která
vyjmenuje každou informaci, jež se do ACD nepřenesla přesně. CharacterStudio soubory ACD neumí otevírat ani
importovat; export slouží k předání postavičky do jiných nástrojů.

## Skripty

Skript je textový soubor s příponou `.charscript` v kódování UTF-8. Kromě zdrojového textu neobsahuje nic dalšího:
propojení s postavičkou (**Bindings**), zarážky ani výsledky běhu se do něj neukládají. Propojení postaviček si
Script Editor pamatuje jen po dobu práce. Jazyk popisuje [reference CharacterScript](characterscript.md).

## Balíčky

Balíček `.charpack` je jediný soubor, který je zároveň dokumentem Package Editoru: neexistuje k němu žádná další
projektová složka. **Save** zapíše balíček i s rozpracovaným obsahem, pokud má platnou strukturu. **Build…** vytvoří
hotový balíček jen tehdy, když úplná kontrola nenajde žádnou chybu. Podrobnosti najdete v
[referenci CharacterPack](characterpack.md).

## Chráněné složky

Chráněná složka je složka, do které CharacterStudio nikdy nic nezapíše: neuloží do ní projekt, nezkompiluje do ní
soubor ACS, neexportuje do ní obrázky a nesestaví do ní balíček. Hodí se pro sbírky originálních postaviček,
referenční data nebo zdrojové kódy, které nechcete omylem změnit. Ochrana platí i pro všechny podsložky.

Na novém počítači není chráněná žádná složka. Seznam upravíte v nabídce ☰ › **Settings…** v části **Protected
directories** tlačítky **Add…** a **Remove**. Seznam se ukládá pro přihlášeného uživatele a stejný seznam používá
i příkazová řádka.

Dále jsou vždy chráněné složky uvedené v proměnných prostředí:

| Proměnná | Význam |
| --- | --- |
| `AGENTSTUDIO_PROTECTED_ROOTS` | jedna nebo více chráněných složek oddělených středníkem |
| `AGENTSTUDIO_CORPUS` | složka se sbírkou postaviček; je vždy chráněná |

Kromě chráněných složek CharacterStudio odmítá zapisovat přes symbolické odkazy a spojení adresářů (junction)
a nikdy nezapíše výstup přes vlastní vstupní soubor. Jak se ochrana projevuje na příkazové řádce, popisuje
[reference CLI](cli.md#chráněné-složky-odkazy-a-vstupy).

## Další proměnné prostředí

| Proměnná | Význam |
| --- | --- |
| `AGENTSTUDIO_RECENT_FILE` | cesta k souboru; složka, ve které leží, se použije místo výchozí složky pro seznam naposledy otevřených dokumentů a nastavení aplikace. Hodí se pro přenosnou instalaci nebo oddělené testovací prostředí. Seznam chráněných složek zůstává vždy ve výchozí složce a příkazová řádka tuto proměnnou nepoužívá. |

## Nastavení a naposledy otevřené dokumenty

CharacterStudio ukládá nastavení pro každého uživatele do složky `%LOCALAPPDATA%\CharacterStudio`:

| Soubor | Obsah |
| --- | --- |
| `recent-documents.json` | naposledy otevřené a uložené dokumenty všech editorů |
| `app-settings.json` | nastavení aplikace, například volba **Open the last project on startup** v okně **Start Window** |
| `script-workspace.json` | velikost písma a šířka tabulátoru ve Script Editoru, rozložení panelů Script a Package Editoru |
| `protected-directories.json` | seznam chráněných složek z dialogu **Settings** |

Soubory jsou běžný JSON a aplikace si je spravuje sama. Když některý chybí nebo je poškozený, použije se výchozí
nastavení; jen poškozený seznam chráněných složek aplikace nepřepíše a chybu ohlásí, aby ochrana tiše nezmizela.

Seznam **Recent Projects** v okně **Start Window** ukazuje dokumenty všech tří editorů s druhem dokumentu a časem
posledního otevření. Soubor, který mezitím zmizel, je označený **Missing**. Položku odeberete z místní nabídky
příkazem **Remove from list**; soubor na disku tím nesmažete.

## Známá omezení

- Rozhraní aplikace je pouze anglické.
- Řeč se do postavičky neukládá. V náhledu se text zobrazí v bublině a pohyb úst se odhaduje podle textu; nahlas ho
  náhled přečte jen hlasem Windows, který si zvolíte na kartě **Playback** (viz [6. návod](../06-character-behavior-tutorial.md)).
- Kompilace podporuje zdokumentovanou podmnožinu formátu ACS. Části původního souboru, kterým aplikace nerozumí
  (například masky oblastí obrázků), zachová beze změny, ale nepoužívá je.
- Export ACD není bezztrátový a soubory ACD nelze otevřít ani importovat.
- Nový zvuk lze přidat jen ze souboru WAV popsaného v části [Zvuky](#zvuky).
- Kontroly kvality animací a navržené opravy jsou heuristické. Výsledek vždy posuďte sami.
- Objekty hostitele (`HostObject`) v balíčcích CharacterStudio nespouští; viz [reference CharacterPack](characterpack.md).
