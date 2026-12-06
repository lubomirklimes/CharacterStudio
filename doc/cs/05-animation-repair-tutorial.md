# Hromadný import, zarovnání a opravy snímků

Animace pro postavičku často nevznikají najednou a ne vždy jsou bez chyb: jedna je nakreslená v jiné velikosti, v jiné
postavička na jednom snímku poskočí nebo se na několika snímcích objeví skvrna. V tomto návodu takovou animaci
naimportujete, srovnáte ji s ostatními a její snímky opravíte.

Návod má dvě samostatné části:

1. [Import a zarovnání](#část-1-import-a-zarovnání) – hromadný import GIFů, hlavní animace (master), měřítko
   a základní linie.
2. [Kontrola a opravy snímků](#část-2-kontrola-a-opravy-snímků) – porovnání snímků, diagnostika, transformace,
   oprava oblasti podle referenčního snímku, přenos opravy na další snímky, kreslicí nástroje a opravy z nálezů.

Návod zabere přibližně 60 minut. Předpokládá, že znáte [4. návod](04-edit-character-tutorial.md).

## Co budete potřebovat

- CharacterStudio.
- [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs).
- [`doc/examples/gif/Idle-ClosedMouth.gif`](../examples/gif/Idle-ClosedMouth.gif) – zdrojový GIF klidové animace
  pandy.
- [`doc/examples/character/Breathe.gif`](../examples/character/Breathe.gif) – nová animace „nádech“, kterou připravil
  někdo jiný. Je to záměrně vadný soubor vytvořený pro tento návod:
  - panda je nakreslená o 20 % větší a stojí níž než v ostatních animacích,
  - snímek 6 je posunutý doprava,
  - na snímcích 9 až 11 je na levém uchu světlá skvrna,
  - na snímku 13 jsou vlevo od pandy tři tmavé tečky.
- Pracovní složku, například `D:\Tutorial`. Zkopírujte do ní `Panda.acs` a vytvořte v ní podsložku `Import05`, do které
  zkopírujte oba GIFy.

Na konci návodu budete mít projekt `Panda05` s opravenou animací `Breathe`.

> **Důležité:** Nástroje kontroly a oprav pracují s pravidly a odhady. Pomohou vám vady najít a navrhnou opravu, ale
> nezaručí, že je animace bez chyb. Některé vady nenajdou a některé nálezy nebudou vadami. Každou navrženou opravu si
> před potvrzením prohlédněte.

## Část 1: Import a zarovnání

### 1. Projekt pro import

Otevřete `Panda.acs`, klikněte na **Decompile** a v dialogu **New project folder** pojmenujte projekt `Panda05`
(postup ukazuje [4. návod](04-edit-character-tutorial.md#2-dekompilace-do-projektu)). Hromadný import pracuje jen
s upravitelným projektem; pokud máte projekt `Panda-v2` ze 4. návodu, můžete použít i ten.

### 2. Výběr animací

1. V panelu **Animations** klikněte na ikonu **Import Animations from Folder…** (druhá ikona ve druhé řadě; popis se
   zobrazí po najetí myší). Otevře se průvodce **Import Animations from Folder** se čtyřmi kroky.
2. V kroku 1 **Select animations** klikněte na **Choose folder…** a vyberte složku `Import05`.
3. V seznamu jsou dva GIFy. Název animace se odvozuje z názvu souboru (jen písmena a číslice):
   - `Breathe` – nová animace,
   - `IdleClosedMouth` – přepište název na `Idle`. Protože animace `Idle` už existuje, objeví se ve sloupci **Action**
     zaškrtnutá volba **Replace**: snímky existující animace se nahradí a žádná kopie nevznikne.

Proč importovat i `Idle`, která už v postavičce je? Průvodce zarovnává všechny animace podle jedné *hlavní animace*
(master) a ta musí být mezi importovanými soubory. `Idle-ClosedMouth.gif` je GIF, ze kterého `Idle` vznikla, takže se
`Idle` importem nezmění.

Soubory PNG průvodce neimportuje, jen je vypíše. Obrázky se importují v okně **Image assets**
([4. návod](04-edit-character-tutorial.md#6-import-obrázků-víčka)).

### 3. Hlavní animace, měřítko a základní linie

Klikněte na **Next**. Krok 2 **Alignment** určuje, jak velká bude postavička a kde bude stát.

1. Zrušte zaškrtnutí **Keep GIF size and placement (no scaling)**. Průvodce tuto volbu předvyplnil, protože oba GIFy
   mají stejný rozměr plátna jako panda (512 × 512). Pro animace, které už jsou nakreslené přesně pro plátno
   postavičky, je to správná volba. `Breathe.gif` ale tento předpoklad nesplňuje.
2. V části **Character** nastavte (po zrušení volby jsou v polích obecné výchozí hodnoty, například **Height** 200,
   které je potřeba přepsat):
   - **Master** `Idle` (průvodce mohl předvybrat `Breathe`) a **Master frame** 1 – velikost a poloha pandy na prvním snímku `Idle` je vzor pro ostatní
     animace,
   - **Height** `340` px – výška pandy na vzorovém snímku,
   - **Canvas** `512` × `512` – plátno postavičky zůstane stejné,
   - **Anchor** `256` a `426` – vodorovný střed pandy a *základní linie*, na které panda stojí (spodní okraj
     chodidel),
   - **Scaling** **Nearest**.

   S těmito hodnotami zůstane `Idle` přesně tam, kde byla, s měřítkem 1,00.
3. V pravé části vyberte animaci `Breathe`. Volba **Match by** je **Auto**: měřítko se odvodí z viditelné výšky pandy
   na referenčním snímku (**Reference frame** 1). Náhled ukazuje `Breathe` přes průsvitný obrys vzorového snímku
   a obě pandy se kryjí. Pod volbami je shrnutí, například *Scale 0.833 (VisibleHeight)*. Tlačítkem ▶ si přehrajete celou
   zarovnanou animaci.
4. Klikněte na **Compare all**. Náhled ukáže referenční snímky všech importovaných animací vedle sebe na společné
   základní linii. Tak rychle poznáte animaci, která vybočuje velikostí nebo polohou.

![Krok Alignment s animací Breathe](../images/character/batch-alignment.png)

**Nearest** nebo **Smooth**? Metoda **Nearest** zachovává tvrdé pixely a hodí se pro kresbu, kterou někdo zvětšil
zdvojováním pixelů – to je případ `Breathe.gif`, takže se po zmenšení vrátí původní pixely a barvy. **Smooth**
při zmenšení průměruje barvy, což je lepší pro kresbu zmenšovanou z vysokého rozlišení; volba **Keep dark outline on
edges** pak zajistí, že se na okraji neztratí tmavý obrys. Rozdíl uvidíte v posledním kroku ve sloupci **Colors**.

Pokud by některá animace potřebovala doladit, slouží k tomu pole **Scale** (úprava v procentech nad automatické
měřítko) a **Offset** (posun celé animace). Všechny snímky jedné animace se posouvají a zvětšují společně, takže pohyb
uvnitř animace zůstane zachovaný.

### 4. Úprava obrázků a paleta

Klikněte na **Next**. Krok 3 **Image processing** čistí pozadí a převádí barvy do palety.

1. Volbu **Remove the solid background** nechte vypnutou, oba GIFy už mají průhledné pozadí. U GIFů s jednobarevným
   pozadím ji zapněte; pomocí **Tolerance**, **Defringe rings** a **Remove specks up to** se zbavíte pozadí, světlého
   lemu i drobných zbytků.
2. V části **Palette** zvolte **Keep the current palette**. Barvy nových obrázků se převedou na nejbližší barvy
   současné palety pandy a stávající obrázky se nezmění. Výchozí volba **Rebuild the character palette** by sestavila
   novou paletu ze všech animací a převedla do ní i všechny dosavadní obrázky.
3. V náhledu vyberte `Breathe` a podívejte se na snímek na černém pozadí (**After, on black**). Na tmavém pozadí je
   nejlépe vidět světlý lem kolem postavičky.

### 5. Kontrola a import

Klikněte na **Next**. Krok 4 **Review & import** shrnuje, co se stane:

- Tabulka ukazuje pro každou animaci akci (`New` nebo `Replace`), počet snímků, časování, měřítko (u `Breathe`
  `0.83x`, u `Idle` `1.00x`), podíl přesně převedených barev (s metodou **Nearest** `100% exact`) a výsledky kontrol
  (`OK`).
- **Suggested states (applied only when checked)**: průvodce podle názvu navrhuje přidat `Breathe` ke stavu
  klidové animace (*Name suggests idle/breathing animation*). Protože postavička stav `IdlingLevel1` už má, průvodce ho
  ukazuje pod tímto názvem a přiřazení se k němu přidá. Návrh nechte zaškrtnutý; panda pak bude při nečinnosti
  vybírat mezi `Idle` a `Breathe`. Průvodce navrhuje jen podle jasných názvů a stavy `Showing` a `Hiding` nenavrhuje
  nikdy.
- **Remove images no longer used** odstraní obrázky, které po importu žádná animace nepoužívá (zde staré obrázky
  `Idle`).

Pod tabulkou je shrnutí, například *1 new, 1 replaced animations · canvas 512×512 → 512×512 · current palette kept ·
1 state mapping(s). One Undo step.* Klikněte na **Import**. Celý import je jeden krok zpět (Ctrl+Z). Nastavení průvodce se uloží do projektu (ne do
zkompilovaného souboru ACS), takže ho při dalším importu do stejné postavičky najdete předvyplněné.

Vyberte `Breathe` a přehrajte ji. Panda je stejně velká jako v `Idle` a stojí na stejném místě. Vady uvnitř animace ale
zůstaly: snímek 6 poskočí, ucho na snímcích 9 až 11 je zašpiněné a na konci se vlevo mihnou tečky. Ty opravíte ve
druhé části.

## Část 2: Kontrola a opravy snímků

Všechny nástroje této části najdete v režimu **Edit** (přepínač nad plátnem). Pod přepínačem jsou karty **Tools**,
**Compare**, **Transform**, **Repair** a **Diagnostics**; výsledky diagnostiky se zobrazují na kartě **Findings**
v inspektoru vpravo.

Pro detailní práci se hodí zvětšení: Ctrl+kolečko myši zvětšuje a zmenšuje plátno v místě ukazatele, Ctrl+0 zobrazí
plátno 1:1 a Ctrl+9 celé. Posouvat se můžete kolečkem (se Shiftem vodorovně) nebo tažením prostředním tlačítkem myši.
Další zkratky jsou v [přehledu klávesových zkratek](reference/keyboard-shortcuts.md).

### 6. Porovnání snímků

1. Vyberte animaci `Breathe`, klikněte na **Frame 1** a přepněte se do režimu **Edit**. Otevřete kartu **Compare**.
2. Výchozí pohled je **Onion skin** proti referenci **Previous frame**: aktuální snímek se kreslí přes předchozí,
   aktuální načerveno a reference namodro (volba **Tint**). Kde se obě kresby kryjí, vidíte normální barvy.
3. Klikněte do prázdné části plátna (klávesy pak patří plátnu) a procházejte snímky klávesou Page Down (Page Up jde
   zpět). U snímku 6 se obrys pandy rozdvojí:
   celá postava je posunutá. U snímku 9 uvidíte na levém uchu skvrnu, která na předchozím snímku není.
4. Vyzkoušejte i další pohledy v poli **Comparison view**:
   - **Side by side** – reference se zobrazí v samostatném panelu vedle plátna; zvětšení a posun jsou sdílené.
   - **Pixel difference** – zvýrazní jen pixely, které se liší. Pole **Tol** určuje, jak velký rozdíl barvy se ještě
     považuje za shodu.
   - **Blink** – střídá aktuální snímek a referenci, takže i malý posun „poskočí“.
5. Vraťte se na snímek 1 a klikněte na **Set current frame as reference**. Referencí je teď pevně snímek 1 a zůstane
   jí, i když budete přecházet mezi snímky (je zapnutá ikona **Lock reference** a na časové ose snímek 1 označuje
   špendlík). S pevnou referencí ukazuje **Pixel difference** na každém snímku rozdíl proti výchozí poloze.

![Onion skin na posunutém snímku 6](../images/character/compare-onion.png)

### 7. Diagnostika

Diagnostika hledá typické vady automaticky:

1. Otevřete kartu **Diagnostics**. Rozsah (**Diagnostic scope**) nechte **Current animation** a profil **General
   artwork review**. Zaškrtnuté kategorie (**Structure**, **Regions**, **Spatial**, **Temporal**, **Continuity**)
   nechte, jak jsou.
2. Klikněte na **Analyze**. Analýza projekt nemění. Inspektor se přepne na kartu **Findings** s nálezy a na časové
   ose se objeví barevné tečky u dotčených snímků.

U `Breathe` uvidíte tyto nálezy:

| Nález | Snímek | Co znamená |
| --- | --- | --- |
| **Position jitter** (`dx +5`) | 6 | postava na jednom snímku krátce poskočí, zatímco sousední snímky souhlasí |
| **Small disconnected component** (3×) | 13 | malé osamocené skupinky pixelů mimo kresbu |

Každý nález má závažnost (Errors, Warnings, Suggestions, Info) a spolehlivost (confidence). Spolehlivost
Deterministic znamená přesné měření proti výslovnému očekávání; High, Medium a Low jsou slovní odhady heuristiky, ne
pravděpodobnosti. Filtrem **Confidence** můžete méně jisté nálezy skrýt, polem pro seskupení je uspořádat podle
pravidla, animace, snímku nebo závažnosti.

Všimněte si, co diagnostika nenašla: skvrnu na uchu. Pravidla nevědí, že se ucho během nádechu nemá měnit,
a skvrna trvá tři snímky, takže ji nepovažují za krátké probliknutí. Jak to diagnostice „vysvětlit“, uvidíte
v oddílu 11.

Výběrem nálezu se plátno přepne na příslušný snímek a zvýrazní dotčené pixely (**Show evidence**). Tlačítka
v podrobnostech nálezu umí pixely vybrat (**Select pixels**), otevřít porovnání (**Compare**) nebo přejít na kartu oprav
(**Repair tab**).

### 8. Posunutý snímek: transformace

Posun opravíte na kartě **Transform**. Nejrychleji se tam dostanete z nálezu:

1. Na kartě **Findings** vyberte nález **Position jitter**. V části **Repair** je jediná metoda, **Open Transform**.
2. Klikněte na **Preview…**. Otevře se karta **Transform** s rozsahem **Current frame** a s navrženou opravou; stavový
   řádek ohlásí *Transform: the suggested correction -5, 0 px is previewed…*. Na plátně vidíte posunutou kresbu
   s úchyty transformace.
3. Klikněte na **Apply**. Transformace je jeden krok zpět. Protože jde o čistý posun, CharacterStudio jen změní posun
   vrstvy a pixely nepřepočítává (*1 moved without resampling*).

Projděte snímky znovu v **Onion skin**: snímek 6 už neposkakuje.

Stejnou opravu můžete udělat ručně: na kartě **Transform** zvolte v poli rozsahu **Current frame** a do pole posunu
**X** napište `-5`, nebo kresbu posuňte šipkami (se Shiftem po 10 pixelech) či tažením na plátně. Na užším okně jsou
pole **Scale**, **X** a **Y** a další volby schované pod šipkou ▾ na konci lišty.

Karta **Transform** umí víc než posun: zvětšení (**Scale**), zrcadlení a zarovnání podle plátna nebo podle reference,
například **Reference baseline** (spodní okraj na úroveň reference) nebo **Match height** (stejná výška jako
reference). S rozsahem **Entire animation** nebo **Selected animations** tak srovnáte i celé animace, které hromadným
importem neprošly. Varování upozorní, pokud by se část kresby dostala mimo plátno. Klávesa Esc vrátí rozpracovanou
transformaci na výchozí hodnoty.

### 9. Skvrna na uchu: oprava podle reference

Ucho se během nádechu nehýbe, takže jeho správná podoba je na snímku 1.

#### Ruční pokus

Nejdřív si vyzkoušejte kreslicí nástroje:

1. Vyberte **Frame 9** a otevřete kartu **Tools**.
2. Zvolte **Eyedropper** (I) a klikněte na tmavou část ucha vedle skvrny. V poli aktivní barvy (**Active palette
   index**) se ukáže převzatá barva a její číslo v paletě. Kreslicí nástroje zapisují vždy barvu palety, takže do
   postavičky nikdy nepřibude barva, kterou paleta nemá.
3. Zvolte **Brush** (B), velikost stopy upravte klávesami `[` a `]` a skvrnu přemalujte. Stavový řádek ukazuje
   souřadnice a index palety pixelu pod ukazatelem.

Výsledek je tmavá plocha, ale ucho má jemné stínování, které se štětcem obtížně napodobuje. Vraťte úpravu zpět
(Ctrl+Z, každý tah je jeden krok) a opravte ucho přesněji, zkopírováním ze snímku 1.

Volba **Edit all uses** v liště nástrojů určuje, co se stane se sdíleným obrázkem. Ve výchozím stavu (vypnuto) dostane
upravovaný snímek vlastní kopii obrázku a ostatní snímky se nezmění. Se zapnutou volbou se změní obrázek všude, kde se
používá. Snímky `Breathe` mají každý vlastní obrázek, takže tady na volbě nezáleží; u `Idle`, kde se obrázky ve druhé
polovině animace opakují, ano.

#### Pojmenovaná oblast

Oblast ucha si uložte, abyste ji mohli použít na všech snímcích:

4. Na kartě **Tools** zvolte **Rectangle selection** (M) a nakreslete tažením výběr kolem levého ucha (zhruba od bodu
   158, 90 do 192, 118; souřadnice ukazuje stavový řádek). Ovládací prvky výběru jsou na liště pod nástroji; na
   užším okně je najdete pod šipkou ▾ na jejím konci. Kliknutím na souřadnice výběru tam můžete zadat i přesné
   hodnoty **X**, **Y**, **W** a **H**.
5. V nabídce pojmenovaných oblastí (tlačítko vedle seznamu oblastí) zvolte **Save Selection as New Region…** a v okně
   **Save Region Preset** oblast pojmenujte `Left ear`. Oblasti se ukládají s projektem a zvolením oblasti se vybere na všech kartách.

#### Oprava jednoho snímku z reference

6. Otevřete kartu **Repair**. Referencí je pořád pevně snímek 1 z kroku 6.
7. Klikněte na **Copy Region**. Náhled ukáže snímek 9 s oblastí zkopírovanou z reference; stavový řádek ohlásí
   rozsah změny, například *125 px change on layer 1*. Přepínačem **Changes**
   zobrazíte, co se změní proti současnému snímku, přepínačem **Remaining**, co se bude od reference lišit i potom.
   Volba **All pixels (incl. transparent)** kopíruje i průhledné pixely, takže odstraní i výstupky přes okraj kresby.
8. Klikněte na **Apply**.

#### Přenos opravy na další snímky

9. V části pro přenos oprav klikněte na **Copy repair**. CharacterStudio si zapamatuje poslední dokončenou úpravu jako
   opravu, kterou lze použít znovu.
10. Klikněte na **Propagate…**. Okno **Propagate Repair** ukáže opravu na všech snímcích rozsahu (**Frames**, výchozí
    **Entire animation**). Shrnutí nahoře říká *12 target frame(s): 2 compatible, 10 already repaired, 0 with
    conflicts*; v seznamu jsou snímky 10 a 11 se stavem **Compatible**. Zkontrolujte je a klikněte na **Apply to
    selected**. Oba snímky se opraví jedním krokem zpět.

![Kontrola přenosu opravy](../images/character/repair-propagate.png)

#### Ověření

11. S vybranou oblastí `Left ear` klikněte na kartě **Repair** na **Analyze region**. Oblast se porovná s referencí na
    každém snímku rozsahu a výsledek se ukáže na časové ose barevným proužkem pod náhledem snímku. Stavový řádek ohlásí
    *12 frames analyzed…: 12 match, 0 differ* a proužky jsou zelené. Tlačítky **Previous different frame** a **Next different frame** byste přeskakovali mezi
    snímky, které se liší.

Když je poškozených snímků víc, je pohodlnější jiný postup: po **Analyze region** klikněte na **Review…**. Okno
**Repair Region in Frames** ukáže všechny odlišné snímky najednou s navrženou opravou a s upozorněním na riziko,
například když rozdíl pokračuje přes okraj oblasti a kresba se tam pravděpodobně hýbe. Volbou **Skip risky frames**
takové snímky vynecháte, **Apply to selected** opraví vybrané snímky jedním krokem zpět a **Review each changed frame**
vás provede snímky jeden po druhém (**Apply**, **& Next**, **Skip**).

Pro drobné ruční opravy slouží štětce na kartě **Repair**: **Restore brush** maluje pixely reference na stejné místo
a **Clone brush** kopíruje kresbu z místa, které zvolíte Alt+kliknutím.

Jiný druh vady – například světlý lem nebo nesprávný odstín v celé animaci – opravíte náhradou barvy na kartě **Tools**:
nastavte, které pixely se mají vybrat (**Color matching**: přesný index, přesná barva, podobná barva s tolerancí nebo
průhlednost), kde (**Color selection limit**: celé plátno, výběr nebo pojmenovaná oblast) a čím se nahradí (**Replace
with**: aktivní barva palety, průhlednost nebo pixely reference). Rozsahem **Replace scope** určíte snímky a tlačítkem
**Replace…** zobrazíte náhled; u více snímků nejdřív okno kontroly. Teprve **Apply** změnu provede.

### 10. Tečky: oprava z nálezu

1. Na kartě **Findings** vyberte první nález **Small disconnected component** a s klávesou Ctrl další dva.
2. V části **Repair** zvolte metodu **Remove (transparent)** a klikněte na **Preview…**. Plátno ukáže snímek 13 bez
   teček a stavový řádek ohlásí *Repair preview: Remove (transparent): 12 px on frame 13.*
3. Klikněte na **Apply**. Animace se po opravě znovu analyzuje a seznam nálezů je prázdný.

Tytéž tečky byste odstranili i ručně nástrojem **Eraser** (E), který zapisuje průhlednou barvu palety.

Nález, který vadou není, nemusíte opravovat. **Suppress finding** ho uloží jako potlačený; znovu se objeví, jen když se
pixely na tom místě změní. **Ignore** nález skryje do konce práce s projektem a **Suppress rule** vypne celé pravidlo
pro danou animaci (znovu ho zapnete v **Diagnostics** › **Settings…** › **Suppressions**).

Zkuste si rozsah **Entire character**. Diagnostika najde nálezy i v ostatních animacích pandy, například drobné
průhledné otvory v tlapce animace `Greet` (**Transparent hole**) nebo několik zbloudilých pixelů u tlapky v `Wave`.
U každého nálezu se podívejte na snímek a rozhodněte sami, zda jde o vadu, kterou chcete opravit.

### 11. Očekávání pro oblast a závěrečná kontrola

Aby diagnostika příště skvrnu na uchu odhalila sama, řekněte jí, že se ucho v této animaci nemá měnit:

1. Na kartě **Diagnostics** otevřete šipkou ▾ na konci druhé lišty volby zobrazení a očekávání. Zvolte oblast
   `Left ear`, režim **Static** a klikněte na **Expect**. Očekávání se uloží do profilu diagnostiky v projektu;
   vestavěný profil se přitom nejdřív zkopíruje jako vlastní a v poli profilu se objeví **General artwork review
   (custom)**.
2. Nastavte rozsah zpět na **Current animation** a klikněte na **Analyze**. `Breathe` by teď neměla mít žádný nález.
   Kdyby se do ucha znovu dostala skvrna, ohlásí ji pravidlo **Static region inconsistency** se spolehlivostí
   Deterministic.

Pravidla, prahy, očekávané oblasti, pózy a smyčky nastavíte podrobně tlačítkem **Settings…** na kartě **Diagnostics**
(okno **Diagnostic Profile**). Nastavení diagnostiky se ukládá s projektem a do souboru ACS se nekompiluje.

Projekt uložte (Ctrl+S). Pokud chcete výsledek vidět v běžící postavičce, zkompilujte ho (**Compile**, například do
`Panda05.acs`) a podívejte se, jak panda při nečinnosti střídá `Idle` a `Breathe`
([6. návod](06-character-behavior-tutorial.md#1-stavy-a-více-animací-pro-jeden-stav)).

## Kam dál

- [4. návod](04-edit-character-tutorial.md): úpravy snímků, vrstev a obrázků v existující postavičce.
- [6. návod](06-character-behavior-tutorial.md): stavy, přechody, mluvení a zvuky.
- [Klávesové zkratky](reference/keyboard-shortcuts.md): kreslicí nástroje, výběr a navigace na plátně.
- [Soubory a nastavení](reference/files-and-settings.md): projekt, paleta, průhledný index a velikost plátna.
