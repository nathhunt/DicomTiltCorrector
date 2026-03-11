using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FellowOakDicom;
using itk.simple;

namespace DicomTiltCorrector
{
    /// <summary>
    /// Writes the resampled SimpleITK volume back out as individual DICOM slice
    /// files, one file per Z index.
    ///
    /// Because the resampled volume has an identity direction matrix, every output
    /// slice has:
    ///   ImageOrientationPatient = 1\0\0\0\1\0   (HFS standard axial)
    ///   ImagePositionPatient    = (originX, originY, originZ + z * Sz)
    ///
    /// All other DICOM tags are copied from the nearest original reference slice
    /// (by Z position) and then the geometry tags are overwritten.
    /// </summary>
    public class DicomSeriesWriter
    {
        private readonly DicomSeriesLoader.SliceInfo[] _referenceSlices;

        public DicomSeriesWriter(List<DicomSeriesLoader.SliceInfo> referenceSlices)
        {
            _referenceSlices = referenceSlices.ToArray();
        }

        /// <summary>
        /// Write the resampled volume as individual DICOM slices.
        /// </summary>
        public void Write(Image resampledVolume, string outputFolder)
        {
            Directory.CreateDirectory(outputFolder);

            // ── Output grid parameters from the identity-direction resampled volume ──
            VectorDouble spacing = resampledVolume.GetSpacing();
            VectorUInt32 size = resampledVolume.GetSize();
            VectorDouble origin = resampledVolume.GetOrigin();
            VectorDouble dir = resampledVolume.GetDirection();

            int nx = (int)size[0];
            int ny = (int)size[1];
            int nz = (int)size[2];

            double Sx = spacing[0];   // col spacing  (LPS-X step per pixel)
            double Sy = spacing[1];   // row spacing  (LPS-Y step per pixel)
            double Sz = spacing[2];   // slice spacing (LPS-Z step per slice)

            DicomWriterHelpers.VerifyIdentityDirection(dir);

            Console.WriteLine($"[Writer] {nz} slices  |  {nx}x{ny} px  |  dz = {Sz:F4} mm");

            // ── Pixel format – read from the first reference slice ────────────────
            var ref0 = _referenceSlices[0].DicomFile.Dataset;

            ushort bitsAlloc = ref0.GetSingleValueOrDefault(DicomTag.BitsAllocated, (ushort)16);
            ushort bitsStore = ref0.GetSingleValueOrDefault(DicomTag.BitsStored, (ushort)16);
            ushort highBit = ref0.GetSingleValueOrDefault(DicomTag.HighBit, (ushort)15);
            ushort pixelRepr = ref0.GetSingleValueOrDefault(DicomTag.PixelRepresentation, (ushort)1); // 1=signed

            double rescaleSlope = ref0.GetSingleValueOrDefault(DicomTag.RescaleSlope, 1.0);
            double rescaleIntercept = ref0.GetSingleValueOrDefault(DicomTag.RescaleIntercept, 0.0);

            bool isSigned = (pixelRepr == 1);

            // Cast the float resampled volume to the correct 16-bit integer type
            PixelIDValueEnum targetPixelType = isSigned
                ? PixelIDValueEnum.sitkInt16
                : PixelIDValueEnum.sitkUInt16;

            Image castVolume = SimpleITK.Cast(resampledVolume, targetPixelType);

            // DICOM PixelSpacing = [rowSpacing, colSpacing]
            //   rowSpacing = distance between row centres = Y step = Sy
            //   colSpacing = distance between col centres = X step = Sx
            double[] pixelSpacing = new double[] { Sy, Sx };

            int bytesPerPixel = 2;
            int sliceByteCount = nx * ny * bytesPerPixel;

            // ── Write one DICOM file per Z slice ─────────────────────────────────
            for (int z = 0; z < nz; z++)
            {
                // 1. Extract 2-D plane at index z from the 3-D cast volume
                Image plane = SimpleITK.Extract(
                    castVolume,
                    new VectorUInt32(new uint[] { (uint)nx, (uint)ny, 0 }),
                    new VectorInt32(new int[] { 0, 0, z }));

                // 2. Copy the pixel buffer via Marshal (ITK's GetBufferAs* returns IntPtr)
                byte[] pixelBytes = DicomWriterHelpers.CopyPixelBuffer(plane, sliceByteCount, isSigned);
                plane.Dispose();

                // 3. Compute ImagePositionPatient for this slice.
                //    With identity direction the grid is LPS-aligned:
                //      IPP(z) = (originX, originY, originZ + z*Sz)
                double ippX = origin[0];
                double ippY = origin[1];
                double ippZ = origin[2] + z * Sz;
                double[] ipp = new double[] { ippX, ippY, ippZ };

                // 4. Find the nearest original slice for non-geometry tag copying
                var refSlice = DicomWriterHelpers.FindNearestReferenceSlice(ippZ, _referenceSlices);
                var refDs = refSlice.DicomFile.Dataset;

                // 5. Build the output dataset
                var outDs = new DicomDataset();

                // Copy all non-geometry tags from the nearest reference slice
                DicomTagCopier.CopyNonGeometryTags(refDs, outDs);

                // 6. Write ALL geometry tags explicitly with corrected values
                //    IOP = HFS identity axial:
                //      row cosine = (1, 0, 0)  – rows run Left→Right
                //      col cosine = (0, 1, 0)  – cols run Anterior→Posterior
                outDs.AddOrUpdate(DicomTag.ImageOrientationPatient,
                    new double[] { 1.0, 0.0, 0.0, 0.0, 1.0, 0.0 });

                outDs.AddOrUpdate(DicomTag.ImagePositionPatient, ipp);

                // SliceLocation = Z component of IPP for axial HFS
                outDs.AddOrUpdate(DicomTag.SliceLocation, (decimal)ippZ);

                outDs.AddOrUpdate(DicomTag.SliceThickness, (decimal)Sz);

                outDs.AddOrUpdate(DicomTag.PixelSpacing,
                    new decimal[] { (decimal)pixelSpacing[0], (decimal)pixelSpacing[1] });

                outDs.AddOrUpdate(DicomTag.Rows, (ushort)ny);
                outDs.AddOrUpdate(DicomTag.Columns, (ushort)nx);

                // New unique SOP Instance UID per slice
                string newUID = DicomUID.Generate().UID;
                outDs.AddOrUpdate(DicomTag.SOPInstanceUID, newUID);
                outDs.AddOrUpdate(DicomTag.InstanceNumber, (z + 1).ToString());

                // 7. Pixel format tags
                outDs.AddOrUpdate(DicomTag.BitsAllocated, bitsAlloc);
                outDs.AddOrUpdate(DicomTag.BitsStored, bitsStore);
                outDs.AddOrUpdate(DicomTag.HighBit, highBit);
                outDs.AddOrUpdate(DicomTag.PixelRepresentation, pixelRepr);
                outDs.AddOrUpdate(DicomTag.SamplesPerPixel, (ushort)1);

                // 8. Preserve HU calibration
                outDs.AddOrUpdate(DicomTag.RescaleSlope, rescaleSlope.ToString("F6"));
                outDs.AddOrUpdate(DicomTag.RescaleIntercept, rescaleIntercept.ToString("F6"));

                // 9. Pixel data — DicomOtherWord requires ushort[], reinterpret the byte buffer
                ushort[] pixelWords = new ushort[pixelBytes.Length / 2];
                Buffer.BlockCopy(pixelBytes, 0, pixelWords, 0, pixelBytes.Length);
                outDs.AddOrUpdate(new DicomOtherWord(DicomTag.PixelData, pixelWords));

                // 10. File meta information
                var outFile = new DicomFile(outDs);
                outFile.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
                outFile.FileMetaInfo.MediaStorageSOPInstanceUID =
                    new DicomUID(newUID, "SOP Instance", DicomUidType.SOPInstance);

                if (refDs.Contains(DicomTag.SOPClassUID))
                {
                    var sopClass = refDs.GetSingleValue<DicomUID>(DicomTag.SOPClassUID);
                    outFile.FileMetaInfo.MediaStorageSOPClassUID = sopClass;
                    outDs.AddOrUpdate(DicomTag.SOPClassUID, sopClass);
                }

                // 11. Save
                string outPath = Path.Combine(outputFolder, $"slice_{z + 1:D4}.dcm");
                outFile.Save(outPath);

                if ((z + 1) % 25 == 0 || z == nz - 1)
                    Console.WriteLine($"  [{z + 1}/{nz}]  IPP-Z = {ippZ:F3} mm  ->  {Path.GetFileName(outPath)}");
            }

            castVolume.Dispose();
            Console.WriteLine($"[Writer] Done. {nz} slices written to: {outputFolder}");
        }
    }
}