# Klávesové zkratky

Přehled klávesových zkratek CharacterStudia podle editorů a pracovních situací. Mnoho zkratek platí jen v určitém
kontextu – například jen v režimu **Edit**, jen když je aktivní časová osa, nebo jen mimo textová pole. Kontext je
uvedený u každé skupiny.

Obecná pravidla:

- Když je kurzor v textovém poli, patří klávesy textovému poli: Ctrl+Z vrací psaní, písmena se píší a Enter nebo Esc
  potvrzuje nebo ruší hodnotu pole. Zkratky nástrojů a historie projektu se v takové chvíli neuplatní.
- Pole, která se potvrzují klávesou (délka snímku, posun vrstvy **X** a **Y**, jméno a popis postavičky, nastavení
  bubliny), přijmou hodnotu klávesou Enter nebo odchodem z pole; Esc vrátí původní hodnotu.
- Tlačítka, která mají v popisku podtržené písmeno, stisknete také kombinací Alt + podtržené písmeno (přístupová
  klávesa; například Alt+S pro **Save**).
- Plus a minus fungují na hlavní klávesnici i na numerické klávesnici.

## Společné operace s dokumenty

Platí v Character Editoru, Script Editoru i Package Editoru, vždy pro dokument daného editoru.

| Zkratka | Akce |
| --- | --- |
| Ctrl+N | nový dokument (v Character Editoru **New Character…**) |
| Ctrl+O | otevření souboru; postavička se otevře v Character Editoru, skript ve Script Editoru, balíček v Package Editoru |
| Ctrl+S | **Save** – uložení |
| Ctrl+Shift+S | **Save As…** – uložení do nového umístění |
| Esc | v okně **Start Window**: zavření okna (editory zůstanou otevřené) |

Zpět a znovu fungují v každém editoru jinak; najdete je v oddílech jednotlivých editorů.

## Character Editor

### Okno a dokument

| Zkratka | Akce |
| --- | --- |
| Ctrl+Z | **Undo** – vrátí poslední potvrzenou úpravu projektu (mimo textová pole) |
| Ctrl+Y, Ctrl+Shift+Z | **Redo** – znovu provede vrácenou úpravu (mimo textová pole) |
| Alt+O | rozbalí nabídku **Open ▾** |
| Alt+D | **Decompile** |
| Alt+S | **Save** |
| Alt+A | **Save As…** |
| Alt+C | **Compile** |
| Alt+E | **Sheet** (export sprite sheetu) |
| Alt+G | **GIF** (export animovaného GIFu) |
| šipky | na zaměřeném oddělovači panelů: změna šířky panelu **Animations** nebo inspektoru |

Přístupové klávesy fungují jen s klávesou Alt. Samotné písmeno tlačítka panelu nástrojů nespustí, ať je aktivní
kterýkoli prvek (záložka inspektoru, seznam, tlačítko nebo plátno). Výjimkou je otevřená nabídka: v ní stačí stisknout
podtržené písmeno položky.

Zpět a znovu se týkají jen potvrzených úprav. Rozepsané koncepty (například neaplikované přechody snímku nebo ústa)
potvrdíte tlačítkem **Apply** nebo zahodíte tlačítkem **Revert**.

### Karty inspektoru

| Kde | Zkratka | Akce |
| --- | --- | --- |
| **Playback** › **Animation requests**, pole s animací | Enter | vybere animaci odpovídající napsanému textu (nebo první vyfiltrovanou) |
| tamtéž | Esc | zavře rozbalený seznam |
| **Playback** › **Sequence**, seznam kroků | Delete | **Remove step** – odebere vybraný krok |
| **States** › **Mapped animations** | Delete | **Remove mapping** – odebere vybrané přiřazení |

## Časová osa animace

Platí, když je aktivní časová osa (klikněte na snímek). Úpravy struktury snímků jsou dostupné jen v upravitelném
projektu.

| Zkratka | Akce |
| --- | --- |
| ← → | předchozí / další snímek |
| Ctrl+klik, Shift+klik | výběr více snímků (například pro **Set ticks**) |
| Ctrl+D | **Duplicate Frame** – kopie vybraného snímku za něj; obrázky a zvuky zůstávají sdílené |
| Delete | **Delete Frame** – smazání snímku (alespoň jeden snímek zůstane; snímek, na který míří větev nebo výstupní větev, smazat nejde) |
| Alt+← | **Move Earlier** – posun snímku o jedno místo dopředu |
| Alt+→ | **Move Later** – posun snímku o jedno místo dozadu |
| tažení pravého okraje snímku | změna délky snímku (2 px = 10 ms) |
| pravé tlačítko myši | místní nabídka snímku (přidání, kopie, smazání a přesun snímku, nastavení délky, reference pro porovnání, transformace a přenos opravy) |

Přehrávání ovládají tlačítka pod časovou osou; vlastní klávesové zkratky nemají.

## Navigace na plátně

Platí pro plátno Character Editoru v režimu **Preview** i **Edit**, včetně panelu reference při porovnání
**Side by side**.

| Zkratka | Akce |
| --- | --- |
| Ctrl+Plus | zvětšit o jeden stupeň |
| Ctrl+Minus | zmenšit o jeden stupeň |
| Ctrl+0 | **Actual size** – zobrazení 1:1 |
| Ctrl+9 | **Fit to view** – největší zvětšení, při kterém je vidět celé plátno |
| Ctrl+kolečko myši | zvětšení nebo zmenšení v místě ukazatele |
| kolečko myši | posun nahoru a dolů |
| Shift+kolečko myši | posun doleva a doprava |
| tažení prostředním tlačítkem | posun plátna |
| Esc | během posunu prostředním tlačítkem: zrušení posunu a návrat na původní místo |

Zvětšení je společné pro plátno i panel reference a posun obou panelů je synchronizovaný.

## Grafické úpravy

Platí v režimu **Edit** (u souboru ACS otevřeného jen pro čtení v režimu **Inspect**). Písmena nástrojů fungují v celém
okně, ale ne, když je aktivní textové pole nebo rozbalovací seznam, a ne s klávesou Ctrl nebo Alt. Stejná písmena
používá i [indexovaný editor pixelů](#indexovaný-editor-pixelů).

### Nástroje

| Zkratka | Nástroj |
| --- | --- |
| V | **Move layer** – posun vrstvy tažením |
| M | **Rectangle selection** – obdélníkový výběr |
| W | **Select by color** – výběr podle barvy |
| Shift+W | **Magic wand** – výběr souvislé oblasti stejné barvy |
| O | **Lasso** – výběr volnou rukou |
| P | **Pencil** – tužka, jednotlivé pixely |
| B | **Brush** – štětec |
| E | **Eraser** – guma (zapisuje průhledný index palety) |
| I | **Eyedropper** – převzetí barvy palety |
| G | **Flood fill** – vyplnění souvislé plochy |
| L | **Line** – čára |
| U | **Rectangle** – obrys obdélníku |
| Shift+U | **Filled rectangle** – vyplněný obdélník |

U souboru ACS otevřeného jen pro čtení fungují jen nástroje výběru (M, W, Shift+W, O).

### Výběr a štětce

| Zkratka | Akce |
| --- | --- |
| Ctrl+A | **Select all** – výběr celého plátna (když je aktivní plátno) |
| Ctrl+Shift+A | **Clear selection** – zrušení výběru |
| Ctrl+Shift+I | **Invert selection** – obrácení výběru |
| Shift+tažení, Alt+tažení | **Rectangle selection**: přidání k výběru, odebrání z výběru |
| Shift+klik, Alt+klik, Shift+Alt+klik | **Magic wand**: přidání, odebrání, průnik s výběrem |
| šipky (se Shiftem po 10 px) | posun výběru, když je aktivní plátno |
| `[` a `]` | zmenšení a zvětšení stopy štětce, gumy a štětců na kartě **Repair** |
| Alt+klik | s tužkou, štětcem a dalšími kreslicími nástroji: převzetí barvy z viditelného snímku |
| Alt+klik | s nástrojem **Clone brush** (karta **Repair**): nastavení zdroje kopírování |
| Esc | zrušení rozpracovaného tahu nebo tažení |

V posuvníku velikosti stopy mění šipky velikost o 1 px a Page Up / Page Down o 8 px.

### Vrstvy, porovnání a transformace

| Kde | Zkratka | Akce |
| --- | --- | --- |
| nástroj **Move layer**, aktivní plátno | šipky (se Shiftem po 10 px) | posun vybrané vrstvy |
| **Move layer** během tažení | Esc | zrušení posunu |
| karta **Compare**, aktivní plátno (klikněte do něj) | Page Up / Page Down | předchozí / další snímek; reference zůstává |
| karta **Transform**, aktivní plátno | šipky (se Shiftem po 10 px) | posun transformované kresby |
| karta **Transform** | Esc | **Reset** – vrácení měřítka, posunu a zrcadlení |
| **Frame Editor** › **Mouth overlays**, **Position on preview** | šipky (se Shiftem po 10 px) | posun celé sady úst |
| tamtéž, tlačítka u **Move set** | Shift+klik | posun o 10 px |

## Indexovaný editor pixelů

Okno **Indexed pixel editor** otevřete tlačítkem **Edit Pixels…** (karta **Frame Editor** nebo okno **Image
assets**) nebo dvojklikem na vrstvu. Upravuje sdílený obrázek, takže se změna projeví všude, kde se obrázek používá.
Tlačítko **?** v okně zobrazí stejný přehled zkratek.

| Zkratka | Akce |
| --- | --- |
| P | **Pencil** – tužka |
| E | **Eraser** – guma (průhledný index palety) |
| G | **Fill** – vyplnění souvislé plochy (4 sousedé) |
| L | **Line** – čára |
| U | **Rect** – obrys obdélníku |
| Shift+U | **Filled** – vyplněný obdélník |
| M | **Select** – obdélníkový výběr |
| V | **Move** – posun výběru |
| Ctrl+A | výběr celého obrázku |
| Ctrl+Shift+A | zrušení výběru |
| Ctrl+C, Ctrl+X, Ctrl+V | kopírování, vyjmutí a vložení výběru (jen v rámci tohoto obrázku) |
| Delete | vymazání výběru |
| šipky | posun čekajícího náhledu (přesunu nebo vložení) o 1 px |
| Enter | potvrzení čekajícího přesunu nebo vložení (**Apply ↵**) |
| Esc | zrušení rozpracované úpravy nebo zrušení výběru (**Cancel Esc**) |
| Ctrl+Z | zpět (historie celého projektu) |
| Ctrl+Y, Ctrl+Shift+Z | znovu (historie celého projektu) |
| tažení prostředním tlačítkem | posun obrázku |

Editor pixelů nemá štětec; klávesa B v něm nic nedělá. Vložení přepisuje všechny indexy včetně průhledného a na okrajích
obrázku se ořízne.

## Script Editor

Zkratky Script Editoru platí v celém jeho okně (v kódu, na panelu nástrojů, v seznamech vlevo, ve spodních panelech
i na scéně). Zkratky editoru kódu (Ctrl+F, Ctrl+H, Ctrl+G, F12, Ctrl+Space) stisknuté mimo kód nejdřív přesunou fokus
do kódu. Většinu příkazů pro práci s kódem nabízí i místní nabídka kódu (pravé tlačítko myši), u každého je jeho
zkratka; pravé tlačítko nejdřív přesune kurzor na místo kliknutí, pokud neklikáte do výběru.

### Soubory

| Zkratka | Příkaz |
| --- | --- |
| Ctrl+N | nový prázdný skript (**New ▾** › **Empty script**) |
| Ctrl+O | otevřít skript (**Open ▾** › **Open Script…**) |
| Ctrl+S | uložit (**Save**); u skriptu z balíčku přenese text do balíčku v Package Editoru |
| Ctrl+Shift+S | uložit jako (**As…**) |
| Ctrl+F4 | zavřít aktivní skript |
| Ctrl+Shift+O | přejít do seznamu **Procedures** (jen když skript nějakou proceduru má); šipky procházejí procedury, Enter nebo Esc vrátí fokus do kódu |

Tlačítka panelu nástrojů mají přístupové klávesy podle podtrženého písmene: Alt+N (**New ▾**), Alt+O (**Open ▾**),
Alt+S (**Save**), Alt+A (**As…**), Alt+R (**Run**), Alt+D (**Debug**), během pozastavení Alt+C (**Continue**).

### Psaní kódu

| Zkratka | Příkaz |
| --- | --- |
| Ctrl+Space | doplňování kódu (**Complete Word**); seznam se otevírá i sám po tečce a po uvozovce v názvu animace nebo stavu |
| Ctrl+Shift+Space | informace o parametrech (**Parameter Info**); otevírá se i sama po `(`, `,` a po mezeře za jménem volané procedury |
| F12 | přejít na definici jména pod kurzorem (**Go to Definition**) |
| Ctrl+G | přejít na řádek (**Go to Line…**) |
| Ctrl+F | hledat (**Find…**); v panelu hledání F3 další výskyt, Shift+F3 předchozí, Esc zavře panel |
| Ctrl+H | nahradit (**Replace…**); v řádku pro nahrazování Enter v poli **Find** hledá další výskyt, Enter v poli **Replace** nahradí a hledá dál, Esc řádek zavře |
| Ctrl+/ | zakomentovat nebo odkomentovat vybrané řádky (**Toggle Comment**) |
| Ctrl+K, Ctrl+C | zakomentovat výběr (**Comment Selection**) |
| Ctrl+K, Ctrl+U | odkomentovat výběr (**Uncomment Selection**) |
| Ctrl+Z / Ctrl+Y | zpět / znovu (Ctrl+Shift+Z v editoru kódu nefunguje, na rozdíl od grafických editorů) |
| Ctrl+X, Ctrl+C, Ctrl+V | vyjmout, kopírovat, vložit |
| Tab / Shift+Tab | odsadit / zrušit odsazení (vkládá mezery) |
| Alt+Shift+šipky, Alt+tažení myší | obdélníkový výběr |
| Ctrl+Plus, Ctrl+Minus, Ctrl+kolečko myši | zvětšit / zmenšit písmo editoru (velikost se pamatuje) |

Během běhu skriptu je kód jen pro čtení; příkazy, které text mění (nahrazování, doplňování, komentáře), jsou pak
nedostupné.


### Spuštění a ladění

| Zkratka | Příkaz |
| --- | --- |
| Ctrl+F5 | **Run**: spustit vybranou vstupní proceduru bez zarážek |
| F5 | **Debug**: spustit se zarážkami; když je skript pozastavený, **Continue** |
| Shift+F5 | **Stop**: ukončit běh |
| Ctrl+Shift+F5 | **Restart**: znovu spustit stejnou kopii skriptu jako poslední **Run** nebo **Debug** |
| F9 | zarážka na řádku s kurzorem (**Toggle Breakpoint**); klik do levého okraje přepne zarážku na kterémkoli řádku |
| F10 | **Step Over** (jen když je skript pozastavený) |
| F11 | **Step Into** (jen když je skript pozastavený) |
| Shift+F11 | **Step Out** (jen když je skript pozastavený) |

**Pause** nemá klávesovou zkratku. Je dostupné, jen když skript provádí nebo čeká uvnitř procedury; když je
pozastavení čekající, druhé kliknutí na **Pause** ho zruší.

Ve spodních panelech: na kartě **Watch** přidá Enter v poli pod seznamem nové sledování; na kartách **Breakpoints**
a **Events** dvojklik na řádek ukáže příslušný řádek v kódu.

## Package Editor

Zkratky dokumentu fungují kdekoli v okně Package Editoru, i když je kurzor v textovém poli.

| Zkratka | Příkaz |
| --- | --- |
| Ctrl+N | **New** – nový balíček |
| Ctrl+O | **Open ▾ › Open Package…** |
| Ctrl+S | **Save** |
| Ctrl+Shift+S | **Save As…** |
| Ctrl+B | **Build…** – sestavení balíčku |
| F7 | **Validate ▾ › Deep** – úplná kontrola |

| Kde | Klávesa | Co udělá |
| --- | --- | --- |
| Strom obsahu balíčku | Delete | odebere vybranou položku (jako ikona koše; skripty, které ji používají, vypíše předem) |
| Strom obsahu balíčku | Enter | otevře vybraný skript ve Script Editoru (**Open in Script editor**) |
| Karta **Diagnostics** | Enter | přejde na položku vybraného hlášení; u chyby ve skriptu otevře skript na řádku chyby (jako dvojklik) |
| Jednořádkové pole v panelu vlastností | Enter | použije zapsanou hodnotu (jinak se použije při opuštění pole) |

Tlačítka panelu nástrojů mají přístupové klávesy s Alt: Alt+N **New**, Alt+O **Open ▾**, Alt+S **Save**, Alt+A
**Save As…**, Alt+D **Add ▾**, Alt+V **Validate ▾**, Alt+B **Build…**. V otevřené nabídce vyberete položku podtrženým
písmenem, například v nabídce **Validate ▾** klávesami S, C, D (**Structure**, **Content**, **Deep**) nebo v nabídce
**Add ▾** klávesou R (**Resource files…**) a T (**New text resource**).

Package Editor nemá příkaz Zpět (Undo). Odmítnutá úprava (například druhá varianta ve stejném jazyce) se ale vůbec
neprovede, a kdo si chce stav uchovat, uloží si kopii příkazem **Save As…**.
