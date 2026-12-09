# ImgMeta

A command-line tool to **inspect, strip and edit the metadata** of Stable Diffusion images (PNG / JPG / WEBP): prompts, ComfyUI workflows, EXIF, XMP and IPTC.

- **Lossless.** Edits happen at the byte level (PNG chunks, JPEG segments, WEBP RIFF chunks). The image data is never re-encoded, so there is no quality loss.
- **Non-destructive by default.** Results go to a `notags` folder next to the source. Overwriting needs an explicit `--in-place`.
- **Script friendly.** Dry-run mode, JSON output, and distinct exit codes.

## Requirements and build

- .NET 8 SDK (developed and tested on Windows)

```
dotnet build ImgMeta -c Release
dotnet run --project ImgMeta -- show image.png
```

The built executable is `ImgMeta/bin/Release/net8.0/ImgMeta.exe`. The examples below call it `imgmeta`.

## Quick start

```
imgmeta show image.png                 # list metadata
imgmeta rm image.png                   # write a stripped copy to notags/image.png
imgmeta rm folder -r --dry-run         # preview what would change
imgmeta rm folder -r --in-place        # strip the originals (irreversible)
imgmeta set image.png --set "parameters=1girl, solo"
```

## Commands

```
imgmeta show <path...> [-r] [--all] [--full] [--json]
imgmeta rm   <path...> [-r] [--type text|exif|xmp|iptc ...] [--key NAME ...]
                       [--out DIR | --in-place] [--engine auto|binary|magick]
                       [--bake-orientation] [--dry-run]
imgmeta set  <path...> [-r] --set KEY=VALUE ... [--set-file KEY=FILE ...]
                       [--out DIR | --in-place] [--dry-run]
```

### Input

- Pass any number of files and folders. Folders are scanned for `.png .jpg .jpeg .webp`; add `-r` to recurse.
- The same file is processed only once, even if given twice.
- The format is detected from the file content, not the extension.
- Wildcards (`*.png`) are not expanded; pass a folder instead.

### `show`

Prints the metadata entries of each file.

| Option | Meaning |
|---|---|
| `--full` | Print complete values (by default values are cut at 200 characters) |
| `--all` | Also print decoded `exif:*` values (uses ImageMagick for this option only) |
| `--json` | Machine-readable output; values are always complete |

A1111-style `parameters` text is split into prompt / negative / settings.

### `rm`

With no options, **everything** removable is removed. `--type` and `--key` restrict it (they combine as a union).

| Type | PNG | JPG | WEBP |
|---|---|---|---|
| `text` | tEXt / iTXt / zTXt | COM (comment) | - |
| `exif` | eXIf | APP1 Exif | EXIF chunk |
| `xmp` | iTXt `XML:com.adobe.xmp` | APP1 XMP | XMP chunk |
| `iptc` | - | APP13 | - |

- `--type exif,xmp` or repeated `--type`. `--key NAME` removes a PNG text key by exact, case-sensitive name (repeatable).
- ICC color profiles are always kept.
- **Where the generation info lives:** PNG keeps it in text chunks (ComfyUI: `prompt`, `workflow`; A1111: `parameters`). JPG/WEBP keep it in EXIF/XMP, so use `--type exif` or `xmp` there.
- **Orientation.** Removing EXIF would drop the rotation tag and make rotated photos appear sideways. If the orientation is not 1, a minimal EXIF containing only the orientation is kept. Use `--bake-orientation` (JPG/WEBP) to rotate the pixels and drop EXIF entirely; this **re-encodes** the image.
- Files with nothing to remove are reported as `skipped`, not as failures.

### `set` (PNG only)

```
imgmeta set image.png --set "Title=Sample" --set "Author=me"
imgmeta set image.png --set-file parameters=prompt.txt
```

- `KEY=VALUE` is split at the first `=`. `--set-file KEY=FILE` reads the value from a UTF-8 file (long or multi-line prompts).
- An existing key is replaced; otherwise it is added. Setting the same value again is a no-op.
- ASCII-only values are stored as `tEXt`, others as `iTXt` (UTF-8).
- Keys: 1-79 printable ASCII characters, no `:`. Values cannot contain NUL.
- JPG/WEBP are rejected.

### Output location (`rm`, `set`)

| Option | Result |
|---|---|
| *(default)* | `notags/` next to the source |
| `--out DIR` | the given folder |
| `--in-place` | overwrite the original (cannot be combined with `--out`) |

- Folder inputs keep their **relative structure**: `folder/a/x.png` becomes `folder/notags/a/x.png`.
- If the destination exists, `name (2).png` is used. Existing files and originals are never overwritten except with `--in-place`.
- The output folder is excluded when scanning with `-r`, so re-running does not process the results.
- Unchanged files are copied as-is in output-folder mode and left alone with `--in-place`.
- Writes go to a `.tmp` file first and are then moved into place; on failure the original is untouched.

### Engines

| `--engine` | Behavior |
|---|---|
| `auto` (default) | Binary editing. ImageMagick only for `--bake-orientation` |
| `binary` | Binary editing only |
| `magick` | Re-encode everything with ImageMagick |

**If binary parsing fails (corrupt file), ImgMeta reports a failure and leaves the file alone. It never falls back to ImageMagick automatically.** Re-encoded results are marked `[재인코딩됨]` in the output.

## Output and exit codes

Per file: `[변경]` changed, `[건너뜀]` skipped, `[실패]` failed (failures go to stderr). A summary line follows. The messages are currently in Korean.

| Exit code | Meaning |
|---|---|
| 0 | All succeeded (skipped files count as success) |
| 1 | Some files failed |
| 2 | Usage error |
| 3 | No target files found |

## Known limitations

- Only PNG, JPG and WEBP are supported.
- `set` edits PNG text keys only; values inside JPG/WEBP EXIF cannot be modified.
- `--engine magick` and `--bake-orientation` re-encode, and do not detect 16-bit or animated images. The default binary path is unaffected.
- The legacy PNG `Raw profile type exif` (EXIF stored in zTXt) is not recognized as EXIF.
- Verified against real files so far: ComfyUI PNG (`prompt` / `workflow`). The A1111 `parameters` splitting and JPG UserComment decoding follow the known formats but have not been checked against real A1111/JPG/WEBP samples yet.
- `.txt` sidecar files (e.g. WD14 captions) are not handled.
- Messages are in Korean; there is no localization option.

## Development

```
tool/verify.ps1          # build with warnings as errors + full test suite
tool/verify.ps1 -Fast    # skips tests marked as Slow (currently none)
```

Projects: `ImgMeta.Core` (editors and processing), `ImgMeta` (CLI), `ImgMeta.Tests` (MSTest).
