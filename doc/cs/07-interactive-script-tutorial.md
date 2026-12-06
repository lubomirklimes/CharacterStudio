# Interaktivní postavička a pokročilé ladění

V tomto návodu napíšete skript se dvěma pandami, které reagují na kliknutí myší: jedna čeká, jestli na ni včas
kliknete, druhá odpovídá na každé kliknutí jinou větou. Na tomto skriptu si potom vyzkoušíte nástroje Script Editoru,
které ve [druhém návodu](02-script-tutorial.md) nebyly potřeba: doplňování kódu, hledání a nahrazování, kartu
**Events**, zarážky ve větvích `Parallel`, pozastavení běžícího skriptu, krokování do funkce, sledování proměnných
a polí a spuštění s postavičkou rozpracovanou v Character Editoru.

Návod zabere přibližně 45 minut. Předpokládá, že znáte postup z druhého návodu (propojení postavičky, spuštění,
zarážka a krokování).

## Co budete potřebovat

- CharacterStudio.
- Soubor `Panda.acs` z [prvního návodu](01-character-tutorial.md) nebo hotový
  [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) zkopírovaný do pracovní složky
  (například `D:\Tutorial`). Návod používá jen to, co panda má: animace `Idle`, `Greet`, `Wave` a `Goodbye` a stavy
  `Showing`, `Hiding` a `IdlingLevel1`.
- Pro poslední část projekt `Panda-v2` ze [4. návodu](04-edit-character-tutorial.md) (nebo projekt `Panda`
  z [1. návodu](01-character-tutorial.md)). Bez projektu můžete poslední část přeskočit.

Hotový skript je v souboru [`doc/examples/script/interactive-panda.charscript`](../examples/script/interactive-panda.charscript).
Jednotlivé příkazy jazyka popisuje kapitola [CharacterScript](reference/characterscript.md).

## 1. Skript

V **Script Editoru** vytvořte prázdný skript (**New ▾** › **Empty script**, Ctrl+N), nahraďte celý jeho text
následujícím skriptem a uložte ho jako `interactive-panda.charscript` do pracovní složky.

```vb
Version 1.0
' Interactive Panda: two characters, mouse events, a function and a race between a click and a timeout.

Private Type Spot
    X As Double
    Y As Double
End Type

Dim WithEvents Panda As Character
Dim WithEvents Buddy As Character
Dim Spots(1 To 3) As Spot
Dim Clicks As Long

Public Sub Main()
    Dim answered As Boolean

    Set Panda = LoadCharacter("panda")
    Set Buddy = LoadCharacter("buddy")
    Panda.Scale = 0.3
    Buddy.Scale = 0.3
    PlanSpots
    Panda.Left = Spots(1).X: Panda.Top = Spots(1).Y
    Buddy.Left = Spots(3).X: Buddy.Top = Spots(3).Y

    Parallel
    Branch
        Panda.Show
    Branch
        Buddy.Show
        Buddy.Speak "Click Panda before I count to ten!"
    End Parallel

    Parallel Any
    Branch
        Wait For Panda.Click
        answered = True
    Branch
        Sleep 10000
    End Parallel

    If answered Then
        Panda.Speak "Hello! Let me show you around."
        Panda.MoveTo Spots(2).X, Spots(2).Y
        Panda.Play "Wave"
        Panda.MoveTo Spots(1).X, Spots(1).Y
    Else
        Buddy.Speak "Too slow! Panda fell asleep."
    End If
    Buddy.Speak "Now click me, or double-click Panda."
End Sub

Private Sub PlanSpots()
    Dim i As Long
    For i = 1 To 3
        Spots(i).X = (i - 1) * 100
        Spots(i).Y = 10
    Next i
End Sub

Private Function Reply(ByVal count As Long) As String
    Select Case count
        Case 1
            Reply = "Hi there!"
        Case 2 To 3
            Reply = "Again? That tickles."
        Case Else
            Reply = "Enough clicking. Goodbye!"
    End Select
End Function

Private Sub Buddy_Click()
    Clicks = Clicks + 1
    Buddy.Speak Reply(Clicks)
    If Clicks >= 4 Then
        Parallel
        Branch
            Buddy.Hide
        Branch
            Panda.Hide
        End Parallel
        End
    End If
End Sub

Private Sub Panda_DoubleClick()
    Panda.Play "Wave"
    Panda.Speak "A double click! You found my secret."
End Sub
```

Co skript dělá:

- `Private Type Spot` je záznam se dvěma položkami. Pole `Spots(1 To 3)` obsahuje tři místa na scéně, která
  vyplní procedura `PlanSpots`.
- `Dim WithEvents Panda As Character` říká, že skript chce dostávat události postavičky `Panda` (kliknutí
  a dvojklik).
- První blok `Parallel` zobrazí obě pandy současně; druhá panda (`Buddy`) přitom vyzve ke kliknutí.
- Blok `Parallel Any` je souboj dvou větví: první čeká na kliknutí na pandu (`Wait For Panda.Click`), druhá deset
  sekund spí. Která větev doběhne dřív, ta vyhraje a druhou zruší.
- `If answered Then` rozhodne podle výsledku souboje. Při kliknutí panda pozdraví, přejde (`MoveTo`) na prostřední
  místo, zamává a vrátí se.
- Funkce `Reply` vrací text podle počtu kliknutí; rozhoduje o něm `Select Case`.
- `Buddy_Click` a `Panda_DoubleClick` jsou obslužné procedury: spustí se po kliknutí na postavičku `Buddy`, resp.
  po dvojkliku na postavičku `Panda`. Po čtvrtém kliknutí se obě pandy skryjí a příkaz `End` skript ukončí.

Co při hře uvidíte: kliknutí na pravou pandu během procedury `Main` se neztratí, `Buddy_Click` se spustí až po
skončení `Main`. Kliknutí na levou pandu po skončení `Main` už nikdo nepřevezme a na kartě **Events** zůstane jako
událost ve frontě (*queued*). Pravidla fronty událostí popisuje oddíl
[Události](reference/characterscript.md#události) v kapitole CharacterScript.

## 2. Propojení dvou postaviček

V části **Bindings** jsou dva řádky druhu **LoadCharacter**: `panda` a `buddy`. Pokud v části **Characters** ještě
není `Panda.acs`, přidejte ho tlačítkem **Add ACS…**. Řádek `panda` se propojí sám, u řádku `buddy` vyberte
v rozbalovacím seznamu `Panda.acs`. Pokud jste ve stejném okně dělali bonus druhého návodu, je `buddy` už propojený:
Script Editor si propojení identifikátorů pamatuje i pro další skripty. Pod oběma řádky musí být *Bound to an opened
ACS*.

Dokud řádek propojený není, hlásí karta **Diagnostics** chybu `character-unresolved`, pod řádky je červený text
*Cannot run: LoadCharacter "buddy" is not bound.* a tlačítko **Run** je neaktivní.

## 3. Pomocníci při psaní

Než skript spustíte, vyzkoušejte si nástroje editoru. Všechny najdete i v místní nabídce kódu (pravé tlačítko myši),
kde je u každého příkazu uvedena jeho klávesová zkratka. Pravé tlačítko nejdřív přesune kurzor na místo kliknutí,
takže **Go to Definition**, **Parameter Info** a **Toggle Breakpoint** působí na kliknutém místě.

**Doplňování kódu.** Na prázdný řádek uvnitř `Main` napište `Panda.`. Po tečce se otevře seznam metod a vlastností
postavičky (`Show`, `Play`, `MoveTo`, `Left` …). Vyberte `Play`, napište mezeru a uvozovku: seznam teď nabízí názvy
animací propojené postavičky (`Idle`, `Greet`, `Wave`, `Goodbye`). Seznam kdykoli otevřete klávesami Ctrl+Space.
Názvy animací editor zná jen u propojeného identifikátoru.

**Informace o parametrech.** Smažte zkušební řádek a napište `Panda.MoveTo ` (s mezerou na konci). Zobrazí se
nápověda `MoveTo(X As Double, Y As Double, [Speed As Double])` s krátkým popisem; aktuální parametr je tučně,
nepovinné parametry jsou v hranatých závorkách. Nápověda se otevírá také po `(` a `,`; ručně ji vyvoláte
klávesami Ctrl+Shift+Space. Zkušební řádek opět smažte.

![Doplňování názvů animací](../images/script/completion.png)

**Přechod na definici.** Klikněte na slovo `Reply` v řádku `Buddy.Speak Reply(Clicks)` a stiskněte F12. Kurzor
skočí na deklaraci funkce a označí její jméno. U jmen, která patří jazyku (například `LoadCharacter`), stavový řádek
oznámí, že nemají deklaraci ve skriptu.

**Seznam procedur.** Klávesy Ctrl+Shift+O přesunou fokus do seznamu **Procedures**. Šipkami procházíte procedury
a editor ukazuje každou z nich; klávesa Enter nebo kliknutí vrátí fokus do kódu. Na konkrétní řádek skočíte
klávesami Ctrl+G (**Go to Line**).

**Hledání a nahrazování.** Ctrl+F otevře v editoru panel hledání (F3 a Shift+F3 hledají další a předchozí výskyt,
Esc panel zavře). Ctrl+H otevře řádek pro nahrazování:

1. Do pole **Find** napište `answered`, do pole **Replace** `pandaClicked` a zaškrtněte **Whole word**.
2. Klikněte na **Replace all**. Stavový řádek oznámí *3 occurrence(s) replaced.* a proměnná je přejmenovaná na
   všech třech místech.
3. Klikněte do kódu a stiskněte Ctrl+Z. Celé nahrazení se vrátí jedním krokem, proměnná se opět jmenuje
   `answered`.
4. Řádek pro nahrazování zavřete klávesou Esc nebo tlačítkem **✕**.

**Find next** a **Replace** postupují po jednotlivých výskytech, **Match case** rozlišuje velikost písmen.

**Komentáře a zvětšení.** Ctrl+/ zakomentuje nebo odkomentuje vybrané řádky, Ctrl+K, Ctrl+C a Ctrl+K, Ctrl+U je
zakomentují a odkomentují jednoznačně. Ctrl+kolečko myši, Ctrl+Plus a Ctrl+Minus mění velikost písma editoru.

Úplný přehled zkratek je v kapitole [Klávesové zkratky](reference/keyboard-shortcuts.md).

## 4. Spuštění a hra

1. Klikněte na **Run** (Ctrl+F5). Na scéně se objeví dvě pandy a pravá vás vyzve ke kliknutí.
2. Do deseti sekund od konce výzvy klikněte na levou pandu. Panda pozdraví, přejde doprava, zamává a vrátí se.
   Když nekliknete, pravá panda řekne *Too slow! Panda fell asleep.*
3. Pravá panda vás vyzve ke kliknutí na ni. Stav běhu (v záhlaví scény a ve stavovém řádku) se změní na
   *Completed — handling events (Stop to end)*: procedura `Main` skončila, ale skript dál čeká na události.
   Editor zůstává jen pro čtení (**Read-only**).
4. Dvakrát klikněte na levou pandu: zamává a prozradí tajemství dvojkliku.
5. Klikejte na pravou pandu. Každé kliknutí spustí `Buddy_Click` a panda odpoví podle počtu kliknutí. Po čtvrtém
   kliknutí se obě pandy skryjí a stav běhu je *Ended (End statement)*.

![Dvě pandy reagují na kliknutí](../images/script/interactive-run.png)

Kliknutí funguje jen na viditelnou část postavičky; kliknutí do průhledné plochy kolem ní se ignoruje. Když hru
nechcete dohrát, ukončete běh tlačítkem **Stop** (Shift+F5); stav bude *Stopped*.

## 5. Logický čas

Vlevo v záhlaví scény je logický čas `T`, podle kterého skript běží. Během hry si všimněte, že čas plyne spolu se
skutečným časem a že stejný čas ukazuje sloupec **Time** na kartě **Events**. Až v části 7 skript pozastavíte, `T` se
zastaví a s ním i obě pandy: animace stojí a desetisekundový spánek neubíhá. Co logický čas posouvá a proč je běh
předvídatelný, vysvětluje oddíl [Logický čas](reference/characterscript.md#logický-čas) v kapitole CharacterScript.

## 6. Karta Events

Spusťte skript ještě jednou (**Run**) a otevřete kartu **Events**.

- Každý běh začíná zvýrazněným řádkem; ve sloupci **Origin** je u něj **Run 1**, **Run 2** atd. a ve sloupci
  **Details** popis běhu (*Run 2: Running Main of interactive-panda.charscript (execution #…)*). Starší běhy
  zůstávají v seznamu pod sebou, dokud je nevymažete tlačítkem **Clear**.
- Zaškrtnutím **Latest run only** zobrazíte jen události posledního běhu. Starší běhy se tím nesmažou. Číslování
  běhů pokračuje i po vymazání seznamu, dokud Script Editor nezavřete.
- Zaškrtávací políčka **Lifecycle**, **Requests**, **Events**, **Errors**, **Debugger**, **Host calls** a **Runtime**
  filtrují druhy událostí: začátky a konce provádění, požadavky na postavičky, události (kliknutí ve frontě,
  převzaté obslužnou procedurou nebo příkazem `Wait For`, `RaiseEvent`), chyby, zásahy ladicího nástroje, volání
  hostitele a události běhového prostředí postaviček. Řádky začátku běhu se zobrazují vždy. Vpravo je souhrn,
  například *34 of 96 events shown*.
- Seznam sleduje nejnovější události. Když se posunete nahoru ke starším, sledování se zastaví; nový běh ho zapne
  znovu.
- Ve sloupci **Origin** je `Script` (události skriptu) nebo `Runtime` (události postaviček), sloupec **Line** ukazuje
  řádek skriptu. Dvojklik na řádek s číslem řádku přesune kurzor na příslušný příkaz. Chyby jsou červené.

Při druhém běhu klikněte na levou pandu ještě během výzvy pravé pandy. Na kartě **Events** uvidíte, že se kliknutí
nejdřív uložilo do fronty (`script-event-queued`) a příkaz `Wait For` ho převzal (`script-event-taken`, řádek 35),
až na něj skript došel. Na obrázku jsou vypnuté filtry **Requests** a **Runtime** a zapnuté **Latest run only**,
takže zbyly jen řádky, o které jde.

![Karta Events se dvěma běhy](../images/script/events.png)

Běh ukončete tlačítkem **Stop**.

## 7. Ladění

V této části se skript spouští tlačítkem **Debug** (F5). Jen v ladicím režimu platí zarážky a stav běhu ukazuje,
ve které větvi skript právě běží.

### Zarážka ve větvi a kontexty provádění

1. Umístěte zarážku (F9) na řádek 30, `Buddy.Speak "Click Panda before I count to ten!"`. Ten leží ve druhé větvi
   prvního bloku `Parallel`.
2. Klikněte na **Debug**. Obě pandy se zobrazí a skript se zastaví na řádku 30. Stav běhu je
   *Paused at line 30 in Main (breakpoint) [Branch 2]*.
3. Na kartě **Call Stack** je nad seznamem rozbalovací seznam **Context**. Zobrazuje se, jen když má běh víc
   kontextů provádění, tj. souběžných „vláken“ jednoho skriptu: procedura `Main`, která čeká na své větve,
   a obě větve bloku `Parallel`. Kontext, ve kterém je skript pozastavený, má značku ⏸.
4. Vyberte v seznamu **Context** položku **Branch 1**. Je hotová (*finished*), protože `Panda.Show` už doběhl, a její
   zásobník volání je proto prázdný. Výběr jiného kontextu jen ukazuje jeho zásobník volání a proměnné; skript
   zůstává pozastavený ve větvi 2 a krokování pokračuje tam.
5. Sloupec **Branch** v zásobníku volání ukazuje, ve které větvi rámec leží.
6. Odstraňte zarážku (F9 na řádku 30) a klikněte na **Continue** (F5).

![Kontexty provádění na kartě Call Stack](../images/script/call-stack-contexts.png)

### Pozastavení na požádání a jeho zrušení

Tlačítko **Pause** (ikona dvou svislých čar) nezastaví skript okamžitě, ale před dalším příkazem, který kterýkoli
kontext provede. Když skript na něco čeká, pozastavení se stane čekajícím.

1. Spusťte skript tlačítkem **Debug**, bez zarážek.
2. Až pravá panda domluví výzvu, skript čeká v bloku `Parallel Any` na kliknutí nebo na konec desetisekundového
   spánku. Klikněte na **Pause**. Tlačítko se zbarví a stav běhu je *Running Main — pause requested (takes effect
   before the next statement) [Branch 2]* (v záhlaví scény se dlouhý text zkrátí; celý ho ukáže popisek po najetí
   myší). Logický čas běží dál: žádný příkaz se zatím neprovádí, takže není kde se zastavit.
3. Klikněte na **Pause** znovu. Požadavek na pozastavení se zruší (na kartě **Events** *Pause request withdrawn*)
   a skript běží, jako by se nic nestalo.
4. Ještě než uplyne deset sekund, klikněte na **Pause** potřetí a hned potom na levou pandu. `Wait For` převezme
   kliknutí, větev 1 chce provést další příkaz a čekající pozastavení se uplatní: skript stojí na řádku 36
   (`answered = True`) se stavem *Paused at line 36 in Main (paused by the user) [Branch 1]*. Pokud mezitím deset
   sekund uplynulo a pravá panda už řekla *Too slow!*, ukončete běh tlačítkem **Stop** a zkuste kroky 1 až 4 znovu
   rychleji.
5. V seznamu **Context** vyberte **Branch 2**: větev *sleeping until …* ukazuje, do kdy by spala. Protože logický čas
   stojí, nevyprší.
6. Klikněte na **Step Over** (F10). Větev 1 doběhne, vyhraje souboj, větev 2 se zruší a skript se zastaví na řádku
   41 (`If answered Then`). Na kartě **Locals** má `answered` hodnotu `True`.
7. Klikněte na **Continue**.

![Čekající pozastavení](../images/script/pause-pending.png)

Čekající pozastavení patří celému běhu, ne jedné proceduře. Když `Main` skončí dřív, než se pozastavení uplatní,
zastaví se skript na prvním příkazu další obslužné procedury. Ve stavu *Completed — handling events* skript žádný
příkaz neprovádí, a tlačítko **Pause** proto není dostupné.

### Krokování do funkce, zásobník volání a proměnné

1. Umístěte zarážku na řádek 73, `Buddy.Speak Reply(Clicks)`, a spusťte skript tlačítkem **Debug**.
2. Dohrajte úvod (klikněte na levou pandu) a po výzvě klikněte na pravou pandu. Spustí se obslužná procedura
   `Buddy_Click` a zastaví se na zarážce. Obslužná procedura je samostatné provádění s jediným kontextem, proto je
   seznam **Context** tentokrát skrytý.
3. Klikněte na **Step Into** (F11). Skript vstoupí do funkce `Reply` a zastaví se na řádku 61 (`Select Case count`).
   Karta **Call Stack** ukazuje `Reply` (řádek 61) nad `Buddy_Click` (řádek 73).
4. Otevřete kartu **Locals**. Nad seznamem je *Variables of Reply, line 61*. Parametr `count` má hodnotu `1`
   a rozsah **Parameter (ByVal)**, výsledek funkce `Reply` je zatím prázdný řetězec `""` s rozsahem **Result**.
5. Klikněte dvakrát na **Step Over** (F10). Skript projde `Case 1` a zastaví se na řádku 63
   (`Reply = "Hi there!"`).
6. Klikněte na **Step Out** (Shift+F11). Funkce doběhne a dokončí se i příkaz, který ji volal: pravá panda řekne
   *Hi there!* a teprve potom se skript zastaví na řádku 74. Krokování přes příkaz s požadavkem na postavičku tedy
   nechá logický čas běžet, dokud požadavek neskončí.
7. Na kartě **Call Stack** klikněte na rámec, který chcete prohlédnout: editor ukáže jeho řádek (zeleně řádek volání
   ve volající proceduře) a karta **Locals** jeho proměnné.

### Proměnné modulu a pole

Otevřete kartu **Globals**. Jsou na ní proměnné modulu: `Panda` a `Buddy` s rozsahem **Module (WithEvents)**,
`Clicks` a pole `Spots` s hodnotou *3 elements (1 To 3)*. Rozbalte `Spots` a potom prvek `(2)`: položky `X` a `Y`
mají hodnoty `100` a `10`.

Velká pole se načítají po stovkách prvků. Poslední řádek rozbaleného pole pak nabízí další stránku (*Show 101–200
of …*); kliknutím na něj ji načtete. Hodnoty se čtou jen během pozastavení.

### Sledování (Watch)

Karta **Watch** ukazuje vybrané proměnné na jednom místě. Do pole pod seznamem napište název a stiskněte Enter (nebo
klikněte na **Add watch**). Přidejte postupně:

| Zápis | Výsledek |
| --- | --- |
| `Clicks` | `1` |
| `Spots(2).X` | `100` |
| `Spots(2)` | záznam, který lze rozbalit |
| `count` | *not available*: skript už není ve funkci `Reply` |
| `Clicks + 1` | *not available* |

Sledování nevyhodnocuje výrazy. Přijímá jen cestu k proměnné: jméno proměnné, položku záznamu (`A.B`) a prvek
pole s celočíselnými indexy (`A(1, 2)`), i v kombinaci (`Spots(2).X`). Index nemůže být proměnná (`Spots(i)`)
a operátory ani volání funkcí sledování nepodporuje: nic ze skriptu se kvůli němu nespouští. Jméno se hledá nejdřív
v rámci vybraném na kartě **Call Stack**, potom mezi proměnnými modulu. Hodnoty jsou k dispozici jen během
pozastavení; po pokračování se sloupec hodnot vyprázdní a při dalším pozastavení se doplní znovu. Název sledování
můžete přímo v seznamu přepsat, tlačítko **✕** ho odstraní.

![Proměnné a sledování během pozastavení](../images/script/watch.png)

### Správa zarážek

Na kartě **Breakpoints** je seznam zarážek aktuálního skriptu. Zaškrtávací políčko **On** zarážku dočasně vypne,
tlačítka **Remove** a **Remove all** zarážky odstraní a dvojklik na řádek ukáže zarážku v kódu. Sloupec **Status**
upozorní na zarážku, která se nemůže uplatnit: *Not bound: no executable statement on this line* (prázdný řádek,
komentář, deklarace `Dim`) nebo *Not bound: the script has errors or has not been analyzed*. Zarážky lze přidávat
a vypínat i během ladění; změna platí okamžitě.

Odstraňte všechny zarážky a ukončete běh tlačítkem **Stop**.

## 8. Restart a nová verze skriptu

Tlačítko **Restart** (Ctrl+Shift+F5) zastaví běh a spustí znovu stejnou kopii skriptu jako poslední **Run**
nebo **Debug**: stejný text, stejnou vstupní proceduru a stejný režim (**Debug** s aktuálními zarážkami). Funguje
i po skončení běhu. Na kartě **Events** začne nový běh řádkem *Run N: Restart (same snapshot) — …*.

1. Klikněte na **Restart**. Hra začne znovu.
2. Klikněte na **Stop**, změňte v kódu text některé věty a klikněte znovu na **Restart**. Restart se nespustí
   a stavový řádek vysvětlí proč: *Restart refused: the script text changed since the last run, and Restart repeats
   that run's snapshot. Use Run (Ctrl+F5) or Debug (F5) to run the current text.*
3. Klikněte na **Run**: spustí se aktuální text.

Během běhu (i ve stavu *handling events*) je editor jen pro čtení, takže text běžícího skriptu nezměníte; pro úpravy
běh zastavte. U skriptu z balíčku si běh pamatuje i obsah balíčku v okamžiku spuštění: změny balíčku provedené
v Package Editoru se projeví až po novém **Run** nebo **Debug**, ne po **Restart** (viz
[8. návod](08-advanced-package-tutorial.md)).

## 9. Postavička z Character Editoru

Identifikátor nemusí ukazovat jen na hotový soubor ACS. Pokud máte v Character Editoru otevřenou postavičku, nabídne
ji rozbalovací seznam v části **Bindings** jako editovatelnou postavičku, i s neuloženými změnami. Můžete tak
ověřit chování postavičky ve skriptu dřív, než ji zkompilujete.

1. V Character Editoru otevřete projekt Panda ze [čtvrtého návodu](04-edit-character-tutorial.md). Můžete to udělat
   i přímo ze Script Editoru: **Open ▾** › **Open Script…** (Ctrl+O), v seznamu typů souborů zvolte
   *All supported documents*, vyberte soubor `agentstudio.project.json` ve složce projektu a projekt se otevře
   v novém okně Character Editoru.
2. Přepněte se do Script Editoru. V rozbalovacím seznamu řádku `panda` přibyla položka s názvem složky projektu,
   `Panda-v2 (editable)` (na obrázku projekt `Panda`); u otevřeného souboru ACS by se jmenovala `Panda.acs (editable)`. Vyberte ji. Pod řádkem se objeví *Bound to the editable
   character*.
3. Klikněte na **Run**. Levou pandu teď hraje postavička z Character Editoru.
4. Za běhu přejmenujte v Character Editoru animaci `Wave` například na `Wave2` (tlačítko **Rename animation** nad
   seznamem animací). Běžící skript to neovlivní: při každém **Run** a **Debug** se z editovatelné postavičky pořídí neměnná kopie a běh používá ji.
5. Zastavte běh a klikněte ve Script Editoru na ikonu kontroly (**Validate**). Kontrola používá aktuální stav
   postavičky, takže karta **Diagnostics** teď hlásí `unknown-animation` u řádků s `Panda.Play "Wave"`.
6. V Character Editoru změnu vraťte (Ctrl+Z) a skript zkontrolujte znovu: chyby zmizí.

![Propojení s editovatelnou postavičkou](../images/script/bindings-editable.png)

Nabízí se vždy postavička z naposledy aktivního okna Character Editoru. Když Character Editor zavřete, řádek
propojení s editovatelnou postavičkou ztratí. Pokud identifikátoru odpovídá jediný soubor v části **Characters**,
propojí se řádek automaticky s ním (zde `Panda.acs`), jinak hlásí *Missing — choose a character*. Pokud jménem
odpovídá identifikátoru nového řádku editovatelná postavička i soubor ACS v části **Characters**, řádek se
automaticky nepropojí s žádnou z nich a vyberete ji sami.

Hotovo: skript `interactive-panda.charscript` reaguje na kliknutí a dvojklik, a vyzkoušeli jste na něm všechny
ladicí nástroje Script Editoru.

## Kam dál

- [CharacterScript](reference/characterscript.md) – příkazy, typy a pravidla jazyka.
- [Klávesové zkratky](reference/keyboard-shortcuts.md) – Script Editor a ladění.
- [8. návod](08-advanced-package-tutorial.md) – skripty a zdroje v balíčku CharacterPack.
- [9. návod](09-cli-tutorial.md) – kontrola skriptů z příkazové řádky (`script-validate`, `script-inspect`).
