# DICOM Tilt Corrector

Removes CT gantry tilt from DICOM series. Each tilted series is resampled onto true axial slices and written as a new series, which planning systems such as Eclipse can import. The series can keep the position it was scanned in, or be changed to the other supine or other prone position.

There are two programs. Both are in the same folder and share the same settings:

| Program | What it is |
|---|---|
| `DicomTiltCorrector.exe` | The Windows app (WPF, .NET 10). Laid out like the trajectory log converter in Trajectory Log Tools. |
| `DicomTiltCorrectorCli.exe` | The command-line tool. It does the same scan and correction, with the same defaults. |

> **Before clinical use:** check each position you use (HFS, FFS, HFP, FFP) with a tilted phantom scan. Import the corrected series into Eclipse and confirm the anatomy, orientation labels and couch position are right.

## The app

1. **From.** Choose the folder with the CT series. Subfolders are optional. The app reads every DICOM file in the folder and groups the files into series. You can also drop a folder on the window. **After correcting** chooses what happens to the original files: **Keep the originals** (the default) or **Delete the originals**. With Delete, the app asks before it starts. Each series' originals are deleted only once its corrected series is completely written. Series that fail, are cancelled or are skipped keep theirs.
2. **To.** Choose the output folder. Each corrected series goes into a folder of its own, named `<PatientID>_S<series number + 1000>_<description>-Rsmpld`.
3. **Resample into.** Choose the position each patient position becomes. The defaults come from Settings. A change made here lasts for the session, and "Back to the defaults" restores them.
4. **The list.** Each series shows its patient, study date, slices, tilt and **Position** (the position it was scanned in), then **Resample to** (the position it will be written in). Resample to can be changed for one series. When it differs from the scanned position, it is highlighted and its tooltip gives the new Patient Position and Image Orientation.
5. **Correct.** The ticked series are corrected one at a time, top to bottom. The row being corrected is highlighted and kept in view. A failure doesn't stop the run. Each row ends as Corrected, Skipped, Failed or Cancelled, and is then unticked. A corrected series can be ticked again only if Replace is on, and never once its originals are deleted. Selecting a row shows its steps and any error, with Retry and Open folder buttons. Cancel stops straight away, and no half-written series is left behind.

Some series are listed but can't be ticked. The reason is shown, and "Show skipped series" hides or shows them:

- series with no tilt;
- series corrected before (unless Replace is on);
- series the app can't correct.

**Settings** (the gear button) holds the defaults for everyone using this copy of the app. They are locked until you press Unlock:

- input and output folders, subfolders, Replace, and whether the originals are kept or deleted;
- the default **Resample into** position for each of HFS, FFS, HFP and FFP;
- whether skipped series are shown;
- the log folder, how long logs are kept, and debug logging.

## Positions

Supine series can only be resampled to a supine position, and prone only to prone. By default every series keeps its position.

| Scanned | Can be resampled into | Image Orientation (Patient) written |
|---|---|---|
| HFS, head first supine | HFS, FFS | HFS: `1\0\0\0\1\0` |
| FFS, feet first supine | HFS, FFS | FFS: `-1\0\0\0\1\0` |
| HFP, head first prone | HFP, FFP | HFP: `-1\0\0\0\-1\0` |
| FFP, feet first prone | HFP, FFP | FFP: `1\0\0\0\-1\0` |

These are the standard axial orientations for each position: rows run to the patient's left in HFS and FFP and to their right in FFS and HFP, and columns run posterior for supine and anterior for prone. See DICOM PS3.3 [C.7.6.2.1.1, Image Position and Image Orientation](https://dicom.nema.org/medical/dicom/current/output/chtml/part03/sect_C.7.6.2.html#sect_C.7.6.2.1.1) and [C.7.3.1.1.2, Patient Position](https://dicom.nema.org/medical/dicom/current/output/chtml/part03/sect_C.7.3.html#sect_C.7.3.1.1.2).

The volume is resampled once in patient coordinates (LPS). Each plane is then mirrored as needed when it is written, so every position describes the same anatomy at the same patient coordinates. Choosing FFS for an HFS scan changes how the images are labelled and displayed, not where the anatomy is.

## The command-line tool

```
DicomTiltCorrectorCli [inputFolder] [outputFolder] [options]

  -s, --subfolders      Include subfolders of the input folder (--no-subfolders: don't)
  -o, --overwrite       Replace series already in the output folder (--no-overwrite: don't)
      --delete-originals
                        Delete each series' original files once it is corrected
                        (--keep-originals: keep them; the default unless set in Settings)
  -l, --list            Only list the series found and what would be done
  -v, --verbose         Show every step of each correction
      --hfs-to HFS|FFS  The position head-first supine series are resampled into
      --ffs-to HFS|FFS  ... feet-first supine series
      --hfp-to HFP|FFP  ... head-first prone series
      --ffp-to HFP|FFP  ... feet-first prone series
      --debug           Debug logging for this run
  -h, --help            This help
```

The folders and options default to those in the settings file. An option given on the command line applies only to that run. Exit codes:

| Code | Meaning |
|---|---|
| 0 | Done, including nothing to do |
| 1 | Wrong arguments or folder |
| 2 | At least one series failed |
| 3 | Cancelled with Ctrl+C |

Example:

```
DicomTiltCorrectorCli C:\scans\tilted C:\scans\corrected --ffs-to HFS
```

## Settings and logs

The app's Settings window writes `DicomTiltCorrector.settings.json`, which sits beside the exes. Both programs read it. It is not published, so redeploying keeps it. A target that isn't allowed (supine to prone, or prone to supine) is replaced by the same position, and the change is logged.

Everything is logged: folders scanned, each series with its source and target positions, settings, and errors. There is one file per user, computer and day, in `Logs` beside the app by default. Logs older than the retention period are deleted.

## What is written

For each corrected series:

- A new Series Instance UID. The Series Number is the original + 1000, and the Series Description gets `-Rsmpld` added.
- **Patient Position** is the chosen position, and **Image Orientation (Patient)** is that position's standard orientation (table above). **Image Position (Patient)** is the first transmitted voxel of each slice.
- The slice spacing is the series' Slice Thickness, or the median gap between slices if Slice Thickness is missing. Slice Thickness and Spacing Between Slices are set to that spacing. Pixel spacing in the rows and columns is unchanged. Instance numbers run from inferior to superior.
- Pixels are the original rescale (slope and intercept) applied to linearly interpolated HU values, rounded and clamped to the stored range. Areas outside the scanned field are −1000 HU (air).
- The other tags, Specific Character Set and window/level included, are copied from the nearest source slice. Tags that no longer apply are rewritten (geometry, instance UIDs and numbers) or left out (smallest/largest pixel value, pixel padding).
- The original files are never changed, and are only deleted if "Delete the originals" (or `--delete-originals`) is chosen. Each series is written to a temporary folder, then moved into place; with Delete, its originals are deleted after that, once all its corrected files are in its folder.

## Inputs

A series is corrected when all of these hold:

- the modality is CT and there are at least 2 slices;
- there is one Image Orientation for every slice, and it is tilted (not axis-aligned);
- the slices are evenly spaced (to 0.01 mm), with no duplicates and no gaps;
- every slice has the same rows, columns and pixel spacing;
- Patient Position is HFS, FFS, HFP or FFP;
- the pixels are uncompressed, little-endian, single-frame and 16-bit.

Any other series is listed with the reason it can't be corrected.

## How the correction differs from the web app's

The resampling code started from CTTiltCorrectorWebApp's corrector. These changes were made:

- **Shear.** With gantry tilt, the couch steps along the patient's long axis while each image plane is tilted. Each slice is therefore offset from the slice normal by step × sin(tilt). The volume is now stacked along the real step between Image Positions, as SimpleITK's direction matrix allows (columns need not be orthogonal). Stacking along the slice normal sheared the anatomy. In a 20° phantom test the error was 12–26 mm, growing with distance from the first slice. Tests now check the corrected anatomy's position.
- **Feet-first ordering.** Slices are sorted by their position along the slice normal. Sorting by Image Position Z is wrong for feet-first scans.
- **Pixels.** Pixel Representation and Bits Stored (masking and sign extension) are honoured, as is each slice's own rescale. Pixel Padding Value becomes air instead of being interpolated as a number.
- **Character set.** Specific Character Set is copied, so names with accents survive.

## Building

The build needs .NET 10 SDK. Windows is needed to run the app and the tests that resample.

```
dotnet build DicomTiltCorrector.sln
dotnet test DicomTiltCorrector.sln
```

To publish the app and the command-line tool into one self-contained folder, `Deploy\DicomTiltCorrector`, run:

```
.\scripts\publish.ps1
```

or use Visual Studio's Publish > Deploy on DicomTiltCorrector.App. Copy the whole folder.

**VS Code:** open the repository folder. It needs the .NET 10 SDK and the C# extension (`ms-dotnettools.csharp`), which VS Code offers to install. Ctrl+Shift+B builds the solution. Terminal > Run Task has build, release build, CLI-only build, clean, rebuild, test, publish, publish to folder, run the CLI (list, correct) and open Deploy folder. F5 runs the app, the app with a folder, or the CLI (list only, correct) under the debugger.

SimpleITK 2.5.3's C# bindings for Windows x64 are in `lib/`. The native DLL is about 97 MB. Tests that resample are skipped when the native library can't be loaded. To fail them instead, as CI does, set `DICOMTILTCORRECTOR_REQUIRE_SIMPLEITK=1`.

| Folder | What |
|---|---|
| `src/DicomTiltCorrector.Core` | The correction (load, validate, resample, write) and the file layer: scanning a folder, writing a series, settings, log |
| `src/DicomTiltCorrector.App` | The Windows app |
| `src/DicomTiltCorrector.Cli` | The command-line tool |
| `tests/DicomTiltCorrector.Tests` | xUnit tests, including end-to-end tests on synthetic tilted phantoms in all four positions |
