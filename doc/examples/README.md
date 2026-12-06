# Example files for the tutorials

[English](#example-files-for-the-tutorials) | [Čeština](#ukázkové-soubory-k-návodům)

This folder contains the files you need to work through the [English tutorials](../en/README.md) without anything else.
All files were created and verified by following the tutorials exactly.

Do not modify the files in this folder. Before you start, copy them into your own working folder, for example
`D:\Tutorial`: CharacterStudio saves projects, compiled ACS files, scripts and packages to the working folder.

## Basic tutorials

| File | Type | Purpose |
| --- | --- | --- |
| [`gif/Idle-ClosedMouth.gif`](gif/Idle-ClosedMouth.gif) | input | [Tutorial 1](../en/01-character-tutorial.md): the first animation, `Idle`; [Tutorial 5](../en/05-animation-repair-tutorial.md): alignment reference |
| [`gif/Greet.gif`](gif/Greet.gif) | input | Tutorial 1: the `Greet` animation |
| [`gif/Wave.gif`](gif/Wave.gif) | input | Tutorial 1: the `Wave` animation |
| [`gif/Goodbye.gif`](gif/Goodbye.gif) | input | Tutorial 1: the `Goodbye` animation |
| [`completed/Panda.acs`](completed/Panda.acs) | finished result of Tutorial 1 | input for Tutorials 2–9 |
| [`completed/hello-panda.charscript`](completed/hello-panda.charscript) | finished result of Tutorial 2 | input for Tutorial 3 |
| [`completed/two-pandas.charscript`](completed/two-pandas.charscript) | finished result of Tutorial 2 (bonus) | example of a `Parallel` block |

Neither the character project (the `Panda` folder) nor the package from Tutorial 3 is included: you create the project
in Tutorial 1 in a few minutes, and the package would contain the whole `Panda.acs` file again. The source folder from
which you can build the same package is in `package/start`.

## Character: Tutorials 4–6

| File | Type | Purpose |
| --- | --- | --- |
| [`character/wink-half.png`](character/wink-half.png), [`character/wink-closed.png`](character/wink-closed.png) | input | [Tutorial 4](../en/04-edit-character-tutorial.md): eyelids for a wink (36 × 43 px, panda palette colors only) |
| [`character/Breathe.gif`](character/Breathe.gif) | input, intentionally defective | [Tutorial 5](../en/05-animation-repair-tutorial.md): different size and position, a shifted frame, a spot on the ear, small dots |
| [`character/mouths/`](character/mouths/) | input | [Tutorial 6](../en/06-character-behavior-tutorial.md): a schematic set of seven mouth shapes for the tutorial only (not production artwork) |
| [`character/pop.wav`](character/pop.wav), [`character/chime.wav`](character/chime.wav) | input | Tutorial 6: short synthetic sounds (16-bit PCM, mono) |

## Scripts: Tutorial 7

| File | Type | Purpose |
| --- | --- | --- |
| [`script/interactive-panda.charscript`](script/interactive-panda.charscript) | finished result of Tutorial 7 | interactive script with two pandas: events, `Wait For`, `Parallel Any`, functions, debugging |

## Packages: Tutorial 8

| File | Type | Purpose |
| --- | --- | --- |
| [`package/start/`](package/start/) | input | source folder of the package from Tutorial 3; Tutorial 8 can start from it without Tutorial 3 |
| [`package/bilingual/`](package/bilingual/) | finished result of Tutorial 8, source folder | preview image and icon, MP3 and WAV sounds, texts and scripts in two languages; the individual files also serve as inputs for Tutorial 8 |
| [`package/host/`](package/host/) | input | [Tutorial 8](../en/08-advanced-package-tutorial.md): a script with `HostCharacter` and `HostObject` and an interface description for validation |

Before building, copy `completed/Panda.acs` into the `package/start` and `package/bilingual` folders as
`characters/panda.acs`. The character is intentionally left out of them so that the large file is not repeated.

## Command line: Tutorial 9

| File | Type | Purpose |
| --- | --- | --- |
| [`cli/build-pack.ps1`](cli/build-pack.ps1) | PowerShell script | [Tutorial 9](../en/09-cli-tutorial.md): script validation, package build, Deep validation and digest output |
| [`cli/hello-pack/`](cli/hello-pack/) | input | Tutorial 9: package source folder (manifest, English and Czech script variants); copy `characters/panda.acs` into it from `completed/Panda.acs` |
| [`cli/host-object/`](cli/host-object/) | input | [CLI reference](../en/reference/cli.md): a script with `HostObject` and an interface description for the `--interface` option |

## Origin and license

- The four GIFs in the `gif` folder are panda animations from the Panda Demo sample (512 × 512 pixels, transparent
  background). `Panda.acs` is compiled from them. The images in the `character` folder (eyelids, `Breathe.gif`) and the
  preview image and icon in `package/bilingual/images` are derived from these animations.
- A license for distributing the panda images has not been determined yet: these files are intended only for work with
  this private repository and must not be published or passed on.
- The mouth shapes in `character/mouths` were drawn for Tutorial 6 only.
- All sounds (WAV and MP3) are synthetic tones, not speech recordings. They were created for these tutorials.
- The texts, scripts, manifests and the PowerShell script were written for these tutorials.

---

# Ukázkové soubory k návodům

Tato složka obsahuje soubory, se kterými můžete projít [české návody](../cs/README.md), aniž byste potřebovali cokoli
dalšího. Všechny soubory byly vytvořeny a ověřeny přesně podle postupů v návodech.

Soubory v této složce neupravujte. Před prací si je zkopírujte do vlastní pracovní složky, například `D:\Tutorial`:
CharacterStudio do pracovní složky ukládá projekty, zkompilované soubory ACS, skripty i balíčky.

## Základní návody

| Soubor | Druh | K čemu slouží |
| --- | --- | --- |
| [`gif/Idle-ClosedMouth.gif`](gif/Idle-ClosedMouth.gif) | vstup | [1. návod](../cs/01-character-tutorial.md): první animace `Idle`; [5. návod](../cs/05-animation-repair-tutorial.md): vzor pro zarovnání |
| [`gif/Greet.gif`](gif/Greet.gif) | vstup | 1. návod: animace `Greet` |
| [`gif/Wave.gif`](gif/Wave.gif) | vstup | 1. návod: animace `Wave` |
| [`gif/Goodbye.gif`](gif/Goodbye.gif) | vstup | 1. návod: animace `Goodbye` |
| [`completed/Panda.acs`](completed/Panda.acs) | hotový výsledek 1. návodu | vstup pro návody 2–9 |
| [`completed/hello-panda.charscript`](completed/hello-panda.charscript) | hotový výsledek 2. návodu | vstup pro 3. návod |
| [`completed/two-pandas.charscript`](completed/two-pandas.charscript) | hotový výsledek 2. návodu (bonus) | ukázka bloku `Parallel` |

Projekt postavičky (složka `Panda`) ani balíček ze 3. návodu zde nejsou: projekt vytvoříte v 1. návodu za pár minut
a balíček by obsahoval znovu celý soubor `Panda.acs`. Zdrojová složka, ze které stejný balíček sestavíte, je
v `package/start`.

## Postavička: návody 4–6

| Soubor | Druh | K čemu slouží |
| --- | --- | --- |
| [`character/wink-half.png`](character/wink-half.png), [`character/wink-closed.png`](character/wink-closed.png) | vstup | [4. návod](../cs/04-edit-character-tutorial.md): víčka pro mrknutí (36 × 43 px, jen barvy palety pandy) |
| [`character/Breathe.gif`](character/Breathe.gif) | vstup, záměrně vadný | [5. návod](../cs/05-animation-repair-tutorial.md): jiná velikost a poloha, posunutý snímek, skvrna na uchu, drobné tečky |
| [`character/mouths/`](character/mouths/) | vstup | [6. návod](../cs/06-character-behavior-tutorial.md): schematická sada sedmi tvarů úst jen pro návod (nejde o produkční kresbu) |
| [`character/pop.wav`](character/pop.wav), [`character/chime.wav`](character/chime.wav) | vstup | 6. návod: krátké syntetické zvuky (16bitové PCM, mono) |

## Skripty: 7. návod

| Soubor | Druh | K čemu slouží |
| --- | --- | --- |
| [`script/interactive-panda.charscript`](script/interactive-panda.charscript) | hotový výsledek 7. návodu | interaktivní skript se dvěma pandami: události, `Wait For`, `Parallel Any`, funkce, ladění |

## Balíčky: 8. návod

| Soubor | Druh | K čemu slouží |
| --- | --- | --- |
| [`package/start/`](package/start/) | vstup | zdrojová složka balíčku ze 3. návodu; 8. návod z ní může začít bez 3. návodu |
| [`package/bilingual/`](package/bilingual/) | hotový výsledek 8. návodu, zdrojová složka | obrázky náhledu a ikony, zvuky MP3 a WAV, texty a skripty ve dvou jazycích; jednotlivé soubory slouží i jako vstupy 8. návodu |
| [`package/host/`](package/host/) | vstup | [8. návod](../cs/08-advanced-package-tutorial.md): skript s `HostCharacter` a `HostObject` a popis rozhraní pro kontrolu |

Do složek `package/start` a `package/bilingual` je před sestavením potřeba zkopírovat `completed/Panda.acs` jako
`characters/panda.acs`. Postavička v nich záměrně není, aby se velký soubor neopakoval.

## Příkazová řádka: 9. návod

| Soubor | Druh | K čemu slouží |
| --- | --- | --- |
| [`cli/build-pack.ps1`](cli/build-pack.ps1) | skript PowerShellu | [9. návod](../cs/09-cli-tutorial.md): kontrola skriptů, sestavení balíčku, kontrola Deep a výpis otisku |
| [`cli/hello-pack/`](cli/hello-pack/) | vstup | 9. návod: zdrojová složka balíčku (manifest, anglická a česká varianta skriptu); `characters/panda.acs` do ní zkopírujete z `completed/Panda.acs` |
| [`cli/host-object/`](cli/host-object/) | vstup | [reference CLI](../cs/reference/cli.md): skript s `HostObject` a popis rozhraní pro volbu `--interface` |

## Původ a licence

- Čtyři GIFy ve složce `gif` jsou animace pandy z ukázky Panda Demo (512 × 512 pixelů, průhledné pozadí). Soubor
  `Panda.acs` je z nich zkompilovaný. Obrázky ve složce `character` (víčka, `Breathe.gif`) a obrázky náhledu a ikony
  v `package/bilingual/images` jsou z těchto animací odvozené.
- Licence pro šíření obrázků pandy zatím nebyla stanovena: tyto soubory jsou určené jen pro práci s tímto soukromým
  repozitářem a nesmí se zveřejňovat ani předávat dál.
- Tvary úst v `character/mouths` byly nakresleny jen pro 6. návod.
- Všechny zvuky (WAV i MP3) jsou synteticky vytvořené tóny, nikoli nahrávky řeči. Byly vytvořeny pro tyto návody.
- Texty, skripty, manifesty a skript PowerShellu byly napsány pro tyto návody.
