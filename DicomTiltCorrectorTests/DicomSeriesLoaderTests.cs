using FellowOakDicom;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DicomTiltCorrector.Tests
{
    [TestFixture]
    public class DicomSeriesLoaderTests
    {
        // ── Helpers ───────────────────────────────────────────────────────────

        private static readonly double[] HfsIop = { 1, 0, 0, 0, 1, 0 };

        // Shared series UID so all slices in one test belong to the same series
        private static readonly string SharedSeriesUID = DicomUID.Generate().UID;

        private static void WriteDicomSlice(string path, double[] ipp, double[] iop,
                                            string? seriesUid = null)
        {
            var sopInstanceUid = DicomUID.Generate();

            var ds = new DicomDataset();
            ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
            ds.AddOrUpdate(DicomTag.SOPInstanceUID, sopInstanceUid);
            ds.AddOrUpdate(DicomTag.StudyInstanceUID, DicomUID.Generate());
            ds.AddOrUpdate(DicomTag.SeriesInstanceUID, seriesUid ?? SharedSeriesUID); // ← shared
            ds.AddOrUpdate(DicomTag.PatientPosition, "HFS");
            ds.AddOrUpdate(DicomTag.ImagePositionPatient, ipp);
            ds.AddOrUpdate(DicomTag.ImageOrientationPatient, iop);
            ds.AddOrUpdate(DicomTag.Rows, (ushort)2);
            ds.AddOrUpdate(DicomTag.Columns, (ushort)2);
            ds.AddOrUpdate(new DicomOtherWord(DicomTag.PixelData, new ushort[] { 0, 0, 0, 0 }));

            var file = new DicomFile(ds);
            file.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
            file.FileMetaInfo.MediaStorageSOPClassUID = DicomUID.CTImageStorage;
            file.FileMetaInfo.MediaStorageSOPInstanceUID = sopInstanceUid;
            file.Save(path);
        }

        private static string MakeTempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(dir);
            return dir;
        }

        // ── Sort order ────────────────────────────────────────────────────────

        [Test]
        public void Load_AxialSlicesInReverseOrder_ReturnsSortedAscendingBySlicePosition()
        {
            // Write 5 slices with descending Z so the loader must reorder them.
            string dir = MakeTempDir();
            try
            {
                double[] zPositions = { 50, 25, 0, -25, -50 };
                for (int i = 0; i < zPositions.Length; i++)
                    WriteDicomSlice(
                        Path.Combine(dir, $"slice_{i:D2}.dcm"),
                        new double[] { 0, 0, zPositions[i] },
                        HfsIop);

                var slices = new DicomSeriesLoader().Load(dir);

                Assert.AreEqual(5, slices.Count);
                for (int i = 1; i < slices.Count; i++)
                    Assert.Less(slices[i - 1].SlicePosition, slices[i].SlicePosition,
                        $"Slice {i - 1} must have a smaller SlicePosition than slice {i}");
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_AxialSlicesAlreadyOrdered_ReturnsSameOrder()
        {
            string dir = MakeTempDir();
            try
            {
                double[] zPositions = { -20, -10, 0, 10, 20 };
                for (int i = 0; i < zPositions.Length; i++)
                    WriteDicomSlice(
                        Path.Combine(dir, $"s{i}.dcm"),
                        new double[] { 0, 0, zPositions[i] },
                        HfsIop);

                var slices = new DicomSeriesLoader().Load(dir);

                CollectionAssert.AreEqual(
                    zPositions.OrderBy(z => z).ToArray(),
                    slices.Select(s => s.SlicePosition).ToArray(),
                    new DoubleEqualityComparer(1e-9));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // ── Projection key ────────────────────────────────────────────────────

        [Test]
        public void Load_AxialSeries_SlicePositionEqualsIppZ()
        {
            // For a pure axial IOP the slice normal is (0,0,1), so the
            // projection onto it equals IPP[2] exactly.
            string dir = MakeTempDir();
            try
            {
                double[] zValues = { -10.0, 0.0, 10.0 };
                for (int i = 0; i < zValues.Length; i++)
                    WriteDicomSlice(
                        Path.Combine(dir, $"s{i}.dcm"),
                        new double[] { 5.0, -3.0, zValues[i] },
                        HfsIop);

                var slices = new DicomSeriesLoader().Load(dir);

                foreach (var s in slices)
                    Assert.AreEqual(s.ImagePositionPatient[2], s.SlicePosition, 1e-9,
                        "SlicePosition must equal IPP[2] for a pure axial series");
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_TiltedSeries_SlicePositionDiffersFromRawIppZ()
        {
            // A 5° tilted IOP produces a normal that is NOT (0,0,1), so the
            // projection onto it will differ from the raw IPP[2] value.
            string dir = MakeTempDir();
            try
            {
                double tiltRad = 5.0 * Math.PI / 180.0;
                double[] tiltedIop =
                {
                    Math.Cos(tiltRad), 0, Math.Sin(tiltRad),
                    0,                 1, 0
                };

                WriteDicomSlice(
                    Path.Combine(dir, "s0.dcm"),
                    new double[] { 10.0, 0.0, 50.0 },
                    tiltedIop);

                var slices = new DicomSeriesLoader().Load(dir);

                double rawZ = slices[0].ImagePositionPatient[2];
                double projected = slices[0].SlicePosition;

                Assert.That(Math.Abs(rawZ - projected), Is.GreaterThan(1e-6),
                    "For a tilted series the projection must differ from raw IPP[2]");
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_IppIsStoredOnSliceInfo()
        {
            // Verify that ImagePositionPatient is correctly read back from
            // the file and stored on SliceInfo — not just zeroed out.
            string dir = MakeTempDir();
            try
            {
                WriteDicomSlice(
                    Path.Combine(dir, "s0.dcm"),
                    new double[] { 1.5, -2.5, 77.0 },
                    HfsIop);

                var slices = new DicomSeriesLoader().Load(dir);

                Assert.AreEqual(1.5, slices[0].ImagePositionPatient[0], 1e-9);
                Assert.AreEqual(-2.5, slices[0].ImagePositionPatient[1], 1e-9);
                Assert.AreEqual(77.0, slices[0].ImagePositionPatient[2], 1e-9);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // ── Skip logic ────────────────────────────────────────────────────────

        [Test]
        public void Load_FileWithoutPixelData_IsSkipped()
        {
            string dir = MakeTempDir();
            try
            {
                WriteDicomSlice(Path.Combine(dir, "good.dcm"),
                    new double[] { 0, 0, 0 }, HfsIop);

                // DICOM file that has no PixelData tag
                var ds = new DicomDataset();
                ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
                ds.AddOrUpdate(DicomTag.SOPInstanceUID, DicomUID.Generate());
                ds.AddOrUpdate(DicomTag.ImagePositionPatient, new double[] { 0, 0, 5 });
                ds.AddOrUpdate(DicomTag.ImageOrientationPatient, HfsIop);
                var f = new DicomFile(ds);
                f.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
                f.FileMetaInfo.MediaStorageSOPClassUID = DicomUID.CTImageStorage;
                f.FileMetaInfo.MediaStorageSOPInstanceUID = DicomUID.Generate();
                f.Save(Path.Combine(dir, "no_pixels.dcm"));

                var slices = new DicomSeriesLoader().Load(dir);

                Assert.AreEqual(1, slices.Count, "Slice without PixelData must be skipped");
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_FileWithoutImagePositionPatient_IsSkipped()
        {
            string dir = MakeTempDir();
            try
            {
                WriteDicomSlice(Path.Combine(dir, "good.dcm"),
                    new double[] { 0, 0, 0 }, HfsIop);

                // DICOM file missing ImagePositionPatient
                var ds = new DicomDataset();
                ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
                ds.AddOrUpdate(DicomTag.SOPInstanceUID, DicomUID.Generate());
                ds.AddOrUpdate(DicomTag.ImageOrientationPatient, HfsIop);
                ds.AddOrUpdate(new DicomOtherWord(DicomTag.PixelData, new ushort[] { 0 }));
                var f = new DicomFile(ds);
                f.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
                f.FileMetaInfo.MediaStorageSOPClassUID = DicomUID.CTImageStorage;
                f.FileMetaInfo.MediaStorageSOPInstanceUID = DicomUID.Generate();
                f.Save(Path.Combine(dir, "no_ipp.dcm"));

                var slices = new DicomSeriesLoader().Load(dir);

                Assert.AreEqual(1, slices.Count, "Slice without ImagePositionPatient must be skipped");
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_NonDicomFile_IsSkippedSilently()
        {
            string dir = MakeTempDir();
            try
            {
                WriteDicomSlice(Path.Combine(dir, "good.dcm"),
                    new double[] { 0, 0, 0 }, HfsIop);

                File.WriteAllText(Path.Combine(dir, "junk.txt"), "not a dicom file");

                var slices = new DicomSeriesLoader().Load(dir);

                Assert.AreEqual(1, slices.Count, "Non-DICOM file must be skipped silently");
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_MixOfValidAndInvalidFiles_ReturnsOnlyValidSlices()
        {
            string dir = MakeTempDir();
            try
            {
                // 3 good slices
                for (int i = 0; i < 3; i++)
                    WriteDicomSlice(Path.Combine(dir, $"good_{i}.dcm"),
                        new double[] { 0, 0, i * 5.0 }, HfsIop);

                // 1 non-DICOM file
                File.WriteAllText(Path.Combine(dir, "readme.txt"), "ignore me");

                // 1 DICOM without pixel data
                var ds = new DicomDataset();
                ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
                ds.AddOrUpdate(DicomTag.SOPInstanceUID, DicomUID.Generate());
                ds.AddOrUpdate(DicomTag.ImagePositionPatient, new double[] { 0, 0, 99 });
                ds.AddOrUpdate(DicomTag.ImageOrientationPatient, HfsIop);
                var f = new DicomFile(ds);
                f.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
                f.FileMetaInfo.MediaStorageSOPClassUID = DicomUID.CTImageStorage;
                f.FileMetaInfo.MediaStorageSOPInstanceUID = DicomUID.Generate();
                f.Save(Path.Combine(dir, "bad.dcm"));

                var slices = new DicomSeriesLoader().Load(dir);

                Assert.AreEqual(3, slices.Count);
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // ── Exception paths ───────────────────────────────────────────────────

        [Test]
        public void Load_EmptyFolder_ThrowsInvalidOperationException()
        {
            string dir = MakeTempDir();
            try
            {
                Assert.Throws<InvalidOperationException>(
                    () => new DicomSeriesLoader().Load(dir));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Test]
        public void Load_FolderContainingOnlyInvalidFiles_ThrowsInvalidOperationException()
        {
            string dir = MakeTempDir();
            try
            {
                File.WriteAllText(Path.Combine(dir, "a.txt"), "garbage");
                File.WriteAllText(Path.Combine(dir, "b.txt"), "garbage");

                Assert.Throws<InvalidOperationException>(
                    () => new DicomSeriesLoader().Load(dir));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        // ── Helper for CollectionAssert with tolerance ────────────────────────

        private class DoubleEqualityComparer : System.Collections.IComparer
        {
            private readonly double _tol;
            public DoubleEqualityComparer(double tolerance) { _tol = tolerance; }
            public int Compare(object? x, object? y)
            {
                double diff = (double)x! - (double)y!;
                if (Math.Abs(diff) <= _tol) return 0;
                return diff < 0 ? -1 : 1;
            }
        }
    }
}
