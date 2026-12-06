# Vytváříme vlastní animovanou postavičku

V tomto návodu vytvoříte v **Character Editoru** postavičku pandy se čtyřmi animacemi. Upravíte délku jednoho snímku,
nastavíte, co má panda dělat při zobrazení, skrytí a nečinnosti, a nakonec ji zkompilujete do souboru `Panda.acs`.
Tento soubor pak použijete ve [druhém](02-script-tutorial.md) a [třetím návodu](03-package-tutorial.md).

Návod zabere přibližně 20 minut.

## Co je animovaná postavička

Animovaná postavička je malá kreslená figurka, která se objeví na obrazovce, zamává, něco řekne v bublině a zase zmizí.
Všechno, co umí, je uložené v souboru **ACS**:

- **Obrázky** – jednotlivé kresby postavičky.
- **Animace** – pojmenované sekvence snímků, například `Wave` (zamávání). Každý snímek zobrazí jeden nebo více obrázků
  po stanovenou dobu.
- **Stavy** – pojmenované situace, například `Showing` (postavička se zobrazuje) nebo `Hiding` (postavička mizí).
  Ke každému stavu přiřadíte animaci, kterou má postavička v dané situaci zahrát.
- **Paleta** – seznam nejvýše 256 barev, ze kterých se skládají všechny obrázky postavičky.

### Projekt a soubor ACS

CharacterStudio pracuje se dvěma podobami postavičky:

- **Projekt** je složka se souborem `agentstudio.project.json` a obrázky. Projekt upravujete, ukládáte a kdykoli se
  k němu vracíte.
- **Soubor ACS** je hotová, zkompilovaná postavička, kterou používají skripty a balíčky. Character Editor ho otevře jen
  pro čtení; když chcete postavičku změnit, upravíte projekt a soubor ACS zkompilujete znovu.

Je to podobné jako u dokumentu z textového editoru a PDF, které z něj vytvoříte: upravujete projekt, ale dál předáváte
soubor ACS.

## Co budete potřebovat

- CharacterStudio.
- Čtyři animované GIFy pandy ze složky [`doc/examples/gif`](../examples/README.md): `Idle-ClosedMouth.gif`,
  `Greet.gif`, `Wave.gif` a `Goodbye.gif`. Všechny mají rozměr 512 × 512 pixelů a průhledné pozadí.
- Prázdnou pracovní složku, například `D:\Tutorial`. Zkopírujte do ní čtyři GIFy. Vznikne v ní složka projektu `Panda`
  a soubor `Panda.acs`.

Hotový výsledek tohoto návodu je pro porovnání uložený v souboru
[`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs).

## 1. Založení nové postavičky

1. Spusťte CharacterStudio. Zobrazí se okno **Start Window**.
2. V části **Quick Actions** klikněte na **New Character…**. Otevře se okno **Character Editor** a nad ním dialog
   **New character**.

![Dialog New character](../images/character/new-character.png)

3. Vyplňte dialog podle obrázku:
   1. Do pole **Name** napište `Panda`. Pole **Description** je nepovinné; můžete do něj napsat krátký popis.
   2. V řádku **Project folder** zadejte pracovní složku (levé pole) a název nové složky projektu (pravé pole), tedy
      `Panda`. Pod polem se zobrazí výsledná cesta. Složka projektu ještě nesmí existovat; CharacterStudio ji vytvoří sám.
   3. V části **First animation** napište do pole **Name** název `Idle`. Klikněte na **Choose GIF…** a vyberte soubor
      `Idle-ClosedMouth.gif`. Pod tlačítkem se objeví shrnutí GIFu: rozměr, počet snímků a počet barev.
   4. Volbu **Make the GIF background transparent** nechte nezaškrtnutou: GIFy pandy už průhledné pozadí mají.
      Zaškrtněte **Keep the GIF's full canvas and placement**. Plátno postavičky (**Size**) se tím nastaví na celých
      512 × 512 pixelů. Bez této volby by se plátno zmenšilo jen na oblast, kterou zabírá stojící panda, a širší
      animace, například zamávání, by se na něj nevešly.
   5. V části **Palette** ponechte **Colors of the GIF**. Paleta postavičky se tak sestaví přímo z barev prvního GIFu.
      Pole **Transparent index** určuje barvu palety, která se bude chovat jako průhledná; výchozí hodnotu `0` ponechte.
4. Klikněte na **Create character**.

CharacterStudio vytvoří složku projektu a hned otevře okno **Import animated GIF**, ve kterém je předvybraná volba
**Replace frames of "Idle"**. Snímky z GIFu tak nahradí prázdnou první animaci. Klikněte na **Import**.

> **Častá chyba:** Pokud složka projektu už existuje, dialog zobrazí upozornění *That folder already exists* a tlačítko
> **Create character** zůstane neaktivní. Zvolte jiný název složky nebo jinou nadřazenou složku.

## 2. Prohlídka Character Editoru

![Character Editor](../images/character/editor-overview.png)

1. **Panel nástrojů** – otevření souborů a export do formátu ACD (**Open ▾**), vytvoření upravitelného projektu ze souboru ACS
   (**Decompile**), uložení projektu (**Save**, **Save As…**), kompilace do ACS (**Compile**), export animace
   (**Sheet**, **GIF**) a tlačítka zpět (Ctrl+Z) a znovu (Ctrl+Y nebo Ctrl+Shift+Z). Ikona domečku vlevo zobrazí okno **Start Window**. Vpravo je ikona
   reproduktoru, která zapíná zvuky v náhledu, a nabídka aplikace (☰), ve které je mimo jiné **Settings…**.
2. **Animations** – seznam animací postavičky (řazený podle abecedy) a nad ním tlačítka pro vytvoření, zkopírování,
   přejmenování, smazání a import animací.
3. **Plátno** – náhled vybrané animace. Přepínač **Preview** / **Edit** přepíná mezi prohlížením a úpravami obrázků.
4. **Časová osa** – snímky vybrané animace. U každého snímku vidíte jeho začátek a délku, například `360 ms + 50 ms`.
5. **Ovládání přehrávání** – přehrát, pozastavit, zastavit, přehrát od začátku a posunout o jeden snímek. Vpravo jsou
   ovládací prvky zvětšení. Pod tlačítky je řádek s názvem animace, číslem snímku a časem.
6. **Inspektor** – karty **Playback**, **Frame Editor**, **States**, **Findings** a **Properties** s podrobnostmi
   o postavičce, vybrané animaci a vybraném snímku.

Úplně dole je stavový řádek. Vlevo ukazuje, zda pracujete s projektem (**Editable project**) nebo se souborem ACS
(**Original ACS**), a vpravo výsledek poslední operace.

## 3. Import dalších animací

Panda zatím umí jen stát. Přidejte jí další tři animace:

1. V panelu **Animations** klikněte na ikonu **Import animated GIF** (první ikona ve druhé řadě; po najetí myší se
   zobrazí popis *Import an animated GIF as a new animation or as the frames of the selected one (editable projects)*).
2. Vyberte soubor `Wave.gif`. Otevře se okno **Import animated GIF**.

![Okno Import animated GIF](../images/character/import-gif.png)

3. Zkontrolujte nastavení:
   1. Je vybraná volba **New animation** a v poli pod ní je název `Wave`, převzatý z názvu souboru. Název můžete změnit;
      v rámci jedné postavičky musí být jedinečný.
   2. V části **Result** si přečtěte shrnutí převodu. Řádek **Colors** říká, jaký podíl pixelů bylo nutné nahradit
      nejbližší barvou palety. GIFy pandy používají prakticky stejné barvy, takže řádek zní *Colors: 0% of visible pixels
      use the nearest palette color (largest channel difference 1)*. Kdyby se barvy shodovaly úplně, uvidíte *Colors: every
      visible pixel matches the character palette.* Řádek **Placement** potvrzuje, že se GIF vykreslí v plné velikosti 1:1.
   3. Klikněte na **Import**.
4. Stejným postupem naimportujte `Greet.gif` (animace `Greet`) a `Goodbye.gif` (animace `Goodbye`).

V seznamu **Animations** teď uvidíte čtyři animace: `Goodbye`, `Greet`, `Idle` a `Wave`.

> **Proč je důležitá paleta:** Barvy každého dalšího GIFu se převádějí do palety, kterou postavička už má. Pokud by GIF
> obsahoval jiné barvy, nahradí je CharacterStudio nejbližšími barvami z palety a obrázek může vypadat jinak.
> Řádek **Colors** v části **Result** vás na to upozorní ještě před importem.

Ikona **Import Animations from Folder…** vedle ikony importu umí naimportovat více GIFů z jedné složky najednou.
Pro čtyři soubory ale stačí import po jednom; hromadný import ukazuje [5. návod](05-animation-repair-tutorial.md).

## 4. Výběr a přehrání animace

1. V seznamu **Animations** klikněte na `Wave`.
2. Pod plátnem klikněte na tlačítko přehrávání. Panda zamává.
3. Tlačítkem pozastavení animaci pozastavíte. Kliknutím na snímek v časové ose zobrazíte konkrétní snímek.

Řádek pod tlačítky přehrávání ukazuje, co právě vidíte, například `Wave · Frame 6 / 33 · 360 / 2670 ms · Paused`.

## 5. Snímky a jejich délka

Animace se skládá ze **snímků**. Každý snímek určuje, které obrázky se zobrazí a jak dlouho. Délka snímku se zadává
v jednotkách zvaných ticky (*ticks*): jeden tick odpovídá 10 milisekundám, takže 50 ticků je půl sekundy.

Prodlužte poslední snímek zamávání, aby panda po zamávání chvíli klidně stála:

1. Ujistěte se, že je vybraná animace `Wave`.
2. Posuňte časovou osu úplně doprava a klikněte na poslední snímek, **Frame 33**. Má délku 200 ms.
3. V liště nad časovou osou je vedle textu **1 selected** pole pro délku. Napište do něj `50` a klikněte na **Set ticks**.

![Změna délky snímku](../images/character/frame-duration.png)

Snímek teď trvá 500 ms. Stejnou hodnotu vidíte i na kartě **Frame Editor** v inspektoru (**Frame 33 of 33**,
**50 ticks · 500 ms**) a celá animace se prodloužila o 300 ms, z 2670 na 2970 ms. Pokud vyberete více snímků najednou, nastaví
**Set ticks** stejnou délku všem.

Karta **Frame Editor** ukazuje i další vlastnosti snímku. V části **Layers** jsou obrázky, ze kterých se snímek skládá,
a jejich posun (**X**, **Y**). Snímek může mít více vrstev, například tělo a zvlášť ústa. Jakoukoli změnu můžete vrátit
tlačítkem zpět na panelu nástrojů (Ctrl+Z).

## 6. Stavy: co dělá panda při zobrazení a skrytí

Když program požádá postavičku, aby se zobrazila, neobjeví se na obrazovce jen tak. Zahraje animaci, kterou má
přiřazenou ke stavu `Showing`. Nová postavička zatím nemá žádné stavy, proto je přidejte:

| Stav | Kdy nastává | Animace |
| --- | --- | --- |
| `Showing` | postavička se zobrazuje | `Greet` |
| `Hiding` | postavička se skrývá | `Goodbye` |
| `IdlingLevel1` | postavička nemá co dělat | `Idle` |

Názvy stavů musí být napsány přesně takto, včetně velkých a malých písmen. Jsou to standardní názvy, podle kterých
stavy hledá běhové prostředí postaviček.

![Karta States](../images/character/states.png)

1. V inspektoru otevřete kartu **States** a klikněte na tlačítko **+** (*Create a state with no mappings (editable projects)*).
   V dialogu **New state** napište do pole **Name** `Showing` a klikněte na **Create**.
2. Nový stav se objeví v seznamu a je vybraný.
3. V části **Mapped animations** vyberte v rozbalovacím seznamu animaci `Greet` a klikněte na tlačítko **+** vedle něj
   (*Add mapping*). Animace se objeví v seznamu pod ním s označením **plays**.
4. Stejným způsobem vytvořte stav `Hiding` s animací `Goodbye` a stav `IdlingLevel1` s animací `Idle`.

Tlačítkem **Play state** (4) si stav můžete hned vyzkoušet: zahraje se animace, kterou by v tomto stavu použilo běhové
prostředí.

## 7. Uložení projektu

Klikněte na **Save** na panelu nástrojů (Ctrl+S). Z názvu postavičky v záhlaví okna zmizí hvězdička a tlačítko
**Save** zešedne, protože už není co ukládat.

Ve složce projektu `Panda` je teď soubor `agentstudio.project.json` s popisem postavičky, složka `images` s obrázky a soubor `decompile-report.json`. Co který soubor obsahuje, popisuje [reference souborů a nastavení](reference/files-and-settings.md#projekt-postavičky). Projekt můžete kdykoli
znovu otevřít z okna **Start Window** (část **Recent Projects**) nebo příkazem **Open ▾**.

## 8. Kompilace do souboru ACS

![Tlačítka Save a Compile a zpráva o úspěšné kompilaci](../images/character/save-compile.png)

1. Klikněte na **Compile** na panelu nástrojů.
2. Otevře se dialog pro uložení souboru s titulkem *Compile current project to a NEW ACS file*. Dialog navrhne název
   `Panda-compiled.acs`. Změňte ho na `Panda.acs`, uložte soubor do pracovní složky a potvrďte.
3. Kompilace trvá několik sekund. Potom se ve stavovém řádku objeví zpráva *Compiled and ACS-reader validated: …*.
   CharacterStudio soubor po zápisu znovu načetl a zkontroloval.

> **Častá chyba:** Kompilace nikdy nepřepíše existující soubor. Zvolíte-li v dialogu soubor, který už existuje,
> CharacterStudio ohlásí v okně **Compile ACS** *Panda.acs already exists. Compile never replaces an existing file; choose a new file name.*
> a dialog otevře znovu s volným názvem (například `Panda-2.acs`). Kompilace se nespustí, dokud nezvolíte nový název.
> Když chcete starý soubor nahradit, nejdřív ho smažte nebo přesuňte.

## 9. Kontrola hotové postavičky

Nakonec si ověřte, že soubor ACS opravdu funguje:

1. Klikněte na **Open ▾** a zvolte **Open File…**. Vyberte soubor `Panda.acs`.
2. Character Editor ukáže soubor ACS jen pro čtení: stavový řádek začíná textem **Original ACS** a místo přepínače
   **Edit** je **Inspect**.
3. Na kartě **Playback** rozbalte část **Character runtime**. Zde můžete postavičku ovládat stejně, jako to později
   bude dělat skript.

![Ověření postavičky v části Character runtime](../images/character/verify-acs.png)

Postavička je v náhledu na začátku už zobrazená, takže kliknutí na **Show** by nemělo viditelný účinek. Začněte proto
tlačítkem **Hide**.

4. Klikněte na **Hide** (1). Panda zahraje animaci `Goodbye` a zmizí.
5. Klikněte na **Show**. Panda se objeví s animací `Greet`. V části **History** (2) vidíte, jak jednotlivé požadavky
   začaly a skončily.

Hotovo: soubor `Panda.acs` obsahuje čtyři animace a tři stavy a můžete ho použít ve skriptech. K projektu se vrátíte
příkazem **Open ▾** a položkou **Panda (Project)** v seznamu naposledy otevřených souborů.

## Kam dál

- [2. návod](02-script-tutorial.md): pandu ovládnete krátkým programem v jazyce CharacterScript.
- [4. návod](04-edit-character-tutorial.md): úpravy hotové postavičky – snímky, vrstvy, obrázky, metadata a export.
- [5. návod](05-animation-repair-tutorial.md): hromadný import, zarovnání animací, kreslení a opravy snímků.
- [6. návod](06-character-behavior-tutorial.md): přechody mezi animacemi, řeč a ústa, zvuky.
- [Soubory a nastavení](reference/files-and-settings.md): co obsahuje projekt, jak se ukládá a co znamená paleta.
- [Klávesové zkratky](reference/keyboard-shortcuts.md).