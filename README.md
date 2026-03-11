# DICOM Tilt Corrector

A .NET Framework 4.8 C# console application that removes gantry tilt from DICOM CT series
(Head-First Supine / Feet-First Supine or equivalent) and re-exports the corrected slices
with all original DICOM tags preserved and geometry tags correctly patched.

---

## What It Does

1. **Loads** all DICOM slices from an input folder and sorts them by physical slice position
   (using the `ImagePositionPatient` tag projected onto the slice normal).

2. **Detects tilt** by examining the `ImageOrientationPatient` tag. If the slice normal
   deviates from the (0, 0, ±1) axis by more than 0.05°, the series is considered tilted.

3. **Resamples** the volume using **SimpleITK** with B-Spline interpolation onto a regular
   axial grid (identity direction cosines), preserving:
   - Original in-plane pixel spacing
   - Original slice spacing (from `SliceThickness` or measured from slice positions)
   - The full physical bounding box (no anatomy is cropped)

4. **Exports** each output slice as a separate DICOM file with:
   - All non-geometry tags copied from the nearest reference slice
   - Corrected geometry tags: `ImageOrientationPatient`, `ImagePositionPatient`,
     `SliceLocation`, `SliceThickness`, `PixelSpacing`, `Rows`, `Columns`
   - New `SOPInstanceUID` per slice
   - Correct `InstanceNumber`
   - Original `RescaleSlope` / `RescaleIntercept` preserved
   - Explicit VR Little Endian transfer syntax

---

## Requirements

| Requirement | Version |
|---|---|
| .NET Framework | 4.8 |
| Visual Studio | 2019 or 2022 (x64) |
| fo-dicom | 5.1.2 |
| SimpleITK | 2.3.0 |

> **Important:** The project must be built for **x64**. SimpleITK does not support x86.

---

## Building

```
git clone / unzip this project
cd DicomTiltCorrector
dotnet restore
dotnet build -c Release
```

Or open `DicomTiltCorrector.sln` in Visual Studio, set configuration to **Release / x64**,
and build.

---

## Usage

```
DicomTiltCorrector.exe <inputFolder> <outputFolder>
```

### Arguments

| Argument | Description |
|---|---|
| `inputFolder` | Folder containing the original tilted DICOM slice files (one file per slice) |
| `outputFolder` | Folder where corrected DICOM slices will be written |

### Example

```cmd
DicomTiltCorrector.exe "C:\scans\patient001\CT_tilted" "C:\scans\patient001\CT_corrected"
```

---

## Console Output Example

```
=== DICOM Tilt Corrector ===
Removes gantry tilt and resamples to standard HFS/FFS orientation.

[Loader] Found 512 files in C:\scans\patient001\CT_tilted
[Loader] Loaded 512 valid DICOM slices.
[Loader] Slice normal  : (0.0523, 0.0000, 0.9986)
[Loader] Tilt angle    : 3.001°
[Loader] Slice positions: -512.340 → 512.660 mm
[Proc]   Slice spacing  : 2.5000 mm
[Proc]   Patient entry  : Head-First
[Proc]   Tilt           : 3.001°
[ITK] Reading DICOM series …
[ITK] Series UID: 1.2.840.10008.5.1.4.1.1.2
[ITK] Original size    : 512 x 512 x 512
[ITK] Original spacing : 0.9766 x 0.9766 x 2.5000 mm
[ITK] Original origin  : (-250.000, -250.000, -512.340)
[ITK] Measured tilt    : 3.0012°
[ITK] Output spacing   : 0.9766 x 0.9766 x 2.5000 mm
[ITK] Output size      : 512 x 512 x 524
[ITK] Output origin    : (-250.000, -263.726, -514.993)
[ITK] Resampling (B-Spline interpolation) …
[ITK] Resampling complete.
[Writer] Writing 524 slices  (512 x 512 px,  Δz=2.5000 mm) …
  Written 20/524 slices …
  ...
  Written 524/524 slices …
[Writer] All 524 slices written to: C:\scans\patient001\CT_corrected

[DONE] Processing complete.
```

---

## How Tilt Detection Works

The `ImageOrientationPatient` tag contains six direction cosines:

```
[Xx, Xy, Xz,  Yx, Yy, Yz]
 ←── row dir ──→  ←─ col dir ─→
```

The slice normal is **row × col**. For a pure axial series this normal is (0, 0, ±1).
Any deviation from this indicates gantry tilt. The tilt angle is:

```
tilt = arccos(|normal · (0,0,1)|)
```

---

## DICOM Tags Updated Per Output Slice

| Tag | Action |
|---|---|
| `(0020,0037)` ImageOrientationPatient | Set to `1\0\0\0\1\0` (standard axial) |
| `(0020,0032)` ImagePositionPatient | Computed from output grid origin + z×Δz |
| `(0020,1041)` SliceLocation | Set to IPP[z] |
| `(0050,0112)` SliceThickness | Set to output Δz |
| `(0028,0030)` PixelSpacing | Set to output in-plane spacing |
| `(0028,0010)` Rows | Set to output grid height |
| `(0028,0011)` Columns | Set to output grid width |
| `(0008,0018)` SOPInstanceUID | New UID generated per slice |
| `(0020,0013)` InstanceNumber | 1-based sequential |
| All other tags | Copied from nearest original reference slice |

---

## Notes

- **Output slice count** may differ slightly from input because the resampled bounding
  box must encompass the full tilted volume without cropping any corners.
- **Pixel values** are written as 16-bit (signed or unsigned matching the source).
  `RescaleSlope` / `RescaleIntercept` are preserved so HU values remain correct.
- **Private tags** are copied where possible; failures are logged as warnings and skipped.
- If no tilt is detected (< 0.05°), files are copied without resampling.

---

## Project Structure

```
DicomTiltCorrector/
├── DicomTiltCorrector.sln
└── DicomTiltCorrector/
    ├── DicomTiltCorrector.csproj
    ├── Program.cs                  Entry point, argument parsing
    ├── DicomSeriesProcessor.cs     Orchestration pipeline
    ├── DicomSeriesLoader.cs        DICOM file loading & slice sorting
    ├── OrientationHelper.cs        IOP / direction cosine mathematics
    ├── SimpleItkResampler.cs       SimpleITK volume resampling
    ├── DicomSeriesWriter.cs        DICOM slice export
    └── DicomTagCopier.cs           Tag copy & geometry patch logic
```
