using System.Runtime.InteropServices;
using FellowOakDicom;
using itk.simple;

namespace DicomTiltCorrector.Core.Correction;

/// <summary>
/// Turns the resampled SimpleITK volume (identity direction, HU) into one DICOM dataset per Z
/// slice, laid out in the target patient position.
///
/// Every output slice has:
///   ImageOrientationPatient = the target position's standard axial orientation
///                             (<see cref="PatientOrientations.OutputIop"/>)
///   ImagePositionPatient    = the centre of its first transmitted voxel
///   PatientPosition         = the target position
///
/// All other DICOM tags are copied from the nearest original reference slice
/// (by SlicePosition, i.e. projection onto the slice normal) and then the
/// geometry tags are overwritten.
/// </summary>
public class DicomSeriesWriter
{
    private readonly DicomSeriesLoader.SliceInfo[] _referenceSlices;
    private readonly PatientOrientation _target;
    private readonly IProgress<string> _progress;

    public DicomSeriesWriter(IProgress<string> progress,
                             IReadOnlyList<DicomSeriesLoader.SliceInfo> referenceSlices,
                             PatientOrientation target)
    {
        _referenceSlices = referenceSlices.ToArray();
        _target = target;
        _progress = progress;
    }

    /// <summary>The series UID given to the datasets built by the last <see cref="BuildDatasets"/>.</summary>
    public string? NewSeriesInstanceUid { get; private set; }

    /// <summary>
    /// Converts a resampled ITK volume into a list of DICOM datasets — one per Z slice, numbered
    /// from inferior (instance 1) to superior.
    /// </summary>
    /// <param name="resampledVolume">Identity-direction float32 HU volume from <see cref="SimpleItkResampler.Resample"/>.</param>
    public List<DicomDataset> BuildDatasets(Image resampledVolume, CancellationToken ct = default)
    {
        var results = new List<DicomDataset>();

        VectorDouble spacing = resampledVolume.GetSpacing();
        VectorUInt32 size = resampledVolume.GetSize();
        VectorDouble origin = resampledVolume.GetOrigin();
        VectorDouble dir = resampledVolume.GetDirection();

        if (!DicomWriterHelpers.IsIdentityDirection(dir.ToArray()))
            throw new InvalidOperationException("Internal error: the resampled volume's direction is not identity.");
        if (resampledVolume.GetPixelID() != PixelIDValueEnum.sitkFloat32)
            throw new InvalidOperationException("Internal error: the resampled volume is not float32.");

        int nx = (int)size[0];
        int ny = (int)size[1];
        int nz = (int)size[2];
        double Sx = spacing[0], Sy = spacing[1], Sz = spacing[2];

        bool flipX = PatientOrientations.FlipX(_target), flipY = PatientOrientations.FlipY(_target);
        double[] iop = PatientOrientations.OutputIop(_target);

        _progress.Report($"[Writer] {nz} slices  |  {nx}x{ny} px  |  dz = {Sz:F4} mm");
        _progress.Report($"[Writer] Output position {_target} ({PatientOrientations.Describe(_target)}), " +
                         $"ImageOrientationPatient {string.Join("\\", iop.Select(v => v.ToString("0", System.Globalization.CultureInfo.InvariantCulture)))}");

        var ref0 = _referenceSlices[0].Dataset;

        ushort bitsAlloc = ref0.GetSingleValueOrDefault(DicomTag.BitsAllocated, (ushort)16);
        ushort bitsStore = ref0.GetSingleValueOrDefault(DicomTag.BitsStored, (ushort)16);
        ushort highBit = ref0.GetSingleValueOrDefault(DicomTag.HighBit, (ushort)(bitsStore - 1));
        ushort pixelRepr = ref0.GetSingleValueOrDefault(DicomTag.PixelRepresentation, (ushort)0);
        bool isSigned = pixelRepr == 1;

        // Same defaults as the resampler's decode, so a missing tag round-trips.
        double rescaleSlope = ref0.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0);
        if (rescaleSlope == 0) rescaleSlope = 1.0;
        double rescaleIntercept = ref0.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0);
        _progress.Report($"[Writer] RescaleSlope={rescaleSlope}, RescaleIntercept={rescaleIntercept}, " +
                         $"{(isSigned ? "signed" : "unsigned")} {bitsStore}-bit");

        double outZmin = origin[2];
        double outZmax = origin[2] + (nz - 1) * Sz;
        double inPosMin = _referenceSlices[0].SlicePosition;
        double inPosMax = _referenceSlices[^1].SlicePosition;

        string newSeriesUID = DicomUID.Generate().UID;
        NewSeriesInstanceUid = newSeriesUID;
        int originalSeriesNumber = ref0.GetSingleValueOrDefault(DicomTag.SeriesNumber, 0);
        string newSeriesNumber = (originalSeriesNumber + 1000).ToString();
        _progress.Report($"[Writer] New SeriesInstanceUID: {newSeriesUID}");

        int planePixels = nx * ny;
        var plane = new float[planePixels];
        IntPtr buffer = resampledVolume.GetBufferAsFloat();

        for (int z = 0; z < nz; z++)
        {
            ct.ThrowIfCancellationRequested();

            // 1. Plane → stored values, in the target layout
            Marshal.Copy(IntPtr.Add(buffer, z * planePixels * sizeof(float)), plane, 0, planePixels);
            ushort[] pixelWords = PixelCodec.EncodePlane(plane, nx, ny, flipX, flipY,
                                                         rescaleSlope, rescaleIntercept, isSigned, bitsStore);

            // 2. Position
            double[] ipp = DicomWriterHelpers.OutputIpp(origin.ToArray(), spacing.ToArray(), nx, ny, z, _target);
            double ippZ = ipp[2];

            // 3. Nearest reference slice for the non-geometry tags
            double mappedPosition = (nz == 1)
                ? inPosMin
                : inPosMin + (ippZ - outZmin) / (outZmax - outZmin) * (inPosMax - inPosMin);
            var refDs = DicomWriterHelpers.FindNearestReferenceSlice(mappedPosition, _referenceSlices).Dataset;

            // 4. Build output dataset
            var outDs = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(refDs, outDs, _progress);

            // 5. Geometry tags
            outDs.AddOrUpdate(DicomTag.ImageOrientationPatient, iop);
            outDs.AddOrUpdate(DicomTag.ImagePositionPatient, ipp);
            outDs.AddOrUpdate(DicomTag.SliceLocation, (decimal)ippZ);
            outDs.AddOrUpdate(DicomTag.SliceThickness, (decimal)Sz);
            outDs.AddOrUpdate(DicomTag.SpacingBetweenSlices, (decimal)Sz);
            outDs.AddOrUpdate(DicomTag.PixelSpacing, new decimal[] { (decimal)Sy, (decimal)Sx });
            outDs.AddOrUpdate(DicomTag.Rows, (ushort)ny);
            outDs.AddOrUpdate(DicomTag.Columns, (ushort)nx);
            outDs.AddOrUpdate(DicomTag.PatientPosition, _target.ToString());

            // 6. Series identity
            outDs.AddOrUpdate(DicomTag.SeriesInstanceUID, newSeriesUID);
            outDs.AddOrUpdate(DicomTag.SeriesNumber, newSeriesNumber);
            refDs.TryGetString(DicomTag.SeriesDescription, out string desc);
            outDs.AddOrUpdate(DicomTag.SeriesDescription, DicomWriterHelpers.ResampledDescription(desc));

            // 7. Per-slice UIDs
            outDs.AddOrUpdate(DicomTag.SOPInstanceUID, DicomUID.Generate().UID);
            outDs.AddOrUpdate(DicomTag.InstanceNumber, (z + 1).ToString());
            if (refDs.Contains(DicomTag.SOPClassUID))
                outDs.AddOrUpdate(DicomTag.SOPClassUID, refDs.GetSingleValue<DicomUID>(DicomTag.SOPClassUID));

            // 8. Pixel format
            outDs.AddOrUpdate(DicomTag.SamplesPerPixel, (ushort)1);
            outDs.AddOrUpdate(DicomTag.BitsAllocated, bitsAlloc);
            outDs.AddOrUpdate(DicomTag.BitsStored, bitsStore);
            outDs.AddOrUpdate(DicomTag.HighBit, highBit);
            outDs.AddOrUpdate(DicomTag.PixelRepresentation, pixelRepr);

            // 9. HU calibration
            outDs.AddOrUpdate(DicomTag.RescaleSlope, (decimal)rescaleSlope);
            outDs.AddOrUpdate(DicomTag.RescaleIntercept, (decimal)rescaleIntercept);
            outDs.AddOrUpdate(DicomTag.RescaleType, "HU");

            // 10. Pixel data
            outDs.AddOrUpdate(new DicomOtherWord(DicomTag.PixelData, pixelWords));

            results.Add(outDs);

            if ((z + 1) % 25 == 0 || z == nz - 1)
                _progress.Report($"  [{z + 1}/{nz}]  IPP-Z = {ippZ:F3} mm");
        }

        _progress.Report($"[Writer] Done. {nz} datasets built.");
        return results;
    }
}
