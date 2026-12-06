# CharacterScript

Tato kapitola shrnuje jazyk CharacterScript 1.0, který používá CharacterStudio 1.0. Slouží k rychlému vyhledání pravidla nebo zápisu; postup práce ve Script Editoru popisují návody
[2](../02-script-tutorial.md) a [7](../07-interactive-script-tutorial.md).

Závazná definice jazyka je specifikace CharacterScript 1.0, soubor `specifications/CharacterScript.md` v repozitáři
[CharacterRuntime.Conformance](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterScript.md).
S CharacterStudiem se nedodává. Zprávy diagnostiky na ni odkazují ve tvaru `(CharacterScript.md §8.3)`, číslo za `§`
je oddíl specifikace. Tato příručka specifikaci nenahrazuje: u okrajových případů (přesné zaokrouhlování, pořadí
událostí, limity) platí vždy specifikace.

Všechny ukázky skriptů v této kapitole jsou úplné skripty. Byly zkontrolovány příkazem `characterstudio script-validate`
a spuštěny s postavičkou `Panda.acs`. Identifikátory `panda` a `buddy`
propojte v části **Bindings** se souborem [`Panda.acs`](../../examples/completed/Panda.acs); ukázky
[zdrojů](#zdroje) a [objektů hostitele](#hostcharacter-a-hostobject) vyžadují prostředí, které popisuje příslušný
oddíl.

## Co umí jazyk a co nabízí CharacterStudio

Jazyk definuje i věci, které musí zajistit aplikace, ve které skript běží (hostitel). CharacterStudio je hostitel
s omezenými možnostmi:

| Schopnost jazyka | Samostatný skript ve Script Editoru | Skript balíčku spuštěný ve Script Editoru |
| --- | --- | --- |
| `LoadCharacter("id")` | identifikátor propojíte v části **Bindings** se souborem ACS nebo s postavičkou otevřenou v Character Editoru | postavička z balíčku |
| `HostCharacter("name")` | řádek **HostCharacter** v části **Bindings**, propojení stejně jako u `LoadCharacter` | stejně jako u samostatného skriptu |
| `LoadResource`, `LoadResString` | nedostupné: řádek hlásí *Not available — needs a package host*, skript nelze spustit | zdroje z balíčku, jazyková varianta podle balíčku |
| `HostObject("name")` | nedostupné: řádek hlásí *Not provided by CharacterStudio*, skript nelze spustit | nedostupné |
| Vstupní procedura s parametry | spustit nelze; nabízejí se jen `Public Sub` bez povinných parametrů | stejně |
| Události `Click`, `DoubleClick` | kliknutí myší na viditelnou část postavičky na scéně | stejně |
| `RaiseEvent` | událost se zapíše na kartu **Events** | stejně |
| Počáteční hodnota generátoru `Rnd` | vždy 0 (každé spuštění dává stejná čísla, dokud skript nezavolá `Randomize` s jiným číslem) | stejně |
| Limity (§17) | výchozí hodnoty | výchozí hodnoty |

Příkazová řádka (CLI) kontroluje skripty i bez propojení postaviček; s přepínačem `--package` je kontroluje proti postavičkám
a zdrojům balíčku a s přepínačem `--interface` proti popisu rozhraní hostitele. Viz kapitolu
[Příkazová řádka (CLI)](cli.md).

## Struktura skriptu

```vb
Version 1.0
Option Explicit

Const Greeting As String = "Hello"
Dim Panda As Character
Dim Visits As Long

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Visits = Visits + 1
    Panda.Show
    Panda.Speak Greeting & ", this is visit number " & Visits & "."
End Sub

Public Sub Goodbye()
    Panda.Hide
End Sub
```

- Prvním řádkem, který není prázdný ani komentář, musí být `Version 1.0` (jinak `missing-version`). Vyšší verzi
  jazyka (`Version 1.1`, `Version 2.0`) kontrola odmítne chybou `unsupported-version`.
- Na úrovni modulu (mimo procedury) smí stát jen `Option Explicit`, `Const`, `Dim`, `Dim WithEvents`, `Type`, `Event`
  a procedury. Výkonné příkazy patří jen do procedur. `Option Explicit` je nepovinné; deklarace jsou povinné vždy.
- Jeden soubor je jeden modul. Skript nemůže načíst ani volat jiný skript.
- Vstupní procedura je `Public Sub`. Procedura `Sub` bez `Public` je soukromá (ve VB6 by byla veřejná).
  `Public Function` není dovolená (`invalid-entry`); výsledek předává skript hostiteli událostí.
- Proměnné modulu si hodnotu drží po celou dobu běhu instance skriptu. V příkladu výše by hostitel mohl spustit `Main`,
  později `Goodbye`, a `Panda` by stále odkazovala na tutéž postavičku. Script Editor ale spouští vždy jen jednu vstupní
  proceduru za běh; ostatní jsou běžné procedury, které může volat skript.

CharacterStudio nabízí v seznamu vstupních procedur na panelu nástrojů jen `Public Sub` bez povinných parametrů (s
parametry `Optional` ano) a předvybírá `Main`.

## Lexikální pravidla

- Velikost písmen se nerozlišuje (`panda.show` = `Panda.Show`); editor ale ponechává zápis tak, jak ho napíšete.
- Text je v UTF-8. Mimo řetězce a komentáře smějí být jen znaky ASCII: identifikátory nemohou obsahovat diakritiku,
  řetězce a komentáře ano.
- Komentář začíná apostrofem `'` (nebo příkazem `Rem`) a končí s řádkem.
- Dvojtečka `:` odděluje příkazy na jednom řádku. Mezera a podtržítko ` _` na konci řádku pokračují na dalším řádku
  (nejvýše 24krát). Fyzický řádek smí mít nejvýše 1 000 bajtů.
- Identifikátor začíná písmenem ASCII a pokračuje písmeny, číslicemi nebo `_` (nejvýše 255 znaků).
- Celé číslo bez desetinné tečky je `Integer` (do 32 767), jinak `Long`, nad rozsah `Long` `Double`. Číslo s tečkou
  nebo exponentem (`1.5`, `2E3`) je `Double`. `&HFF` a `&O17` jsou vždy `Long`.
- Řetězec je v uvozovkách, uvozovka uvnitř se zdvojuje: `"Say ""hi"""`. Řetězec musí skončit na stejném řádku.
- Přípony typů (`x%`, `n&`, `s$`) neexistují: typ se píše vždy za `As`. Znak `$` je jen součástí jmen řetězcových
  funkcí (`Left$`, `Mid$`, `String$` …).
- Čísla řádků neexistují. Návěští (`Failed:` samostatně na řádku) slouží jen pro `On Error GoTo` a `Resume`.
- Klíčová slova nelze použít jako identifikátory (`reserved-word`). Některá slova z VB6 jsou rezervovaná, ale nemají
  význam (`Variant`, `New`, `GoSub`, `Stop`, `Each`, `Like`, `Property` …); jejich použití hlásí `not-supported`
  s nápovědou, co použít místo nich.

## Datové typy

| Typ | Hodnoty | Výchozí hodnota |
| --- | --- | --- |
| `Byte` | 0 … 255 | `0` |
| `Integer` | −32 768 … 32 767 | `0` |
| `Long` | −2 147 483 648 … 2 147 483 647 | `0` |
| `Single` | 32bitové číslo s plovoucí řádovou čárkou, jen konečné hodnoty | `0` |
| `Double` | 64bitové číslo s plovoucí řádovou čárkou, jen konečné hodnoty | `0` |
| `Boolean` | `True`, `False` | `False` |
| `String` | 0 … 65 536 znaků Unicode | `""` |
| `Character` | odkaz na postavičku | `Nothing` |
| `Resource` | odkaz na zdroj balíčku (vlastnosti `Name`, `MediaType`) | `Nothing` |
| rozhraní hostitele | odkaz na objekt hostitele, například `CodeEditor` | `Nothing` |

Typy `Variant`, `Currency`, `Decimal`, `Date`, `LongLong`, `Object` ani třídy v jazyce nejsou. Výsledek, který by byl
nekonečný nebo NaN, je běhová chyba 6 (*Overflow*); takové hodnoty v jazyce neexistují.

## Konstanty a proměnné

| Deklarace | Kde | Význam |
| --- | --- | --- |
| `Dim x As T` | modul i procedura | proměnná; typ je povinný (`Dim a, b As Long` je chyba `missing-type` u `a`) |
| `Dim x As Long, y As Long` | modul i procedura | více proměnných, každá se svým typem |
| `Static x As T` | procedura | lokální proměnná, která si drží hodnotu mezi voláními |
| `Const N As T = výraz` | modul i procedura | konstanta skalárního typu; výraz musí jít vyhodnotit předem |
| `Dim WithEvents x As T` | jen modul | proměnná, jejíž události skript zpracovává (`T` je `Character` nebo rozhraní hostitele) |

- Proměnné modulu jsou vidět ve všech procedurách, proměnné procedury jen v ní. Blokový rozsah (uvnitř `If`, `For`)
  neexistuje.
- Lokální jméno se nesmí shodovat se jménem na úrovni modulu (`shadowed-name`). Ve VB6 by zakrylo proměnnou modulu.
- Každá proměnná začíná výchozí hodnotou svého typu, lokální proměnné při každém volání znovu.

## Operátory a převody

```vb
Version 1.0

Public Sub Main()
    Dim small As Integer
    Dim big As Long
    Dim ratio As Double
    Dim label As String
    Dim ok As Boolean

    small = 7.5                     ' Banker's rounding: 8
    big = small * 1000              ' Integer * Integer is Integer: 8000 still fits
    ratio = 7 / 2                   ' / always divides in floating point: 3.5
    label = "Ratio: " & ratio       ' & converts numbers with CStr: "Ratio: 3.5"
    big = big + CLng("42")          ' a String needs an explicit conversion
    ok = big > 0 And Len(label) > 0 ' conditions must be Boolean
    If ok Then label = label & vbCrLf & Hex$(255)
End Sub
```

Priorita operátorů od nejvyšší: `^`; unární `-`; `*` `/`; `\`; `Mod`; `+` `-`; `&`; porovnání `=` `<>` `<` `>` `<=`
`>=` `Is`; `Not`; `And`; `Or`; `Xor`; `Eqv`; `Imp`.

- `/` dělí vždy v plovoucí řádové čárce (`7 / 2` = 3,5). `\` je celočíselné dělení, `Mod` zbytek se znaménkem
  dělence. `^` počítá v `Double`.
- Celočíselný výsledek mimo rozsah svého typu je chyba 6, i u mezivýsledku: `Integer * Integer` je `Integer`, takže
  `200 * 200` přiřazené do `Integer` za běhu selže.
- Dělení nulou je chyba 11 (`0 / 0` chyba 6).
- `&` spojuje řetězce a čísla i logické hodnoty převádí na text. `+` spojí jen dva řetězce; řetězec s číslem je
  chyba `type-mismatch`.
- `And`, `Or`, `Xor`, `Not` jsou logické u `Boolean` a bitové u celých čísel. Obě strany se vyhodnotí vždy (žádné
  zkrácené vyhodnocení).
- Podmínka v `If`, `Do`, `While` musí být typu `Boolean`. `If n Then` je chyba; pište `If n <> 0 Then`.
- `Is` porovnává odkazy na objekty (`If a Is b Then`, `If p Is Nothing Then`); `=` na objektech je chyba.

Převody:

- Mezi číselnými typy se převádí automaticky při přiřazení i předání argumentu. Při převodu na celé číslo se
  zaokrouhluje na nejbližší sudé (`CInt(2.5)` = 2, `CInt(3.5)` = 4); hodnota mimo rozsah je chyba 6.
- Mezi řetězcem a číslem ani mezi `Boolean` a číslem se automaticky nepřevádí. Použijte `CLng`, `CDbl`, `Val`, `CStr`,
  `Str$`, `CBool`. `CInt(True)` je −1.
- Čísla se formátují vždy s desetinnou tečkou bez ohledu na nastavení Windows (`CStr(3.5)` = `"3.5"`).

## Procedury a funkce

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Dim x As Long, y As Long
    x = 1: y = 2
    Swap x, y                       ' ByRef is the default: x = 2, y = 1
    Swap (x), y                     ' (x) is a temporary copy: only y changes
    Set Panda = LoadCharacter("panda")
    Panda.Show
    Greet Panda, Text:="Hi!"        ' a named argument
    Call Greet(Panda)               ' Call needs parentheses; Text takes its default
    Panda.Speak "Sum: " & Sum(x, y)
End Sub

Private Sub Swap(A As Long, B As Long)
    Dim t As Long
    t = A: A = B: B = t
End Sub

Private Sub Greet(ByVal Who As Character, Optional ByVal Text As String = "Hello!")
    Who.Speak Text
End Sub

Private Function Sum(ByVal A As Long, ByVal B As Long) As Long
    Sum = A + B
End Function
```

- Procedura se volá bez závorek (`Swap x, y`) nebo slovem `Call` se závorkami (`Call Swap(x, y)`). Zápis
  `Swap(x, y)` jako příkaz je chyba `call-parentheses`. Funkce ve výrazu se volá se závorkami: `Sum(x, y)`.
- Funkce vrací hodnotu přiřazením do svého jména (`Sum = A + B`). Výsledek začíná výchozí hodnotou typu.
- Parametr bez `ByVal` je `ByRef`: procedura pracuje přímo s proměnnou volajícího. Proměnná předaná `ByRef` musí mít
  přesně typ parametru (`byref-type-mismatch`). Výraz, konstanta nebo argument v závorkách se předá jako dočasná kopie.
- `Optional` parametr musí mít výchozí hodnotu a stát za povinnými. `IsMissing` neexistuje.
- Pojmenované argumenty (`Text:="Hi!"`) fungují u procedur skriptu, metod postaviček i hostitele, ne u vestavěných
  funkcí.
- Procedury lze volat před jejich definicí a rekurzivně (nejvýše 64 úrovní, jinak chyba 28). Přetěžování neexistuje.
- `Exit Sub` a `Exit Function` proceduru ukončí.

## Pole a záznamy

```vb
Version 1.0

Private Type Spot
    X As Double
    Y As Double
End Type

Dim Route(1 To 4) As Spot
Dim Names() As String

Public Sub Main()
    Dim i As Long
    For i = LBound(Route) To UBound(Route)
        Route(i).X = i * 50
        Route(i).Y = 20
    Next i
    ReDim Names(0 To 1)
    Names(0) = "Panda"
    Names(1) = "Buddy"
    ReDim Preserve Names(0 To 2)    ' keeps Names(0) and Names(1)
    Names(2) = "Guest"
    Shout Names
End Sub

Private Sub Shout(Items() As String)  ' array parameters are always by reference
    Dim k As Long
    For k = LBound(Items) To UBound(Items)
        Items(k) = UCase$(Items(k))
    Next k
End Sub
```

### Pole

- `Dim a(10) As Long` má meze 0 … 10 (`Option Base` neexistuje), `Dim m(1 To 3, 1 To 4) As Single` dvě dimenze.
  Nejvýše 8 dimenzí a 1 000 000 prvků.
- `Dim a() As T` je dynamické pole bez prvků; prvky vzniknou až příkazem `ReDim`. `ReDim Preserve` zachová prvky,
  ale smí měnit jen horní mez poslední dimenze.
- `Erase` vynuluje pevné pole, dynamické pole uvolní. `LBound(a[, d])` a `UBound(a[, d])` vracejí meze.
- Index mimo meze je chyba 9. Pole se předává vždy odkazem; funkce pole vrátit nemůže. Pole polí neexistují.
- `a = b` zkopíruje celé pole do dynamického pole `a`.

### Záznamy (uživatelské typy)

- `[Private] Type … End Type` jen na úrovni modulu; `Public Type` není dovolený. Položky mohou být skaláry,
  `Character`, `Resource`, jiné záznamy a pole s pevnými mezemi.
- Přiřazení `p = q` kopíruje hodnoty všech položek. Záznamy nelze porovnávat operátorem `=`.
- Záznam se procedurám předává vždy odkazem (`ByVal` je chyba `record-byval`). Nesmí být parametrem vstupní procedury
  ani události.

## Podmínky a cykly

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Dim n As Long
    Set Panda = LoadCharacter("panda")
    Panda.Show
    For n = 1 To 3
        Select Case n
            Case 1
                Panda.Play "Wave"
            Case 2, 3
                Panda.Speak "Round " & n
            Case Else
                Panda.Speak "Never here"
        End Select
    Next n
    Do While n > 0                  ' after the For loop n is 4
        n = n - 1
        If n Mod 2 = 0 Then Panda.Play "Greet" Else Panda.Speak CStr(n)
    Loop
    While Panda.Visible
        Panda.Hide
    Wend
End Sub
```

| Konstrukce | Poznámka |
| --- | --- |
| `If c Then … Else …` na jednom řádku | příkazy oddělené `:` |
| `If c Then` … `ElseIf c Then` … `Else` … `End If` | |
| `Select Case e` … `Case 1, 2` … `Case 3 To 5` … `Case Is > 10` … `Case Else` … `End Select` | provede se první vyhovující `Case` |
| `For v = a To b [Step s]` … `Next [v]` | `v` musí být lokální číselná proměnná; uvnitř cyklu ji nelze přiřadit (`loop-variable-assigned`); krok 0 je chyba 5 |
| `Do [While c \| Until c]` … `Loop` nebo `Do` … `Loop [While c \| Until c]` | |
| `While c` … `Wend` | |
| `Exit For`, `Exit Do` | opustí nejvnitřnější cyklus daného druhu |
| `With objekt` … `.Člen` … `End With` | objekt nebo záznam (proměnná, prvek, položka) |
| `End` | ukončí celou instanci skriptu, včetně obsluhy dalších událostí |

`For Each`, `GoTo` (kromě `On Error GoTo`), `GoSub` a `Stop` v jazyce nejsou. Místo `Stop` použijte zarážku.

## Zpracování chyb

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    On Error GoTo Failed
    Set Panda = LoadCharacter("panda")
    Panda.Show
    On Error Resume Next
    Panda.Speak "Ratio: " & Ratio(0)  ' error 11 inside Ratio: this statement is skipped
    If Err.Number = 11 Then Panda.Speak "Nothing to divide yet."
    On Error GoTo Failed
    Err.Raise 20001, "demo", "Something went wrong"
    Panda.Speak "Done."
    Exit Sub
Failed:
    Panda.Speak "Error " & Err.Number & ": " & Err.Description
    Resume Next                       ' continues after the failed statement
End Sub

Private Function Ratio(ByVal d As Long) As Double
    Ratio = 10 / d
End Function
```

- Platí jediné pravidlo: chyba zastaví proceduru, pokud ji procedura neošetří, a šíří se do volající procedury
  (stejně jako ve VB6). Neošetřená chyba ukončí celé provádění (stav *Failed* ve Script Editoru).
- `On Error GoTo návěští`, `On Error Resume Next` a `On Error GoTo 0` platí pro aktuální proceduru. `Resume Next`
  pokračuje za příkazem, který chybu způsobil (u chyby uvnitř volané procedury za příkazem volání), `Resume návěští`
  na návěští. Samotné `Resume` (opakování příkazu) není dovolené, protože by znovu odeslalo požadavek postavičce.
- Chyba v hlavičce bloku (podmínka `If`, meze `For`, výraz `Select Case`) se týká celého bloku: `Resume Next`
  pokračuje až za `End If`, `Next`, `End Select`.
- `Err.Number`, `Err.Description`, `Err.Source`, `Err.Raise číslo[, zdroj[, popis]]` (čísla 1 … 65 535),
  `Err.Clear`. `Erl` neexistuje.
- Zrušení není chyba: když skript zastavíte tlačítkem **Stop** nebo když prohraje větev `Parallel Any`, obsluha
  `On Error` se nespustí.
- Každá chyba, ošetřená i neošetřená, se ve Script Editoru objeví na kartě **Events** (*handled* / *unhandled*).

Nejčastější běhové chyby:

| Číslo | Význam |
| --- | --- |
| 5 | neplatný argument (např. `Sleep` nad 600 000 ms, záporná délka v `Left$`, `Unload` postavičky hostitele) |
| 6 | přetečení (*Overflow*) |
| 9 | index mimo meze pole, pole bez prvků |
| 11 | dělení nulou |
| 13 | řetězec není číslo (`CLng("abc")`) |
| 91 | proměnná objektu je `Nothing` |
| 1001 | postavička nemá animaci (u animace, kterou nešlo zkontrolovat předem) |
| 1004 | postavička nemá stav |
| 1020 | požadavek postavičky zrušil někdo jiný (hostitel, jiné provádění) |
| 1030 | postavičku už používá jiná větev `Parallel` |
| 1031 | postavičku nelze načíst |
| 1040 – 1042 | zdroj neexistuje, má jiný typ nebo je poškozený |
| 1050 | překročen limit (například nekonečná smyčka bez čekání: 100 000 příkazů v jednom okamžiku logického času) |

Úplný seznam je v oddílu §12.3 specifikace.

## Události

Postavička i objekt hostitele mohou vyvolávat události. Skript je přijímá dvěma způsoby: obslužnou procedurou
nebo příkazem **`Wait For`**. Jeden druh události (proměnná a událost) smí skript přijímat jen jedním z nich
(`event-observed-twice`).

```vb
Version 1.0

Dim WithEvents Panda As Character
Dim Clicks As Long
Event Greeted(ByVal Total As Long)

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Panda.Show
    Panda.Speak "Click me!"
End Sub

Private Sub Panda_Click()
    Clicks = Clicks + 1
    Panda.Play "Wave"
    RaiseEvent Greeted(Clicks)
End Sub
```

- `Dim WithEvents` stojí na úrovni modulu. Obslužná procedura se jmenuje *proměnná*`_`*událost*, je `Private`, typu
  `Sub` a má parametry události deklarované `ByVal` (jinak `handler-signature`).
- Postavička má události `Click()` a `DoubleClick()`. Ve Script Editoru je vyvolá kliknutí na viditelnou (neprůhlednou)
  část postavičky na scéně. Dvojklik pošle nejdřív `Click`, potom `DoubleClick`.
- V instanci běží vždy jen jedno provádění. Obslužná procedura se proto spustí, až když vstupní procedura
  (nebo předchozí obslužná procedura) skončí; do té doby událost čeká ve frontě (nejvýše 64 událostí). Události se
  neztrácejí ani tehdy, když přijdou dřív, než na ně skript začne čekat.
- Skript, který má obslužné procedury, po skončení vstupní procedury dál čeká na události. Script Editor pak ukazuje
  stav *Completed — handling events (Stop to end)*; běh ukončíte tlačítkem **Stop** nebo příkazem `End` ve skriptu.
- `DoEvents` uvnitř vstupní procedury spustí obsluhu událostí, které jsou právě ve frontě, a pak pokračuje. Uvnitř
  obslužné procedury ani větve `Parallel` není dovolené.
- Každé nastavení proměnné `WithEvents` příkazem `Set` (i na stejný objekt) zahodí události této proměnné, které ještě
  čekají ve frontě.
- `Event Jméno(ByVal …)` a `RaiseEvent Jméno(…)` posílají událost hostiteli. CharacterStudio ji jen zapíše na kartu
  **Events** (filtr **Events**).

`Wait For` čeká na nejstarší událost daného druhu ve frontě. Hodnoty parametrů události lze uložit do proměnných
přesně stejného typu: `Wait For Editor.RunFinished(success)`. Časový limit se zapisuje jako souboj se `Sleep`
v bloku `Parallel Any`:

```vb
Version 1.0

Dim WithEvents Panda As Character

Public Sub Main()
    Dim clicked As Boolean
    Set Panda = LoadCharacter("panda")
    Panda.Show
    Panda.Speak "Click me within five seconds."
    Parallel Any
    Branch
        Wait For Panda.Click
        clicked = True
    Branch
        Sleep 5000
    End Parallel
    If clicked Then Panda.Play "Wave" Else Panda.Speak "Never mind."
    Panda.Hide
End Sub
```

## Postavičky

Postavičku skript získá dvěma způsoby: `Set Panda = LoadCharacter("panda")` ji načte a patří skriptu,
`Set Guide = HostCharacter("guide")` si ji půjčí od hostitele (viz [HostCharacter a HostObject](#hostcharacter-a-hostobject)).

- Argument `LoadCharacter` a `HostCharacter` musí být konstantní řetězec (`dynamic-name`), aby nástroje poznaly
  potřebné postavičky bez spuštění skriptu. Identifikátor není název souboru: na soubor ACS ho mapuje hostitel
  (Script Editor v části **Bindings**, balíček svými položkami).
- Opakované `LoadCharacter` se stejným identifikátorem vrátí tutéž postavičku. Načtená postavička je skrytá a stojí
  na pozici (0, 0).
- `Unload Panda` uvolní postavičku načtenou skriptem a všechny proměnné, které na ni odkazují, nastaví na `Nothing`.
  `Set Panda = Nothing` vymaže jen proměnnou. Postavičku hostitele uvolnit nelze (chyba 5).
- Na konci běhu se postavičky načtené skriptem uvolní samy.

### Metody, které čekají na postavičku

Tyto metody odešlou požadavek a čekají, než ho postavička dokončí:

| Metoda | Parametry | Skript pokračuje, když |
| --- | --- | --- |
| `Show` | `[Fast As Boolean = False]` | postavička je zobrazená (zahraje animaci stavu `Showing`) |
| `Hide` | `[Fast As Boolean = False]` | postavička je skrytá (stav `Hiding`) |
| `Play` | `Animation As String`, `[Interrupt As Boolean = False]` | animace skončí; opakující se animaci je nutné ukončit jinak (`Stop`, `Parallel Any`) |
| `PlayState` | `State As String`, `[Interrupt As Boolean = False]` | animace stavu začne |
| `Speak` | `Text As String`, `[Audio As Resource]`, `[Balloon As Boolean]`, `[Interrupt As Boolean = False]` | postavička domluví |
| `Think` | `Text As String`, `[Interrupt As Boolean = False]` | bublina s myšlenkou skončí |
| `MoveTo` | `X As Double`, `Y As Double`, `[Speed As Double]` | přesun skončí |
| `GestureAt` | `X As Double`, `Y As Double` | gesto skončí |
| `Wait` | `Milliseconds As Long` (0 … 600 000) | uplyne zadaný čas; postavička je celou dobu zaneprázdněná |

`Interrupt:=True` přeruší, co postavička právě dělá. Text pro `Speak` a `Think` smí mít nejvýše 4 096 znaků.
Neznámý název animace nebo stavu v uvozovkách odhalí kontrola předem (`unknown-animation`, `unknown-state`), pokud je
identifikátor propojený s postavičkou. Název složený za běhu kontrola ověřit nemůže (varování `unchecked-name`)
a chyba se projeví až za běhu (1001, 1004).

`PlayState` po spuštění animace stavu hned pokračuje a další požadavek téže postavičky stav přeruší. Kontrola na to
upozorní varováním `state-preempted`.

### Metody bez čekání

`Stop` (zastaví požadavky postavičky kromě `Show` a `Hide`), `StopAll` (zastaví všechny),
`DismissBalloon` (zavře bublinu).

### Vlastnosti

| Vlastnost | Typ | Přístup |
| --- | --- | --- |
| `Name` | `String` | čtení: identifikátor z `LoadCharacter` nebo jméno z `HostCharacter` |
| `Left`, `Top` | `Double` | čtení i zápis: poloha levého horního rohu v pixelech scény; zápis postavičku přesune okamžitě |
| `Width`, `Height` | `Double` | čtení: velikost snímku krát `Scale` |
| `Scale` | `Double` | čtení i zápis (větší než 0) |
| `Visible` | `Boolean` | čtení (zobrazit nebo skrýt ji lze jen metodami `Show` a `Hide`) |
| `IdleEnabled`, `SoundEffectsEnabled`, `SpeechEnabled`, `BalloonEnabled` | `Boolean` | čtení i zápis |

## Logický čas

Skript neběží podle hodin počítače, ale podle logického času T, který vlastní hostitel. Ve Script Editoru je T
vidět vlevo v záhlaví scény (`T = 12345 ms`) a ve sloupci **Time** karty **Events**.

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Panda.Show                      ' waits until the Showing animation has ended
    Sleep 1000                      ' the script pauses; Panda may start idling
    Panda.Wait 1000                 ' Panda stays busy for one second
    Panda.MoveTo 120, 40            ' waits until the move ends
    Panda.Left = 0                  ' a property write takes no time
End Sub
```

- Příkazy se provádějí jeden po druhém. Výpočty, přiřazení a zápisy vlastností trvají nulový logický čas. Čas plyne
  jen tam, kde skript čeká: na dokončení požadavku postavičky, na `Sleep`, na `Wait For`, na konec větví
  `Parallel` a na volání hostitele.
- `Sleep ms` je pauza skriptu (postavička může mezitím přejít do nečinnosti), `Panda.Wait ms` je pauza ve frontě
  postavičky (postavička je zaneprázdněná).
- Hostitel posouvá logický čas přesně k okamžikům, kdy může něco skončit. Při stejných vstupech (stejný skript,
  postavičky a stejně časované kliknutí) proto běh dopadne pokaždé stejně, na každém počítači.
- Ve Script Editoru plyne T spolu se skutečným časem, dokud není skript pozastavený ladicím nástrojem. Při pozastavení
  se logický čas zastaví pro všechny postavičky a po pokračování navazuje tam, kde byl; doba pozastavení v logickém
  čase neexistuje.
- Výpočet, který nikde nečeká (například nekonečný cyklus bez `Sleep`), se po 100 000 příkazech v jednom okamžiku
  logického času ukončí chybou 1050. Tuto chybu nelze ošetřit pomocí `On Error`.

## Parallel a Parallel Any

```vb
Version 1.0

Dim Panda As Character
Dim Buddy As Character

Public Sub Main()
    Set Panda = LoadCharacter("panda")
    Set Buddy = LoadCharacter("buddy")
    Buddy.Left = 180
    Parallel
    Branch
        Panda.Show
        Panda.Play "Wave"
    Branch
        Buddy.Show
        Buddy.Speak "Hello, Panda!"
    End Parallel
    Parallel Any
    Branch
        Panda.Play "Idle"
        Panda.Play "Idle"
    Branch
        Buddy.Wait 2000             ' the first branch to finish cancels the other one
    End Parallel
End Sub
```

- Blok má 2 až 8 větví `Branch`; bloky lze vnořit nejvýše čtyřikrát. Mezi `Parallel` a první `Branch` nesmí nic být.
- `Parallel` skončí, až doběhnou všechny větve. `Parallel Any` skončí, jakmile jedna větev normálně doběhne; ostatní
  větve se zruší (jejich požadavky postavičkám se zruší, zrušení není chyba). Co zrušené větve stihly zapsat,
  zůstává.
- Větve neběží ve vláknech. Střídají se v pevném pořadí vždy v místech, kde čekají, takže výsledek je
  předvídatelný.
- Jednu postavičku smí v bloku používat pro požadavky a zápisy vlastností jen jedna větev (`character-conflict`,
  za běhu chyba 1030). Čtení vlastností a `Stop` jsou dovolené odkudkoli.
- Dvě větve nesmějí zapisovat do stejné proměnné deklarované mimo blok (`branch-assignment`). Čtení je dovolené.
- Ve větvi ani v procedurách, které větev volá, nesmí být `DoEvents` a `End` (`invalid-in-branch`).
- Neošetřená chyba ve větvi zruší ostatní větve a vznikne na řádku `Parallel`, kde ji lze ošetřit.

Ve Script Editoru je každá větev samostatný kontext provádění; při ladění je vybíráte na kartě **Call Stack**
(viz [7. návod](../07-interactive-script-tutorial.md#zarážka-ve-větvi-a-kontexty-provádění)).

## Zdroje

Zdroje (texty, obrázky, zvuky) dodává skriptu balíček CharacterPack. Skript je zná jen podle identifikátoru;
jazykovou variantu vybírá balíček.

```vb
Version 1.0

Dim Panda As Character

Public Sub Main()
    Dim words As String
    Set Panda = LoadCharacter("panda")
    words = LoadResString("greeting")       ' a text/plain resource of the package
    Panda.Show
    Panda.Speak words
End Sub
```

- `LoadResString("id")` vrátí text zdroje typu `text/plain` nebo `text/markdown`.
- `LoadResource("id")` vrátí objekt `Resource`; zvuk typu `audio/wav` nebo `audio/mpeg` přehraje
  `Panda.Speak text, Audio:=zdroj`. U MP3 určuje délku řeči délka uložená v balíčku.
- Identifikátor musí být konstantní řetězec. Chybějící zdroj je chyba 1040, nesprávný typ 1041.

Ve Script Editoru fungují zdroje jen u skriptu otevřeného z balíčku v Package Editoru. U samostatného skriptu hlásí
kontrola `resource-unresolved` a řádek zdroje v části **Bindings** *Not available — needs a package host*. Postup
ukazují návody [3](../03-package-tutorial.md) a [8](../08-advanced-package-tutorial.md); formát balíčku popisuje
kapitola [CharacterPack](characterpack.md).

## HostCharacter a HostObject

Aplikace, ve které skript běží, mu může půjčit vlastní postavičku (`HostCharacter`) a zpřístupnit své funkce jako
objekty hostitele (`HostObject`). Objekt hostitele má rozhraní (typ), které hostitel popisuje souborem JSON:
metody, vlastnosti a události s typy parametrů.

```vb
Version 1.0

Dim Guide As Character
Dim WithEvents Editor As CodeEditor

Public Sub Main()
    Dim success As Boolean
    Set Guide = HostCharacter("guide")      ' a character the host application binds
    Set Editor = HostObject("editor")       ' an object of the host's CodeEditor interface
    Guide.Speak "Your program has " & Editor.LineCount() & " lines."
    Wait For Editor.RunFinished(success)
    If success Then Guide.Speak "It works!"
End Sub
```

Popis rozhraní `CodeEditor` použitý ke kontrole ukázky:

```json
{
  "interface": "CodeEditor",
  "members": [
    { "name": "LineCount", "kind": "function", "parameters": [], "returns": "Long" }
  ],
  "events": [
    { "name": "RunFinished", "parameters": [ { "name": "Success", "type": "Boolean" } ] }
  ]
}
```

- `HostObject` se používá jen ve tvaru `Set x = HostObject("jméno")`; typ proměnné určuje rozhraní. Volání metody
  hostitele je místo čekání: skript pokračuje, až hostitel volání dokončí.
- Parametry a výsledky jsou jen skalární hodnoty. Hostitel nemůže skriptu vrátit objekt a skript nemůže volat nic,
  co hostitel nepopsal.
- Bez popisu rozhraní kontrola členy objektu neověří (varování `unchecked-member`).

V CharacterStudiu: jméno z `HostCharacter` dostane v části **Bindings** řádek druhu **HostCharacter** a propojíte
ho se souborem ACS nebo s postavičkou z Character Editoru stejně jako `LoadCharacter`. Objekty hostitele
CharacterStudio neposkytuje: řádek **HostObject** hlásí *Not provided by CharacterStudio*, kontrola hlásí
`host-object-missing` a skript nelze spustit. Skript s objekty hostitele můžete v CharacterStudiu napsat
a zkontrolovat příkazem `characterstudio script-validate skript.charscript --interface popis.json`, spustit ho ale
musí aplikace, která tyto objekty poskytuje.

## Vestavěné funkce a konstanty

Vestavěné funkce přijímají jen poziční argumenty. Pozice v řetězcích se počítají od 1 a po znacích Unicode.

| Skupina | Funkce |
| --- | --- |
| Řetězce | `Len`, `Left$`, `Right$`, `Mid$`, `InStr([start,] s, hledané)`, `InStrRev`, `UCase$`, `LCase$`, `Trim$`, `LTrim$`, `RTrim$`, `Space$`, `String$(n, znak)`, `Replace(s, co, čím[, start[, počet]])`, `Asc`, `Chr$` |
| Převody | `CByte`, `CInt`, `CLng`, `CSng`, `CDbl`, `CBool`, `CStr`, `Str$`, `Val`, `Hex$`, `Oct$` |
| Matematika | `Abs`, `Sgn`, `Int`, `Fix`, `Round(x[, míst])`, `Sqr`, `Sin`, `Cos`, `Tan`, `Atn`, `Log`, `Exp` |
| Náhodná čísla | `Rnd` (bez argumentu), `Randomize [semínko]` |
| Pole | `LBound`, `UBound` |
| Objekty | `LoadCharacter`, `HostCharacter`, `HostObject`, `LoadResource`, `LoadResString` |
| Konstanty | `True`, `False`, `Nothing`, `vbCrLf`, `vbLf`, `vbTab`, `Pi` |
| Chyby | objekt `Err` |

Funkce s `$` lze psát i bez něj (`Left` = `Left$`), kromě `String$`. Nejsou k dispozici: `Format$`, `Split`, `Join`,
`StrComp`, `StrReverse`, `Like`, `MsgBox`, `InputBox`, `Timer`, `Now`, `Date` ani práce se soubory. `Rnd` vrací
`Single` z intervalu 0 až 1; `Int(Rnd * 6) + 1` je hod kostkou. `Randomize` bez čísla vrátí generátor na počáteční
hodnotu, `Randomize 7` ho nastaví na hodnotu 7: stejné semínko dává vždy stejnou řadu čísel. `UCase$` a `LCase$` ani
převody čísel nezávisí na jazyku Windows.

## Diagnostika

Kontrolu skriptu provádí Script Editor průběžně při psaní (karta **Diagnostics**, podtržení v kódu), Package Editor
při kontrole balíčku a příkazová řádka (`script-validate`). Každá zpráva má kód, závažnost (chyba nebo varování)
a pozici řádek:sloupec. Skript s chybou nelze spustit; varování spuštění nebrání.

| Druh | Kdy vzniká | Příklady kódů |
| --- | --- | --- |
| syntaxe | text nejde přečíst | `missing-version`, `unexpected-token`, `unterminated-string`, `call-parentheses`, `block-mismatch`, `not-supported`, `type-suffix` |
| statická kontrola | jména, typy, pravidla jazyka | `unknown-name`, `missing-type`, `type-mismatch`, `set-required`, `set-not-allowed`, `byref-type-mismatch`, `missing-argument`, `handler-signature`, `event-observed-twice`, `character-conflict`, `branch-assignment`, `invalid-entry`, `dynamic-name` |
| statická varování | podezřelý, ale platný kód | `unused-variable`, `unreachable-code`, `state-preempted`, `unchecked-member` |
| propojení | postavičky, animace, zdroje, objekty hostitele | `character-unresolved`, `unknown-animation`, `unknown-state`, `resource-unresolved`, `host-object-missing`; varování `unchecked-name` |
| běh | chyba za běhu | čísla chyb (viz [Zpracování chyb](#zpracování-chyb)) |

Animace a stavy se kontrolují jen u identifikátorů propojených s postavičkou. Skript zkontrolovaný bez postaviček
(například `script-validate` bez `--package`) proto může projít kontrolou a za běhu přesto skončit chybou 1001.

Běhové chyby ukazuje Script Editor na kartě **Events** červeně a ve stavu běhu (*Failed: error 11: Division by zero
(line 22)*). Dvojklik na řádek události s číslem řádku přesune kurzor na příslušný příkaz.

## Hlavní rozdíly oproti VB6

CharacterScript vychází z VB6, ale není s ním zdrojově kompatibilní. Nejčastější překvapení:

| Ve VB6 | V CharacterScript |
| --- | --- |
| `Sub Main()` bez `Public` je veřejná | je soukromá; vstupní procedura musí být `Public Sub` |
| `Dim x` bez typu je `Variant` | typ je povinný; `Variant` neexistuje |
| `Dim a, b As Long`: `a` je `Variant` | chyba `missing-type` |
| `"5" + 1` = 6, `"a" & 1` | `+` s řetězcem a číslem je chyba; spojujte `&`, převádějte `CLng`, `CStr` |
| `If n Then`, `b = 1` pro `Boolean` | podmínka i přiřazení do `Boolean` vyžadují `Boolean` (`If n <> 0 Then`, `CBool`) |
| `x%`, `n&`, `s$` | přípony typů nejsou; `$` jen ve jménech řetězcových funkcí |
| `GoTo`, `GoSub`, čísla řádků, `Stop` | nejsou; `GoTo` jen v `On Error GoTo` |
| `Resume` (opakovat příkaz) | není; jen `Resume Next` a `Resume návěští` |
| `For Each`, kolekce, třídy, `New`, `Property` | nejsou |
| `&HFFFF` = −1 (`Integer`) | `&HFFFF` = 65 535 (vždy `Long`) |
| lokální proměnná smí zakrýt proměnnou modulu | chyba `shadowed-name` |
| `DoEvents` spustí obsluhy kdykoli, i vnořeně | spustí jen čekající události; v obsluze a ve větvi `Parallel` není dovolené |
| `Rnd` a `Randomize` bez čísla podle času | pevný generátor; stejné semínko dává stejnou řadu |
| formát čísel podle nastavení Windows | vždy desetinná tečka |
| `Asc`, `Chr$` podle kódové stránky ANSI | kódové body Unicode |
| `End` ukončí program | ukončí instanci skriptu |
| `MsgBox`, soubory, `Declare`, COM, `CreateObject` | nejsou; skript ovlivní jen postavičky a objekty hostitele |

Navíc oproti VB6: řádek `Version`, typy `Character` a `Resource`, `LoadCharacter`, `HostCharacter`, `HostObject`,
`LoadResource`, `LoadResString`, `Parallel` / `Branch` / `Parallel Any`, `Wait For`, `Sleep` a konstanta `Pi`.

## Limity

| Limit | Výchozí hodnota |
| --- | --- |
| velikost skriptu | 1 MiB |
| délka fyzického řádku | 1 000 bajtů |
| vnoření bloků | 32 (`Parallel` 4) |
| procedur / proměnných modulu / příkazů | 500 / 1 000 / 10 000 |
| parametrů procedury | 16 |
| prvků jednoho pole | 1 000 000 |
| délka řetězce | 65 536 znaků |
| hloubka volání | 64 |
| `Sleep`, `Wait` | 600 000 ms |
| postaviček načtených najednou | 16 |
| větví `Parallel` | 8 |
| událostí ve frontě | 64 (další se zahodí a na kartě **Events** se objeví *dropped*) |
| příkazů v jednom okamžiku logického času | 100 000 (chyba 1050) |

## Související kapitoly

- [2. návod: Oživujeme postavičku pomocí CharacterScript](../02-script-tutorial.md)
- [7. návod: Interaktivní postavička a pokročilé ladění](../07-interactive-script-tutorial.md)
- [Klávesové zkratky](keyboard-shortcuts.md)
- [Příkazová řádka (CLI)](cli.md): `script-validate`, `script-inspect`
- [CharacterPack](characterpack.md)
