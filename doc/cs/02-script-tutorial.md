# Oživujeme postavičku pomocí CharacterScript

V tomto návodu napíšete v **Script Editoru** krátký program, který pandu zobrazí, nechá ji pozdravit, dvakrát zamávat
a zase ji skryje. Program spustíte, projdete ho krok za krokem v ladicím režimu a uložíte. Na konci si ukážeme, jak
nechat dvě postavičky pracovat současně.

Návod zabere přibližně 25 minut.

## Co je CharacterScript

Postavička sama od sebe nic nedělá. Teprve skript jí říká, co a kdy má udělat: „objev se, zamávej, řekni ahoj,
zmiz“. CharacterScript je jednoduchý programovací jazyk, jehož zápis vychází z jazyka Visual Basic. Skript je obyčejný
textový soubor s příponou `.charscript`.

Skript se odkazuje na postavičku krátkým identifikátorem, například `panda`. Který soubor ACS se za tímto
identifikátorem skrývá, se určuje zvlášť:

- Samostatný skript (tento návod): identifikátor propojíte se souborem ACS v části **Bindings** Script Editoru.
  Tomuto propojení se říká propojení postavičky (anglicky *binding*).
- Skript v balíčku CharacterPack ([třetí návod](03-package-tutorial.md)): postavičku se stejným identifikátorem
  obsahuje přímo balíček, takže se nic propojovat nemusí.
- Postavička hostitele: skript může místo vlastní postavičky použít postavičku, kterou mu poskytne aplikace, ve které
  běží (`HostCharacter`). V tomto návodu ji nepotřebujeme.

## Co budete potřebovat

- CharacterStudio.
- Soubor `Panda.acs` z [prvního návodu](01-character-tutorial.md). Pokud jste první návod nedělali, zkopírujte si do
  pracovní složky hotový soubor [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs). Stačí i jiný
  soubor ACS, který má animaci `Wave` a stavy `Showing` a `Hiding`.

Hotové skripty z tohoto návodu jsou pro porovnání ve složce [`doc/examples/completed`](../examples/README.md)
(`hello-panda.charscript` a `two-pandas.charscript`).

## 1. Otevření Script Editoru

V okně **Start Window** klikněte v části **Quick Actions** na **New Script…**. Otevře se **Script Editor** s novým
skriptem `Untitled.charscript`. Script Editor můžete otevřít také kartou **Script** v horní části okna
**Start Window**.

## 2. Prohlídka Script Editoru

![Script Editor](../images/script/editor-overview.png)

1. **Panel nástrojů** – vytvoření, otevření a uložení skriptu (**New ▾**, **Open ▾**, **Save**, **As…**), kontrola
   skriptu (ikona zatržítka, *Validate*), výběr vstupní procedury, spuštění (**Run**), ladění (**Debug**) a tlačítka
   pro řízení běhu a krokování.
2. **Scripts** a **Procedures** – otevřené skripty a procedury aktuálního skriptu. Kliknutím na proceduru na ni skočíte.
3. **Bindings** a **Characters** – propojení identifikátorů postaviček se soubory ACS.
4. **Editor kódu** – barevné zvýraznění, čísla řádků a sbalování bloků. Pravým tlačítkem myši otevřete místní
   nabídku s nejčastějšími příkazy a jejich klávesovými zkratkami: hledání a nahrazování, **Go to Definition** (F12),
   doplňování kódu (Ctrl+Space), komentování řádků a zarážky.
5. **Scéna** (stage) – zde postavičky vystupují, když skript běží. V záhlaví scény je vlevo logický čas `T` a stav
   běhu (například **Ready** nebo **Running Main**), vpravo zvětšení.
6. **Spodní panely** – **Diagnostics** (chyby a varování), **Call Stack**, **Locals**, **Globals**, **Watch**,
   **Breakpoints** a **Events** (záznam všeho, co se během běhu stalo).
7. **Stavový řádek** – název skriptu, výsledek poslední operace, stav běhu a pozice kurzoru.

## 3. První skript

Nový skript obsahuje jen nejnutnější kostru: deklaraci `Version 1.0` a prázdnou proceduru `Main`. Takový skript je
platný a dá se spustit, jen zatím nic nedělá. Nahraďte celý text v editoru tímto skriptem:

```vb
Version 1.0

' My first CharacterScript program.
Dim Panda As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Panda.Scale = 0.6
    Panda.Show
    Panda.Speak "Hello! I am Panda."
    Sleep 500
    WaveTimes 2
    Panda.Hide
End Sub

Sub WaveTimes(ByVal count As Long)
    Dim i As Long
    For i = 1 To count
        Panda.Play "Wave"
    Next i
End Sub
```

Co jednotlivé řádky dělají:

- `Version 1.0` – každý skript musí začínat řádkem s verzí jazyka. Podle něj CharacterStudio ví, jak má text číst.
- Řádek začínající apostrofem `'` je komentář. Program ho ignoruje.
- `Dim Panda As Character` – deklarace proměnné `Panda`. Proměnná je pojmenované místo pro hodnotu, tady pro
  postavičku. Typ za slovem `As` je povinný.
- `Public Sub Main()` … `End Sub` – procedura `Main`. Procedura je pojmenovaný blok příkazů. Veřejné procedury
  (`Public Sub`) lze spustit zvenku; `Main` je obvyklý vstupní bod programu.
- `Set Panda = LoadCharacter("panda")` – načte postavičku s identifikátorem `panda` a uloží ji do proměnné. Postavička
  se do proměnné přiřazuje klíčovým slovem `Set`.
- `Panda.Scale = 0.6` – zmenší pandu na 60 % původní velikosti, aby se lépe vešla na scénu.
- `Panda.Show` – zobrazí pandu. Protože má stav `Showing` přiřazenou animaci `Greet`, panda při tom pozdraví.
- `Panda.Speak "Hello! I am Panda."` – panda „řekne“ text v bublině.
- `Sleep 500` – skript počká 500 milisekund.
- `WaveTimes 2` – zavolá vlastní proceduru `WaveTimes` s hodnotou 2. Všimněte si, že argument se při volání nepíše do
  závorek.
- `For i = 1 To count` … `Next i` – cyklus: příkaz uvnitř se zopakuje pro `i` = 1, 2, … až `count`.
  Příkazem `Panda.Play "Wave"` tak panda zamává dvakrát.
- `Panda.Hide` – skryje pandu; zahraje se animace stavu `Hiding`, tedy `Goodbye`.

Příkazy postavičky jako `Show`, `Play`, `Speak` nebo `Hide` čekají, až postavička požadavek dokončí. Další řádek se proto
provede až po dohrání animace.

Hned během psaní se v seznamu **Procedures** objeví `Sub Main` a `Sub WaveTimes`. Texty v ukázkách jsou anglicky,
aby bylo možné použít stejné obrázky i v anglické verzi návodu; do uvozovek ale můžete napsat i češtinu, například
`Panda.Speak "Ahoj, já jsem Panda."`.

## 4. Propojení postavičky

V části **Bindings** se objeví řádek `panda` s druhem **LoadCharacter**. Pokud není otevřený Character Editor, řádek
upozorní, že identifikátor není propojený (*Missing — choose a character*): skript zatím neví, která postavička je
„panda“.

![Bindings](../images/script/bindings.png)

1. V části **Characters** klikněte na **Add ACS…** (2) a vyberte soubor `Panda.acs`.
2. Pokud se řádek `panda` nepropojil sám nebo v jeho rozbalovacím seznamu (1) není vybraný `Panda.acs`, vyberte ho.
3. Pod seznamem se objeví zelený text **Bound to an opened ACS**.

Identifikátor ve skriptu se propojí automaticky, když se s ním shoduje název souboru ACS nebo jméno postavičky (bez
ohledu na velikost písmen) a když takovou shodu má jen jedna nabízená postavička. Proto se `panda` propojí
s `Panda.acs` obvykle sám.

> **Tip:** Je-li současně otevřený Character Editor s postavičkou Panda (například po prvním návodu), nabídne seznam
> i položku `Panda.acs (editable)` nebo `Panda (editable)` a řádek `panda` se s ní může propojit hned (*Bound to the
> editable character*). Tato položka používá aktuální, ještě neuloženou podobu postavičky z editoru. Pro tento návod
> zvolte v seznamu obyčejný `Panda.acs`.

## 5. Kontrola skriptu

Script Editor kontroluje skript průběžně při psaní. Výsledek vidíte na kartě **Diagnostics**. Kontrolu můžete spustit
i ručně ikonou zatržítka na panelu nástrojů (**Validate**); ve stavovém řádku se pak objeví *Valid (0 warnings)*.

Zkuste si, jak vypadá chyba. Na řádku s `Panda.Play` změňte `"Wave"` na `"Dance"`:

![Chyba na kartě Diagnostics](../images/script/diagnostics.png)

Text `"Dance"` se podtrhne červenou vlnovkou a karta **Diagnostics** ukáže chybu `unknown-animation` s vysvětlením, že
postavička `panda` takovou animaci nemá. Sloupec **Line:Col** udává řádek a sloupec, kde chyba je. Tlačítko **Run** je teď
neaktivní: skript s chybou spustit nelze.

Kliknutím na řádek na kartě **Diagnostics** přejdete do editoru přímo na chybné místo: text s chybou se vybere a kurzor zůstane
v editoru, takže ho můžete hned opravit. Když najedete myší na podtržený text, zobrazí se bublina s kódem chyby, jejím
umístěním (řádek:sloupec) a vysvětlením. Vraťte text zpět na `"Wave"`.

Časté chyby začátečníků:

| Kód | Příčina |
| --- | --- |
| `set-required` | Postavička se přiřazuje bez slova `Set` (`Panda = LoadCharacter(...)`). |
| `unknown-animation` | Animace s tímto názvem v souboru ACS není. Záleží na přesném názvu. |
| `character-unresolved` | Identifikátor postavičky není propojený se souborem ACS (viz krok 4). |
| `missing-version` | Na prvním řádku chybí `Version 1.0`. |

## 6. Uložení skriptu

Klikněte na **Save** (Ctrl+S) a uložte skript do pracovní složky jako `hello-panda.charscript`. Název v záhlaví okna
se změní z `Untitled.charscript` na `hello-panda.charscript`.

## 7. Spuštění

Klikněte na **Run** (Ctrl+F5). Vlevo od tlačítka je seznam vstupních procedur; ponechte v něm `Main`.

![Běžící skript](../images/script/run.png)

Na scéně se objeví panda, pozdraví, v bublině řekne *Hello! I am Panda.*, dvakrát zamává a rozloučí se. Během běhu je
editor jen pro čtení (ve stavovém řádku svítí **Read-only**) a stav běhu v záhlaví scény i ve stavovém řádku ukazuje
**Running Main**. Po skončení se stav změní na **Completed**.

Co přesně se stalo, vidíte na kartě **Events**: začátek a konec skriptu, každý požadavek na postavičku, změny
viditelnosti a přehrané animace. Údaje jsou seřazené podle času a mohou se hodit, když se skript nechová podle
očekávání. Každé spuštění začíná zvýrazněným řádkem, který má ve sloupci **Origin** text **Run 1**, **Run 2** atd.;
události dřívějších běhů zůstávají nad ním. Seznam sleduje nejnovější události. Zaškrtnutím **Latest run only**
zobrazíte jen události posledního běhu, zaškrtávací políčka vlevo od něj filtrují druhy událostí (podrobněji je
popisuje [sedmý návod](07-interactive-script-tutorial.md#6-karta-events)) a tlačítko **Clear** seznam vymaže.

## 8. Ladění krok za krokem

Ladicí režim umožňuje zastavit skript na zvoleném řádku a provádět ho po jednotlivých příkazech.

### Zarážka

Zarážka (breakpoint) je značka na řádku, na kterém se má skript při ladění zastavit. Umístěte kurzor na řádek
`WaveTimes 2` a stiskněte F9 nebo klikněte do levého okraje editoru vedle čísla řádku. Objeví se červená tečka.

![Zarážka na řádku 12](../images/script/breakpoint.png)

Zarážka musí být na řádku s příkazem. Na prázdném řádku, komentáři nebo deklaraci se nenaváže; na kartě
**Breakpoints** pak uvidíte stav *Not bound: no executable statement on this line*.

### Spuštění ladění a krokování

1. Klikněte na **Debug** (F5). Skript poběží jako obvykle, ale na řádku 12 se zastaví. Žlutá šipka ukazuje příkaz,
   který se provede jako další, a stavový řádek hlásí *Paused at line 12 in Main (breakpoint)*.
2. Klikněte na **Step Into** (F11). Skript vstoupí do procedury `WaveTimes` a zastaví se na řádku `For`.
3. Klikněte znovu na **Step Into**. Šipka se přesune na řádek `Panda.Play "Wave"`.

![Ladění: tlačítka a zásobník volání](../images/script/debugging.png)

Tlačítka pro řízení ladění (na obrázku označená čísly):

1. **Continue** (F5) – pokračovat až do další zarážky nebo do konce. Když je skript pozastavený, zobrazuje se na místě
   tlačítka **Debug** tlačítko **Continue**.
2. **Pause**, **Stop** (Shift+F5) a **Restart** (Ctrl+Shift+F5) – pozastavit, ukončit a spustit znovu od začátku.
   **Pause** zastaví skript před jeho dalším příkazem; když skript právě čeká, například než panda domává, pozastavení
   počká a druhé kliknutí na **Pause** ho zruší (viz [sedmý návod](07-interactive-script-tutorial.md#pozastavení-na-požádání-a-jeho-zrušení)).
   **Restart** zopakuje poslední **Run** nebo **Debug** se stejným textem skriptu (podrobnosti v [sedmém
   návodu](07-interactive-script-tutorial.md#8-restart-a-nová-verze-skriptu)).
3. **Step Into** (F11), **Step Over** (F10) a **Step Out** (Shift+F11) – provést jeden příkaz a vstoupit do volané
   procedury, provést jeden příkaz včetně celé volané procedury, nebo dokončit aktuální proceduru a zastavit se
   v té, která ji volala.

### Zásobník volání a proměnné

Na kartě **Call Stack** (4) vidíte, kudy se skript k aktuálnímu místu dostal: procedura `WaveTimes` na řádku 19 byla
zavolána z `Main` na řádku 12.

Otevřete kartu **Locals**. Zobrazí proměnné aktuální procedury: parametr `count` s hodnotou 2 a proměnnou cyklu `i`
s hodnotou 1.

![Karta Locals](../images/script/locals.png)

Klikněte na **Step Over** (F10). Panda zamává a skript se zastaví znovu na řádku 19, tentokrát v druhém průchodu
cyklem: na kartě **Locals** má `i` hodnotu 2. Karta **Globals** ukazuje proměnné celého skriptu, zde `Panda`.

Ladění ukončíte buď tlačítkem **Continue** (skript doběhne do konce), nebo tlačítkem **Stop** (skript se okamžitě
zastaví, stav **Stopped**). Zarážku odstraníte opět klávesou F9 nebo na kartě **Breakpoints**.

> **Častá chyba:** Tlačítko **Run** zarážky nebere v úvahu. Chcete-li se na zarážce zastavit, spouštějte skript
> tlačítkem **Debug**.

## 9. Bonus: dvě postavičky současně

Blok `Parallel` spustí několik větví najednou. Následující skript ukáže dvě pandy vedle sebe: zatímco jedna mává,
druhá mluví.

```vb
Version 1.0

Dim Panda As Character
Dim Buddy As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Set Buddy = LoadCharacter("buddy")
    Panda.Scale = 0.4
    Buddy.Scale = 0.4
    Buddy.Left = 170

    Parallel
    Branch
        Panda.Show
        Panda.Play "Wave"
    Branch
        Buddy.Show
        Buddy.Speak "Hi, Panda!"
    End Parallel

    Parallel
    Branch
        Panda.Hide
    Branch
        Buddy.Hide
    End Parallel
End Sub
```

1. Na panelu nástrojů klikněte na **New ▾** a zvolte **Empty script**. Otevře se nový skript, který obsahuje
   jen `Version 1.0` a prázdnou proceduru `Main`; nahraďte celý jeho text výše uvedeným skriptem.
2. V části **Bindings** jsou teď dva řádky, `panda` a `buddy`. Řádek `panda` se propojí sám. U řádku `buddy` vyberte
   v rozbalovacím seznamu také `Panda.acs`. Obě postavičky tak použijí stejný soubor ACS, ale na scéně budou dvě
   samostatné pandy.
3. Klikněte na **Run** a skript uložte jako `two-pandas.charscript`.

![Dvě pandy současně](../images/script/parallel.png)

Vlastnost `Left` posouvá postavičku vodorovně, takže `Buddy` stojí vpravo od postavičky `Panda`. Blok `Parallel` skončí, až
doběhnou všechny jeho větve. Jedna postavička smí být v daném bloku použita jen v jedné větvi.

Další ukázky jazyka najdete v nabídce **New ▾** v části *Examples (CharacterRuntime.Conformance)*. Každá ukázka se
otevře jako nový, dosud neuložený skript (například `10-character-events.charscript`). Před spuštěním je potřeba propojit identifikátory postaviček, které používá.
Ukázky počítají s animacemi, které panda z prvního návodu nemá (například `Bow`); s pandou proto kontrola ohlásí chybu
`unknown-animation` a skript nepůjde spustit. Použijte postavičku s odpovídajícími animacemi, nebo názvy animací
v ukázce změňte.

## Kam dál

- [3. návod: Vytváříme vlastní CharacterPack](03-package-tutorial.md) – postavičku a skript zabalíte do balíčku.
- [7. návod: Interaktivní postavička a pokročilé ladění](07-interactive-script-tutorial.md) – události, podmínky,
  funkce a pokročilé ladění.
- [CharacterScript](reference/characterscript.md) – přehled jazyka.
- [Klávesové zkratky](reference/keyboard-shortcuts.md)
