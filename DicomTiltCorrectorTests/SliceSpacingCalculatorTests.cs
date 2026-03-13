using FellowOakDicom;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;

namespace DicomTiltCorrector.Tests
{
    // ─────────────────────────────────────────────────────────────
    // Shared helpers
    // ─────────────────────────────────────────────────────────────

    internal static class SliceSpacingCalculatorTestHelpers
    {
        /// <summary>
        /// Build an in-memory SliceInfo at a given position, optionally with a
        /// SliceThickness tag in the dataset.
        /// </summary>
        public static DicomSeriesLoader.SliceInfo MakeSlice(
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
    }

    // ─────────────────────────────────────────────────────────────
    // Compute
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class SliceSpacingCalculatorComputeTests
    {
        private static DicomSeriesLoader.SliceInfo S(double z, double? t = null)
            => SliceSpacingCalculatorTestHelpers.MakeSlice(z, t);

        [Test]
        public void Compute_SliceThicknessTagPresent_ReturnsTagValue()
        {
            var slices = new[] { S(0.0, 3.0), S(3.0, 3.0), S(6.0, 3.0) };
            Assert.AreEqual(3.0, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_SliceThicknessIsZero_FallsBackToMeasuredMedian()
        {
            var slices = new[] { S(0.0, 0.0), S(2.5, 0.0), S(5.0, 0.0) };
            Assert.AreEqual(2.5, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_NoSliceThicknessTag_FallsBackToMeasuredMedian()
        {
            var slices = new[] { S(0.0), S(5.0), S(10.0) };
            Assert.AreEqual(5.0, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_TagValuePreferredOverMeasuredSpacing_WhenTheyDiffer()
        {
            // Tag says 2.5 mm; actual gaps are 5 mm. Tag must win.
            var slices = new[] { S(0.0, 2.5), S(5.0, 2.5), S(10.0, 2.5) };
            Assert.AreEqual(2.5, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_SingleSliceWithThicknessTag_ReturnsTagValue()
        {
            var slices = new[] { S(0.0, 1.25) };
            Assert.AreEqual(1.25, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

        [Test]
        public void Compute_SingleSliceNoTag_ReturnsFallbackOne()
        {
            var slices = new[] { S(0.0) };
            Assert.AreEqual(1.0, SliceSpacingCalculator.Compute(slices), 1e-10);
        }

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
                () => SliceSpacingCalculator.Compute(new List<DicomSeriesLoader.SliceInfo>()));
        }
    }

    // ─────────────────────────────────────────────────────────────
    // MedianPositionSpacing
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class MedianPositionSpacingTests
    {
        private static DicomSeriesLoader.SliceInfo S(double z)
            => SliceSpacingCalculatorTestHelpers.MakeSlice(z);

        [Test]
        public void MedianPositionSpacing_UniformSpacing_ReturnsSpacingValue()
        {
            var slices = new[] { 0.0, 2.5, 5.0, 7.5, 10.0 }.Select(S).ToList();
            Assert.AreEqual(2.5, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_OneOutlierGap_IgnoredByMedian()
        {
            // 4 gaps of 2.5 mm + 1 outlier gap of 10 mm → median is still 2.5
            var slices = new[] { 0.0, 2.5, 5.0, 7.5, 10.0, 20.0 }.Select(S).ToList();
            Assert.AreEqual(2.5, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_TwoSlices_ReturnsSingleGap()
        {
            var slices = new[] { S(-10.0), S(5.0) };
            Assert.AreEqual(15.0, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_SingleSlice_ReturnsFallbackOne()
        {
            var slices = new[] { S(0.0) };
            Assert.AreEqual(1.0, SliceSpacingCalculator.MedianPositionSpacing(slices), 1e-10);
        }

        [Test]
        public void MedianPositionSpacing_NullList_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(
                () => SliceSpacingCalculator.MedianPositionSpacing(null!));
        }
    }
}