# Creating your own CharacterPack

In this tutorial you use the **Package Editor** to combine the panda from [Tutorial 1](01-character-tutorial.md) and the
script from [Tutorial 2](02-script-tutorial.md) into a single package. You add a greeting in English and Czech, then
validate and build the package and verify that it still works after you move it to another folder.

This tutorial takes about 25 minutes.

## What a CharacterPack is

A **CharacterPack** is a single file with the `.charpack` extension that contains everything an application needs to
present a character:

- one or more characters in ACS format,
- scripts written in CharacterScript,
- resources, that is, additional files such as texts, images or sounds,
- metadata: the package id, version, name, description, authors and license.

Why use a package:

| | ACS file | Standalone script | CharacterPack |
| --- | --- | --- | --- |
| Contains the character | yes | no, only refers to it | yes |
| Contains a program | no | yes | yes |
| The character must be bound manually | – | yes | no, it is in the package |
| Texts in multiple languages | no | no | yes |
| Works after being copied elsewhere | yes | only together with the ACS file | yes |

The standalone script from Tutorial 2 worked only because you manually specified in the **Bindings** section which ACS
file is "panda". In a package, the panda is right inside, and the script finds it by its id on its own.

## What you need

- CharacterStudio.
- `Panda.acs` from Tutorial 1.
- `hello-panda.charscript` from Tutorial 2.

If you skipped the previous tutorials, copy the finished files
[`doc/examples/completed/Panda.acs`](../examples/completed/Panda.acs) and
[`doc/examples/completed/hello-panda.charscript`](../examples/completed/hello-panda.charscript) to your working folder.

## 1. A new package

In the **Start Window**, click **New Package…** in the **Quick Actions** section. The **Package Editor** opens with a new
empty package. The `empty-package` error immediately appears on the **Diagnostics** tab at the bottom: a package must
contain at least one character or script. The error disappears once you add the first item.

## 2. A tour of the Package Editor

![Package Editor](../images/package/editor-overview.png)

1. **Toolbar** – **New**, **Open ▾**, **Save**, **Save As…**, adding items (**Add ▾**), removing the selected item (trash
   icon), validation (**Validate ▾**) and build (**Build…**).
2. **Package contents** – a tree with the **Characters**, **Scripts**, **Resources** and **Localization** groups. The root
   item shows the package name and version.
3. **Center panel** – details of the selected item. For the package root these are the package properties (**Package
   properties**), for a character its animations, for a text resource its text.
4. **Right panel** – properties of the selected item, above all its id.
5. **Bottom panel** – the **Diagnostics** tab with validation results and the **Output** tab with the build result.
6. **Preview language** (globe icon) – the language in which the package is tried out when you run a script in
   CharacterStudio.

## 3. Package properties

Click the root item of the tree and fill in the following in the center panel:

- **Package id**: `org.example.panda-tutorial`. The package id must be unique. It consists of dot-separated parts; each
  part starts with a lowercase letter and contains only lowercase letters, digits and hyphens. By convention, it starts
  with your own domain name reversed.
- **Content version**: leave `1.0.0`. The version has the form *major.minor.patch*; increase it every time you release a
  new version of the package.
- **Name**: `Panda Tutorial`.
- **Description**: a short description, for example `A small CharacterPack from the CharacterStudio tutorials.`

The **Authors**, **Copyright** and **License (SPDX expression)** fields are optional. Fill in the license only if you
know the terms under which the package contents may be distributed.

## 4. Adding the character

1. Click **Add ▾** and choose **Character from ACS file…**.

   ![The Add menu](../images/package/add-menu.png)

2. Select the `Panda.acs` file.

The `panda` item appears in the **Characters** group. The center panel shows the character's size, the number of
animations and states, the list of animations and a preview of the character.

![The character in the package](../images/package/add-character.png)

The right panel contains the **Package id (LoadCharacter)** field (1). This is the id that scripts use to load the
character with `LoadCharacter`. CharacterStudio derived it from the file name: `Panda.acs` → `panda`. The script from
Tutorial 2 calls `LoadCharacter("panda")`, so keep the id.

Because this is the package's first character, CharacterStudio also made it the default character (**Default character**
in the package properties). Click **Open in Character editor** (2) to view the character in the Character Editor. This
opens a copy of the character from the package; changes made in the Character Editor are not carried over to the package
automatically. To put a new version of the character into the package, click **Replace…** in the right panel.

> **Item ids** (of characters, scripts and resources) can contain only lowercase letters without diacritics, digits
> and hyphens, and must start with a letter. If you change an id later, CharacterStudio tells you which scripts use it.
> It does not rewrite the script text itself, though; you must update it yourself.

## 5. Adding the script

1. Click **Add ▾** and choose **Script file…**.
2. Select the `hello-panda.charscript` file.

The `hello-panda` item appears in the **Scripts** group, and the package makes it the default script (**Default script**).
The default script is the package's *entry point*: the one an application offers to run first. You can type a readable
name, such as `Hello Panda`, in the **Title** field in the right panel.

When you select the script in the tree, the center panel shows what CharacterStudio found in the script: public
procedures (**Public Sub entries (CharacterScript SDK)**: `Main`), host requirements (**Host requirements**: none) and
references to package items (**Package references**: `character panda`).

The script is copied into the package. Later changes to the `hello-panda.charscript` file on disk are not reflected in
the package, and vice versa.

## 6. A text resource and localization

The panda currently greets in English with a sentence written directly in the script. Move the greeting into a resource
and prepare it in two languages. This is called *localization*.

### A resource with the English text

1. Click **Add ▾** and choose **New text resource**. A `text` resource is created in the **Resources** group.
2. In the large text box in the center panel, type `Hello! I am Panda.`
3. In the right panel, change **Package id (LoadResource, LoadResString)** to `greeting`.

Leave the **Language (empty: language-neutral)** field empty. This makes the resource *language-neutral*: it is used for
every language that has no translation of its own.

A new package already has one language: English (`en`). You can see it in the **Localization** section and in the
**Localization (en)** node name in the tree. You add Czech in the next step.

### Adding Czech

1. Click **Localization** in the tree. The center panel shows a table of languages.
2. In the box next to the **Add language** button, type `cs` and click **Add language** (1). A language is entered as a
   language tag, for example `cs` for Czech or `de` for German. The package now has the languages `en` (the one it had
   from the start) and `cs`.
3. In the table (2), double-click the cell in the `cs` column for the `greeting` resource. CharacterStudio asks whether
   to create the Czech variant as a copy to translate (*There is no cs variant of greeting. Create it as a copy to
   translate?*). Click **Yes**. The `greeting (cs)` resource is created in the tree and opens.
4. In the text box, replace the English text with Czech: `Ahoj! Já jsem Panda.`

![The Czech variant of the resource](../images/package/resource.png)

The table in the **Localization** section now looks like this:

![The localization table](../images/package/localization.png)

- The `greeting` resource has a check mark in the **neutral** column (the English text) and in the `cs` column (the
  Czech translation).
- The `en` column shows `→ neutral`: English (the language the package had from the start) has no variant of its own,
  so the language-neutral text is used for it. That is also why the table reports *1 missing translation*. This is enough
  for this tutorial. However, a host that prefers English and then Czech (`[en, cs]`) gets the Czech text, because Czech
  has its own variant; [Tutorial 8](08-advanced-package-tutorial.md#3-how-the-language-is-selected) explains why and how
  to avoid it.
- The `hello-panda` script shows `→ neutral` in both languages: there is only one script, shared by all languages. Only
  the text will be translated.

The order of languages in the package determines their priority: the first language (`en`) is the default. Select a
language in the **Languages (preferred first):** list and use the **Move earlier** and **Move later** buttons to move it
by one position. [Tutorial 8](08-advanced-package-tutorial.md#3-how-the-language-is-selected) shows how the order
affects language selection.

## 7. Editing the script in the package

The script still greets with hard-coded text. Change it so that it loads the greeting from the resource:

1. Select the `hello-panda` script in the tree and click **Open in Script editor** in the center panel. The script opens
   in the Script Editor as `hello-panda — <package file name>` (1). Until you save the package, this is
   `hello-panda — Untitled package`.
2. Change the line

   ```vb
   Panda.Speak "Hello! I am Panda."
   ```

   to

   ```vb
   Panda.Speak LoadResString("greeting")
   ```

   The changed line is marked (3) in the screenshot. The `LoadResString` function returns the text of the resource
   with the given id in the language the script is currently running in.
3. Click **Save** in the Script Editor (Ctrl+S). This saves the text into the package, not to the file on disk.
   The status bar confirms it with the message *Applied hello-panda to the package … Save the package in the Package
   editor to keep it.*

![The package script in the Script Editor](../images/package/script-in-editor.png)

In the **Bindings** section (2), both the `panda` character and the `greeting` resource now show **Provided by the
package**. Nothing needs to be bound manually.

> **Common mistake:** Saving in the Script Editor changes only the package open in the Package Editor. To get the change
> into the `.charpack` file, you must also save the package (step 9). If unsaved changes to a package script remain in
> the Script Editor, the Package Editor asks whether to apply them when you save or build (the **Package scripts**
> dialog: **Yes** applies them, **No** saves the package with the existing script text, **Cancel** saves nothing).

## 8. Running the script from the package

1. In the Package Editor, select `cs` in the preview language list (globe icon).
2. In the Script Editor, click **Run**.

The panda appears and says *Ahoj! Já jsem Panda.* in a speech balloon. If you switch the preview language to `en` and run
the script again, it says *Hello! I am Panda.* English has no variant of its own, so the language-neutral text is used.
This is exactly what the table in the **Localization** section shows.

You debug a script run from a package exactly like the standalone script from Tutorial 2: set a breakpoint (F9), start
**Debug** and step through. Each run works with a copy of the package taken at the moment it starts, so package changes
take effect only on a new **Run** or **Debug**, not on **Restart** (see [Restart and a new script
version](07-interactive-script-tutorial.md#8-restart-and-a-new-script-version)).

## 9. Saving the package

In the Package Editor, click **Save** and save the package to your working folder as `panda-tutorial.charpack`.
CharacterStudio immediately validates the saved file at the **Structure** level (see step 10) and shows the summary
*Saved (structure check of the written file): valid · 0 errors, 0 warnings* on the **Diagnostics** tab. A package with a
structure error (for example, an empty package) is not saved: the status bar reports *Not saved*, and the existing file
stays unchanged.

The Package Editor has no separate project format: the document you edit is the `.charpack` file itself. You can reopen
it at any time with **Open ▾** and continue editing.

## 10. Validating the package

Click **Validate ▾**. The menu offers three validation levels; each one also includes the checks of the previous level:

![Package validation](../images/package/validation.png)

- **Structure** – checks that the archive and its description (the manifest) are well formed: ids, versions, languages
  and file paths. This validation runs automatically after every change.
- **Content** – additionally reads all files in the package and verifies their checksums, content type, ACS file headers
  and that the scripts can be loaded and have the declared entry procedures.
- **Deep** (F7) – additionally loads the characters fully and checks the scripts against the package contents: that the
  characters, animations and resources the scripts refer to exist.

Run all three validations in turn. After each one, the result appears on the **Diagnostics** tab; after the last one it
is *Deep: valid · 0 errors, 0 warnings*.

> **Common mistake:** You can save a package even with content errors, for example with a script that calls a
> nonexistent animation. **Deep** validation reveals such errors before you send the package to anyone.

## 11. Building the package

A saved package is a working document. A built package is a finished version meant for distribution: the build
validates it again at all three levels and writes the output file only if it contains no errors.

1. Click **Build…** (Ctrl+B).
2. Choose an output file name, for example `panda-tutorial-1.0.0.charpack`, and confirm.
3. The **Output** tab shows the file path, its size, the validation result and the package digest (shown as *digest*), which you
   can use to compare package versions (the same line also appears after saving). The summary on the **Diagnostics** tab
   is *Built (structure, content and deep checks): valid · 0 errors, 0 warnings*.

![Build result](../images/package/build-result.png)

If the build fails, *Not built* is shown and any existing output file stays unchanged.

## 12. Opening and running the finished package

Finally, verify that the package is self-contained:

1. Copy the `panda-tutorial-1.0.0.charpack` file to another folder, for example to the desktop or to a new empty folder.
   In the screenshot it is the `D:\Portable` folder. Do not copy the `Panda.acs` and `hello-panda.charscript` files.
2. In the Package Editor, click **Open ▾** and choose **Open Package…**. Select the copied file. Opening the package
   runs nothing, as the status bar also confirms: *Nothing runs until you choose a script.*
3. Select the default script `hello-panda` in the tree, click **Open in Script editor**, and then click **Run** in the
   Script Editor.

![The package run from another folder](../images/package/portable-run.png)

The Script Editor title (1) shows that the script comes from the copied package. Both the character and the greeting are
**Provided by the package** (2), and the panda speaks (3) in the language selected for the preview. The package does not
need the original files, and you can pass it on.

## Host requirements

Besides the characters in the package, a script can also use a character or objects provided by the application it runs
in (the host). The package from this tutorial needs nothing like that (*No script needs host characters or host
objects.*); details are in the [CharacterPack reference](reference/characterpack.md#host-requirements).

## What's next

- [A bilingual package with images and sound, and its maintenance](08-advanced-package-tutorial.md)
- [Automating work from the command line](09-cli-tutorial.md)
- [CharacterPack](reference/characterpack.md)
- [CharacterScript](reference/characterscript.md)
