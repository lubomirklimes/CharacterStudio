# CharacterPack

This chapter summarizes what you need to know about the CharacterPack format when working in CharacterStudio and on the
command line. The normative rules of the format are in the
[CharacterPack 1.0](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md)
specification (hereafter "CP") in the CharacterRuntime.Conformance repository. If this chapter and the specification
differ, the specification applies. "CP §n" links lead to the corresponding section.

For hands-on steps, see the tutorials [Creating your own CharacterPack](../03-package-tutorial.md) and
[A bilingual package with images and sound, and its maintenance](../08-advanced-package-tutorial.md); package commands are
in the [command-line reference](cli.md).

## Format and identity

A package is a ZIP archive with the `.charpack` extension. Its root contains a description of the contents, the
*manifest* `characterpack.json` (JSON encoded in UTF-8). Every other file in the archive must be listed in the manifest,
with its size and SHA-256 checksum. Characters are unmodified ACS files. A package is a finished product for
distribution: character projects, source images and other working files don't belong in it (CP [§1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#1-scope-and-responsibilities)).

The recommended archive layout, used by both CharacterStudio and the `pack-extract` command:

```
characterpack.json
characters/<id>.acs
scripts/[<language>/]<id>.charscript
images/[<language>/]<id>.png | .jpg
audio/[<language>/]<id>.wav | .mp3
docs/[<language>/]<id>.txt | .md
data/[<language>/]<id>.json
```

Paths in the archive can contain only lowercase ASCII letters, digits, `.`, `_` and `-` (CP
[§6.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#61-entry-paths)).
CharacterStudio derives them from the item kind, language and id; it preserves the paths from an opened package until you
rename the item or change its language. Scripts and applications never refer to paths, only to ids.

The package id (**Package id**) consists of dot-separated parts; each part starts with a lowercase letter and contains
lowercase letters, digits and hyphens, at most 128 characters in total, for example `org.example.panda-tutorial`. A
reversed domain name is recommended. Outside the package, a character is uniquely identified by the pair
`<package id>/<character id>`.

## Versions

| Version | Where you see it | Form | Meaning |
| --- | --- | --- | --- |
| CharacterPack format | **Format** in the package properties (read-only) | `1.0` | which specification version the manifest is written against; CharacterStudio writes `1.0` |
| Content version | **Content version** | SemVer 2.0.0, for example `1.1.0` or `1.2.0-beta.1` | a release of the package contents; informational only, does not determine compatibility |
| CharacterScript language level | **CharacterScript** in the package properties | `major.minor`, for example `1.0` | the highest `Version` level of the scripts in the package; filled in automatically when you add the first script |
| CharacterRuntime or CharacterStudio version | – | – | a package never states it |

See CP [§4](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#4-version-concepts).

## Characters, scripts and resources

| Item | In the Package Editor | Loaded by a script with | Note |
| --- | --- | --- | --- |
| Character | **Package id (LoadCharacter)** | `LoadCharacter("panda")` | an ACS 2.x or ACS 1.5 file; independent of the character name inside the ACS |
| Script | **Package id** | – | a `.charscript` file; the manifest lists its entry procedures and host requirements |
| Resource | **Package id (LoadResource, LoadResString)** | `LoadResource("greeting-voice")`, `LoadResString("greeting-text")` | an image, sound, text or data (see below) |

A character, script or resource id has 1 to 64 characters: lowercase letters `a`–`z`, digits and hyphens, starting with a
letter. It is unique within its kind, so a character, a script and a resource can have the same id
(CP [§6.2](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#62-identifiers)).

Package properties refer to items by id: **Default character**, **Default script**, **Preview**, **Icon** (image
resources), **License text** (a text resource); a character has its own **Preview · icon**. The default character and
the default script are recommendations for the application that offers the package.

### Renaming and removing

- Renaming a character, script or resource updates the references in the package and character properties. Script text
  is never rewritten. Before renaming, CharacterStudio lists the scripts that use the old id; **Deep** validation then
  reports them as `script-reference`.
- If a script or resource has multiple language variants, CharacterStudio asks whether to rename all of them (**Yes**)
  or only the selected variant (**No**); that variant then becomes a variant of the new id.
- Removing an item (trash icon, the Delete key in the tree, **Remove**) lists the scripts that use it and clears the
  properties that pointed to it.
- CharacterStudio rejects and leaves unchanged any edit that would create two variants with the same language, two
  characters with the same id or a resource with variants of different types.

## Language variants

Scripts and resources can have *language variants*: items with the same id and different languages
(CP [§5.4](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#54-script-entries),
[§5.5](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#55-resource-entries)).

- Each language can have at most one variant; at most one variant is *language-neutral* (no language, the
  **Language (empty: language-neutral)** field empty).
- A variant's language must be one of the package languages (**Localization**) and must not be `und`.
- All variants of a resource have the same type (for example, all MP3).
- All variants of a script have the same entry procedures and the same host requirements. Different parameters of
  procedures with the same name are only a `script-variant-mismatch` warning.

Package languages are ordered by priority; the first one is the default. Without any listed languages, a package has a
single language, `und` (undetermined). Languages are written as language tags (BCP 47), for example `en`, `cs`, `de-CH`;
comparison is case-insensitive.

## Localized metadata

The package name and description, the character display name and description, the script name (**Title**) and the
resource description can be either a single text or a text per language (the **Per language** check box). A localized
text must include the package's first language
(CP [§5.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#51-encoding)).
That is why, when you move a language to the first position and some text has no translation into it, or when you
remove a language, CharacterStudio first lists the affected texts. The character's manifest name is used only for
presentation in the package; it does not change the ACS file.

## Resource types

| Type (Media type) | Extension | Purpose | From a script |
| --- | --- | --- | --- |
| `image/png` | `.png` | preview, icon, documentation images | not available |
| `image/jpeg` | `.jpg`, `.jpeg` | preview | not available |
| `audio/wav` | `.wav` | recorded speech, sounds | `Speak …, Audio:=LoadResource("id")` |
| `audio/mpeg` | `.mp3` | recorded speech only; `durationMs` required | `Speak …, Audio:=LoadResource("id")` |
| `text/plain` | `.txt` | texts for scripts, licenses | `LoadResString("id")` |
| `text/markdown` | `.md` | documentation, licenses | `LoadResString("id")` |
| `application/json` | `.json` | data for the application that uses the package | not available |

A package must not contain other types (HTML, SVG, executables, archives, other audio formats). Files are embedded
unchanged; **Content** validation verifies that the data matches the type (PNG signature, JPEG start, readable WAV, MP3
frames, valid UTF-8 and JSON). The WAV file must be readable by the CharacterRuntime decoder. For details, see CP
[§8](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#8-resource-types).

### MP3 audio duration

An MP3 resource must have `durationMs` (1 to 600,000 ms). This is the *logical speech duration*: for this time the
character speaks, shows the speech balloon and moves its mouth, identically on every platform. The actual length of the
decoded audio is never used: a longer recording is cut off at that point, a shorter one is padded with silence, and if
the platform cannot play MP3, the speech runs silently.

Both CharacterStudio and `pack-create` fill in `durationMs` with an estimate from the number of MP3 frames (the
**Estimate** button repeats the estimate). **Deep** validation reports the `audio-duration-mismatch` warning when the
declared duration differs from the estimate by more than max(500 ms, 5% of the declared duration). The warning changes
nothing; `durationMs` always applies. See CP
[§8.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#81-mp3-recorded-speech-approved-with-runtime-extension-r3).

For WAV, the speech duration is taken from the file.

## Language selection

The application that uses the package specifies a list of preferred languages (default: the package languages). A script
or resource variant is then selected as follows (CP
[§9](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#9-language-selection)):

1. For each preferred language in order: the variant in exactly that language; otherwise the language is shortened by
   its last part (`de-CH` → `de`) and the search is repeated.
2. Otherwise, the language-neutral variant.
3. Otherwise, the variant in the language ranked highest among the package languages.
4. Otherwise, the `unknown-id` error.

Resources that a script reads from the package are selected according to the script variant that is running:

- a script in language L uses the preference `[L]` and nothing else; when a variant in L is missing, the neutral variant
  takes over, and then the package's first language,
- a language-neutral script uses the host preferences, and when there are none, the package languages.

**Deep** validation evaluates each script variant against the same resource selection, so validation and runtime agree.

An example for a package with the languages `en, cs`, the `greeting-text` resource in `en` and `cs` variants and the
`bye` resource as neutral only:

| Preference | `greeting-text` | `bye` | Why |
| --- | --- | --- | --- |
| `[cs-CZ]` | `cs` | neutral | `cs-CZ` shortened to `cs`; `bye` has no language variants |
| `[de]` | `en` | neutral | neither a `de` nor a neutral variant exists, so the package's first language is used |
| `[en, cs]` | `en` | neutral | the first preferred language has a variant |
| script `hello-panda (cs)`, host `[en]` | `cs` | neutral | a script in the `cs` language uses only `[cs]` |

The neutral variant applies only in step 2, that is, only when none of the preferred languages has its own variant. If a
resource has neutral English text and a Czech variant, a host with the preferences `[en, cs]` gets Czech. Therefore, mark
text in a specific language with that language, and leave only language-independent resources neutral.

In CharacterStudio:

- The script variant open in the Script Editor always runs. Only a host selects the variant by preferences.
- The preview language (globe icon in the Package Editor) offers the package languages. A language-neutral script runs
  with the preference `[preview language]`; a script in language L always with `[L]`.
- For each id and language, the **Localization** table shows either ✓ (the variant exists) or `→ x`: the variant that
  CharacterRuntime selects for the preference `[language]`. A neutral item serves all languages and does not count as a
  missing translation.
- On the command line, you specify the preference with the `--language` option of `script-validate` and
  `script-inspect`; the output names the selected variant.

## Host requirements

A script can require a host character (`HostCharacter("name")`) and a host object
(`HostObject("name")` with an interface, for example `CodeEditor`). The manifest lists them with the script
(`hostCharacters`, `hostObjects`), and they must exactly match the script text; CharacterStudio fills them in
automatically (the **Entries and host requirements follow the script** check box). An application that does not meet a
requirement does not offer the script.

| | CharacterStudio | Command line |
| --- | --- | --- |
| `HostCharacter` | runs it; you bind the character in the **Bindings** section of the Script Editor | validation |
| `HostObject` | does not run it (it does not provide host objects); **Deep** validation ends with *valid, partly unchecked* and the `unchecked-member` warning | full validation with an interface description (`--interface description.json`), result `valid` |

Interface descriptions and the rules for host objects are described in the [CharacterScript language
reference](characterscript.md).

## Package validation

| Level | In the Package Editor | On the command line | What it verifies |
| --- | --- | --- | --- |
| Structure | automatically after every change, **Validate ▾ › Structure** | `pack-validate --level structure` | archive and manifest: form, ids, languages, variants, references between items, file existence and size |
| Content | **Validate ▾ › Content** | `--level content` | additionally the file data: checksums, types, ACS headers, loading scripts, the `Version` level, entry procedures |
| Deep | **Validate ▾ › Deep** (F7), **Build…** | `--level deep` (default) | additionally full loading of characters, checking scripts against the package, host requirements, script variants, MP3 durations |

For details, see CP
[§12.1](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#121-validation-levels).

Validation result:

| Result | In CharacterStudio | Meaning |
| --- | --- | --- |
| `valid` | *valid* | no errors (warnings are possible) |
| `valid-unchecked` | *valid, partly unchecked* | no errors, but something could not be verified, typically a host object interface |
| `invalid` | *not valid* | at least one error |

Validation reports at most 1,000 messages plus the total count; CharacterStudio marks a truncated list with *(showing X of
Y)*. The **Diagnostics** tab has the columns **Level** (the validation level; `Authoring` for CharacterStudio's own
checks), **Code**, **Item**, **Path · position** and **Message**.

The most common codes:

| Code | Level | What it means | What to do |
| --- | --- | --- | --- |
| `empty-package` | Structure | the package has neither a character nor a script | add a character or a script |
| `manifest-invalid` | Structure | a value in the manifest breaks the rules, for example a localized text without the first language or script variants with different procedures | fix the value the manifest path points to |
| `unknown-id`, `invalid-reference` | Structure | a package property points to a nonexistent item or an item of the wrong type | choose another item |
| `content-type-mismatch` | Content | the data does not match the type (for example, a `.png` file that is not a PNG) | replace the file |
| `character-invalid` | Content, Deep | the ACS file cannot be read or some animation cannot be prepared | replace the character |
| `script-invalid` | Content, Deep | the script has a syntax or other error; the CharacterScript code is in parentheses | double-click to open the script at the error line |
| `script-entries` | Content | the entry procedures in the manifest do not match the script | turn on **Entries and host requirements follow the script** or use **Take them from the script** |
| `script-reference` | Deep | the script calls a nonexistent character or resource, typically after a rename | fix the script |
| `script-requirements` | Deep | the host requirements in the manifest do not match the script | same as `script-entries` |
| `script-variant-mismatch` | Deep, warning | script variants have procedures with different parameters | make the parameters consistent |
| `audio-duration-mismatch` | Deep, warning | `durationMs` differs significantly from the MP3 estimate | **Estimate**, or keep the value intentionally |
| `unchecked-member` | Deep, warning | a member of a host object interface was not verified | validate with an interface description on the command line |

In addition, before every validation and write, CharacterStudio verifies that archive paths can be built from the ids
and languages (`invalid-id`, `invalid-language`, level `Authoring`). The complete list of codes is in CP
[§15](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#15-diagnostics).

## Package digest and file checksum

The *package digest* is the SHA-256 of the canonical form of the manifest (CP
[§11.2](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#112-package-digest)).
The manifest contains the size and SHA-256 of every file, so the digest identifies the entire package contents, but it
does not depend on how the ZIP archive is organized and compressed. Two packages with the same digest are
interchangeable.

The checksum of a `.charpack` file (for example, from `Get-FileHash`), by contrast, depends on every byte of the archive.
The same contents packed by a different tool or with different compression have a different file checksum but the same
digest.

CharacterStudio and `pack-create` build the archive deterministically: the same contents produce the same bytes.
You can find the digest on the **Output** tab after saving or building, and in the output of `pack-inspect`,
`pack-validate` and `pack-create`. The digest is not stored in the package and does not prove authorship; format 1.0 has
no package signatures.

## Saving and building

In the Package Editor, the document you edit is the `.charpack` file itself; there is no other project format.

| | **Save** / **Save As…** | **Build…** |
| --- | --- | --- |
| Output | the document file | the chosen file, suggested as `<last part of id>-<version>.charpack` |
| Validation of the written file | Structure | Structure, Content and Deep |
| Written when | the structure is valid (Content and Deep errors are saved and reported) | there are no errors (warnings and *valid, partly unchecked* are fine) |
| Summary in **Diagnostics** | *Saved (structure check of the written file): …* | *Built (structure, content and deep checks): …* |

Both commands first write to a temporary file next to the output, have it validated and only then replace the target
file with it. On error, the existing file stays unchanged (*Not saved* / *Not built*). Writing is refused for output in a
protected directory (configured in the ☰ › **Settings…** menu), for a file that one of the items was added from and for
an extension other than `.charpack`. Building into the document's own file with unsaved changes asks first; after a
successful build, the document is saved.

## Compatibility

| Situation | Behavior |
| --- | --- |
| Major format version other than 1 | the package cannot be opened (`unsupported-version`) |
| Newer minor version (for example 1.1) | the package opens; unknown manifest entries and unknown resource types are only warnings and are not available. CharacterStudio opens it read-only (*(read-only)* in the title): you can browse, validate and run it, but not save or build it |
| Required CharacterScript level higher than CharacterRuntime supports | characters and resources work; scripts cannot run (`script-unsupported`) and validation reports `script-unchecked` |
| Older or the same minor version | an unknown manifest entry is an error (a typo) |

See CP
[§14](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#14-compatibility).
If, when you open a package, the data of a file turns out not to match the checksum in the manifest, CharacterStudio
reports it on the **Output** tab; saving writes the actual checksum, so check such an item first.

## Limits

A package can have at most 512 MiB, 2,048 files, 256 characters, 1,024 scripts and 2,048 resources; a single file at
most 128 MiB uncompressed. The manifest is at most 1 MiB. Applications can lower these limits. See CP
[§13](https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md#13-limits).
