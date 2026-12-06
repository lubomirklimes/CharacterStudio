# CharacterStudio – začínáme

[English](../en/README.md) | Čeština

CharacterStudio je aplikace pro Windows, ve které vytvoříte animovanou postavičku, pomocí krátkého programu ji naučíte,
co má dělat, a nakonec ji spolu s programem zabalíte do jediného souboru, který můžete předat dál.

Po spuštění se zobrazí okno **Start Window**. Z něj otevřete jeden ze tří editorů: **Character**, **Script** nebo **Package**.
V části **Recent Projects** najdete naposledy otevřené soubory a v části **Quick Actions** příkazy pro vytvoření nového
dokumentu.

![Okno Start Window](../images/common/start-window.png)

## Tři základní pojmy

- **ACS** je soubor s animovanou postavičkou (přípona `.acs`). Obsahuje obrázky jednotlivých snímků, animace složené
  z těchto snímků a stavy, které určují, co postavička dělá například při zobrazení nebo skrytí. Formát pochází
  z technologie Microsoft Agent a CharacterStudio ho umí otevírat, upravovat i vytvářet.
- **CharacterScript** je jednoduchý programovací jazyk podobný jazyku Visual Basic. Skript (přípona `.charscript`)
  říká postavičce, kdy se má objevit, jakou animaci zahrát, co má říct a kdy zmizet.
- **CharacterPack** je balíček (přípona `.charpack`), který spojí postavičky, skripty a další soubory, například texty
  v několika jazycích, do jednoho souboru. Balíček je soběstačný: funguje i po zkopírování na jiné místo nebo jiný počítač.

## Základní návody

| Návod | Co se naučíte | Výsledek |
| --- | --- | --- |
| [1. Vytváříme vlastní animovanou postavičku](01-character-tutorial.md) | Character Editor: nová postavička z GIFů, náhled, délka snímků, stavy, kompilace | `Panda.acs` |
| [2. Oživujeme postavičku pomocí CharacterScript](02-script-tutorial.md) | Script Editor: první skript, spuštění, ladění krok za krokem | `hello-panda.charscript` |
| [3. Vytváříme vlastní CharacterPack](03-package-tutorial.md) | Package Editor: balíček s postavičkou, skriptem a českým i anglickým textem | `panda-tutorial-1.0.0.charpack` |

Základní návody doporučujeme projít v uvedeném pořadí, protože každý navazuje na výsledek předchozího.

## Pokročilé návody

| Návod | Co se naučíte | Výsledek |
| --- | --- | --- |
| [4. Upravujeme existující postavičku a její animace](04-edit-character-tutorial.md) | dekompilace ACS, úpravy animací, snímků, vrstev a obrázků, export GIFu a sprite sheetu, metadata, kontroly, nová kompilace | `Panda-v2.acs` |
| [5. Hromadný import, zarovnání a opravy snímků](05-animation-repair-tutorial.md) | import složky GIFů se zarovnáním, porovnávání snímků, diagnostika, kreslení, opravy a jejich přenos na další snímky | projekt `Panda05` |
| [6. Postavička, která přechází mezi animacemi a mluví](06-character-behavior-tutorial.md) | stavy a nečinnost, větve snímků a výstupní větve, požadavky na animace, bublina, ústa a lip-sync, zvuky | `Panda-talk.acs` |
| [7. Interaktivní postavička a pokročilé ladění](07-interactive-script-tutorial.md) | události, podmínky, funkce, `Wait For`, `Parallel Any`, pohyb, ladění souběžných větví | `interactive-panda.charscript` |
| [8. Dvojjazyčný balíček s obrázky, zvukem a jeho údržba](08-advanced-package-tutorial.md) | lokalizovaná metadata, obrázky a zvuky, varianty skriptů, pořadí jazyků, přejmenování a údržba, verze a otisk balíčku | `panda-tutorial-1.1.0.charpack` |
| [9. Automatizujeme práci z příkazové řádky](09-cli-tutorial.md) | příkazová řádka CharacterStudio, výstupy JSON, bezpečné přepisování, skript `build-pack.ps1` | `hello-panda-cli-1.0.0.charpack` |

Pokročilé návody na sebe nenavazují. Každý začíná hotovým výsledkem některého základního návodu nebo ukázkovými soubory.

## Referenční příručky

| Příručka | Obsah |
| --- | --- |
| [CharacterScript](reference/characterscript.md) | jazyk CharacterScript: typy, příkazy, procedury, události, metody postavičky, logický čas, rozdíly oproti VB6 |
| [CharacterPack](reference/characterpack.md) | formát balíčku: identifikátory, jazykové varianty, výběr jazyka, požadavky na hostitele, úrovně kontroly, otisk |
| [Příkazová řádka](reference/cli.md) | všech 19 příkazů, návratové kódy, chybové kódy, výstupy JSON, pravidla přepisování |
| [Klávesové zkratky](reference/keyboard-shortcuts.md) | zkratky všech tří editorů, plátna, editoru pixelů a ladicího nástroje |
| [Soubory a nastavení](reference/files-and-settings.md) | projekty a soubory, ukládání a obnovení, chráněné složky, nastavení, známá omezení |

## Co budete potřebovat

- Počítač s Windows 10 nebo novějším a aplikaci CharacterStudio. K 9. návodu navíc příkazovou řádku CharacterStudio,
  která se dodává jako samostatný archiv.
- Ukázkové soubory ze složky [`doc/examples`](../examples/README.md). Tam je i přehled, ke kterému návodu který soubor
  patří.

Návody ukládají všechny soubory do jedné pracovní složky. Na obrázcích v návodech je to složka `D:\Tutorial`; vy můžete
použít libovolnou složku, například ve složce Dokumenty. Ukázkové soubory si do ní zkopírujte a originály ve složce
`doc/examples` neměňte.

Názvy tlačítek, nabídek a dalších ovládacích prvků uvádějí návody přesně tak, jak se zobrazují v anglickém rozhraní
aplikace.
