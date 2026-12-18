# How the program is put together

## Structure

The app and the command-line tool are thin front ends over one library, `DicomTiltCorrector.Core`. Both read the same settings file and do the same scan and correction.

```mermaid
flowchart TB
    subgraph Front["Front ends (same scan, correction and defaults)"]
        direction LR
        subgraph App["DicomTiltCorrector.exe · WPF app"]
            direction TB
            MW["MainWindow + MainViewModel<br/>From / To / Resample into, list, run, results"]
            SR["SeriesRow<br/>one series: position, target, status, steps"]
            SW["SettingsWindow + SettingsViewModel<br/>defaults, locked until Unlock"]
        end
        subgraph Cli["DicomTiltCorrectorCli.exe"]
            direction TB
            CO["CliOptions<br/>arguments over the settings"]
            CR["Program / CliRunner<br/>list or correct, exit codes"]
        end
    end

    subgraph Core["DicomTiltCorrector.Core"]
        direction TB
        subgraph Files["Files · folders and series"]
            direction LR
            SS["SeriesScanner<br/>find and group series"]
            SC["SeriesCorrector<br/>read, correct, write one series<br/>to its own folder"]
            ON["OutputNaming<br/>folder and file names"]
            CS["CorrectorSettings"]
        end
        subgraph Correction["Correction · the resampling"]
            direction LR
            TC["TiltCorrector<br/>runs the steps"]
            LD["DicomSeriesLoader<br/>+ DicomLoadValidators"]
            RS["SimpleItkResampler<br/>+ VolumeGeometry"]
            WR["DicomSeriesWriter<br/>+ DicomTagCopier"]
            PO["PatientOrientation<br/>targets, IOP, mirroring"]
            PC["PixelCodec<br/>stored values ↔ HU"]
        end
        LOG["Logging · AppLog"]
    end

    JSON[("DicomTiltCorrector.settings.json<br/>beside the exes")]
    subgraph Libs["Libraries"]
        direction LR
        FO[["fo-dicom · read / write DICOM"]]
        ITK[["SimpleITK · lib/, Windows x64"]]
    end

    App --> Files
    Cli --> Files
    CS <--> JSON
    SC --> TC
    TC --> LD & RS & WR
    WR --> PO & PC
    RS --> PC
    SS & SC --> FO
    RS --> ITK
```

## What happens when you press Correct

The list comes from a scan of the From folder. Then each ticked series goes through these steps, one at a time.

```mermaid
flowchart TD
    A(["From folder"]) --> B["SeriesScanner.Scan<br/>read headers, group by Series Instance UID"]
    B --> C{"Each series:<br/>CT, 2+ slices, tilted,<br/>HFS/FFS/HFP/FFP?"}
    C -- "no tilt / corrected before /<br/>can't correct" --> X["Listed, not ticked<br/>(reason shown)"]
    C -- yes --> D["Listed and ticked<br/>Resample to = the default for its position"]
    D --> E(["Correct: ticked series, top to bottom"])

    E --> F{"Its output folder<br/>already has files?"}
    F -- "yes, Replace off" --> FAIL["Failed: already exists<br/>(next series)"]
    F -- "no, or Replace on" --> G["Read every slice (fo-dicom)"]
    G --> H

    subgraph TC["TiltCorrector.Correct (in memory)"]
        H["Sort by position along the slice normal<br/>check: one series, same orientation,<br/>even spacing, supported position and pixels"]
        H --> I{"Tilted?"}
        I -- no --> SKIP["Skipped: no tilt"]
        I -- yes --> J["Target position: the row's choice<br/>supine → supine, prone → prone"]
        J --> K["Slice spacing = Slice Thickness<br/>(else the median gap)"]
        K --> L["Pixels → HU (each slice's rescale,<br/>padding → −1000 HU)"]
        L --> M["Build the source volume along the real<br/>step between slices (no shear)"]
        M --> N["SimpleITK resample, linear, −1000 HU outside,<br/>onto an axial grid covering the whole volume"]
        N --> O["Each plane: mirror for the target position,<br/>HU → stored values, new UIDs,<br/>IOP / IPP / Patient Position, other tags copied"]
    end

    O --> P["Write CT0001.dcm … to<br/>output\.name.partial-xxxx"]
    P --> Q["Move into place:<br/>output\PatientID_S(n+1000)_desc-Rsmpld"]
    Q --> R{"Delete the originals?"}
    R -- no --> OK["Corrected"]
    R -- "yes, and every slice is in its folder" --> S["Delete the series' original files"] --> OK

    P -. "error or Cancel" .-> T["Temporary folder deleted,<br/>originals kept"]
```

The steps a series went through are shown under its row in the app (`--verbose` in the command-line tool), and everything is logged.
