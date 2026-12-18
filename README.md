# DICOM Tilt Corrector

Removes CT gantry tilt from DICOM series. Each tilted series is resampled onto true axial slices and written as a new series, which planning systems such as Eclipse can import. The series can keep the position it was scanned in, or be changed to the other supine or other prone position.

There are two programs. Both are in the same folder and share the same settings:

| Program | What it is |
|---|---|
| `DicomTiltCorrector.exe` | The Windows app (WPF, .NET 10). Laid out like the trajectory log converter in Trajectory Log Tools. |
| `DicomTiltCorrectorCli.exe` | The command-line tool. It does the same scan and correction, with the same defaults. |

How the parts fit together, and what happens to a series when you press Correct: [docs/architecture.md](docs/architecture.md).

> **Before clinical use:** check each position you use (HFS, FFS, HFP, FFP) with a tilted phantom scan. Import the corrected series into Eclipse and confirm the anatomy, orientation labels and couch position are right.

## Using the app

The images below are renders of the app's layout with demo data, not screenshots.

### 1. Choose the folders and positions

![The main window with five series listed](docs/images/main.png)

1. **From.** Choose the folder with the CT series, or drop a folder on the window. Tick **Include subfolders** to search below it too. The app reads every DICOM file and groups the files into series.
2. **After correcting.** Choose what happens to the original files: **Keep the originals** (the default) or **Delete the originals**.
3. **To.** Choose the output folder. Each corrected series gets its own folder, named `<PatientID>_S<series number + 1000>_<description>-Rsmpld`. Tick **Replace series already corrected** to redo a series whose folder already exists.
4. **Resample into.** Choose the position each patient position becomes. Supine can only become supine, and prone only prone. The defaults come from Settings. A change here lasts for the session, and **Back to the defaults** restores them. A line under the box lists the positions that will change, e.g. "Changes position: FFS → HFS".

### 2. Check the list

The list fills as soon as the From folder is read. Each row is one series:

- **Position** is the position it was scanned in.
- **Resample to** is the position it will be written in. It follows the Resample into box, but can be changed for one series. When it differs from the scanned position it is highlighted, and its tooltip gives the new Patient Position and Image Orientation.
- The summary above the list counts the series to correct and those that will be skipped.

Every series that can be corrected starts ticked. **All** and **None** change the ticks, and ↻ reads the folder again. Some series are listed but can't be ticked; their Status gives the reason:

- no tilt;
- corrected before (unless Replace is on);
- something the app can't correct, such as an unsupported Patient Position or compressed pixels.

**Show skipped series** hides or shows these.

### 3. Correct

Press **Correct n series**. With **Delete the originals**, the app asks first.

- The From/To/Resample section folds to one line, and the ticks and positions are locked.
- The ticked series are corrected one at a time, top to bottom. The current row is highlighted and kept in view, and its Status shows the step.
- The bar and the panel at the bottom show progress ("Correcting 2 of 5…") and the number corrected or failed so far. The window title and taskbar button show progress too.
- A failure doesn't stop the run. **Cancel** stops straight away: nothing is written for the series in progress, and the rest are marked "Not corrected (cancelled)".

### 4. Review the result

![The finished run, with one series' details open](docs/images/finished.png)

- Each row ends as **Corrected** (e.g. "FFS → HFS, 125 slices"), **Skipped**, **Failed** or **Cancelled**, and is unticked so pressing Correct again doesn't repeat it. A corrected series can be ticked again only with Replace on, and never once its originals are deleted.
- The panel turns green (all corrected), red (some failed) or grey (cancelled). After failures, **Show failed (n)** filters the list and **↻ Retry n failed** runs just those again.
- Click a row to see its steps and any error, with **Open folder** (its corrected series), **Copy** (series, error and steps) and, for a failed series, **Retry this series**.
- **Edit** (or ✕) closes the result and opens From/To again.

With **Delete the originals**, each series' original files are deleted only once its corrected series is completely in its folder. Series that fail, are cancelled or are skipped keep theirs. If a file can't be deleted (locked, or no permission), the row is shown in the warning colour and lists the files.

### Settings

![The Settings window, unlocked](docs/images/settings.png)

The gear button opens the defaults for everyone using this copy of the app. They are locked until you press **Unlock to edit**:

- input and output folders, Include subfolders, After correcting (keep or delete the originals), Replace, Show skipped series;
- the default **Resample into** position for each of HFS, FFS, HFP and FFP (**Same as scanned** sets each to keep its position);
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

Everything is built **self-contained for 64-bit Windows**: the .NET runtime is copied in beside the exes, so nothing needs installing on the PCs that run it. That holds for any build or publish, including Visual Studio and `dotnet publish`. Copy the whole folder, not just the exe.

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
