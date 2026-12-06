# A bilingual package with images and sound, and its maintenance

In this tutorial you extend the `panda-tutorial` package from [Tutorial 3](03-package-tutorial.md) to a new version,
1.1.0: it gets a Czech and an English name, a preview image and an icon, a spoken greeting in both languages, a second
script with two entry procedures and a Czech variant of the first script. Along the way you try out how CharacterStudio
selects the language, what happens when you rename resources, how to get from an error message to the location in the
script and how to release a new version of the package.

This tutorial takes about 60 minutes. It assumes you are familiar with the **Package Editor** from Tutorial 3.

## What you need

- CharacterStudio.
- The `panda-tutorial.charpack` package from Tutorial 3 (the working document, not the built
  `panda-tutorial-1.0.0.charpack`).
- The sample files from the [`doc/examples/package/bilingual`](../examples/package/bilingual) folder (copy them to your
  working folder, for example `D:\Tutorial\bilingual`):

  | File | Purpose |
  | --- | --- |
  | `images/panda-preview.jpg` | package preview (JPEG 256 × 256) |
  | `images/panda-icon.png` | package and character icon (PNG 64 × 64 with transparency) |
  | `audio/en/greeting-voice.mp3` | "English recording" of the greeting, about 1.25 s |
  | `audio/cs/greeting-voice.mp3` | "Czech recording" of the greeting, about 2.06 s |
  | `audio/bye.wav` | a short farewell sound (16-bit PCM, mono, 0.7 s) |
  | `scripts/tour.charscript` | the text of the second script |

  The audio files are not real speech recordings but short synthetic melodies. That is enough for this tutorial: they
  differ in length, so you can tell which language variant is playing. The images are a scaled-down first frame of the
  panda animation.

- For step 11, the [`doc/examples/package/host/host-demo.charscript`](../examples/package/host) file.

If you don't have the package from Tutorial 3, you can build it from the prepared source folder
[`doc/examples/package/start`](../examples/package/start): copy it to your working folder, create a `characters`
subfolder in the copied `start` folder, copy [`Panda.acs`](../examples/completed/Panda.acs) into it as `panda.acs` and
run `characterstudio pack-create start --out panda-tutorial.charpack` on the command line (details in the
[command-line tutorial](09-cli-tutorial.md)).

The finished result of this tutorial is in the `bilingual` folder as a package source folder: the `characterpack.json`
file and all the files it describes, except the character. You can use its scripts for comparison.

## 1. Starting point

In the Package Editor, open `panda-tutorial.charpack` (**Open ▾ › Open Package…**; the **Open ▾** menu also lists
recently opened packages directly). The package contains the `panda` character, the `hello-panda` script and the
`greeting` text resource in a language-neutral variant (English text) and in Czech.

The **Open Package…** dialog also offers other documents in its file type list (*All supported documents*). If you choose
an ACS file, a character project or a script there, it opens in its own editor, and the package in the Package Editor
stays as it was.

If you want to keep the original state as well, first save a copy with **Save As…** (Ctrl+Shift+S). Note: after
**Save As…** you continue working in the new copy, and the original file stays unchanged.

## 2. Name and description in two languages

Click the root item of the tree. For the **Name** and **Description** fields, select **Per language**. Instead of a single
field, a row appears for each package language (`en`, `cs`), each still containing the existing text. Edit them as
follows:

| Field | `en` | `cs` |
| --- | --- | --- |
| **Name** | `Panda Tutorial` | `Výuková panda` |
| **Description** | `A small bilingual CharacterPack from the CharacterStudio tutorials.` | `Malý dvojjazyčný balíček z návodů k CharacterStudiu.` |

A localized text must always include a translation in the package's first language; the other languages are optional.
This way, an application that offers the package always has at least one text it can display.

The script's **Title**, the character's **Display name (manifest)** and **Description**, and the resource's
**Description** have the same **Per language** check box. In the `hello-panda` script, set **Title** to `Hello Panda` /
`Ahoj, pando`.

## 3. How the language is selected

The application that runs the package (the host) passes a list of preferred languages, for example `[cs-CZ, en]`. For
each id, it then takes the variant in the first preferred language that has one (also in shortened form, `cs-CZ` →
`cs`); if none has one, the language-neutral variant; if there is none either, the variant in the package's first
language. The exact rules are in the [CharacterPack reference](reference/characterpack.md#language-selection).

So the neutral variant applies only after all preferred languages. In Tutorial 3, `greeting` has neutral English text and
a Czech variant, so a host with the preferences `[en, cs]` gets Czech. When the English text really is English, mark it
as such:

1. Select the `greeting` resource in the tree.
2. In the right panel, change **Language (empty: language-neutral)** to `en`.

In the **Localization** table, `greeting` now has check marks in the `en` and `cs` columns, and the **neutral** column is
empty. The summary above the table reports *Every id has a variant in every package language.* For a language the
package doesn't have (for example German), the package's first language, English, is used.

Keep resources that don't depend on language language-neutral: images, sound effects, data.

> **Tip:** The preview language list (globe icon) offers only the package languages. When you run a
> language-neutral script, CharacterStudio passes only the selected preview language as the preference, for example `[en]`.
> The result therefore matches the **Localization** table column for that language.

## 4. Preview image and icon

1. Click **Add ▾ › Resource files…** and select `images/panda-preview.jpg`. The `panda-preview` resource is created in
   the **Resources** group; the center panel shows the image and, below the heading, its type and size (for PNG also its
   dimensions).
2. Add `images/panda-icon.png` the same way (the `panda-icon` resource).
3. Click the root item of the tree and, in the package properties, set **Preview** to `panda-preview` and **Icon** to
   `panda-icon`.
4. Select the `panda` character and set the same two resources in the **Preview · icon** section of the right panel.

![Localized package properties with a preview and an icon](../images/package/localized-metadata.png)

The screenshot shows the selected **Per language** check boxes (1) and the selected **Preview** and **Icon** resources
(2).

A package can contain PNG and JPEG images. They are used to present the package and its characters in the application
that offers the package; a script cannot display them. Added files are embedded in the package unchanged; CharacterStudio
does not convert or downscale them.

## 5. The greeting sound in both languages

### The English recording

1. Click **Add ▾ › Resource files…** and select `audio/en/greeting-voice.mp3`. The `greeting-voice` resource is created.
   The status bar reports *Added resource greeting-voice (audio/mpeg; durationMs 1253 from the MP3 frames — check it)*.
2. In the right panel, change **Language (empty: language-neutral)** to `en`.

In the **Localization** table, `greeting-voice` now shows `→ en` in the `cs` column. The resource has neither a Czech nor
a neutral variant, so the variant in the package's first language is used.

### The Czech recording and collision checks

1. Add `audio/cs/greeting-voice.mp3`. Because the `greeting-voice` id already exists, a new resource `greeting-voice-2` is
   created.
2. In the right panel, change **Package id (LoadResource, LoadResString)** to `greeting-voice` and press Enter. This makes
   the resource the neutral variant of the `greeting-voice` id.
3. Try changing its **Language** to `en`. CharacterStudio rejects the change because `greeting-voice` already has an
   English variant: *Not changed: resource "greeting-voice" already has a en variant. Choose another language, or remove
   that variant first.* The field reverts to its original value.
4. Choose `cs`. The tree now shows `greeting-voice (en)` and `greeting-voice (cs)`.

CharacterStudio likewise rejects any change that would give an id two variants in the same language or give the variants
of one resource different types (for example MP3 and text). In that case nothing changes.

### Recording duration, playback and estimate

Select `greeting-voice (cs)`. The center panel shows *MPEG Layer III, 44100 Hz, 79 frames, about 2063 ms, 12.5 KiB*, and
the right panel shows the **durationMs (the logical speech duration)** field with the value `2063`.

![An MP3 audio resource](../images/package/audio-resource.png)

The **Play** and **Stop** buttons (1) are in the center panel; the **durationMs** field (2) and the **Estimate** button
(3) are in the right panel.

For MP3 audio, **durationMs** is required: it is the logical speech duration during which the character speaks,
regardless of the actual length of the recording. When you add the file, CharacterStudio estimates it from the number of
MP3 frames; for WAV, the duration is taken from the file. Details are in the
[CharacterPack reference](reference/characterpack.md#mp3-audio-duration).

See how a mismatch shows up:

1. Select `greeting-voice (en)`, type `3000` in **durationMs** and press Enter.
2. Click **Play**. The melody plays for about 1.25 s, followed by silence until 3 s. **Play** always plays the declared
   duration, so it is unavailable for an MP3 without **durationMs**. **Stop** ends playback.
3. Run **Deep** validation (F7). The `audio-duration-mismatch` warning appears on the **Diagnostics** tab: *The frame walk
   estimates 1253 ms; durationMs is 3000.* The summary is *Deep: valid · 0 errors, 1 warning*: a warning does not make
   the package invalid; it only alerts you.
4. Click **Estimate**. The value returns to `1253`.

A longer value entered manually can make sense, for example when the speech balloon should stay up longer than the
recording lasts.

> **Common mistake:** **Replace…** replaces the resource data but keeps **durationMs**. After replacing a recording with
> one of a different length, click **Estimate**.

## 6. Consistent ids: renaming a resource

The resources are now named `greeting` and `greeting-voice`. Rename the text resource to `greeting-text` so that the
names match. Along the way you see what renaming does to scripts.

1. Select `greeting (en)` and, in the right panel, change the id to `greeting-text`. Press Enter.
2. CharacterStudio asks what to do with the other language variants (the **Rename resource** dialog):
   - **Yes** renames all variants, and with them the references in the package properties (for example **Preview**,
     **Icon** or **License text**, if they point to the resource).
   - **No** renames only the selected variant; it becomes a variant of the new id, and the others stay under the old one.
   - **Cancel** changes nothing.

   Choose **Yes**.
3. A warning follows that the `hello-panda` script uses `LoadResource/LoadResString("greeting")` and that its text will
   not change. Click **Yes**.

The status bar summarizes: *Renamed resource "greeting" to "greeting-text" (all 2 variants renamed; 1 script still uses
"greeting": run Deep validation to find them).*

CharacterStudio never rewrites script text, either when renaming or when removing an item. The script now refers to a
nonexistent resource. Find and fix that location:

1. Press F7 (**Deep**). The **Diagnostics** tab shows an error:

   | Level | Code | Item | Path · position | Message |
   | --- | --- | --- | --- | --- |
   | Deep | `script-reference` | script hello-panda | scripts/hello-panda.charscript 10:31 | CharacterScript resource-unresolved at 10:31: There is no resource "greeting" … |

   The summary above the list is *Deep: not valid · 1 error, 0 warnings*, and the script has a red dot in the tree (1).
   The error row (2) shows which script and which location in it causes the error.
2. Double-click the error row (or select it and press Enter). The Script Editor opens the `hello-panda` script with the
   cursor on line 10. The Script Editor underlines the invalid id, and in the **Bindings** section it shows *Missing —
   the package has no resource with this…* for the `greeting` resource; the **Run** button is unavailable until you fix
   it.
3. Fix the line and add sound to the greeting at the same time:

   ```vb
   Panda.Speak LoadResString("greeting-text"), Audio:=LoadResource("greeting-voice")
   ```

   The `Audio:=` parameter plays the resource as recorded speech; it accepts WAV and MP3 resources.
4. Save the script in the Script Editor (Ctrl+S); this applies the text to the package.
5. In the Package Editor, press F7 again. The summary is *Deep: valid · 0 errors, 0 warnings*.

![The error after renaming a resource](../images/package/rename-diagnostics.png)

> **Tip:** After every change to the package, the old results are briefly grayed out (*Outdated*),
> and the automatic **Structure** validation replaces them with its own result. Errors that only **Content** or **Deep**
> finds therefore disappear from the list even though they may not have been fixed. Always run **Deep** again after a fix.

Try the script: select `cs` in the preview language list and click **Run** in the Script Editor. The panda says
*Ahoj! Já jsem Panda.* in Czech, and the speech balloon stays up for about two seconds, the length of the Czech recording.
With the preview language `en`, it speaks English and for a shorter time.

## 7. A second script with two entry procedures

### Farewell sound and text

1. Add the `audio/bye.wav` file (**Add ▾ › Resource files…**). The language-neutral `bye` resource is created; the center
   panel shows *WAVE, 16000 Hz, 700 ms, 21.9 KiB*. Click **Play**.
2. Click **Add ▾ › New text resource**, type `Goodbye!`, change the id to `bye-text` and the language to `en`.
3. In the **Localization** table, double-click the `cs` cell for `bye-text`, confirm creating the copy and replace the
   text with `Na shledanou!`.

Instead of double-clicking in the table, you can use the **Add variant** button in the right panel or **Add ▾ › Language
variant of the selection**. Both create a copy of the selected variant in the first package language that doesn't have
its own variant yet; you can then change the copy's language in the **Language** field.

The `en` and `cs` columns for the `bye` resource both show `→ neutral`: a neutral resource serves all languages, and the
table does not count it as a missing translation.

### The new script

1. Click **Add ▾ › New script**. A `script` script with an empty `Main` procedure is created and immediately opens in the
   Script Editor as `script — panda-tutorial.charpack`.
2. Replace the entire text with the contents of the `scripts/tour.charscript` file:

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

   and save it (Ctrl+S).
3. In the Package Editor, select the `script` script and change its id to `tour` in the right panel. The document title in
   the Script Editor immediately changes to `tour — panda-tutorial.charpack`. Set **Title** to `Panda tour` /
   `Prohlídka s pandou`.

In the **Public Sub entries (CharacterScript SDK)** section, the center panel of the `tour` script shows two entry
procedures: `Main, Farewell`. An entry procedure is a public procedure (`Public Sub`) that the host can call; `ShowPanda`
is a private helper procedure. CharacterStudio writes the entry procedures and host requirements to the package based on
the script text on its own (the **Entries and host requirements follow the script** check box is selected).

You can also get a script into the package in other ways: **Add ▾ › Script file…** inserts a copy of a file from disk, and
**Add ▾ › Script from the Script editor** inserts a copy of the standalone script that is currently active in the Script
Editor. In both cases a copy is created; later changes to the original file are not reflected in the package.

> **Common mistake:** Save As (**As…**, Ctrl+Shift+S) in the Script Editor saves the package script as a standalone file,
> which detaches the document from the package. The package keeps the text you last saved into it. To edit a package
> script, use **Save** (Ctrl+S).

In the Script Editor, select the `Farewell` procedure in the drop-down list next to the **Run** button and click **Run**.
The panda appears, says goodbye with the `bye.wav` sound and disappears. The list offers only procedures that can be run
without parameters.

### Default script

Click the root item of the tree and set **Default script** to `tour`. The default script is the one an application offers
first for the package. Both the default script and the default character are only recommendations for the host; in
CharacterStudio you can run any script.

## 8. A Czech variant of the script

Translating the texts is usually enough. Create a language variant of the whole script when the character should behave
differently in another language. The Czech panda will greet with the `Greet` animation instead of waving.

1. Select the `hello-panda` script and change its **Language** to `en` (for the same reason as the text in step 3).
2. In the **Localization** table, double-click the `cs` cell for `hello-panda` and confirm creating the copy.
   `hello-panda (cs)` is created.
3. Select it, click **Open in Script editor** and change the `Main` procedure as follows (you can delete the `WaveTimes`
   helper procedure):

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

4. Save (Ctrl+S).

All variants of one script must have the same entry procedures and the same host requirements, because the host selects
the variant by language only and then calls the same procedure. A different number of procedures is a package error;
different parameters of procedures with the same name produce the `script-variant-mismatch` warning (**Deep**
validation).

### Which language a script uses

A script in language L (`hello-panda (cs)`) always reads resources according to its own language; neither the preview
language nor the host preferences affect it. A language-neutral script (`tour`) reads resources according to the host
preferences, which in CharacterStudio means the preview language (see
[Language selection](reference/characterpack.md#language-selection)).

Verify it: choose the preview language `en` and run `hello-panda (cs)`. The panda speaks Czech and plays `Greet`. Then
run `tour`: it speaks English. Switch the preview to `cs` and run `tour` again: it speaks Czech.

![The Czech script variant with the preview language en](../images/package/script-variant-run.png)

The window title (1) shows the running variant `hello-panda (cs)`. The preview language in the Package Editor is `en`,
yet the panda speaks Czech (2). The run state is shown above the stage (3).

### Selecting the script variant

In CharacterStudio you always run the script variant you open. A host selects the variant on its own according to its
preferences, using the same rules as for resources. After saving the package, you can check which variant it would
select on the command line:

```powershell
characterstudio script-validate panda-tutorial.charpack --script hello-panda --language cs-CZ
```

The output names the selected variant, here `…!scripts/cs/hello-panda.charscript`. See the [command-line
tutorial](09-cli-tutorial.md).

## 9. Language order and removing a language

The order of the package languages is their priority order. The first language is the default: every localized text
must include it, it is used when another variant is missing, and the package opens with it in the preview.

1. Click **Localization** in the tree. In the **Languages (preferred first):** list, select `cs` and click
   **Move earlier**. The status bar reports *cs is now the first (default) language (preference order: cs, en)*, and the
   tree shows **Localization (cs, en)**.
2. Restore the order with the **Move later** button (with `cs` selected).

If some localized text lacked a translation into the language that is to become first, CharacterStudio would ask first
(the **Language order** dialog). The package would then not be valid until you add the translation.

Try removing a language, using German as an example:

1. Type `de` in the box next to **Add language** and click **Add language**. A `de` column is added to the table; it shows
   `→ en` for resources with `en` and `cs` variants and `→ neutral` for neutral resources.
2. Double-click the `de` cell for `bye-text` and confirm creating the copy.
3. Select `de` in the language list and click **Remove**. The **Remove language** dialog lists what will be removed:
   *1 variant in de is removed: resource bye-text.* Click **Yes**.

Removing a language is a single edit: it deletes all variants in that language and its translations in localized texts,
and clears package properties that would point to a removed resource. Open documents of removed script variants are
closed in the Script Editor (it asks if there are unsaved changes). Scripts that use the removed resources do not
change.

![The localization table of the finished package](../images/package/localization-final.png)

## 10. A new version of the character

The character is stored in the package as a copy of the ACS file. Changes made in the Character Editor do not get into
the package on their own.

- **Open in Character editor** (with the character selected in the tree) opens only a temporary copy of the character
  from the package. Edits to it do not change the package.
- To put a new version of the character into the package, click **Replace…** in the right panel. You select an ACS file,
  the `panda` id stays, and scripts still find the character. If the package declares the character's GUID (the
  **Declare the ACS GUID** check box), it takes over the GUID of the new file.
- **Add ▾ › Character from the Character editor** adds the character from the active Character Editor as a new item.
  If the package already has a `panda` character, the new one gets the id `panda-2`; it is not merged with the existing
  character.

Procedure: edit the character, for example following the [tutorial on editing an existing
character](04-edit-character-tutorial.md), compile it to a new file (say `Panda-1.1.acs`), select `panda` in the Package
Editor and click **Replace…**. If you don't have an edited character, try the procedure with `Panda.acs` from the sample
files; the status bar reports *Replaced character panda with Panda.acs*, with the suffix *(the declared GUID follows the
new ACS)* if the new file has a different GUID. After replacing, run **Deep**: it verifies that the new character has
all the animations the scripts call.

## 11. Host requirements

A script can also use a host character (`HostCharacter`) and host objects (`HostObject`) provided by the application it
runs in. In CharacterStudio, you bind the host character in the **Bindings** section of the Script Editor; CharacterStudio
does not provide host objects, so a script that requires them cannot run in it, only be validated. The rules are in the
[CharacterPack reference](reference/characterpack.md#host-requirements).

Try it out on a short script:

1. **Add ▾ › Script file…** and select `host-demo.charscript` from the `doc/examples/package/host` folder.
2. In **Host requirements**, the script's center panel shows *HostCharacter guide, HostObject editor (CodeEditor)*.
   In the package properties, the **Languages and host requirements** section contains the row *host-demo: HostCharacter
   guide (bind it in the Script editor); HostObject editor (CodeEditor) — not provided by CharacterStudio: the script
   cannot run here*.
3. Press F7. The result is *Deep: valid, partly unchecked · 0 errors, 1 warning*: the `unchecked-member` warning says
   that the `LineCount` method of the `CodeEditor` interface was not verified because CharacterStudio does not have the
   interface description.
4. Open the script in the Script Editor. In the **Bindings** section, the host character `guide` shows *Missing — choose
   a character*, and the `editor` object shows *Not provided by CharacterStudio*. The Script Editor underlines both names
   in the script, and the **Run** button is unavailable. You could bind the `guide` character to an ACS file, but
   not the `editor` object.
5. Remove the `host-demo` script from the package: select it in the tree and press Delete. The script is removed without
   a prompt because nothing uses it, and its document in the Script Editor closes.

The `unchecked-member` warning row has the value *Deep* in the **Level** column. The command line can perform full
validation with an interface description: `characterstudio pack-validate <package> --interface code-editor.json` (a
sample description is in the `host` folder) ends with the result `valid`.

A package whose script requires a host object can be built (the *valid, partly unchecked* result is not an error).
However, it can run only in an application that provides that object.

## 12. Validating, saving and building the new version

Before releasing, run **Deep** validation (F7). The *valid, partly unchecked* result means the package has no errors, but
something could not be verified; warnings don't change the result. **Save** writes the working document (validating only
the structure); **Build…** writes the finished package only if it finds no errors at any level. For details, see [Package
validation](reference/characterpack.md#package-validation) and [Saving and building](reference/characterpack.md#saving-and-building).

### The new version

1. Click the root item of the tree and change **Content version** to `1.1.0`.
2. Save the document (Ctrl+S). The summary on the **Diagnostics** tab is *Saved (structure check of the written file):
   valid · 0 errors, 0 warnings*.
3. Click **Build…** and confirm the suggested name `panda-tutorial-1.1.0.charpack`. The summary is *Built (structure,
   content and deep checks): valid · 0 errors, 0 warnings*, and the **Output** tab shows the path, size, item counts and
   the line *Validation: Valid · digest …*.

![Building version 1.1.0](../images/package/build-1.1.0.png)

**Content version** is the version of the package contents in the form *major.minor.patch*. Increase it with every
release you give to someone. Applications only display it; it does not determine compatibility.

The package digest (shown as *digest*) on the **Output** tab identifies the package contents regardless of how the archive is
stored; compare digests, not file checksums (see [Package
digest](reference/characterpack.md#package-digest-and-file-checksum)). The digest of version 1.0.0 from Tutorial 3 is
shown on the **Output** tab after you save or build it, or by the command
`characterstudio pack-inspect panda-tutorial-1.0.0.charpack`. The digest of version 1.1.0 is different because the
contents changed; when you build the same contents again, the digest does not change.

## 13. Running from another folder

1. Copy `panda-tutorial-1.1.0.charpack` to another folder, for example `D:\Portable`. Don't copy anything else.
2. In the Package Editor, click **Open ▾ › Open Package…** and open the copied file. The status bar reports *Opened
   panda-tutorial-1.1.0.charpack: 1 character, 3 scripts, 9 resources. Nothing runs until you choose a script.*
3. Select the default script `tour`, open it in the Script Editor and run it with the preview language `cs` and then `en`.
4. Also open and run `hello-panda (cs)` and `hello-panda (en)`.

All characters, texts and sounds are **Provided by the package**. The package is self-contained, and you can pass it on.

## What's next

- [CharacterPack](reference/characterpack.md): ids, variants, file types, language selection, validation levels,
  digest and compatibility.
- [Automating work from the command line](09-cli-tutorial.md): building a package from a folder, validation and the
  digest in a PowerShell script.
- [CharacterScript](reference/characterscript.md): `LoadResource`, `LoadResString`, `Speak` with the `Audio` parameter,
  `HostCharacter` and `HostObject`.
- [Keyboard shortcuts](reference/keyboard-shortcuts.md).
