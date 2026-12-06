# Upravujeme existující postavičku a její animace

V tomto návodu vezmete hotovou pandu z [prvního návodu](01-character-tutorial.md), vytvoříte z ní upravitelný projekt
a přidáte jí novou animaci `WaveWink`: panda zamává a na konci mrkne. Cestou si vyzkoušíte práci se snímky, vrstvami
a obrázky, přidáte české jméno a popis postavičky, zkontrolujete projekt a zkompilujete nový soubor ACS, aniž byste
změnili ten původní.

Návod zabere přibližně 45 minut.

## Co budete potřebovat

- CharacterStudio.
- Hotovou pandu [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) (nebo `Panda.acs` z prvního
  návodu).
- Dva malé obrázky víčka pro mrknutí ze složky [`doc/examples/character`](../examples/character/):
  `wink-half.png` (přivřené oko) a `wink-closed.png` (zavřené oko). Oba mají rozměr 36 × 43 pixelů a používají jen barvy
  palety pandy.
- Pracovní složku, například `D:\Tutorial`. Zkopírujte do ní `Panda.acs` a oba obrázky.

Na konci návodu budete mít v pracovní složce projekt `Panda-v2` a soubor `Panda-v2.acs`. Původní `Panda.acs` zůstane
beze změny.

## 1. Otevření souboru ACS jen pro čtení

1. V okně **Start Window** klikněte na **Open…** (nebo v Character Editoru použijte **Open ▾** › **Open File…**,
   Ctrl+O) a vyberte `Panda.acs`.
2. Postavička se otevře jen pro čtení. Poznáte to podle několika věcí:
   - stavový řádek začíná textem **Original ACS**,
   - přepínač nad plátnem nabízí místo **Edit** volbu **Inspect** a vedle něj je ikona zámku (**Read-only ACS**; na
     širokém okně i s textem),
   - na kartě **Frame Editor** jsou jen údaje o vybraném snímku (**Sound**, **Exit route**, **Branches**), věta
     *Original ACS files are read-only.* a tlačítko **Decompile…**,
   - časová osa nemá nad sebou lištu s tlačítky pro úpravy snímků.

Soubor ACS si přesto můžete důkladně prohlédnout: přehrávat animace, procházet snímky, zjistit délky snímků a na kartě
**Properties** si přečíst údaje o postavičce. Režim **Inspect** nabízí karty **Tools** (jen nástroje výběru),
**Compare** a **Diagnostics**, takže snímky můžete porovnávat i analyzovat; kreslicí nástroje a karty **Transform**
a **Repair** jsou neaktivní. Nic z toho soubor nemění.

## 2. Dekompilace do projektu

Aby šla postavička upravovat, musíte z ní vytvořit projekt, tedy složku s upravitelnými daty. Tomuto kroku se říká
*dekompilace*.

1. Na panelu nástrojů klikněte na **Decompile**.
2. Otevře se dialog **New project folder**. Jako **Parent folder** nechte pracovní složku a v poli **Project folder
   name** ponechte navržený název `Panda-project`. Klikněte na **Create project**.
3. CharacterStudio vytvoří novou složku, uloží do ní projekt, znovu ho načte a ohlásí ve stavovém řádku
   *Decompiled and independently loaded: …*. Stavový řádek teď začíná textem **Editable project** a nad časovou osou se
   objevila lišta s tlačítky pro úpravy snímků.

Dekompilace nikdy nepřepíše existující složku a soubor `Panda.acs` nezmění. Kdybyste projekt potřebovali znovu, můžete
ho z původního souboru vytvořit kdykoli znovu.

## 3. Save a Save As

Složku `Panda-project` si ponecháte jako věrnou kopii původní postavičky a upravovat budete její kopii:

1. Klikněte na **Save As…** (Ctrl+Shift+S).
2. V dialogu **New project folder** přepište navržený název `Panda-project-edited` na `Panda-v2` a klikněte na
   **Create project**.
3. Stavový řádek ohlásí *Saved and standalone-validated: …*. Od této chvíle pracujete s projektem `Panda-v2`;
   složka `Panda-project` zůstala beze změny.

Tlačítko **Save** (Ctrl+S) pak ukládá změny do právě otevřeného projektu. Neuložené změny poznáte podle hvězdičky
v záhlaví okna a textu *\* (unsaved)* ve stavovém řádku. Podrobnosti o ukládání najdete v kapitole
[Soubory a nastavení](reference/files-and-settings.md#save-a-save-as).

## 4. Nová animace jako kopie existující

Animaci `Wave` nebudete měnit. Uděláte si její kopii a upravíte tu:

1. V seznamu **Animations** vyberte `Wave`.
2. Klikněte na tlačítko **Duplicate animation** (druhé tlačítko v horní řadě). Dialog **Duplicate animation** navrhne
   název `Wave copy`; potvrďte ho tlačítkem **Duplicate**. Kopie má stejné snímky a sdílí s originálem obrázky i zvuky.
3. S vybranou kopií klikněte na **Rename animation**, napište `WaveWink` a potvrďte tlačítkem **Rename**.

Pod seznamem se zobrazí výsledek poslední akce, například *Renamed to 'WaveWink'.* Názvy animací musí být jedinečné bez
ohledu na velká a malá písmena. Seznam je vždy řazený podle abecedy; pořadí animací v souboru se tím nemění.

Vyzkoušejte si i mazání: vyberte `Greet` a klikněte na **Delete animation**. Smazání se neprovede, protože animaci
používá stav `Showing`. Pod seznamem se objeví zpráva *Cannot delete animation 'Greet': mapping 1 of state
'Showing' references it.* Animace, na kterou nic neodkazuje,
se smaže; zpět ji vrátíte tlačítkem zpět (Ctrl+Z).

## 5. Snímky: přidání, kopie, přesun a smazání

Mrknutí přidáte na konec animace. Výsledkem bude pět posledních snímků: otevřené oko, přivřené, zavřené, přivřené
a znovu otevřené.

1. Vyberte animaci `WaveWink`, posuňte časovou osu doprava a klikněte na poslední snímek, **Frame 33**.
2. Stiskněte Ctrl+D (**Duplicate frame**). Za snímek 33 přibude jeho kopie **Frame 34**. Stejnou akci najdete na liště
   nad časovou osou i v místní nabídce snímku (pravé tlačítko myši, **Duplicate Frame**).
3. Zkuste i prázdný snímek: v místní nabídce snímku 34 zvolte **Add Frame After**. Nový snímek 35 nemá žádnou vrstvu,
   a proto podle karty **Frame Editor** dál zobrazuje předchozí obrázek (*No layers — this frame keeps showing the
   previous image.*). Tento snímek nepotřebujete: s vybraným snímkem 35 stiskněte Delete (**Delete Frame**).

Klávesy Ctrl+D, Delete, Alt+← a Alt+→ fungují, když je aktivní časová osa (stačí kliknout na snímek). Šipky vlevo
a vpravo přecházejí mezi snímky. Smazat nejde poslední zbývající snímek animace ani snímek, na který míří větev nebo
výstupní větev jiného snímku ([6. návod](06-character-behavior-tutorial.md)).

## 6. Import obrázků víčka

Víčka jsou samostatné malé obrázky. Do postavičky je naimportujete v okně **Image assets**:

1. Na kartě **Frame Editor** klikněte v části **Layers** na **Image Assets…**.
2. V části **Import PNG files as new images** klikněte na **Choose PNG files…** a vyberte oba soubory, `wink-half.png`
   i `wink-closed.png`.
3. Zkontrolujte volby převodu:
   - **Exact palette colors only** – každá neprůhledná barva PNG už musí v paletě postavičky existovat. Oba obrázky
     byly připravené z barev pandy, takže převod je přesný. U vlastních obrázků můžete zvolit **Convert to nearest
     palette color**; paleta se nikdy nemění.
   - **Refuse partial alpha** – soubor ACS zná jen úplně průhledné a úplně neprůhledné pixely. Obrázky s
     poloprůhlednými okraji odmítne; volbou **Opaque when alpha ≥** je převedete podle prahu.
   - **Trim transparent margins** nechte vypnuté. Ořezání průhledných okrajů by posunulo začátek obrázku a museli byste
     upravit posun vrstvy.
4. V náhledu **PNG samples** a **Indexed conversion** zkontrolujte, že se nic neobjevilo purpurově (purpurové jsou pixely,
   které by převod odmítl), a klikněte na **Apply import**.

![Okno Image assets s importem dvou PNG](../images/character/image-assets.png)

V knihovně přibudou dva nové obrázky pojmenované podle souborů: `wink-half` a `wink-closed`. Import nemění žádný
snímek ani paletu a celý je jedním krokem zpět. Okno zavřete.

Každý obrázek v knihovně je sdílený: může ho používat libovolný počet vrstev a snímků. Proto okno nabízí
**Duplicate** (kopie, kterou můžete upravit, aniž by se změnila ostatní použití) a **Edit Pixels…** (úprava, která se
projeví všude, kde se obrázek používá). V části **New blank image** vytvoříte prázdný průhledný obrázek zadaného
rozměru, **Use on selected layer** zobrazí vybraný obrázek ve vybrané vrstvě snímku a **Use for mouth shape** ho
nabídne pro tvar úst ([6. návod](06-character-behavior-tutorial.md#8-ústa-animace-pro-mluvení)). Editor pixelů je popsaný v [5. návodu](05-animation-repair-tutorial.md);
klávesové zkratky najdete v [přehledu zkratek](reference/keyboard-shortcuts.md#indexovaný-editor-pixelů).

## 7. Vrstvy: víčko přes obličej

Snímek může skládat obraz z několika *vrstev*. Každá vrstva zobrazuje jeden obrázek z knihovny na zadaném místě
(**X**, **Y** v pixelech plátna). Panda má v každém snímku jednu vrstvu s celou postavou; víčko přidáte jako druhou
vrstvu nad ni.

1. V časové ose vyberte **Frame 34**.
2. V části **Layers** klikněte na první ikonu (**Add layer**, popis *Add a layer showing a chosen image*) a v nabídce **Add layer showing…** zvolte
   `wink-half`. Nová vrstva se vloží na první řádek, tedy dopředu, a začíná na souřadnicích 0, 0 – víčko je zatím
   v levém horním rohu plátna.
3. S vybranou novou vrstvou napište do pole **X** hodnotu `277`, ale ještě nepotvrzujte. Všimněte si, že tlačítka
   **Save** a **Compile** zešedla: rozepsaná hodnota je zatím jen *koncept* (draft), který se do projektu nezapsal.
   Klávesou Esc koncept zahodíte a pole vrátí původní hodnotu.
4. Napište znovu `277` do pole **X** a `180` do pole **Y** a potvrďte klávesou Enter. Víčko teď přesně zakrývá pravé
   oko pandy.

![Vrstva víčka v části Layers](../images/character/edit-layers.png)

Vyzkoušejte si pořadí vrstev: tlačítkem **Draw layer later** (šipka dolů) přesunete víčko pod tělo pandy a víčko
zmizí, protože ho tělo zakryje. Tlačítkem **Draw layer earlier** (šipka nahoru) ho vrátíte dopředu. První řádek
v seznamu je vždy vpředu.

Vrstvy můžete posouvat i přímo na plátně: v režimu **Edit** zvolte nástroj **Move layer** (V) a vrstvu přetáhněte nebo
posuňte šipkami (se Shiftem po 10 pixelech). Další tlačítka v části **Layers** vybranou vrstvu zkopírují (**Duplicate
layer**) nebo odeberou (**Remove layer**); odebráním vrstvy se obrázek z knihovny nesmaže.

### Zpět, znovu a koncepty

Každá potvrzená úprava je jeden krok v historii projektu:

- Ctrl+Z vrátí posun vrstvy zpět na 0, 0, Ctrl+Y (nebo Ctrl+Shift+Z) ho znovu provede. Stejné akce mají tlačítka se
  šipkami na panelu nástrojů. Klávesové zkratky nefungují, když je kurzor v textovém poli; tam Ctrl+Z vrací psaní.
- Hodnoty, které se potvrzují klávesou Enter (délka snímku, **X** a **Y**, jméno postavičky), se při odchodu z pole
  také potvrdí. Esc rozepsanou hodnotu zahodí.
- Některé části inspektoru shromažďují více změn najednou a mají vlastní tlačítka **Apply** a **Revert**: přechody
  snímku, ústa a návrat animace ([6. návod](06-character-behavior-tutorial.md)). Dokud koncept nepotvrdíte nebo
  nezahodíte, nejde projekt uložit ani zkompilovat (tlačítka **Save** a **Compile** jsou šedá). Pod sekcemi karty
  **Frame Editor** se přitom zobrazí oranžová poznámka, co je potřeba udělat, například *Layer draft - Apply or
  reselect the layer before saving.*

## 8. Náhrada obrázku a přesun snímku

Zavřené oko vytvoříte z kopie snímku s přivřeným okem:

1. S vybraným snímkem 34 stiskněte Ctrl+D. Vznikne snímek 35 se stejnými dvěma vrstvami.
2. Ve snímku 35 vyberte v části **Layers** vrstvu víčka (první řádek) a v poli **Replace image** zvolte `wink-closed`.
   Náhrada platí hned a je jedním krokem zpět. Posun **X**, **Y** zůstává, protože oba obrázky víčka mají stejný
   rozměr.
3. Znovu vyberte snímek 34 a stiskněte Ctrl+D. Kopie přivřeného oka se vloží hned za snímek 34, tedy před zavřené oko.
   Přesuňte ji o jedno místo doprava klávesami Alt+→ (**Move Later**). Pořadí je teď: 34 přivřené, 35 zavřené,
   36 přivřené.
4. Nakonec vyberte snímek 33 (otevřené oko), stiskněte Ctrl+D a novou kopii (snímek 34) přesuňte na úplný konec:
   třikrát stiskněte Alt+→. Animace končí snímkem 37 s otevřeným okem.

Přesun snímků mění jen jejich pořadí; obrázky, zvuky a ostatní nastavení snímků zůstávají. Pokud některý jiný snímek
na přesouvaný snímek odkazuje větví nebo výstupní větví, CharacterStudio odkaz upraví.

## 9. Délka snímků

Mrknutí má být rychlé, zavřené oko o něco delší:

1. Kliknutím vyberte snímek 34 a s klávesou Ctrl klikněte na snímek 36. Lišta nad časovou osou ukáže **2 selected**.
2. Do pole vedle napište `6` a klikněte na **Set ticks**. Oba snímky teď trvají 60 ms.
3. Vyberte snímek 35. Na kartě **Frame Editor** napište do pole délky v záhlaví `30` a stiskněte Enter (300 ms).
4. Vyberte snímek 37. Délku tentokrát nastavte tažením pravého okraje snímku na časové ose: tažením doleva snímek
   zkracujete, doprava prodlužujete (asi 10 ms na každé 2 body obrazovky). Nastavte přibližně 200 ms; přesnou hodnotu
   `20` pak dopište do pole v záhlaví.

Spusťte přehrávání. Panda zamává, chvíli stojí a mrkne. Čas na časové ose (například `2970 ms + 60 ms`) a řádek pod
tlačítky přehrávání ukazují, kde v animaci jste.

## 10. Export animace jako GIF a sprite sheet

Hotovou animaci si můžete uložit jako obrázek, například pro web nebo pro kontrolu v jiném programu:

1. S vybranou animací `WaveWink` klikněte na panelu nástrojů na **GIF**. Dialog navrhne název podle projektu
   a animace (`Panda-v2-WaveWink.gif`); uložte soubor do pracovní složky. Stavový řádek ohlásí
   *Exported GIF WaveWink: … frames → …*. Pokud musel export něco přizpůsobit formátu GIF, připojí poznámku, například
   že snímky kratší než 20 ms prodloužil na 20 ms nebo že vynechal snímky s nulovou délkou.
2. Klikněte na **Sheet** (navržený název `Panda-v2-WaveWink.png`). Vznikne jeden PNG, ve kterém jsou všechny snímky
   animace vedle sebe v mřížce (sprite sheet). Stavový řádek ohlásí *Exported WaveWink: 37 frames → …*.

Exporty používají standardní dialog pro uložení souboru: pokud zvolíte existující soubor, dialog se zeptá, zda ho
přepsat. Jednotlivé snímky jako samostatné PNG vyexportujete z příkazové řádky příkazem `export-frames`
([CLI](reference/cli.md)).

## 11. Jméno a popis v češtině

Soubor ACS může obsahovat jméno a popis postavičky ve více jazycích. Aplikace, které postavičku používají, si
vyberou jazyk podle svého nastavení.

1. Otevřete kartu **Properties** a rozbalte část **Character**. V poli **Language** je zatím jen
   `English (United States) (1033)`.
2. Do pole vedle tlačítka **Add language** napište `cs-CZ` (nebo číselný kód `1029`) a klikněte na **Add language**.
   Přibude jazyk `Czech (Czechia) (1029)` s kopií aktuálního jména.
3. S vybraným českým jazykem ponechte **Name** `Panda` a do pole **Description** napište `Přátelská panda
   z návodů CharacterStudia.`. Potvrďte klávesou Enter.
4. Přepněte **Language** zpět na angličtinu a jako **Description** napište `A friendly panda from the CharacterStudio
   tutorials.`.

Jazyk odeberete tlačítkem **Remove**; postavička si vždy ponechá alespoň jeden.

## 12. Kontrola projektu před kompilací

CharacterStudio projekt průběžně kontroluje. Výsledek najdete na kartě **Properties** v poslední, sbalené části. Její
nadpis ukazuje shrnutí, například **Checks · No problems found**.

Vyzkoušejte, jak kontrola reaguje na chybu:

1. Na kartě **States** vyberte stav `Hiding`, v části **Mapped animations** vyberte `Goodbye` a stiskněte Delete
   (**Remove mapping**).
2. Vraťte se na kartu **Properties**. Nadpis kontrol se změní na **Checks · 1 warning**. Po rozbalení uvidíte řádek
   *No Hiding state maps to an animation; Hide removes the character without an animation.* a pod ním vysvětlení
   *The character compiles. Click a row to go to it.*
3. Klikněte na řádek. CharacterStudio přepne na kartu **States**, kde je potřeba problém opravit.
4. Mapování vraťte stisknutím Ctrl+Z.

Kontroly mají tři úrovně. Chyby (errors) brání kompilaci, protože by výsledný soubor nebyl platný. Varování
(warnings) a poznámky k běhu (runtime notes) kompilaci nebrání; upozorňují na něco, co se pravděpodobně bude
chovat jinak, než čekáte. Kontroly se týkají stavby postavičky (stavy, animace, odkazy, zvuky, paleta), ne kvality
kresby. Kresbu kontroluje karta **Diagnostics** v režimu **Edit** ([5. návod](05-animation-repair-tutorial.md)).

## 13. Uložení a kompilace nového souboru ACS

1. Klikněte na **Save** (Ctrl+S).
2. Klikněte na **Compile**. Dialog *Compile current project to a NEW ACS file* navrhne název `Panda-v2-compiled.acs`;
   změňte ho na `Panda-v2.acs` a uložte do pracovní složky.
3. Po dokončení stavový řádek ohlásí *Compiled and ACS-reader validated: …*. Během delších operací (kompilace,
   ukládání, export) je ve stavovém řádku tlačítko **Cancel**, kterým operaci zrušíte; nedokončený výstup se nezapíše.

Kdybyste omylem zvolili `Panda.acs`, CharacterStudio kompilaci odmítne a dialog otevře znovu s volným názvem
(`Panda-2.acs`); kompilace nikdy nepřepíše existující soubor ([1. návod](01-character-tutorial.md#8-kompilace-do-souboru-acs)).
Kompilace zahrnuje všechny potvrzené úpravy, i když projekt ještě není uložený.

## 14. Kontrola výsledku

1. Otevřete `Panda-v2.acs` (**Open ▾** › **Open File…**). Pokud má projekt neuložené změny, CharacterStudio se nejdřív
   zeptá, zda je uložit.
2. V seznamu **Animations** vyberte `WaveWink` a přehrajte ji.
3. Na kartě **Properties** je u souboru otevřeného jen pro čtení vidět jméno a popis prvního jazyka (angličtiny).
   Obě jazykové verze jsou v souboru uložené; když otevřete projekt `Panda-v2`, přepnete mezi nimi polem **Language**.
   Z příkazové řádky je vypíše `characterstudio inspect Panda-v2.acs` (pole `names`).

Hotovo: `Panda-v2.acs` obsahuje pět animací, mrknutí i jméno a popis ve dvou jazycích. Projekt `Panda-v2` můžete dál
upravovat a kdykoli z něj zkompilovat další verzi.

## Kam dál

- [5. návod](05-animation-repair-tutorial.md): hromadný import animací, zarovnání a opravy snímků.
- [6. návod](06-character-behavior-tutorial.md): přechody mezi animacemi, mluvení, ústa a zvuky.
- [Klávesové zkratky](reference/keyboard-shortcuts.md) a [Soubory a nastavení](reference/files-and-settings.md).
- Ověření a kompilace z příkazové řádky: [9. návod](09-cli-tutorial.md).
