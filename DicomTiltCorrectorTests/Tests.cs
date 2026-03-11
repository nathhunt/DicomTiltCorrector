using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FellowOakDicom;
using NUnit.Framework;

namespace DicomTiltCorrector.Tests
{
    // =========================================================================
    //  OrientationHelper Tests
    // =========================================================================

    [TestFixture]
    public class OrientationHelperTests
    {
        // ── ParseIOP ──────────────────────────────────────────────────────────

        [Test]
        public void ParseIOP_StandardHFS_ReturnsTwoUnitVectors()
        {
            var (row, col) = OrientationHelper.ParseIOP("1\\0\\0\\0\\1\\0");

            Assert.AreEqual(new double[] { 1, 0, 0 }, row);
            Assert.AreEqual(new double[] { 0, 1, 0 }, col);
        }

        [Test]
        public void ParseIOP_WrongElementCount_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() =>
                OrientationHelper.ParseIOP("1\\0\\0\\0\\1"));   // only 5 values
        }

        [Test]
        public void ParseIOP_NonNumericValue_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() =>
                OrientationHelper.ParseIOP("1\\0\\0\\0\\1\\X"));
        }

        // ── SliceNormal ───────────────────────────────────────────────────────

        [Test]
        public void SliceNormal_HFS_ReturnsPositiveZAxis()
        {
            double[] row = { 1, 0, 0 };
            double[] col = { 0, 1, 0 };
            var n = OrientationHelper.SliceNormal(row, col);

            Assert.AreEqual(0.0, n[0], 1e-10);
            Assert.AreEqual(0.0, n[1], 1e-10);
            Assert.AreEqual(1.0, n[2], 1e-10);
        }

        [Test]
        public void SliceNormal_FFS_ReturnsNegativeZAxis()
        {
            double[] row = { -1, 0, 0 };
            double[] col = { 0, 1, 0 };
            var n = OrientationHelper.SliceNormal(row, col);

            Assert.AreEqual(0.0, n[0], 1e-10);
            Assert.AreEqual(0.0, n[1], 1e-10);
            Assert.AreEqual(-1.0, n[2], 1e-10);
        }

        [Test]
        public void SliceNormal_IsUnitLength()
        {
            double tiltRad = 5.0 * Math.PI / 180.0;
            double[] row = { Math.Cos(tiltRad), 0, -Math.Sin(tiltRad) };
            double[] col = { 0, 1, 0 };

            var n = OrientationHelper.SliceNormal(row, col);
            double len = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);

            Assert.AreEqual(1.0, len, 1e-10);
        }

        [Test]
        public void SliceNormal_ZeroVector_Throws()
        {
            double[] row = { 0, 0, 0 };
            double[] col = { 1, 0, 0 };

            Assert.Throws<InvalidOperationException>(() =>
                OrientationHelper.SliceNormal(row, col));
        }

        // ── TiltAngleDeg ──────────────────────────────────────────────────────

        [Test]
        public void TiltAngleDeg_PureAxial_ReturnsZero()
        {
            double[] row = { 1, 0, 0 };
            double[] col = { 0, 1, 0 };

            Assert.AreEqual(0.0, OrientationHelper.TiltAngleDeg(row, col), 1e-8);
        }

        [Test]
        public void TiltAngleDeg_FiveDegreeTilt_ReturnsApproximatelyFive()
        {
            double tiltRad = 5.0 * Math.PI / 180.0;
            double[] row = { Math.Cos(tiltRad), 0, Math.Sin(tiltRad) };
            double[] col = { 0, 1, 0 };

            Assert.AreEqual(5.0, OrientationHelper.TiltAngleDeg(row, col), 0.001);
        }

        [Test]
        public void TiltAngleDeg_NegativeTilt_ReturnsPositiveAngle()
        {
            double tiltRad = 7.0 * Math.PI / 180.0;
            double[] rowPos = { Math.Cos(tiltRad), 0, Math.Sin(tiltRad) };
            double[] rowNeg = { Math.Cos(tiltRad), 0, -Math.Sin(tiltRad) };
            double[] col = { 0, 1, 0 };

            double pos = OrientationHelper.TiltAngleDeg(rowPos, col);
            double neg = OrientationHelper.TiltAngleDeg(rowNeg, col);

            Assert.AreEqual(pos, neg, 1e-8);
        }

        [TestCase(0.0)]
        [TestCase(3.0)]
        [TestCase(10.0)]
        [TestCase(20.0)]
        public void TiltAngleDeg_VariousAngles_RoundTrip(double expectedDeg)
        {
            double rad = expectedDeg * Math.PI / 180.0;
            double[] row = { Math.Cos(rad), 0, Math.Sin(rad) };
            double[] col = { 0, 1, 0 };

            double actual = OrientationHelper.TiltAngleDeg(row, col);

            Assert.AreEqual(expectedDeg, actual, 0.001,
                $"Expected {expectedDeg}° but got {actual}°");
        }

        // ── HeadFirstSign ─────────────────────────────────────────────────────

        [Test]
        public void HeadFirstSign_HFS_ReturnsPositiveOne()
        {
            double[] row = { 1, 0, 0 };
            double[] col = { 0, 1, 0 };

            Assert.AreEqual(1, OrientationHelper.HeadFirstSign(row, col));
        }

        [Test]
        public void HeadFirstSign_FFS_ReturnsNegativeOne()
        {
            double[] row = { -1, 0, 0 };
            double[] col = { 0, 1, 0 };

            Assert.AreEqual(-1, OrientationHelper.HeadFirstSign(row, col));
        }

        // ── Dot ───────────────────────────────────────────────────────────────

        [Test]
        public void Dot_OrthogonalVectors_ReturnsZero()
        {
            double[] a = { 1, 0, 0 };
            double[] b = { 0, 1, 0 };

            Assert.AreEqual(0.0, OrientationHelper.Dot(a, b), 1e-15);
        }

        [Test]
        public void Dot_ParallelUnitVectors_ReturnsOne()
        {
            double[] a = { 1, 0, 0 };

            Assert.AreEqual(1.0, OrientationHelper.Dot(a, a), 1e-15);
        }

        [Test]
        public void Dot_ArbitraryVectors_MatchesManualCalc()
        {
            double[] a = { 1, 2, 3 };
            double[] b = { 4, 5, 6 };

            Assert.AreEqual(32.0, OrientationHelper.Dot(a, b), 1e-10);
        }

        // ── Integration: ParseIOP → TiltAngleDeg ─────────────────────────────

        [Test]
        public void ParseThenTilt_StandardIOP_IsZero()
        {
            var (row, col) = OrientationHelper.ParseIOP("1\\0\\0\\0\\1\\0");

            Assert.AreEqual(0.0, OrientationHelper.TiltAngleDeg(row, col), 1e-8);
        }
    }


    // =========================================================================
    //  DicomTagCopier Tests
    // =========================================================================

    [TestFixture]
    public class DicomTagCopierTests
    {
        private static DicomDataset MakeReferenceDataset()
        {
            var ds = new DicomDataset();

            // Tags that SHOULD be copied
            ds.AddOrUpdate(DicomTag.PatientID, "PAT001");
            ds.AddOrUpdate(DicomTag.StudyInstanceUID, "1.2.3.4.5");
            ds.AddOrUpdate(DicomTag.SeriesInstanceUID, "1.2.3.4.5.6");
            ds.AddOrUpdate(DicomTag.Modality, "CT");
            ds.AddOrUpdate(DicomTag.RescaleSlope, "1.0");
            ds.AddOrUpdate(DicomTag.RescaleIntercept, "-1024.0");

            // Geometry tags — must NOT be copied
            ds.AddOrUpdate(DicomTag.ImageOrientationPatient, new double[] { 1, 0, 0, 0, 1, 0 });
            ds.AddOrUpdate(DicomTag.ImagePositionPatient, new double[] { -250, -250, -100 });
            ds.AddOrUpdate(DicomTag.SliceLocation, (decimal)(-100));
            ds.AddOrUpdate(DicomTag.SliceThickness, (decimal)2.5);
            ds.AddOrUpdate(DicomTag.PixelSpacing, new decimal[] { (decimal)0.977, (decimal)0.977 });
            ds.AddOrUpdate(DicomTag.Rows, (ushort)512);
            ds.AddOrUpdate(DicomTag.Columns, (ushort)512);

            // Per-slice regenerated tags — must NOT be copied
            ds.AddOrUpdate(DicomTag.SOPInstanceUID, "1.2.3.4.5.6.7.8.9");
            ds.AddOrUpdate(DicomTag.InstanceNumber, "42");

            return ds;
        }

        [Test]
        public void CopyNonGeometryTags_CopiesPatientID()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsTrue(dst.Contains(DicomTag.PatientID));
            Assert.AreEqual("PAT001", dst.GetString(DicomTag.PatientID));
        }

        [Test]
        public void CopyNonGeometryTags_CopiesModality()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsTrue(dst.Contains(DicomTag.Modality));
            Assert.AreEqual("CT", dst.GetString(DicomTag.Modality));
        }

        [Test]
        public void CopyNonGeometryTags_CopiesRescaleTags()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsTrue(dst.Contains(DicomTag.RescaleSlope), "RescaleSlope missing");
            Assert.IsTrue(dst.Contains(DicomTag.RescaleIntercept), "RescaleIntercept missing");
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesImageOrientationPatient()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.ImageOrientationPatient));
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesImagePositionPatient()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.ImagePositionPatient));
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesSliceLocation()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.SliceLocation));
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesSliceThickness()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.SliceThickness));
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesPixelSpacing()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.PixelSpacing));
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesRowsAndColumns()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.Rows), "Rows should be excluded");
            Assert.IsFalse(dst.Contains(DicomTag.Columns), "Columns should be excluded");
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesSOPInstanceUID()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.SOPInstanceUID));
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesInstanceNumber()
        {
            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(MakeReferenceDataset(), dst);

            Assert.IsFalse(dst.Contains(DicomTag.InstanceNumber));
        }

        [Test]
        public void CopyNonGeometryTags_EmptySource_DoesNotThrow()
        {
            var dst = new DicomDataset();
            Assert.DoesNotThrow(() =>
                DicomTagCopier.CopyNonGeometryTags(new DicomDataset(), dst));
        }

        [Test]
        public void CopyNonGeometryTags_DoesNotModifySource()
        {
            var src = MakeReferenceDataset();
            int before = src.Count();

            DicomTagCopier.CopyNonGeometryTags(src, new DicomDataset());

            Assert.AreEqual(before, src.Count());
        }

        [Test]
        public void CopyNonGeometryTags_ExcludesPixelData()
        {
            var src = MakeReferenceDataset();
            src.AddOrUpdate(new DicomOtherWord(DicomTag.PixelData, new ushort[512 * 512]));

            var dst = new DicomDataset();
            DicomTagCopier.CopyNonGeometryTags(src, dst);

            Assert.IsFalse(dst.Contains(DicomTag.PixelData));
        }
    }


    // =========================================================================
    //  DicomSeriesLoader Tests
    //
    //  Tests the real Load() method by writing minimal but valid DICOM files
    //  to a temp folder. Covers sort order, projection key assignment, all
    //  skip-and-continue branches, and both throw-on-empty paths.
    // =========================================================================

    [TestFixture]
    public class DicomSeriesLoaderTests
    {
        // ── Helpers ───────────────────────────────────────────────────────────

        private static readonly double[] HfsIop = { 1, 0, 0, 0, 1, 0 };

        /// <summary>
        /// Write a minimal valid DICOM file that the loader will accept:
        /// has PixelData, ImagePositionPatient, and ImageOrientationPatient.
        /// </summary>
        private static void WriteDicomSlice(string path, double[] ipp, double[] iop)
        {
            var sopInstanceUid = DicomUID.Generate();

            var ds = new DicomDataset();
            ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
            ds.AddOrUpdate(DicomTag.SOPInstanceUID, sopInstanceUid);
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


    // =========================================================================
    //  SliceSpacingCalculator Tests
    //
    //  Tests the real Compute() and MedianPositionSpacing() methods directly
    //  using in-memory SliceInfo objects — no file system required.
    // =========================================================================

    [TestFixture]
    public class SliceSpacingCalculatorTests
    {
        // ── Helper ────────────────────────────────────────────────────────────

        /// <summary>
        /// Build an in-memory SliceInfo at a given position, optionally with a
        /// SliceThickness tag in the dataset.
        /// </summary>
        private static DicomSeriesLoader.SliceInfo MakeSlice(
            double position,
            double? sliceThicknessMm = null)
        {
            var ds = new DicomDataset();
            ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
            ds.AddOrUpdate(DicomTag.SOPInstanceUID, DicomUID.Generate());
            ds.AddOrUpdate(DicomTag.ImagePositionPatient, new double[] { 0, 0, position });

            if (sliceThicknessMm.HasValue)
                ds.AddOrUpdate(DicomTag.SliceThickness, (decimal)sliceThicknessMm.Value);

            var file = new DicomFile(ds);
            file.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
            file.FileMetaInfo.MediaStorageSOPClassUID = DicomUID.CTImageStorage;
            file.FileMetaInfo.MediaStorageSOPInstanceUID = DicomUID.Generate();

            return new DicomSeriesLoader.SliceInfo
            {
                FilePath = "",
                DicomFile = file,
                SlicePosition = position,
                ImagePositionPatient = new double[] { 0, 0, position }
            };
        }

        // ── Compute: SliceThickness tag path ──────────────────────────────────

        [Test]
        public void Compute_SliceThicknessTagPresent_ReturnsTagValue()
        {
            var slices = new[]
            {
                MakeSlice(0.0,  sliceThicknessMm: 3.0),
                MakeSlice(3.0,  sliceThicknessMm: 3.0),
                MakeSlice(6.0,  sliceThicknessMm: 3.0),
            };

            Assert.AreEqual(3.0, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_SliceThicknessIsZero_FallsBackToMeasuredMedian()
        {
            // Zero SliceThickness must not be used; fall back to measured 2.5 mm gap.
            var slices = new[]
            {
                MakeSlice(0.0,  sliceThicknessMm: 0.0),
                MakeSlice(2.5,  sliceThicknessMm: 0.0),
                MakeSlice(5.0,  sliceThicknessMm: 0.0),
            };

            Assert.AreEqual(2.5, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_NoSliceThicknessTag_FallsBackToMeasuredMedian()
        {
            var slices = new[]
            {
                MakeSlice(0.0),
                MakeSlice(5.0),
                MakeSlice(10.0),
            };

            Assert.AreEqual(5.0, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_TagValuePreferredOverMeasuredSpacing_WhenTheyDiffer()
        {
            // Tag says 2.5 mm; actual gaps are 5 mm. Tag must win.
            var slices = new[]
            {
                MakeSlice(0.0,  sliceThicknessMm: 2.5),
                MakeSlice(5.0,  sliceThicknessMm: 2.5),
                MakeSlice(10.0, sliceThicknessMm: 2.5),
            };

            Assert.AreEqual(2.5, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_SingleSliceWithThicknessTag_ReturnsTagValue()
        {
            var slices = new[] { MakeSlice(0.0, sliceThicknessMm: 1.25) };

            Assert.AreEqual(1.25, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_SingleSliceNoTag_ReturnsFallbackOne()
        {
            // One slice, no tag → no gaps to measure → 1.0 mm fallback.
            var slices = new[] { MakeSlice(0.0) };

            Assert.AreEqual(1.0, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        // ── Compute: guard clauses ────────────────────────────────────────────

        [Test]
        public void Compute_NullList_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(
                () => SliceSpacingCalculator.Compute(null!));
        }

        [Test]
        public void Compute_EmptyList_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(
                () => SliceSpacingCalculator.Compute(
                    new List<DicomSeriesLoader.SliceInfo>()));
        }

        // ── MedianPositionSpacing ─────────────────────────────────────────────

        [Test]
        public void MedianPositionSpacing_UniformSpacing_ReturnsSpacingValue()
        {
            var slices = new[] { 0.0, 2.5, 5.0, 7.5, 10.0 }
                .Select(z => MakeSlice(z)).ToList();

            Assert.AreEqual(2.5,
                SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_OneOutlierGap_IgnoredByMedian()
        {
            // 4 gaps of 2.5 mm + 1 outlier gap of 10 mm → median is still 2.5
            var slices = new[] { 0.0, 2.5, 5.0, 7.5, 10.0, 20.0 }
                .Select(z => MakeSlice(z)).ToList();

            Assert.AreEqual(2.5,
                SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_TwoSlices_ReturnsSingleGap()
        {
            var slices = new[] { MakeSlice(-10.0), MakeSlice(5.0) };

            Assert.AreEqual(15.0,
                SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_SingleSlice_ReturnsFallbackOne()
        {
            var slices = new[] { MakeSlice(0.0) };

            Assert.AreEqual(1.0,
                SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_NullList_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(
                () => SliceSpacingCalculator.MedianPositionSpacing(null!));
        }
    }


    // =========================================================================
    //  VolumeGeometry.ComputeAxisAlignedBoundingBox Tests
    //
    //  Tests the real static method directly — no ITK or DICOM needed.
    // =========================================================================

    [TestFixture]
    public class VolumeGeometryTests
    {
        // ── Helpers ───────────────────────────────────────────────────────────

        private static double[] IdentityDir() =>
            new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };

        /// <summary>Row-major 3×3 rotation around Y axis by <paramref name="deg"/>.</summary>
        private static double[] TiltAroundY(double deg)
        {
            double r = deg * Math.PI / 180.0;
            double c = Math.Cos(r), s = Math.Sin(r);
            // [ c  0 -s ]
            // [ 0  1  0 ]
            // [ s  0  c ]
            return new double[] { c, 0, -s, 0, 1, 0, s, 0, c };
        }

        // ── Identity direction ────────────────────────────────────────────────

        [Test]
        public void IdentityDirection_OriginEqualsSourceOrigin()
        {
            var (origin, _) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                origin: new double[] { -250, -250, -100 },
                direction: IdentityDir(),
                spacing: new double[] { 1.0, 1.0, 2.5 },
                size: new uint[] { 512, 512, 80 },
                outSx: 1.0, outSy: 1.0, outSz: 2.5);

            Assert.AreEqual(-250.0, origin[0], 1e-6);
            Assert.AreEqual(-250.0, origin[1], 1e-6);
            Assert.AreEqual(-100.0, origin[2], 1e-6);
        }

        [Test]
        public void IdentityDirection_SizeMatchesSource()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                origin: new double[] { 0, 0, 0 },
                direction: IdentityDir(),
                spacing: new double[] { 1.0, 1.0, 1.0 },
                size: new uint[] { 100, 100, 50 },
                outSx: 1.0, outSy: 1.0, outSz: 1.0);

            Assert.AreEqual(100u, size[0]);
            Assert.AreEqual(100u, size[1]);
            Assert.AreEqual(50u, size[2]);
        }

        // ── Tilted direction ──────────────────────────────────────────────────

        [Test]
        public void TiltedDirection_OutputSliceCountGreaterThanSource()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                origin: new double[] { 0, 0, 0 },
                direction: TiltAroundY(10),
                spacing: new double[] { 1.0, 1.0, 2.5 },
                size: new uint[] { 512, 512, 80 },
                outSx: 1.0, outSy: 1.0, outSz: 2.5);

            Assert.Greater((int)size[2], 80,
                "10° tilt must expand the output slice count beyond the source count");
        }

        [Test]
        public void TiltedDirection_ZExtentAtLeastAsLargeAsUntilted()
        {
            double untiltedZmm = (80 - 1) * 2.5;

            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                origin: new double[] { -250, -250, 0 },
                direction: TiltAroundY(5),
                spacing: new double[] { 1.0, 1.0, 2.5 },
                size: new uint[] { 512, 512, 80 },
                outSx: 1.0, outSy: 1.0, outSz: 2.5);

            double outputZmm = (size[2] - 1) * 2.5;
            Assert.GreaterOrEqual(outputZmm, untiltedZmm);
        }

        [TestCase(3.0)]
        [TestCase(5.0)]
        [TestCase(15.0)]
        public void IncreasingTilt_MonotonicallyIncreasesZSize(double deg)
        {
            var (_, sizeSmall) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, TiltAroundY(deg),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                outSx: 1.0, outSy: 1.0, outSz: 2.5);

            var (_, sizeLarge) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, TiltAroundY(deg * 2),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                outSx: 1.0, outSy: 1.0, outSz: 2.5);

            Assert.LessOrEqual(sizeSmall[2], sizeLarge[2],
                $"Z size at {deg * 2}° should be >= Z size at {deg}°");
        }

        // ── Output spacing effect ─────────────────────────────────────────────

        [Test]
        public void HalvedOutputSpacing_DoublesGridSize()
        {
            var (_, sizeNormal) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, IdentityDir(),
                new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                outSx: 1.0, outSy: 1.0, outSz: 1.0);

            var (_, sizeHalf) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, IdentityDir(),
                new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                outSx: 0.5, outSy: 0.5, outSz: 0.5);

            Assert.Greater(sizeHalf[0], sizeNormal[0]);
            Assert.Greater(sizeHalf[1], sizeNormal[1]);
            Assert.Greater(sizeHalf[2], sizeNormal[2]);
        }

        // ── Edge cases ────────────────────────────────────────────────────────

        [Test]
        public void SingleVoxelVolume_AllDimensionsAreAtLeastOne()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 5, 10, 15 }, IdentityDir(),
                new double[] { 1, 1, 1 }, new uint[] { 1, 1, 1 },
                outSx: 1.0, outSy: 1.0, outSz: 1.0);

            Assert.GreaterOrEqual(size[0], 1u);
            Assert.GreaterOrEqual(size[1], 1u);
            Assert.GreaterOrEqual(size[2], 1u);
        }

        // ── Guard clauses ─────────────────────────────────────────────────────

        [Test]
        public void NullOrigin_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    null!, IdentityDir(),
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    1, 1, 1));
        }

        [Test]
        public void WrongLengthDirection_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 },
                    new double[] { 1, 0, 0, 0, 1, 0 },   // only 6 elements, not 9
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    1, 1, 1));
        }

        [Test]
        public void ZeroOutputSpacing_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 }, IdentityDir(),
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    outSx: 0, outSy: 1, outSz: 1));
        }
    }
}