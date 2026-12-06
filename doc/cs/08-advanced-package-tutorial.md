# Dvojjazyčný balíček s obrázky, zvukem a jeho údržba

V tomto návodu rozšíříte balíček `panda-tutorial` ze [třetího návodu](03-package-tutorial.md) na novou verzi 1.1.0:
dostane český a anglický název, náhledový obrázek a ikonu, pozdrav namluvený zvukem v obou jazycích, druhý skript se
dvěma vstupními procedurami a českou variantu prvního skriptu. Cestou si vyzkoušíte, jak CharacterStudio vybírá jazyk,
co se stane při přejmenování zdrojů, jak z chybového hlášení najít místo ve skriptu a jak vydat novou verzi balíčku.

Návod zabere přibližně 60 minut. Předpokládá, že znáte práci v **Package Editoru** ze třetího návodu.

## Co budete potřebovat

- CharacterStudio.
- Balíček `panda-tutorial.charpack` ze třetího návodu (pracovní dokument, ne sestavený `panda-tutorial-1.0.0.charpack`).
- Ukázkové soubory ze složky [`doc/examples/package/bilingual`](../examples/package/bilingual) (zkopírujte si je do
  pracovní složky, například `D:\Tutorial\bilingual`):

  | Soubor | K čemu slouží |
  | --- | --- |
  | `images/panda-preview.jpg` | náhled balíčku (JPEG 256 × 256) |
  | `images/panda-icon.png` | ikona balíčku a postavičky (PNG 64 × 64 s průhledností) |
  | `audio/en/greeting-voice.mp3` | „anglická nahrávka“ pozdravu, asi 1,25 s |
  | `audio/cs/greeting-voice.mp3` | „česká nahrávka“ pozdravu, asi 2,06 s |
  | `audio/bye.wav` | krátký zvuk k rozloučení (16bitový PCM, mono, 0,7 s) |
  | `scripts/tour.charscript` | text druhého skriptu |

  Zvukové soubory nejsou skutečné nahrávky řeči, ale krátké syntetické melodie. Pro tento návod stačí: liší se délkou,
  takže poznáte, která jazyková varianta hraje. Obrázky jsou zmenšený první snímek animace pandy.

- V kroku 11 soubor [`doc/examples/package/host/host-demo.charscript`](../examples/package/host).

Pokud nemáte balíček ze třetího návodu, můžete ho sestavit z připravené zdrojové složky
[`doc/examples/package/start`](../examples/package/start): zkopírujte ji do pracovní složky, ve zkopírované složce
`start` vytvořte podsložku `characters`, do ní zkopírujte [`Panda.acs`](../examples/completed/Panda.acs) pod názvem `panda.acs` a v příkazové řádce
spusťte `characterstudio pack-create start --out panda-tutorial.charpack` (podrobnosti v
[návodu k příkazové řádce](09-cli-tutorial.md)).

Hotový výsledek tohoto návodu je ve složce `bilingual` jako zdrojová složka balíčku: soubor `characterpack.json`
a všechny soubory, které popisuje, kromě postavičky. Skripty v ní můžete použít pro porovnání.

## 1. Výchozí stav

V Package Editoru otevřete `panda-tutorial.charpack` (**Open ▾ › Open Package…**; naposledy otevřené balíčky nabízí
nabídka **Open ▾** i přímo). Balíček obsahuje postavičku `panda`,
skript `hello-panda` a textový zdroj `greeting` v jazykově neutrální variantě (anglický text) a v češtině.

Dialog **Open Package…** nabízí v seznamu typů souborů i ostatní dokumenty (*All supported documents*). Zvolíte-li v něm
soubor ACS, projekt postavičky nebo skript, otevře se ve svém vlastním editoru a balíček v Package Editoru zůstane, jak byl.

Chcete-li si ponechat i původní stav, uložte nejdřív kopii příkazem **Save As…** (Ctrl+Shift+S). Pozor: po **Save As…**
pracujete dál v nové kopii a původní soubor zůstane beze změny.

## 2. Název a popis ve dvou jazycích

Klikněte na kořenovou položku stromu. U polí **Name** a **Description** zaškrtněte **Per language**. Místo jednoho pole se
objeví řádek pro každý jazyk balíčku (`en`, `cs`) a v obou je zatím dosavadní text. Upravte je takto:

| Pole | `en` | `cs` |
| --- | --- | --- |
| **Name** | `Panda Tutorial` | `Výuková panda` |
| **Description** | `A small bilingual CharacterPack from the CharacterStudio tutorials.` | `Malý dvojjazyčný balíček z návodů k CharacterStudiu.` |

Lokalizovaný text musí vždy obsahovat překlad v prvním jazyce balíčku; ostatní jazyky jsou nepovinné. Aplikace,
která balíček nabízí, tak má vždy aspoň jeden text, který může zobrazit.

Stejné zatržítko **Per language** mají i **Title** skriptu, **Display name (manifest)** a **Description** postavičky
a **Description** zdroje. Ve skriptu `hello-panda` nastavte **Title** na `Hello Panda` / `Ahoj, pando`.

## 3. Jak se vybírá jazyk

Aplikace, která balíček spouští (hostitel), předá seznam preferovaných jazyků, například `[cs-CZ, en]`. Pro každý
identifikátor se pak vezme varianta v prvním preferovaném jazyce, který ji má (i ve zkrácené podobě, `cs-CZ` → `cs`);
když žádný nemá, jazykově neutrální varianta; když ani ta není, varianta v prvním jazyce balíčku. Přesná pravidla jsou
v [referenci CharacterPack](reference/characterpack.md#výběr-jazyka).

Neutrální varianta se tedy uplatní až po všech preferovaných jazycích. Ve třetím návodu má `greeting` neutrální
anglický text a českou variantu, takže hostitel s preferencemi `[en, cs]` dostane češtinu. Když je anglický text
skutečně anglický, označte ho tak:

1. Ve stromu vyberte zdroj `greeting`.
2. V pravém panelu změňte **Language (empty: language-neutral)** na `en`.

V tabulce **Localization** má teď `greeting` zatržítka ve sloupcích `en` a `cs` a sloupec **neutral** je prázdný. Souhrn
nad tabulkou hlásí *Every id has a variant in every package language.* Pro jazyk, který balíček nemá (například němčinu),
se použije první jazyk balíčku, tedy angličtina.

Jazykově neutrální nechávejte zdroje, které na jazyku nezávisí: obrázky, zvukové efekty, data.

> **Tip:** Seznam jazyků náhledu (ikona zeměkoule) nabízí jen jazyky balíčku. Při spuštění
> jazykově neutrálního skriptu předá CharacterStudio jako preferenci jen vybraný jazyk náhledu, například `[en]`.
> Výsledek tedy odpovídá sloupci tabulky **Localization** pro tento jazyk.

## 4. Obrázek náhledu a ikona

1. Klikněte na **Add ▾ › Resource files…** a vyberte `images/panda-preview.jpg`. Ve skupině **Resources** vznikne zdroj
   `panda-preview`; střední panel ukáže obrázek a pod nadpisem jeho typ a velikost (u PNG i rozměr).
2. Stejně přidejte `images/panda-icon.png` (zdroj `panda-icon`).
3. Klikněte na kořenovou položku stromu a ve vlastnostech balíčku nastavte **Preview** na `panda-preview` a **Icon** na
   `panda-icon`.
4. Vyberte postavičku `panda` a v pravém panelu v části **Preview · icon** nastavte stejné dva zdroje.

![Lokalizované vlastnosti balíčku s náhledem a ikonou](../images/package/localized-metadata.png)

Na obrázku jsou zaškrtnutá pole **Per language** (1) a vybrané zdroje **Preview** a **Icon** (2).

Balíček smí obsahovat obrázky PNG a JPEG. Slouží k prezentaci balíčku a postaviček v aplikaci, která balíček nabízí;
skript je zobrazit nemůže. Přidávané soubory se do balíčku vkládají beze změny, CharacterStudio je nepřevádí ani
nezmenšuje.

## 5. Zvuk pozdravu v obou jazycích

### Anglická nahrávka

1. Klikněte na **Add ▾ › Resource files…** a vyberte `audio/en/greeting-voice.mp3`. Vznikne zdroj `greeting-voice`.
   Stavový řádek hlásí *Added resource greeting-voice (audio/mpeg; durationMs 1253 from the MP3 frames — check it)*.
2. V pravém panelu změňte **Language (empty: language-neutral)** na `en`.

V tabulce **Localization** je teď u `greeting-voice` ve sloupci `cs` údaj `→ en`. Zdroj nemá ani českou, ani neutrální
variantu, a tak se použije varianta v prvním jazyce balíčku.

### Česká nahrávka a kontrola kolizí

1. Přidejte `audio/cs/greeting-voice.mp3`. Protože identifikátor `greeting-voice` už existuje, vznikne nový zdroj
   `greeting-voice-2`.
2. V pravém panelu přepište **Package id (LoadResource, LoadResString)** na `greeting-voice` a potvrďte klávesou Enter.
   Zdroj se tím stane neutrální variantou identifikátoru `greeting-voice`.
3. Zkuste změnit jeho **Language** na `en`. CharacterStudio změnu odmítne, protože `greeting-voice` už anglickou variantu
   má: *Not changed: resource "greeting-voice" already has a en variant. Choose another language, or remove that variant
   first.* Pole se vrátí na původní hodnotu.
4. Zvolte `cs`. Ve stromu je teď `greeting-voice (en)` a `greeting-voice (cs)`.

CharacterStudio stejně odmítne každou úpravu, po které by identifikátor měl dvě varianty ve stejném jazyce nebo by
varianty jednoho zdroje měly různý typ (například MP3 a text). Nic se v takovém případě nezmění.

### Délka nahrávky, přehrání a odhad

Vyberte `greeting-voice (cs)`. Střední panel ukazuje *MPEG Layer III, 44100 Hz, 79 frames, about 2063 ms, 12.5 KiB*
a pravý panel pole **durationMs (the logical speech duration)** s hodnotou `2063`.

![Zvukový zdroj MP3](../images/package/audio-resource.png)

Tlačítka **Play** a **Stop** (1) jsou ve středním panelu, pole **durationMs** (2) a tlačítko **Estimate** (3) v pravém
panelu.

U zvuku MP3 je **durationMs** povinné: je to logická délka řeči, po kterou postavička mluví, bez ohledu na skutečnou
délku nahrávky. Při přidání souboru ji CharacterStudio odhadne z počtu rámců MP3; u WAV se délka bere ze souboru.
Podrobnosti jsou v [referenci CharacterPack](reference/characterpack.md#délka-zvuku-mp3).

Vyzkoušejte, jak se nesoulad projeví:

1. Vyberte `greeting-voice (en)`, do **durationMs** napište `3000` a stiskněte Enter.
2. Klikněte na **Play**. Melodie hraje přibližně 1,25 s a pak je ticho až do 3 s. **Play** hraje vždy deklarovanou délku;
   u MP3 bez **durationMs** je proto nedostupné. **Stop** přehrávání ukončí.
3. Spusťte kontrolu **Deep** (F7). Na kartě **Diagnostics** se objeví varování `audio-duration-mismatch`: *The frame walk
   estimates 1253 ms; durationMs is 3000.* Souhrn je *Deep: valid · 0 errors, 1 warning*: varování balíček neznehodnotí,
   jen upozorňuje.
4. Klikněte na **Estimate**. Hodnota se vrátí na `1253`.

Ručně zadaná delší hodnota může mít smysl, například když má bublina zůstat déle, než trvá nahrávka.

> **Častá chyba:** **Replace…** nahradí data zdroje, ale **durationMs** ponechá. Po nahrazení nahrávky jiné délky
> klikněte na **Estimate**.

## 6. Jednotné identifikátory: přejmenování zdroje

Zdroje se teď jmenují `greeting` a `greeting-voice`. Přejmenujte textový zdroj na `greeting-text`, aby si názvy
odpovídaly. Uvidíte přitom, co přejmenování udělá se skripty.

1. Vyberte `greeting (en)` a v pravém panelu přepište identifikátor na `greeting-text`. Potvrďte klávesou Enter.
2. CharacterStudio se zeptá, co s ostatními jazykovými variantami (dialog **Rename resource**):
   - **Yes** přejmenuje všechny varianty a s nimi i odkazy ve vlastnostech balíčku (například **Preview**, **Icon** nebo
     **License text**, pokud na zdroj ukazují).
   - **No** přejmenuje jen vybranou variantu; ta se stane variantou nového identifikátoru a ostatní zůstanou pod starým.
   - **Cancel** nic nezmění.

   Zvolte **Yes**.
3. Následuje upozornění, že skript `hello-panda` používá `LoadResource/LoadResString("greeting")` a že se jeho text
   nezmění. Potvrďte **Yes**.

Stavový řádek shrne: *Renamed resource "greeting" to "greeting-text" (all 2 variants renamed; 1 script still uses
"greeting": run Deep validation to find them).*

CharacterStudio nikdy nepřepisuje text skriptů, ani při přejmenování, ani při odebrání položky. Skript teď odkazuje na
neexistující zdroj. Najděte a opravte to místo:

1. Stiskněte F7 (**Deep**). Na kartě **Diagnostics** je chyba:

   | Level | Code | Item | Path · position | Message |
   | --- | --- | --- | --- | --- |
   | Deep | `script-reference` | script hello-panda | scripts/hello-panda.charscript 10:31 | CharacterScript resource-unresolved at 10:31: There is no resource "greeting" … |

   Souhrn nad seznamem je *Deep: not valid · 1 error, 0 warnings* a skript má ve stromu červený puntík (1). Řádek
   chyby (2) ukazuje, který skript a které místo v něm chybu způsobuje.
2. Dvakrát klikněte na řádek chyby (nebo ho vyberte a stiskněte Enter). Otevře se Script Editor se skriptem
   `hello-panda` a kurzor stojí na řádku 10. Script Editor chybný identifikátor podtrhne a v části **Bindings** u zdroje
   `greeting` ukazuje *Missing — the package has no resource with this…*; tlačítko **Run** je do opravy nedostupné.
3. Opravte řádek a rovnou k pozdravu přidejte zvuk:

   ```vb
   Panda.Speak LoadResString("greeting-text"), Audio:=LoadResource("greeting-voice")
   ```

   Parametr `Audio:=` přehraje zdroj jako nahranou řeč; přijímá zdroje WAV a MP3.
4. Uložte skript ve Script Editoru (Ctrl+S); text se tím použije v balíčku.
5. V Package Editoru stiskněte znovu F7. Souhrn je *Deep: valid · 0 errors, 0 warnings*.

![Chyba po přejmenování zdroje](../images/package/rename-diagnostics.png)

> **Tip:** Po každé úpravě balíčku se staré výsledky na okamžik zašednou (*Outdated*)
> a automatická kontrola **Structure** je nahradí svým výsledkem. Chyby, které najde jen **Content** nebo **Deep**, tím
> ze seznamu zmizí, i když opravené být nemusí. Po opravě proto vždy spusťte **Deep** znovu.

Vyzkoušejte skript: v seznamu jazyků náhledu zvolte `cs` a ve Script Editoru klikněte na **Run**. Panda řekne česky
*Ahoj! Já jsem Panda.* a bublina zůstane přibližně dvě sekundy, po dobu české nahrávky. S jazykem náhledu `en` mluví
anglicky a kratší dobu.

## 7. Druhý skript se dvěma vstupními procedurami

### Zvuk a text k rozloučení

1. Přidejte soubor `audio/bye.wav` (**Add ▾ › Resource files…**). Vznikne jazykově neutrální zdroj `bye`; střední panel
   ukazuje *WAVE, 16000 Hz, 700 ms, 21.9 KiB*. Klikněte na **Play**.
2. Klikněte na **Add ▾ › New text resource**, napište `Goodbye!`, identifikátor změňte na `bye-text` a jazyk na `en`.
3. V tabulce **Localization** dvakrát klikněte na buňku `cs` u `bye-text`, potvrďte vytvoření kopie a text přepište na
   `Na shledanou!`.

Místo dvojkliku v tabulce můžete použít tlačítko **Add variant** v pravém panelu nebo **Add ▾ › Language variant of the
selection**. Obě vytvoří kopii vybrané varianty v prvním jazyce balíčku, který ještě vlastní variantu nemá; jazyk kopie
pak můžete změnit v poli **Language**.

Ve sloupcích `en` i `cs` u zdroje `bye` je `→ neutral`: neutrální zdroj slouží všem jazykům a tabulka ho nepočítá mezi
chybějící překlady.

### Nový skript

1. Klikněte na **Add ▾ › New script**. Vznikne skript `script` s prázdnou procedurou `Main` a hned se otevře ve Script
   Editoru jako `script — panda-tutorial.charpack`.
2. Celý text nahraďte obsahem souboru `scripts/tour.charscript`:

   ```vb
   Version 1.0

   ' A second script with two entry procedures.
   Dim Panda As Character

   Public Sub Main()
       ShowPanda
       Panda.Speak LoadResString("greeting-text"), Audio:=LoadResource("greeting-voice")
       Panda.Play "Wave"
       Farewell
   End Sub

   Public Sub Farewell()
       ShowPanda
       Panda.Speak LoadResString("bye-text"), Audio:=LoadResource("bye")
       Panda.Hide
   End Sub

   Sub ShowPanda()
       If Panda Is Nothing Then
           Set Panda = LoadCharacter("panda")
           Panda.Scale = 0.6
       End If
       Panda.Show
   End Sub
   ```

   a uložte ho (Ctrl+S).
3. V Package Editoru vyberte skript `script` a v pravém panelu změňte identifikátor na `tour`. Záhlaví dokumentu ve
   Script Editoru se hned změní na `tour — panda-tutorial.charpack`. **Title** nastavte na `Panda tour` /
   `Prohlídka s pandou`.

Střední panel skriptu `tour` ukazuje v části **Public Sub entries (CharacterScript SDK)** dvě vstupní procedury:
`Main, Farewell`. Vstupní procedura je veřejná procedura (`Public Sub`), kterou může hostitel zavolat; `ShowPanda` je
soukromá pomocná procedura. CharacterStudio vstupní procedury a požadavky na hostitele zapisuje do balíčku podle textu
skriptu sám (zatržítko **Entries and host requirements follow the script** je zapnuté).

Skript můžete do balíčku dostat i jinak: **Add ▾ › Script file…** vloží kopii souboru z disku a **Add ▾ › Script from
the Script editor** kopii samostatného skriptu, který je právě aktivní ve Script Editoru. V obou případech vznikne kopie;
pozdější změny původního souboru se do balíčku nepromítnou.

> **Častá chyba:** Uložení jako (**As…**, Ctrl+Shift+S) ve Script Editoru uloží skript balíčku jako samostatný soubor
> a dokument se tím od balíčku odpojí. Balíček si ponechá text, který jste do něj naposledy uložili. Pro úpravy skriptu balíčku používejte **Save**
> (Ctrl+S).

Ve Script Editoru vyberte v rozbalovacím seznamu vedle tlačítka **Run** proceduru `Farewell` a klikněte na **Run**.
Panda se objeví, rozloučí se se zvukem `bye.wav` a zmizí. Seznam nabízí jen procedury, které lze spustit bez parametrů.

### Výchozí skript

Klikněte na kořenovou položku stromu a nastavte **Default script** na `tour`. Výchozí skript je ten, který aplikace
s balíčkem nabídne jako první. Výchozí skript i výchozí postavička jsou jen doporučení pro hostitele; v CharacterStudiu
spustíte kterýkoli skript.

## 8. Česká varianta skriptu

Překlad textů většinou stačí. Jazykovou variantu celého skriptu vytvořte, když se má postavička v jiném jazyce chovat
jinak. Česká panda bude místo mávání zdravit animací `Greet`.

1. Vyberte skript `hello-panda` a změňte jeho **Language** na `en` (ze stejného důvodu jako u textu v kroku 3).
2. V tabulce **Localization** dvakrát klikněte na buňku `cs` u `hello-panda` a potvrďte vytvoření kopie. Vznikne
   `hello-panda (cs)`.
3. Vyberte ho, klikněte na **Open in Script editor** a upravte proceduru `Main` takto (pomocnou proceduru `WaveTimes`
   můžete smazat):

   ```vb
   Public Sub Main()
       Set Panda = LoadCharacter("panda")
       Panda.Scale = 0.6
       Panda.Show
       Panda.Speak LoadResString("greeting-text"), Audio:=LoadResource("greeting-voice")
       Sleep 500
       Panda.Play "Greet"
       Panda.Hide
   End Sub
   ```

4. Uložte (Ctrl+S).

Všechny varianty jednoho skriptu musí mít stejné vstupní procedury a stejné požadavky na hostitele, protože hostitel
vybírá variantu jen podle jazyka a pak volá tutéž proceduru. Jiný počet procedur je chyba balíčku; jiné parametry
procedur se stejným názvem jsou varování `script-variant-mismatch` (kontrola **Deep**).

### Který jazyk skript používá

Skript v jazyce L (`hello-panda (cs)`) čte zdroje vždy podle svého jazyka; jazyk náhledu ani preference hostitele na to
vliv nemají. Jazykově neutrální skript (`tour`) čte zdroje podle preferencí hostitele, v CharacterStudiu podle jazyka
náhledu (viz [Výběr jazyka](reference/characterpack.md#výběr-jazyka)).

Ověřte si to: zvolte jazyk náhledu `en` a spusťte `hello-panda (cs)`. Panda mluví česky a zahraje `Greet`. Pak
spusťte `tour`: mluví anglicky. Přepněte náhled na `cs` a spusťte `tour` znovu: mluví česky.

![Česká varianta skriptu s jazykem náhledu en](../images/package/script-variant-run.png)

Záhlaví okna (1) ukazuje spuštěnou variantu `hello-panda (cs)`. Jazyk náhledu v Package Editoru je `en`, a přesto panda
mluví česky (2). Nad scénou je stav běhu (3).

### Výběr varianty skriptu

V CharacterStudiu spustíte vždy tu variantu skriptu, kterou otevřete. Hostitel ji vybírá sám podle svých preferencí,
stejnými pravidly jako u zdrojů. Jakou variantu by vybral, si po uložení balíčku můžete ověřit v příkazové řádce:

```powershell
characterstudio script-validate panda-tutorial.charpack --script hello-panda --language cs-CZ
```

Výstup jmenuje vybranou variantu, zde `…!scripts/cs/hello-panda.charscript`. Viz [návod k příkazové
řádce](09-cli-tutorial.md).

## 9. Pořadí jazyků a odebrání jazyka

Pořadí jazyků balíčku je pořadí priority. První jazyk je výchozí: musí ho obsahovat každý lokalizovaný text, použije se,
když jiná varianta chybí, a s ním se balíček otevře v náhledu.

1. Ve stromu klikněte na **Localization**. V seznamu **Languages (preferred first):** vyberte `cs` a klikněte na
   **Move earlier**. Stavový řádek hlásí *cs is now the first (default) language (preference order: cs, en)* a strom
   ukazuje **Localization (cs, en)**.
2. Vraťte pořadí tlačítkem **Move later** (s vybraným `cs`).

Pokud by některému lokalizovanému textu chyběl překlad do jazyka, který se má stát prvním, CharacterStudio se nejdřív
zeptá (dialog **Language order**). Balíček by pak nebyl platný, dokud překlad nedoplníte.

Odebrání jazyka si vyzkoušejte na němčině:

1. Do pole vedle **Add language** napište `de` a klikněte na **Add language**. V tabulce přibude sloupec `de`; u zdrojů
   s variantami `en` a `cs` je v něm `→ en`, u neutrálních zdrojů `→ neutral`.
2. Dvakrát klikněte na buňku `de` u `bye-text` a potvrďte vytvoření kopie.
3. V seznamu jazyků vyberte `de` a klikněte na **Remove**. Dialog **Remove language** vyjmenuje, co se odebere:
   *1 variant in de is removed: resource bye-text.* Potvrďte **Yes**.

Odebrání jazyka je jedna úprava: smaže všechny varianty v tomto jazyce, jeho překlady v lokalizovaných textech
a vyčistí vlastnosti balíčku, které by ukazovaly na odebraný zdroj. Otevřené dokumenty odebraných variant skriptů se ve
Script Editoru zavřou (u neuložených změn se zeptá). Skripty, které odebrané zdroje používají, se nezmění.

![Tabulka lokalizace hotového balíčku](../images/package/localization-final.png)

## 10. Nová verze postavičky

Postavička je v balíčku uložená jako kopie souboru ACS. Změny v Character Editoru se do balíčku nedostanou samy.

- **Open in Character editor** (postavička vybraná ve stromu) otevře jen dočasnou kopii postavičky z balíčku. Úpravy
  v ní balíček nezmění.
- Novou verzi postavičky do balíčku vložíte tlačítkem **Replace…** v pravém panelu. Vyberete soubor ACS, identifikátor
  `panda` zůstane a skripty postavičku najdou dál. Pokud balíček deklaruje GUID postavičky (zatržítko **Declare the ACS
  GUID**), převezme GUID nového souboru.
- **Add ▾ › Character from the Character editor** přidá postavičku z aktivního Character Editoru jako novou položku.
  Když balíček už postavičku `panda` má, dostane nová identifikátor `panda-2`; ke stávající postavičce se nepřipojí.

Postup: upravte postavičku, například podle [návodu k úpravě existující postavičky](04-edit-character-tutorial.md),
zkompilujte ji do nového souboru (třeba `Panda-1.1.acs`), v Package Editoru vyberte `panda` a klikněte na **Replace…**.
Pokud upravenou postavičku nemáte, vyzkoušejte si postup s `Panda.acs` z ukázkových souborů; stavový řádek ohlásí
*Replaced character panda with Panda.acs*, případně s dodatkem *(the declared GUID follows the new ACS)*, když má nový
soubor jiný GUID. Po výměně spusťte **Deep**: ověří, že nová postavička má všechny animace, které skripty
volají.

## 11. Požadavky na hostitele

Skript může používat i postavičku hostitele (`HostCharacter`) a objekty hostitele (`HostObject`), které mu poskytne
aplikace, ve které běží. Postavičku hostitele v CharacterStudiu propojíte v části **Bindings** Script Editoru; objekty
hostitele CharacterStudio neposkytuje, takže skript, který je vyžaduje, v něm nelze spustit, jen zkontrolovat. Pravidla
jsou v [referenci CharacterPack](reference/characterpack.md#požadavky-na-hostitele).

Vyzkoušejte si to na krátkém skriptu:

1. **Add ▾ › Script file…** a vyberte `host-demo.charscript` ze složky `doc/examples/package/host`.
2. Střední panel skriptu ukazuje v **Host requirements** *HostCharacter guide, HostObject editor (CodeEditor)*.
   Ve vlastnostech balíčku v části **Languages and host requirements** je řádek *host-demo: HostCharacter guide (bind it
   in the Script editor); HostObject editor (CodeEditor) — not provided by CharacterStudio: the script cannot run here*.
3. Stiskněte F7. Výsledek je *Deep: valid, partly unchecked · 0 errors, 1 warning*: varování `unchecked-member` říká, že
   metoda `LineCount` rozhraní `CodeEditor` nebyla ověřena, protože CharacterStudio popis rozhraní nemá.
4. Otevřete skript ve Script Editoru. V části **Bindings** je u postavičky hostitele `guide` *Missing — choose
   a character* a u objektu `editor` *Not provided by CharacterStudio*. Script Editor oba názvy ve skriptu podtrhne
   a tlačítko **Run** je nedostupné. Postavičku `guide` byste mohli propojit se souborem ACS; objekt `editor` nijak.
5. Skript `host-demo` z balíčku odeberte: vyberte ho ve stromu a stiskněte Delete. Skript se odebere bez dotazu, protože
   ho nic nepoužívá, a jeho dokument ve Script Editoru se zavře.

Řádek varování `unchecked-member` má ve sloupci **Level** hodnotu *Deep*. Úplnou kontrolu s popisem rozhraní umí
příkazová řádka: `characterstudio pack-validate <balíček> --interface code-editor.json` (ukázkový popis je ve složce
`host`) skončí výsledkem `valid`.

Balíček, jehož skript vyžaduje objekt hostitele, sestavit lze (výsledek *valid, partly unchecked* není chyba). Spustit ho
ale půjde jen v aplikaci, která daný objekt poskytuje.

## 12. Kontrola, uložení a sestavení nové verze

Před vydáním spusťte kontrolu **Deep** (F7). Výsledek *valid, partly unchecked* znamená, že balíček nemá chyby, ale něco
nešlo ověřit; varování výsledek nemění. **Save** zapíše rozpracovaný dokument (zkontroluje jen strukturu), **Build…**
zapíše hotový balíček jen tehdy, když nenajde žádnou chybu na žádné úrovni. Podrobně viz [Kontrola
balíčku](reference/characterpack.md#kontrola-balíčku) a [Uložení a sestavení](reference/characterpack.md#uložení-a-sestavení).

### Nová verze

1. Klikněte na kořenovou položku stromu a změňte **Content version** na `1.1.0`.
2. Uložte dokument (Ctrl+S). Souhrn na kartě **Diagnostics** je *Saved (structure check of the written file): valid ·
   0 errors, 0 warnings*.
3. Klikněte na **Build…** a potvrďte navržený název `panda-tutorial-1.1.0.charpack`. Souhrn je *Built (structure, content
   and deep checks): valid · 0 errors, 0 warnings* a karta **Output** ukazuje cestu, velikost, počty položek a řádek
   *Validation: Valid · digest …*.

![Sestavení verze 1.1.0](../images/package/build-1.1.0.png)

**Content version** je verze obsahu balíčku ve tvaru *hlavní.vedlejší.oprava*. Zvyšte ji při každém vydání, které někomu
předáte. Aplikace ji jen zobrazuje; o kompatibilitě nerozhoduje.

Otisk balíčku (*digest*) na kartě **Output** určuje obsah balíčku bez ohledu na to, jak je archiv uložen; porovnávejte
otisky, ne kontrolní součty souborů (viz [Otisk balíčku](reference/characterpack.md#otisk-balíčku-a-kontrolní-součet-souboru)).
Otisk verze 1.0.0 ze třetího návodu ukáže karta **Output** po jejím uložení nebo sestavení, případně příkaz
`characterstudio pack-inspect panda-tutorial-1.0.0.charpack`. Otisk verze 1.1.0 je jiný, protože se změnil obsah;
když tentýž obsah sestavíte znovu, otisk se nezmění.

## 13. Spuštění z jiné složky

1. Zkopírujte `panda-tutorial-1.1.0.charpack` do jiné složky, například `D:\Portable`. Nic dalšího nekopírujte.
2. V Package Editoru klikněte na **Open ▾ › Open Package…** a zkopírovaný soubor otevřete. Stavový řádek hlásí *Opened
   panda-tutorial-1.1.0.charpack: 1 character, 3 scripts, 9 resources. Nothing runs until you choose a script.*
3. Vyberte výchozí skript `tour`, otevřete ho ve Script Editoru a spusťte s jazykem náhledu `cs` i `en`.
4. Otevřete a spusťte i `hello-panda (cs)` a `hello-panda (en)`.

Všechny postavičky, texty a zvuky jsou **Provided by the package**. Balíček je soběstačný a můžete ho předat dál.

## Kam dál

- [CharacterPack](reference/characterpack.md): identifikátory, varianty, typy souborů, výběr jazyka, úrovně
  kontroly, otisk a kompatibilita.
- [Automatizujeme práci z příkazové řádky](09-cli-tutorial.md): sestavení balíčku ze složky, kontrola a otisk ve
  skriptu PowerShell.
- [CharacterScript](reference/characterscript.md): `LoadResource`, `LoadResString`, `Speak` s parametrem
  `Audio`, `HostCharacter` a `HostObject`.
- [Klávesové zkratky](reference/keyboard-shortcuts.md).
