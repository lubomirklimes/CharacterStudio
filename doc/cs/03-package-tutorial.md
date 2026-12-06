# Vytváříme vlastní CharacterPack

V tomto návodu spojíte v **Package Editoru** pandu z [prvního návodu](01-character-tutorial.md) a skript
z [druhého návodu](02-script-tutorial.md) do jednoho balíčku. Přidáte do něj pozdrav v angličtině a češtině, balíček
zkontrolujete, sestavíte a ověříte, že funguje i po přesunu do jiné složky.

Návod zabere přibližně 25 minut.

## Co je CharacterPack

**CharacterPack** je jeden soubor s příponou `.charpack`, který obsahuje všechno, co aplikace potřebuje k předvedení
postavičky:

- jednu nebo více postaviček ve formátu ACS,
- skripty v jazyce CharacterScript,
- zdroje (resources), tedy další soubory jako texty, obrázky nebo zvuky,
- metadata: identifikátor balíčku, verzi, název, popis, autory a licenci.

Proč balíček používat:

| | Soubor ACS | Samostatný skript | CharacterPack |
| --- | --- | --- | --- |
| Obsahuje postavičku | ano | ne, jen se na ni odkazuje | ano |
| Obsahuje program | ne | ano | ano |
| Postavičku je třeba ručně propojit | – | ano | ne, je v balíčku |
| Texty ve více jazycích | ne | ne | ano |
| Funguje po zkopírování jinam | ano | jen spolu se souborem ACS | ano |

Samostatný skript z druhého návodu fungoval jen proto, že jste v části **Bindings** ručně řekli, který soubor ACS je
„panda“. V balíčku je panda přímo uvnitř a skript ji najde podle identifikátoru sám.

## Co budete potřebovat

- CharacterStudio.
- `Panda.acs` z prvního návodu.
- `hello-panda.charscript` z druhého návodu.

Pokud jste předchozí návody nedělali, zkopírujte si do pracovní složky hotové soubory
[`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) a
[`doc/examples/completed/hello-panda.charscript`](../examples/completed/hello-panda.charscript).

## 1. Nový balíček

V okně **Start Window** klikněte v části **Quick Actions** na **New Package…**. Otevře se **Package Editor** s novým
prázdným balíčkem. Na kartě **Diagnostics** dole se hned objeví chyba `empty-package`: balíček musí obsahovat aspoň jednu
postavičku nebo skript. Po přidání první položky zmizí.

## 2. Prohlídka Package Editoru

![Package Editor](../images/package/editor-overview.png)

1. **Panel nástrojů** – **New**, **Open ▾**, **Save**, **Save As…**, přidávání položek (**Add ▾**), odebrání vybrané
   položky (ikona koše), kontrola (**Validate ▾**) a sestavení (**Build…**).
2. **Obsah balíčku** – strom se skupinami **Characters**, **Scripts**, **Resources** a **Localization**. Kořenová položka
   nese název a verzi balíčku.
3. **Střední panel** – podrobnosti vybrané položky. Pro kořen balíčku jsou to vlastnosti balíčku (**Package
   properties**), pro postavičku její animace, pro textový zdroj jeho text.
4. **Pravý panel** – vlastnosti vybrané položky, především její identifikátor.
5. **Spodní panel** – karta **Diagnostics** s výsledky kontrol a karta **Output** s výsledkem sestavení.
6. **Jazyk náhledu** (ikona zeměkoule) – jazyk, ve kterém se balíček zkouší při spuštění skriptu v CharacterStudiu.

## 3. Vlastnosti balíčku

Klikněte na kořenovou položku stromu a ve středním panelu vyplňte:

- **Package id**: `org.example.panda-tutorial`. Identifikátor balíčku musí být jedinečný. Skládá se z částí oddělených
  tečkami; každá část začíná malým písmenem a obsahuje jen malá písmena, číslice a pomlčky. Zvykem je začít obráceným
  názvem vlastní domény.
- **Content version**: ponechte `1.0.0`. Verze má tvar *hlavní.vedlejší.oprava*; při každém vydání nové podoby balíčku
  ji zvyšte.
- **Name**: `Panda Tutorial`.
- **Description**: krátký popis, například `A small CharacterPack from the CharacterStudio tutorials.`

Pole **Authors**, **Copyright** a **License (SPDX expression)** jsou nepovinná. Licenci vyplňte jen tehdy, když víte,
za jakých podmínek smí být obsah balíčku šířen.

## 4. Přidání postavičky

1. Klikněte na **Add ▾** a zvolte **Character from ACS file…**.

   ![Nabídka Add](../images/package/add-menu.png)

2. Vyberte soubor `Panda.acs`.

Ve skupině **Characters** se objeví položka `panda`. Střední panel ukazuje rozměr postavičky, počet animací a stavů,
seznam animací a náhled postavičky.

![Postavička v balíčku](../images/package/add-character.png)

V pravém panelu je pole **Package id (LoadCharacter)** (1). Je to identifikátor, pod kterým skripty postavičku načtou
příkazem `LoadCharacter`. CharacterStudio ho odvodil z názvu souboru: `Panda.acs` → `panda`. Skript z druhého návodu
volá `LoadCharacter("panda")`, takže identifikátor ponechte.

Protože je to první postavička balíčku, nastavil ji CharacterStudio i jako výchozí postavičku (**Default character**
ve vlastnostech balíčku). Tlačítkem **Open in Character editor** (2) si postavičku můžete prohlédnout v Character Editoru.
Otevře se tam kopie postavičky z balíčku; změny v Character Editoru se do balíčku samy nepromítnou. Novou verzi
postavičky do balíčku vložíte tlačítkem **Replace…** v pravém panelu.

> **Identifikátory položek** (postaviček, skriptů a zdrojů) mohou obsahovat jen malá písmena bez diakritiky, číslice
> a pomlčky a musí začínat písmenem. Pokud identifikátor později změníte, CharacterStudio vás upozorní, které skripty
> ho používají. Text skriptů ale sám nepřepíše; musíte ho upravit vy.

## 5. Přidání skriptu

1. Klikněte na **Add ▾** a zvolte **Script file…**.
2. Vyberte soubor `hello-panda.charscript`.

Ve skupině **Scripts** se objeví položka `hello-panda` a balíček ji nastaví jako výchozí skript (**Default script**).
Výchozí skript je *vstupní bod* balíčku: ten, který aplikace s balíčkem nabídne spustit jako první. Do pole **Title**
v pravém panelu můžete napsat čitelný název, například `Hello Panda`.

Když vyberete skript ve stromu, střední panel ukáže, co CharacterStudio ve skriptu našel: veřejné procedury (**Public Sub
entries (CharacterScript SDK)**: `Main`), požadavky na hostitele (**Host requirements**: none) a odkazy na položky balíčku (**Package
references**: `character panda`).

Skript se do balíčku zkopíruje. Pozdější změny souboru `hello-panda.charscript` na disku se do balíčku nepromítnou
a naopak.

## 6. Textový zdroj a lokalizace

Panda teď zdraví anglicky větou, která je napsaná přímo ve skriptu. Přesuňte pozdrav do zdroje a připravte ho ve
dvou jazycích. Tomu se říká *lokalizace*.

### Zdroj s anglickým textem

1. Klikněte na **Add ▾** a zvolte **New text resource**. Ve skupině **Resources** vznikne zdroj `text`.
2. Do velkého textového pole ve středním panelu napište `Hello! I am Panda.`
3. V pravém panelu přepište **Package id (LoadResource, LoadResString)** na `greeting`.

Pole **Language (empty: language-neutral)** nechte prázdné. Zdroj tak bude *jazykově neutrální*: použije se pro každý
jazyk, který nemá vlastní překlad.

Nový balíček už jeden jazyk má: angličtinu (`en`). Uvidíte ji v části **Localization** i v názvu uzlu
**Localization (en)** ve stromu. Čeština se přidá v dalším kroku.

### Přidání češtiny

1. Ve stromu klikněte na **Localization**. Střední panel ukáže tabulku jazyků.
2. Do pole vedle tlačítka **Add language** napište `cs` a klikněte na **Add language** (1). Jazyk se zadává jazykovou
   značkou, například `cs` pro češtinu nebo `de` pro němčinu. Balíček má teď jazyky `en` (ten v něm byl od začátku)
   a `cs`.
3. V tabulce (2) dvakrát klikněte na buňku ve sloupci `cs` u zdroje `greeting`. CharacterStudio se zeptá, zda má českou
   variantu vytvořit jako kopii k překladu (*There is no cs variant of greeting. Create it as a copy to translate?*).
   Potvrďte tlačítkem **Yes**. Ve stromu vznikne zdroj `greeting (cs)` a otevře se.
4. V textovém poli nahraďte anglický text českým: `Ahoj! Já jsem Panda.`

![Česká varianta zdroje](../images/package/resource.png)

Tabulka v části **Localization** teď vypadá takto:

![Tabulka lokalizace](../images/package/localization.png)

- U zdroje `greeting` je zatržítko ve sloupci **neutral** (anglický text) a ve sloupci `cs` (český překlad).
- Ve sloupci `en` je `→ neutral`: angličtina (jazyk, který balíček měl od začátku) nemá vlastní variantu, proto se pro ni
  použije jazykově neutrální text. Proto také tabulka hlásí *1 missing translation*. Pro tento návod to stačí. Hostitel,
  který preferuje angličtinu a pak češtinu (`[en, cs]`), ale dostane český text, protože čeština vlastní variantu má;
  proč to tak je a jak tomu předejít, ukazuje [osmý návod](08-advanced-package-tutorial.md#3-jak-se-vybírá-jazyk).
- U skriptu `hello-panda` je `→ neutral` v obou jazycích: skript je jen jeden, společný pro všechny jazyky. Překládat se
  bude jen text.

Pořadí jazyků v balíčku určuje jejich prioritu: první jazyk (`en`) je výchozí. Jazyk vyberete v seznamu **Languages
(preferred first):** a tlačítky **Move earlier** a **Move later** ho posunete o jedno místo. Jak pořadí ovlivňuje výběr
jazyka, ukazuje [osmý návod](08-advanced-package-tutorial.md#3-jak-se-vybírá-jazyk).

## 7. Úprava skriptu v balíčku

Skript ještě zdraví pevně zapsaným textem. Upravte ho tak, aby pozdrav načítal ze zdroje:

1. Ve stromu vyberte skript `hello-panda` a ve středním panelu klikněte na **Open in Script editor**. Skript se otevře
   ve Script Editoru jako `hello-panda — <název souboru balíčku>` (1). Dokud balíček neuložíte, je to
   `hello-panda — Untitled package`.
2. Řádek

   ```vb
   Panda.Speak "Hello! I am Panda."
   ```

   změňte na

   ```vb
   Panda.Speak LoadResString("greeting")
   ```

   Změněný řádek je na obrázku označený (3). Funkce `LoadResString` vrátí text zdroje s daným identifikátorem v jazyce, ve kterém skript právě běží.
3. Klikněte na **Save** ve Script Editoru (Ctrl+S). Text se tím uloží do balíčku, ne do souboru na disku.
   Stavový řádek to potvrdí zprávou *Applied hello-panda to the package … Save the package in the Package editor to
   keep it.*

![Skript balíčku ve Script Editoru](../images/package/script-in-editor.png)

V části **Bindings** (2) teď u postavičky `panda` i u zdroje `greeting` stojí **Provided by the package**. Nic není třeba
propojovat ručně.

> **Častá chyba:** Uložení ve Script Editoru změní jen otevřený balíček v Package Editoru. Aby se změna dostala do
> souboru `.charpack`, musíte uložit i balíček (krok 9). Pokud ve Script Editoru zůstanou neuložené změny skriptu
> balíčku, Package Editor se při ukládání nebo sestavení zeptá, zda je má použít (dialog **Package scripts**:
> **Yes** je použije, **No** uloží balíček s dosavadním textem skriptu, **Cancel** nic neuloží).

## 8. Spuštění skriptu z balíčku

1. V Package Editoru vyberte v seznamu jazyků náhledu (ikona zeměkoule) `cs`.
2. Ve Script Editoru klikněte na **Run**.

Panda se objeví a v bublině řekne *Ahoj! Já jsem Panda.* Když jazyk náhledu přepnete na `en` a skript spustíte znovu,
řekne *Hello! I am Panda.* Angličtina totiž nemá vlastní variantu, a tak se použije jazykově neutrální text. Přesně to
ukazuje i tabulka v části **Localization**.

Skript spuštěný z balíčku se ladí úplně stejně jako samostatný skript z druhého návodu: nastavte zarážku (F9), spusťte
**Debug** a krokujte. Každé spuštění pracuje s kopií balíčku pořízenou v okamžiku spuštění, takže změny balíčku se
projeví až při novém **Run** nebo **Debug**, ne při **Restart** (viz [Restart a nová verze
skriptu](07-interactive-script-tutorial.md#8-restart-a-nová-verze-skriptu)).

## 9. Uložení balíčku

V Package Editoru klikněte na **Save** a uložte balíček do pracovní složky jako `panda-tutorial.charpack`. Uložený
soubor CharacterStudio hned zkontroluje na úrovni **Structure** (viz krok 10) a na kartě **Diagnostics** ukáže souhrn
*Saved (structure check of the written file): valid · 0 errors, 0 warnings*. Balíček se strukturální chybou (například
prázdný balíček) se neuloží: stavový řádek hlásí *Not saved* a existující soubor zůstane beze změny.

V Package Editoru neexistuje zvláštní formát projektu: upravovaným dokumentem je přímo soubor `.charpack`. Kdykoli ho
můžete znovu otevřít příkazem **Open ▾** a pokračovat v úpravách.

## 10. Kontrola balíčku

Klikněte na **Validate ▾**. Nabídka obsahuje tři úrovně kontroly; každá zahrnuje i kontroly předchozí úrovně:

![Kontrola balíčku](../images/package/validation.png)

- **Structure** – zkontroluje, že archiv a jeho popis (manifest) mají správný tvar: identifikátory, verze, jazyky
  a cesty k souborům. Tato kontrola běží automaticky po každé úpravě.
- **Content** – navíc přečte všechny soubory v balíčku a ověří jejich kontrolní součty, typ obsahu, hlavičky souborů ACS
  a to, že skripty lze načíst a mají deklarované vstupní procedury.
- **Deep** (F7) – navíc úplně načte postavičky a zkontroluje skripty vůči obsahu balíčku: že existují postavičky,
  animace a zdroje, na které se skripty odkazují.

Spusťte postupně všechny tři kontroly. Po každé se na kartě **Diagnostics** zobrazí výsledek; po poslední
*Deep: valid · 0 errors, 0 warnings*.

> **Častá chyba:** Uložit lze i balíček s chybami obsahu, například se skriptem, který volá neexistující animaci.
> Kontrola **Deep** takové chyby odhalí ještě předtím, než balíček někomu pošlete.

## 11. Sestavení balíčku

Uložený balíček je pracovní dokument. Sestavený balíček je hotová verze určená k předání: sestavení ho znovu
zkontroluje na všech třech úrovních a výsledný soubor zapíše, jen když v něm nejsou žádné chyby.

1. Klikněte na **Build…** (Ctrl+B).
2. Zvolte název výstupního souboru, například `panda-tutorial-1.0.0.charpack`, a potvrďte.
3. Na kartě **Output** se objeví cesta k souboru, jeho velikost, výsledek kontroly a otisk balíčku (*digest*), podle
   kterého se dají porovnávat verze balíčku (stejný řádek se objeví i po uložení). Souhrn na kartě **Diagnostics** je *Built (structure, content and deep
   checks): valid · 0 errors, 0 warnings*.

![Výsledek sestavení](../images/package/build-result.png)

Pokud by sestavení selhalo, zobrazí se *Not built* a případný existující výstupní soubor zůstane beze změny.

## 12. Otevření a spuštění hotového balíčku

Nakonec ověřte, že je balíček soběstačný:

1. Zkopírujte soubor `panda-tutorial-1.0.0.charpack` do jiné složky, například na plochu nebo do nové prázdné složky.
   Na obrázku je to složka `D:\Portable`. Soubory `Panda.acs` a `hello-panda.charscript` nekopírujte.
2. V Package Editoru klikněte na **Open ▾** a zvolte **Open Package…**. Vyberte zkopírovaný soubor. Otevřením se nic
   nespustí, což potvrzuje i stavový řádek: *Nothing runs until you choose a script.*
3. Ve stromu vyberte výchozí skript `hello-panda`, klikněte na **Open in Script editor** a ve Script Editoru na **Run**.

![Balíček spuštěný z jiné složky](../images/package/portable-run.png)

Záhlaví Script Editoru (1) ukazuje, že skript pochází ze zkopírovaného balíčku. Postavička i pozdrav jsou **Provided by
the package** (2) a panda mluví (3) v jazyce zvoleném pro náhled. Balíček nepotřebuje původní soubory a můžete ho předat
dál.

## Požadavky na hostitele

Skript může kromě postaviček z balíčku používat i postavičku nebo objekty, které mu poskytne aplikace, ve které běží
(hostitel). Balíček z tohoto návodu nic takového nepotřebuje (*No script needs host characters or host objects.*);
podrobnosti jsou v [referenci CharacterPack](reference/characterpack.md#požadavky-na-hostitele).

## Kam dál

- [Dvojjazyčný balíček s obrázky, zvukem a jeho údržba](08-advanced-package-tutorial.md)
- [Automatizujeme práci z příkazové řádky](09-cli-tutorial.md)
- [CharacterPack](reference/characterpack.md)
- [CharacterScript](reference/characterscript.md)
