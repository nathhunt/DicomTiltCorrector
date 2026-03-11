using System;
using System.Collections.Generic;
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
            // row=(1,0,0), col=(0,1,0)  →  normal = (0,0,1)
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
            // FFS: row=(-1,0,0), col=(0,1,0)  →  normal = (0,0,-1)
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

            double tilt = OrientationHelper.TiltAngleDeg(row, col);

            Assert.AreEqual(5.0, tilt, 0.001);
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
            // 1*4 + 2*5 + 3*6 = 32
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
            ds.AddOrUpdate(DicomTag.ImageOrientationPatient,
                new double[] { 1, 0, 0, 0, 1, 0 });
            ds.AddOrUpdate(DicomTag.ImagePositionPatient,
                new double[] { -250, -250, -100 });
            ds.AddOrUpdate(DicomTag.SliceLocation, (decimal)(-100));
            ds.AddOrUpdate(DicomTag.SliceThickness, (decimal)2.5);
            ds.AddOrUpdate(DicomTag.PixelSpacing,
                new decimal[] { (decimal)0.977, (decimal)0.977 });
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
            int before = 0;
            foreach (var _ in src) before++;

            DicomTagCopier.CopyNonGeometryTags(src, new DicomDataset());

            int after = 0;
            foreach (var _ in src) after++;

            Assert.AreEqual(before, after);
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
    //  Slice position projection and sort logic
    // =========================================================================

    [TestFixture]
    public class SlicePositionSortTests
    {
        private static double Project(double[] ipp, double[] normal)
            => OrientationHelper.Dot(ipp, normal);

        [Test]
        public void SlicesInReverseOrder_ProjectionSortIsAscending()
        {
            double[] zValues = { 100, 75, 50, 25, 0, -25 };
            double[] normal = { 0, 0, 1 };

            var projected = new List<double>();
            foreach (double z in zValues)
                projected.Add(Project(new double[] { 0, 0, z }, normal));

            projected.Sort();

            for (int i = 1; i < projected.Count; i++)
                Assert.LessOrEqual(projected[i - 1], projected[i]);
        }

        [Test]
        public void PureAxialNormal_ProjectionEqualsIPPZ()
        {
            double[] normal = { 0, 0, 1 };
            double[] ipp = { 15.0, -30.0, 77.5 };

            Assert.AreEqual(ipp[2], Project(ipp, normal), 1e-10);
        }

        [Test]
        public void TiltedNormal_ProjectionDiffersFromRawZ()
        {
            double tiltRad = 5.0 * Math.PI / 180.0;
            double[] row = { Math.Cos(tiltRad), 0, Math.Sin(tiltRad) };
            double[] col = { 0, 1, 0 };
            double[] normal = OrientationHelper.SliceNormal(row, col);

            double[] ipp = { 10.0, 0.0, 50.0 };

            Assert.That(Math.Abs(Project(ipp, normal) - ipp[2]), Is.GreaterThan(0.001),
                "For tilted series, projection onto normal must differ from raw IPP[2]");
        }
    }


    // =========================================================================
    //  SliceSpacingCalculator Tests
    //  (exercises the real static class, no in-test reimplementation)
    // =========================================================================

    [TestFixture]
    public class SliceSpacingCalculatorTests
    {
        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// Build a minimal SliceInfo list with the given sorted positions.
        /// No DicomFile is set — these tests target MedianPositionSpacing only.
        /// </summary>
        private static List<DicomSeriesLoader.SliceInfo> MakeSlices(params double[] positions)
        {
            var list = new List<DicomSeriesLoader.SliceInfo>();
            foreach (double p in positions)
                list.Add(new DicomSeriesLoader.SliceInfo { SlicePosition = p });
            return list;
        }

        // ── MedianPositionSpacing ─────────────────────────────────────────────

        [Test]
        public void MedianPositionSpacing_UniformSpacing_ReturnsSpacingValue()
        {
            var slices = MakeSlices(0, 2.5, 5.0, 7.5, 10.0);
            Assert.AreEqual(2.5, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_OneOutlier_IgnoredByMedian()
        {
            // 4 gaps of 2.5 mm and one outlier gap of 10 mm
            var slices = MakeSlices(0, 2.5, 5.0, 7.5, 10.0, 20.0);
            Assert.AreEqual(2.5, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_TwoSlices_ReturnsSingleGap()
        {
            var slices = MakeSlices(-10.0, 5.0);
            Assert.AreEqual(15.0, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_SingleSlice_ReturnsFallback()
        {
            var slices = MakeSlices(42.0);
            Assert.AreEqual(1.0, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_NullList_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                SliceSpacingCalculator.MedianPositionSpacing(null!));
        }

        // ── Compute (guard paths, no real DicomFile needed) ───────────────────

        [Test]
        public void Compute_NullList_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() =>
                SliceSpacingCalculator.Compute(null!));
        }

        [Test]
        public void Compute_EmptyList_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                SliceSpacingCalculator.Compute(new List<DicomSeriesLoader.SliceInfo>()));
        }
    }


    // =========================================================================
    //  VolumeGeometry.ComputeAxisAlignedBoundingBox Tests
    //  (calls the real static method — no in-test reimplementation)
    // =========================================================================

    [TestFixture]
    public class AxisAlignedBoundingBoxTests
    {
        // ── Convenience builders ──────────────────────────────────────────────

        private static double[] Identity() => new double[]
            { 1, 0, 0,
              0, 1, 0,
              0, 0, 1 };

        /// <summary>Rotation around the Y axis by <paramref name="deg"/> degrees.</summary>
        private static double[] TiltAroundY(double deg)
        {
            double r = deg * Math.PI / 180.0;
            double c = Math.Cos(r), s = Math.Sin(r);
            return new double[]
            {
                 c, 0, -s,
                 0, 1,  0,
                 s, 0,  c
            };
        }

        // ── Input validation ──────────────────────────────────────────────────

        [Test]
        public void NullOrigin_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    null!, Identity(),
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    1, 1, 1));
        }

        [Test]
        public void NullDirection_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 }, null!,
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    1, 1, 1));
        }

        [Test]
        public void NullSpacing_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 }, Identity(),
                    null!, new uint[] { 10, 10, 10 },
                    1, 1, 1));
        }

        [Test]
        public void NullSize_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 }, Identity(),
                    new double[] { 1, 1, 1 }, null!,
                    1, 1, 1));
        }

        [Test]
        public void WrongLengthDirection_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 },
                    new double[] { 1, 0, 0, 0, 1, 0 },   // only 6 elements, need 9
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    1, 1, 1));
        }

        [Test]
        public void ZeroOutputSpacingX_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 }, Identity(),
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    outSx: 0, outSy: 1, outSz: 1));
        }

        [Test]
        public void NegativeOutputSpacingZ_ThrowsArgumentOutOfRangeException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                VolumeGeometry.ComputeAxisAlignedBoundingBox(
                    new double[] { 0, 0, 0 }, Identity(),
                    new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                    outSx: 1, outSy: 1, outSz: -2.5));
        }

        // ── Geometry correctness ──────────────────────────────────────────────

        [Test]
        public void IdentityDirection_OriginEqualsSourceOrigin()
        {
            var (origin, _) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { -250, -250, -100 }, Identity(),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                1.0, 1.0, 2.5);

            Assert.AreEqual(-250.0, origin[0], 1e-6);
            Assert.AreEqual(-250.0, origin[1], 1e-6);
            Assert.AreEqual(-100.0, origin[2], 1e-6);
        }

        [Test]
        public void IdentityDirection_SizeMatchesSource()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, Identity(),
                new double[] { 1.0, 1.0, 1.0 }, new uint[] { 100, 100, 50 },
                1.0, 1.0, 1.0);

            Assert.AreEqual(100u, size[0]);
            Assert.AreEqual(100u, size[1]);
            Assert.AreEqual(50u, size[2]);
        }

        [Test]
        public void TiltedDirection_OutputSliceCountGreaterThanSource()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, TiltAroundY(10),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                1.0, 1.0, 2.5);

            Assert.Greater((int)size[2], 80,
                "10° tilt must increase the output slice count");
        }

        [Test]
        public void TiltedDirection_ZExtentGreaterThanUntilted()
        {
            double untiltedZmm = (80 - 1) * 2.5;

            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { -250, -250, 0 }, TiltAroundY(5),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                1.0, 1.0, 2.5);

            double outputZmm = (size[2] - 1) * 2.5;
            Assert.GreaterOrEqual(outputZmm, untiltedZmm);
        }

        [Test]
        public void HalvedOutputSpacing_IncreasesSize()
        {
            var (_, sizeNormal) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, Identity(),
                new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                1.0, 1.0, 1.0);

            var (_, sizeHalf) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, Identity(),
                new double[] { 1, 1, 1 }, new uint[] { 10, 10, 10 },
                0.5, 0.5, 0.5);

            Assert.Greater(sizeHalf[0], sizeNormal[0]);
            Assert.Greater(sizeHalf[1], sizeNormal[1]);
            Assert.Greater(sizeHalf[2], sizeNormal[2]);
        }

        [Test]
        public void SingleVoxelVolume_SizeIsAtLeastOne()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 5, 10, 15 }, Identity(),
                new double[] { 1, 1, 1 }, new uint[] { 1, 1, 1 },
                1.0, 1.0, 1.0);

            Assert.GreaterOrEqual(size[0], 1u);
            Assert.GreaterOrEqual(size[1], 1u);
            Assert.GreaterOrEqual(size[2], 1u);
        }

        [TestCase(3.0)]
        [TestCase(5.0)]
        [TestCase(15.0)]
        public void IncreasingTilt_MonotonicallyIncreasesZSize(double deg)
        {
            var (_, sizeSmall) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, TiltAroundY(deg),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                1.0, 1.0, 2.5);

            var (_, sizeLarge) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, TiltAroundY(deg * 2),
                new double[] { 1.0, 1.0, 2.5 }, new uint[] { 512, 512, 80 },
                1.0, 1.0, 2.5);

            Assert.LessOrEqual(sizeSmall[2], sizeLarge[2],
                $"Z size at {deg * 2}° should be >= Z size at {deg}°");
        }

        [Test]
        public void IdentityDirection_OriginHasThreeElements()
        {
            var (origin, _) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 1, 2, 3 }, Identity(),
                new double[] { 1, 1, 1 }, new uint[] { 5, 5, 5 },
                1.0, 1.0, 1.0);

            Assert.AreEqual(3, origin.Length);
        }

        [Test]
        public void IdentityDirection_GridSizeHasThreeElements()
        {
            var (_, size) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, Identity(),
                new double[] { 1, 1, 1 }, new uint[] { 5, 5, 5 },
                1.0, 1.0, 1.0);

            Assert.AreEqual(3, size.Length);
        }

        /// <summary>
        /// For a pure-axial volume the X/Y AABB extents must be unchanged regardless
        /// of where the origin sits in LPS space.
        /// </summary>
        [Test]
        public void IdentityDirection_XYExtentIsIndependentOfOrigin()
        {
            uint nx = 64, ny = 32;
            double sx = 0.5, sy = 0.75;

            var (_, sizeA) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 0, 0, 0 }, Identity(),
                new double[] { sx, sy, 1 }, new uint[] { nx, ny, 10 },
                sx, sy, 1.0);

            var (_, sizeB) = VolumeGeometry.ComputeAxisAlignedBoundingBox(
                new double[] { 500, -300, 100 }, Identity(),
                new double[] { sx, sy, 1 }, new uint[] { nx, ny, 10 },
                sx, sy, 1.0);

            Assert.AreEqual(sizeA[0], sizeB[0], "X grid size must be origin-independent");
            Assert.AreEqual(sizeA[1], sizeB[1], "Y grid size must be origin-independent");
        }
    }
}