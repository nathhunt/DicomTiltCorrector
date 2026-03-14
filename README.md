I'm hitting a container rate limit — I'll write the README as a markdown file directly in the meantime and present it to you.I'm still hitting the rate limit on the container. Here's the full README — you can copy it directly:

---

# DICOM Tilt Corrector

A command-line tool that removes CT gantry tilt from DICOM series by resampling the volume into standard HFS axial orientation with identity direction cosines (`ImageOrientationPatient = 1\0\0\0\1\0`).

## Overview

CT scanners can acquire images with the gantry tilted relative to the patient axis. While this is physically correct, many downstream applications — including radiation treatment planning systems such as Eclipse — require a standard non-tilted axial orientation. This tool corrects that tilt by:

1. Loading and validating all DICOM slices from an input folder
2. Resampling the tilted volume to identity orientation using SimpleITK
3. Writing the corrected slices as a new DICOM series with updated geometry tags

If the series is already in identity orientation, the files are copied as-is without any resampling.

## Usage

```
DicomTiltCorrector <inputFolder> <outputFolder>
```

| Argument | Description |
|---|---|
| `inputFolder` | Folder containing the tilted DICOM slice files |
| `outputFolder` | Folder where corrected DICOM slices will be written |

**Example**

```
DicomTiltCorrector C:\scans\tilted C:\scans\corrected
```

The output folder will be created if it does not exist. It must be empty before running.

## Requirements

- .NET runtime (compatible with the build target)
- [SimpleITK](https://simpleitk.org/) .NET bindings (`itk.simple`)
- [fo-dicom](https://github.com/fo-dicom/fo-dicom) (`FellowOakDicom`)

## Input Requirements

The input folder must contain a single DICOM CT series satisfying all of the following:

- All files share the same `SeriesInstanceUID`
- All slices have the same `ImageOrientationPatient` (tolerance: 0.01 per element sum)
- Slice spacing is uniform throughout the series (tolerance: 0.01 mm)
- Every slice has `PixelData`, `ImagePositionPatient`, and `ImageOrientationPatient` tags

If any condition is not met the tool exits immediately with a diagnostic error message identifying the offending file and values.

## Output

Each output file corresponds to one Z-plane of the resampled volume. Corrected files have:

- `ImageOrientationPatient` = `1\0\0\0\1\0` (standard HFS axial)
- `ImagePositionPatient` recalculated for the resampled grid
- `SliceThickness` and `SpacingBetweenSlices` set to the output Z voxel spacing
- `PatientPosition` updated to match the corrected orientation (see below)
- A new `SeriesInstanceUID` and `SeriesNumber` (original number + 1000)
- `SeriesDescription` with `-Rsmpld` appended
- All other non-geometry tags copied from the nearest matching source slice

**PatientPosition correction**

| Original | Corrected | Reason |
|---|---|---|
| HFS | HFS | Already head-first supine |
| FFS | HFS | Identity IOP implies head-up in LPS |
| HFP | HFP | Prone orientation preserved |
| FFP | HFP | Identity IOP implies head-up in LPS |

## Resampling Details

**Slice ordering.** Slices are sorted by projecting each slice's `ImagePositionPatient` onto the slice normal derived from `ImageOrientationPatient`. Raw IPP-Z ordering is not used because it is incorrect for tilted acquisitions.

**Output spacing.** Z voxel spacing is taken from the `SliceThickness` tag of the first slice. If that tag is absent the median IPP gap is used as a fallback. X and Y spacing are preserved from the source.

**Bounding box.** The output grid covers the full axis-aligned bounding box (AABB) of the tilted source volume, computed by enumerating all 8 corners. This ensures no anatomy is clipped when tilt rotates corner voxels outside the original X/Y footprint.

**Interpolation.** Linear interpolation is used. The background fill value for regions outside the original FOV is set to the corner voxel of the source volume, typically air (~−1024 HU).

**HU calibration.** The original `RescaleSlope` and `RescaleIntercept` are preserved. Because SimpleITK applies the rescale transform on read, the tool inverts it before casting back to integer, ensuring stored pixel values round-trip correctly.

## Architecture

| File | Responsibility |
|---|---|
| `Program.cs` | Entry point; argument parsing |
| `DicomSeriesProcessor.cs` | Top-level pipeline: load → resample → write |
| `DicomSeriesLoader.cs` | Reads DICOM files, computes slice positions, sorts |
| `DicomLoadValidators.cs` | Enforces single series, uniform IOP, uniform spacing |
| `SimpleItkResampler.cs` | Drives `ImageSeriesReader`, computes AABB, runs `ResampleImageFilter` |
| `VolumeGeometry.cs` | Stateless geometry: AABB from 8-corner enumeration |
| `SliceSpacingCalculator.cs` | Selects output Z spacing from `SliceThickness` or IPP fallback |
| `DicomSeriesWriter.cs` | Extracts 2-D planes, builds DICOM datasets, writes files |
| `DicomTagCopier.cs` | Copies non-geometry tags from reference slices to output |
| `DicomWriterHelpers.cs` | Pixel buffer extraction, nearest-slice lookup, direction check |
| `OrientationHelper.cs` | IOP parsing, slice normal, dot product |

## Important Notes

**Do not substitute ITK's series discovery.** The tool passes the file list from `DicomSeriesLoader` directly to `ImageSeriesReader`. Using `GetGDCMSeriesFileNames` risks loading a different subset or ordering when multiple series share a folder, producing an incorrect origin and spacing.

**One series per folder.** Separate multi-series folders before running. The tool rejects folders containing more than one `SeriesInstanceUID`.

**Non-uniform spacing is rejected.** Series with gaps, duplicate slices, or mixed acquisitions will produce an error. The uniformity tolerance is 0.01 mm.