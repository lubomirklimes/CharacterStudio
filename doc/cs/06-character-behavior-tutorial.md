# Postavička, která přechází mezi animacemi a mluví

Postavička v programu nejen přehrává animace. Když nemá co dělat, přehrává klidové animace; když ji program přeruší,
má se rozumně „uklidit“; a když mluví, otevírá ústa a ozve se. V tomto návodu tohle chování pandě nastavíte a vyzkoušíte ho
přímo v Character Editoru, bez psaní skriptu. Nakonec pandě přidáte zvukový efekt a výsledek zkompilujete.

Návod zabere přibližně 60 minut. Předpokládá, že znáte [1.](01-character-tutorial.md)
a [4. návod](04-edit-character-tutorial.md).

## Co budete potřebovat

- CharacterStudio.
- [`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs).
- Ze složky [`doc/examples/character`](../examples/character/):
  - `mouths\` – sadu sedmi obrázků úst (`Closed.png`, `Wide1.png` až `Wide4.png`, `Medium.png`, `Narrow.png`).
    Je to jednoduchá schematická sada připravená jen pro tento návod, ne produkční kresba pandy. Každý obrázek má
    rozměr celého plátna (512 × 512) a obsahuje malou plošku v barvě obličeje, která zakryje nakreslený úsměv, a na ní
    tvar úst.
  - `pop.wav` a `chime.wav` – dva krátké syntetické zvuky (16bitové PCM, mono, 22 050 Hz).
- Pracovní složku, například `D:\Tutorial`. Zkopírujte do ní `Panda.acs`, oba zvuky a složku `mouths`.

Otevřete `Panda.acs` a dekompilujte ho do projektu `Panda-talk` (**Decompile**, postup ukazuje
[4. návod](04-edit-character-tutorial.md#2-dekompilace-do-projektu)). Na konci návodu z něj zkompilujete
`Panda-talk.acs`.

Většinu chování budete zkoušet na kartě **Playback**. Její části:

- **Animation requests** – žádosti o animace, jaké posílá program: hned, s přerušením, nebo jako připravená sekvence.
  Části **Live queue** (co se právě hraje a co čeká) a **History** (co se skutečně stalo).
- **Character runtime** – zobrazení a skrytí, nečinnost, mluvení, bublina, gesta a pohyb.
- **Lip-sync preview** – ruční zobrazení tvarů úst.
- **Branch & exit** – náhled větvení a výstupních větví vybrané animace.

## 1. Stavy a více animací pro jeden stav

Stav říká, co má postavička dělat v určité situaci ([1. návod](01-character-tutorial.md#6-stavy-co-dělá-panda-při-zobrazení-a-skrytí)).
Jeden stav může mít více animací. Běhové prostředí pak pokaždé vybere jednu z použitelných animací náhodně, takže
postavička nepůsobí strojově.

1. Na kartě **States** vyberte stav `IdlingLevel1`. V části **Mapped animations** je zatím jen `Idle`.
2. V rozbalovacím seznamu pod ním vyberte `Wave` a klikněte na **Add mapping** (+). Stav má teď dvě animace:
   `1. Idle, plays` a `2. Wave`.
3. Tlačítkem **Play state** si stav přehrajte. **Play state** přehraje vždy první použitelnou animaci seznamu (proto
   je u ní poznámka *plays*); pořadí změníte tlačítky **Move mapping up** a **Move mapping down**. Při skutečném běhu
   (nečinnost, **Show**, žádost o stav ze skriptu) vybírá běhové prostředí mezi použitelnými animacemi náhodně.

Při nečinnosti používá běhové prostředí stavy `IdlingLevel1`, `IdlingLevel2` a `IdlingLevel3`: nejdřív animace
první úrovně, po několika přehráních další úrovně, pokud ji postavička má.

4. Na kartě **Playback** v části **Character runtime** zaškrtněte **Idle**. Panda je v náhledu zobrazená a nic nedělá.
   Asi po 4 sekundách začne sama přehrávat `Idle` nebo občas zamává; další klidová animace přijde vždy asi 4 sekundy
   po skončení předchozí. V části **History** a v seznamu **Runtime events** vidíte, kdy a kterou animaci nečinnost
   spustila (například `#7 IdlingLevel1 started` a `animation Wave from frame 1`).
5. Zaškrtnutí **Idle** zrušte, aby vás nečinnost při dalších krocích nerušila.

Další stav si připravte rovnou, budete ho potřebovat později:

6. Na kartě **States** klikněte na tlačítko **+** (*Create a state with no mappings (editable projects)*), v dialogu
   **New state** vytvořte stav `GesturingRight` a přiřaďte mu animaci `Wave`.

Názvy stavů pro gesta a pohyb jsou z pohledu postavičky, která stojí čelem k vám: její pravá strana je na obrazovce
vlevo. `GesturingRight` tedy postavička hraje, když ukazuje na místo vlevo na obrazovce, a `MovingLeft`, když jde
po obrazovce doprava.

## 2. Větev snímku: zamávání, které se opakuje

*Větev snímku* (branch) je náhodný skok: po přehrání snímku animace s určitou pravděpodobností pokračuje jiným
snímkem. Takto se opakuje část animace, aniž byste ji museli kopírovat.

Animace `Wave` má tři části: zvednutí tlapky (snímky 1–8), dvě mávnutí (snímky 9–24) a spuštění tlapky (snímky
25–33). Nastavte, aby panda občas zamávala ještě jednou:

1. Vyberte animaci `Wave` a v časové ose **Frame 24**.
2. Na kartě **Frame Editor** rozbalte část **Transitions**. Řádek **In order** říká, co se stane po snímku, když se
   žádná větev nepoužije.
3. Klikněte na **Add branch**. V novém řádku nastavte pravděpodobnost `50` % a v poli **Jump to** zvolte
   **Frame 9**.
4. Klikněte na **Apply**. Větve se zapíšou jedním krokem zpět. Dokud jste na **Apply** nekliknuli, byla změna jen
   konceptem a projekt nešel uložit; **Revert** by ji zahodil.

Snímek může mít nejvýše tři větve a jejich pravděpodobnosti dohromady nesmí přesáhnout 100 %. Snímek s větví je na
časové ose označený ikonou.

## 3. Výstupní větev: rychlý konec při přerušení

Když program požádá o jinou animaci, právě hrající animace se nepřeruší uprostřed pohybu. Odejde po své *výstupní
větvi* (exit route), aby postavička skončila v klidné poloze. Ve výchozím nastavení (**Continue in order
(default)**) pokračuje animace po přerušení normálně až do konce, takže by panda dvakrát dozamávala.

Nastavte, aby při přerušení rovnou spustila tlapku:

1. Ve `Wave` vyberte **Frame 16** (konec prvního mávnutí).
2. V části **Transitions** zvolte v poli **Exit route** hodnotu **Frame 27** a klikněte na **Apply**.
3. Totéž nastavte pro **Frame 24**.

Pokud animaci přerušíte kdekoli během mávání, dohraje se jen do konce rozpracovaného mávnutí (do snímku 16 nebo 24)
a pak přeskočí na snímek 27, odkud tlapku spustí. Volba **End the animation** by animaci ukončila hned.

![Přechody snímku 24 a značky na časové ose](../images/character/transitions.png)

## 4. Náhled větvení a výstupní větve

1. Na kartě **Playback** v části **Branch & exit** přepněte z **Sequential** na **Preview with branching**.
   **Sequential** přehrává snímky jen popořadě a větve ignoruje.
2. Spusťte přehrávání pod plátnem. Panda teď některé mávnutí zopakuje. Náhled používá pevné semínko náhody (seed 0),
   takže se při každém spuštění chová stejně a výsledek můžete opakovaně kontrolovat.
3. Během mávání klikněte na **Test exit route**. Animace odejde z aktuálního snímku po výstupních větvích; řádky pod
   tlačítkem to potvrdí, například *Finished at frame 33 (via exit routes)* a *Exit finished at frame 33; the
   animation ended.*

Pod tím vidíte přechody snímku vybraného v časové ose (**In order**, **Branches**, **Exit route**). Kliknutím na číslo
snímku na něj přejdete, tlačítkem **Edit transitions…** otevřete jeho nastavení na kartě **Frame Editor**.

## 5. Co se hraje po skončení animace

Kromě přechodů jednotlivých snímků má každá animace návrat – co se přehraje, když skončí:

1. Vyberte `Wave` a na kartě **Properties** v části **Selected animation** najděte **After it finishes**.
2. Zvolte **Named animation**, do pole pod ním napište nebo vyberte `Idle` a klikněte na **Apply**.

Po zamávání se panda „nadechne“, než začne další požadovaná animace. Další možnosti jsou **Exit path** (animace
odejde po svých výstupních větvích) a **None** (postavička zůstane na posledním snímku). Na kartě **Playback** je
návrat vidět v části **Branch & exit** jako **After the animation**.

## 6. Žádosti o animace, přerušení a sekvence

Program obvykle nepřehrává animace přímo, ale posílá žádosti do fronty. Tak to zkoušíte i tady:

1. Na kartě **Playback** v části **Animation requests** vyberte v poli animaci `Wave` a klikněte na **Request animation
   now** (▶). Panda zamává, po skončení se přehraje návratová animace `Idle`.
2. Znovu vyžádejte `Wave` a hned potom vyberte `Goodbye` a klikněte na **Interrupt with animation**. Zamávání se
   přeruší, panda spustí tlapku po výstupní větvi a zahraje `Goodbye`.

Část **History** zaznamenává, co se skutečně stalo, například `#2 Wave started`, `#2 exit route of Wave (interrupted)`
a `#3 Goodbye started`. **Live queue** ukazuje, co právě hraje a co čeká.

Delší scénář si připravte jako sekvenci:

3. Vyberte `Greet` a klikněte na **Add**. Stejně přidejte `Wave`.
4. Vyberte `Goodbye` a klikněte na **Interrupt**. Krok se přidá se zaškrtnutou volbou **Interrupt previous step
   after** a výchozí hodnotou 500 ms; přepište ji na `1500`. `Goodbye` tak přeruší `Wave` jeden a půl sekundy po jeho začátku.
5. Klikněte na **Play sequence**. Sledujte **Live queue** a **History**.

![Sekvence, fronta a historie](../images/character/playback-sequence.png)

Během přehrávání žádostí je náhled v režimu **Agent playback** (štítek nad plátnem) a úpravy postavičky jsou
neaktivní. Do běžného náhledu se vrátíte tlačítkem **Stop preview** (čtvereček) pod plátnem.

Sekvence zůstane uložená v okně, dokud ji nezměníte: **Replay** ji přehraje znovu, kroky můžete přetáhnout nebo
posunout tlačítky, klávesa Delete odstraní vybraný krok. Sekvence slouží jen k vyzkoušení chování a do postavičky se neukládá.

## 7. Bublina, mluvení a myšlenky

Panda zatím nemá zapnutou bublinu. Nastavení bubliny je uložené přímo v postavičce:

1. Na kartě **Properties** v části **Character Style** zaškrtněte **Word balloon**. Tím postavička získá nastavení
   bubliny a zpřístupní se část **Speech Balloon**.
2. Část **Speech Balloon** teď ukazuje výchozí nastavení: **Lines · chars** 2 řádky po 28 znacích, barvy a písmo.
   Hodnoty můžete změnit; potvrzují se klávesou Enter. Ukázka pod nastavením je jen přibližný náčrt; skutečnou bublinu
   kreslí aplikace, která postavičku používá.

Teď pandu nechte promluvit:

3. Na kartě **Playback** v části **Character runtime** zaškrtněte **Balloon**. Volba platí jen pro náhled v editoru
   (výchozí hodnotu bere ze stylu postavičky při jejím otevření).
4. Do textového pole napište `Ahoj! Já jsem panda.` a klikněte na **Speak**. Pod tlačítky se zobrazí náhled bubliny
   s textem a řádek stavu ukáže, že postavička mluví (*speaking (Approximate, no audio, …)*).
5. Klikněte na **Think**: text se zobrazí v bublině myšlenek, bez hlasu a bez pohybu úst. **Stop speech** mluvení
   ukončí a bublinu zavře.

Pole **Voice** nabízí kromě výchozí volby **No audio (balloon and mouth only)** také **Automatic voice (character
language)** a hlasy nainstalované ve Windows; vybraný hlas se použije jen pro náhled v editoru. Historický hlas
uložený v postavičce (část **Text-to-Speech**) CharacterStudio nepoužívá ani nemění.

Panda zatím pusu neotvírá: nemá žádné tvary úst. To napravíte v dalším kroku.

## 8. Ústa: animace pro mluvení

Při mluvení postavička střídá *překrytí úst* (mouth overlays): sedm tvarů úst, které se kreslí přes snímek podle
toho, jaká hláska právě zní. Tvary se jmenují `Closed`, `Wide1` až `Wide4`, `Medium` a `Narrow`. Překrytí patří
k jednotlivým snímkům. Obvykle je má jedna jednoduchá animace, kterou postavička hraje ve stavu `Speaking`.

### Animace pro mluvení

1. V panelu **Animations** klikněte na **New animation** a vytvořte animaci `Speak`. Nová animace má jeden prázdný
   snímek bez vrstev.
2. Na kartě **Frame Editor** klikněte v části **Layers** na **Add layer…** a zvolte `image-000000` (první obrázek
   klidové animace). Vrstvě nastavte **X** `141` a **Y** `86` a potvrďte klávesou Enter. Snímek teď vypadá jako první
   snímek `Idle`.

### Import sady úst

3. Rozbalte část **Mouth overlays** a klikněte na **Import Set…**. Otevře se okno **Import mouth overlays**.
4. Klikněte na **Add PNG files…** a vyberte všech sedm souborů ze složky `mouths`. Každý řádek tabulky dostane tvar
   podle názvu souboru (okno upozorní, že nenašlo soubor s údaji o umístění `MouthOverlays.json` a tvary odvodilo
   z názvů; zkontrolujte je).
5. Zkontrolujte umístění. Obrázky mají rozměr celého plátna, proto **Source canvas origin** je `0`, `0`. Díky volbě
   **Trim transparent margins** se z každého obrázku uloží jen viditelná část a její posun se přičte k umístění:
   ve sloupcích **X** a **Y** uvidíte `226` a `229`.
6. Volby převodu nechte výchozí (**Exact palette colors only**, **Refuse partial alpha**). Sloupec **Replace** nechte
   nezaškrtnutý: ústa se kreslí přes snímek. (Volba **Replace body** by při zobrazení tvaru skryla první vrstvu
   snímku, což se hodí jen pro ústa nakreslená jako součást celé postavy.)
7. V náhledu **Preview on the current frame** zkontrolujte, že ústa sedí pod nosem, a klikněte na **Apply**. Shrnutí
   předem uvádí, že vznikne sedm obrázků a vše je jeden krok zpět.

![Import sady úst](../images/character/mouth-import.png)

Část **Mouth overlays** teď ukazuje **7 of 7 shapes**. Kliknutím na tvar zobrazíte jeho obrázek a posun; tlačítkem
**Preview shape** ho uvidíte na plátně. Polohu všech tvarů najednou posunete šipkami u **Move set** nebo tažením
na plátně (**Position on preview**). Obrázek tvaru upravíte stejně jako jiné obrázky (**Image Assets…**, ikona pro
úpravu pixelů).

### Kontrola a stav `Speaking`

8. Na kartě **Properties** se v kontrolách objeví varování *Frames define mouth overlays but no Speaking state maps to
   an animation, so lip-sync has nothing to play on.*
9. Na kartě **States** vytvořte stav `Speaking` a přiřaďte mu animaci `Speak`. Varování zmizí.

### Vyzkoušení

10. Na kartě **Playback** rozbalte část **Lip-sync preview**. S vybranou animací `Speak` ukazuje tlačítka všech sedmi
    tvarů; kliknutím na tvar ho zobrazíte na snímku, **Cycle** ukáže postupně všechny tvary (každý na 300 ms)
    a **Reset** ústa odstraní. U animace, jejíž snímek ústa nemá, nabídne část tlačítko **Find mouth frame**, které
    vybere nejbližší snímek s ústy.
11. Vyberte například animaci `Greet` a v části **Character runtime** klikněte na **Speak**. Panda přejde do animace
    `Speak` (stav `Speaking`), v náhledu bubliny je text a ústa se střídají. Bez zvoleného hlasu se pohyb úst jen
    přibližně odhaduje z textu; řádek stavu ukazuje aktuální tvar (například *mouth Wide4*).

![Panda mluví](../images/character/lip-sync.png)

Postavička použije animaci stavu `Speaking` jen tehdy, když snímek, na kterém zrovna stojí, ústa nemá. Pokud chcete,
aby mluvila i během jiné animace, přidejte ústa i jejím snímkům: tlačítkem **Copy overlay set** zkopírujete sadu
z jednoho snímku a **Paste overlay set** nebo **Apply overlay set to frames** ji použijete na dalších snímcích
(okno **Apply mouth overlay set** ukáže pro každý cílový snímek, zda mu sada geometricky odpovídá). Snímky s ústy jsou
na časové ose označené ikonou.

## 9. Gesta a pohyb

1. V části **Character runtime** klikněte u **Gesture** na šipku ←. Panda ukáže na místo vlevo na obrazovce, tedy na
   svou pravou stranu, a zahraje stav `GesturingRight`, kterému jste přiřadili `Wave`.
2. U **Move** klikněte na šipku →. Panda se posune o šířku postavičky doprava (v historii `MoveTo 512,0`). Náhled
   zůstává vystředěný; novou polohu ukazuje řádek stavu pod tlačítky (*position (512, 0)*). Při pohybu doprava po obrazovce
   by se hrál stav `MovingLeft` (doleva z pohledu postavičky); panda ho nemá, takže se jen přesune.

Stavy pro gesta (`GesturingLeft`, `GesturingRight`, `GesturingUp`, `GesturingDown`) a pohyb (`MovingLeft`,
`MovingRight`, `MovingUp`, `MovingDown`) přiřadíte stejně jako ostatní stavy. Skript je používá příkazy `GestureAt`
a `MoveTo` ([7. návod](07-interactive-script-tutorial.md)).

## 10. Zvuky

Ke snímku můžete přiřadit zvuk, který zazní, když se snímek zobrazí. Nový zvuk přidáte ze souboru WAV (8/16bitové PCM nebo
Microsoft/IMA ADPCM, mono nebo stereo, nejvýše 1 MiB); jiné soubory CharacterStudio odmítne a vysvětlí proč. Přesné
podmínky jsou v kapitole [Soubory a nastavení](reference/files-and-settings.md#zvuky).

### Přidání zvuku ke snímku

1. Vyberte animaci `Greet` a **Frame 1**.
2. Na kartě **Frame Editor** v části **Sound** klikněte na tlačítko **+** vedle seznamu zvuků a vyberte `pop.wav`.
   Zvuk se přidá do postavičky pod názvem `pop` a rovnou se přiřadí snímku; obojí je jeden krok zpět.
   Na časové ose se u snímku objeví ikona reproduktoru.
3. Tlačítkem ▶ (**Preview frame sound**) si zvuk přehrajte. Tlačítko hraje vždy, i když je vypnutý zvuk náhledu.
4. Zapněte ikonu reproduktoru vpravo na panelu nástrojů (**Sound**) a přehrajte `Greet`: zvuk zazní na začátku animace.

### Sdílený zvuk

5. Vyberte animaci `Goodbye` a její poslední snímek (**Frame 27**). V části **Sound** vyberte v rozbalovacím seznamu
   `pop`. Výběr platí hned.
6. Na kartě **Properties** v části **Assets** vyberte v poli zvuků `pop`. Pod ním je napsáno **Used by 2 frames**:
   oba snímky odkazují na tentýž zvuk.

![Sdílený zvuk v části Assets](../images/character/sound-assets.png)

### Náhrada zvuku

7. S vybraným `pop` klikněte na **Replace with WAV…** a vyberte `chime.wav`. Zvuk si ponechá název `pop`, ale oba
   snímky teď hrají nový zvuk. Náhrada je jeden krok zpět.

### Odebrání nepoužívaného zvuku a zpět

8. Klikněte na **Add WAV…** a vyberte znovu `chime.wav`. Do postavičky přibude zvuk `chime`, který zatím žádný snímek
   nepoužívá (**Not used by any frame**).
9. S vybraným `chime` klikněte na **Remove**. Zvuk zmizí.
10. Zkuste vybrat `pop`: tlačítko **Remove** je neaktivní a jeho popisek vysvětlí *Sound 'pop' is used by 2 frames
    (Greet frame 1, Goodbye frame 27). Choose another sound or No sound for those frames first.* Zvuk, který některý snímek používá, nejde odebrat; nejdřív mu musíte v části **Sound** přiřadit
    jiný zvuk nebo **No sound**.
11. Stiskněte Ctrl+Z: odebraný `chime` se vrátí. Ctrl+Y ho znovu odebere.

Vedle **No sound** nabízí seznam zvuků snímku i **Silent marker (stops sound)**, který na daném snímku ukončí
přehrávaný zvuk.

## 11. Uložení, opětovné otevření a kompilace

1. Uložte projekt (Ctrl+S) a zavřete okno Character Editoru. Pokud to bylo poslední otevřené okno, CharacterStudio se
   ukončí.
2. Spusťte CharacterStudio znovu a v okně **Start Window** otevřete projekt ze seznamu **Recent Projects**
   (`Panda-talk (Panda)`). Zkontrolujte, že `Greet` má na
   prvním snímku zvuk a že `Speak` má ústa.
3. Klikněte na **Compile** a uložte postavičku jako `Panda-talk.acs`.
4. Otevřete `Panda-talk.acs`. Na kartě **Properties** v části **Assets** je uvedený **1 sound**. Na kartě **Playback**
   vyzkoušejte **Speak**, **Gesture** a s nečinností **Idle** – všechno funguje i v hotovém souboru ACS, který je
   otevřený jen pro čtení.

Obsah hotového souboru můžete ověřit i z příkazové řádky: `characterstudio inspect Panda-talk.acs` vypíše mimo jiné
seznam zvuků a u každého snímku jeho zvuk a data úst ([CLI](reference/cli.md)).

Hotovo: `Panda-talk.acs` zamává jednou nebo vícekrát, při přerušení se rychle uklidí, při nečinnosti se zabaví,
mluví s bublinou a pohybem úst a pozdraví zvukem.

## Kam dál

- [7. návod](07-interactive-script-tutorial.md): postavičku ovládá skript, který reaguje na kliknutí a používá
  žádosti, přerušení a mluvení.
- [8. návod](08-advanced-package-tutorial.md): postavička v balíčku spolu se zvuky a texty v několika jazycích.
- [Soubory a nastavení](reference/files-and-settings.md): stavy, zvuky, paleta a omezení formátu ACS.
