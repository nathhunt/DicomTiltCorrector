using FellowOakDicom;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using DicomTiltCorrector;
using static DicomTiltCorrector.DicomSeriesLoader;

namespace DicomTiltCorrector.Tests
{
    // ─────────────────────────────────────────────────────────────
    // Shared helpers
    // ─────────────────────────────────────────────────────────────

    internal static class DicomLoadValidatorsTestHelpers
    {
        public const string SeriesUid1 = "1.2.840.10008.5.1.4.1.1.1";
        public const string SeriesUid2 = "1.2.840.10008.5.1.4.1.1.2";
        public const string SeriesUid3 = "1.2.840.10008.5.1.4.1.1.3";
        public const string SopClassUid = "1.2.840.10008.5.1.4.1.1.4";

        /// <summary>Standard axial IOP: row = X+, col = Y+</summary>
        public const string AxialIop = @"1\0\0\0\1\0";

        /// <summary>Coronal IOP: row = X+, col = Z-</summary>
        public const string CoronalIop = @"1\0\0\0\0\-1";

        public static SliceInfo MakeSlice(
            string filePath,
            double slicePosition,
            string seriesUid,
            string iop)
        {
            var dataset = new DicomDataset
            {
                { DicomTag.SOPClassUID,            SopClassUid },
                { DicomTag.SOPInstanceUID,          seriesUid   },
                { DicomTag.SeriesInstanceUID,       seriesUid   },
                { DicomTag.ImageOrientationPatient, iop         }
            };

            return new SliceInfo
            {
                FilePath = filePath,
                SlicePosition = slicePosition,
                DicomFile = new DicomFile(dataset)
            };
        }
    }

    // ─────────────────────────────────────────────────────────────
    // AssertSingleSeries
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class AssertSingleSeriesTests
    {
        private static SliceInfo S(string f, double p, string uid)
            => DicomLoadValidatorsTestHelpers.MakeSlice(f, p, uid, DicomLoadValidatorsTestHelpers.AxialIop);

        [Test]
        public void SingleSeries_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("slice1.dcm", 0.0,  DicomLoadValidatorsTestHelpers.SeriesUid1),
                S("slice2.dcm", 5.0,  DicomLoadValidatorsTestHelpers.SeriesUid1),
                S("slice3.dcm", 10.0, DicomLoadValidatorsTestHelpers.SeriesUid1),
            };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertSingleSeries(slices));
        }

        [Test]
        public void SingleSlice_DoesNotThrow()
        {
            var slices = new List<SliceInfo> { S("slice1.dcm", 0.0, DicomLoadValidatorsTestHelpers.SeriesUid1) };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertSingleSeries(slices));
        }

        [Test]
        public void TwoDistinctUIDs_ThrowsInvalidOperationException()
        {
            var slices = new List<SliceInfo>
            {
                S("slice1.dcm", 0.0, DicomLoadValidatorsTestHelpers.SeriesUid1),
                S("slice2.dcm", 5.0, DicomLoadValidatorsTestHelpers.SeriesUid2),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertSingleSeries(slices));
            StringAssert.Contains("2 distinct SeriesInstanceUID", ex!.Message);
            StringAssert.Contains(DicomLoadValidatorsTestHelpers.SeriesUid1, ex.Message);
            StringAssert.Contains(DicomLoadValidatorsTestHelpers.SeriesUid2, ex.Message);
        }

        [Test]
        public void ThreeDistinctUIDs_ThrowsAndListsAllUIDs()
        {
            var slices = new List<SliceInfo>
            {
                S("a.dcm", 0.0,  DicomLoadValidatorsTestHelpers.SeriesUid1),
                S("b.dcm", 5.0,  DicomLoadValidatorsTestHelpers.SeriesUid2),
                S("c.dcm", 10.0, DicomLoadValidatorsTestHelpers.SeriesUid3),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertSingleSeries(slices));
            StringAssert.Contains("3 distinct", ex!.Message);
            StringAssert.Contains(DicomLoadValidatorsTestHelpers.SeriesUid1, ex.Message);
            StringAssert.Contains(DicomLoadValidatorsTestHelpers.SeriesUid2, ex.Message);
            StringAssert.Contains(DicomLoadValidatorsTestHelpers.SeriesUid3, ex.Message);
        }

        [Test]
        public void DuplicateUIDsCountAsOne_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("a.dcm", 0.0,  DicomLoadValidatorsTestHelpers.SeriesUid1),
                S("b.dcm", 5.0,  DicomLoadValidatorsTestHelpers.SeriesUid1),
                S("c.dcm", 10.0, DicomLoadValidatorsTestHelpers.SeriesUid1),
            };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertSingleSeries(slices));
        }
    }

    // ─────────────────────────────────────────────────────────────
    // AssertUniformIop
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class AssertUniformIopTests
    {
        private static SliceInfo S(string f, double p, string iop)
            => DicomLoadValidatorsTestHelpers.MakeSlice(f, p, DicomLoadValidatorsTestHelpers.SeriesUid1, iop);

        [Test]
        public void IdenticalAxialIop_ReturnsCorrectVectors()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0,  DicomLoadValidatorsTestHelpers.AxialIop),
                S("s2.dcm", 5.0,  DicomLoadValidatorsTestHelpers.AxialIop),
                S("s3.dcm", 10.0, DicomLoadValidatorsTestHelpers.AxialIop),
            };
            var (row, col) = DicomLoadValidators.AssertUniformIop(slices);
            Assert.That(row, Is.EqualTo(new double[] { 1, 0, 0 }).Within(1e-9));
            Assert.That(col, Is.EqualTo(new double[] { 0, 1, 0 }).Within(1e-9));
        }

        [Test]
        public void SingleSlice_DoesNotThrow()
        {
            var slices = new List<SliceInfo> { S("s1.dcm", 0.0, DicomLoadValidatorsTestHelpers.AxialIop) };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformIop(slices));
        }

        [Test]
        public void SlightlyDifferentIop_BelowTolerance_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0, DicomLoadValidatorsTestHelpers.AxialIop),
                S("s2.dcm", 5.0, @"1\0\0.005\0\1\0"),
            };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformIop(slices));
        }

        [Test]
        public void MismatchedIop_AboveTolerance_ThrowsInvalidOperationException()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0, DicomLoadValidatorsTestHelpers.AxialIop),
                S("s2.dcm", 5.0, DicomLoadValidatorsTestHelpers.CoronalIop),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertUniformIop(slices));
            StringAssert.Contains("IOP mismatch", ex!.Message);
            StringAssert.Contains("s2.dcm", ex.Message);
        }

        [Test]
        public void MismatchOnThirdSlice_ExceptionMentionsCorrectFile()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0,  DicomLoadValidatorsTestHelpers.AxialIop),
                S("s2.dcm", 5.0,  DicomLoadValidatorsTestHelpers.AxialIop),
                S("s3.dcm", 10.0, @"1\0\0.1\0\1\0"),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertUniformIop(slices));
            StringAssert.Contains("s3.dcm", ex!.Message);
        }

        [Test]
        public void CoronalSeries_AllMatchingIop_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0,  DicomLoadValidatorsTestHelpers.CoronalIop),
                S("s2.dcm", 5.0,  DicomLoadValidatorsTestHelpers.CoronalIop),
                S("s3.dcm", 10.0, DicomLoadValidatorsTestHelpers.CoronalIop),
            };
            var (row, col) = DicomLoadValidators.AssertUniformIop(slices);
            Assert.That(row, Is.EqualTo(new double[] { 1, 0, 0 }).Within(1e-9));
            Assert.That(col, Is.EqualTo(new double[] { 0, 0, -1 }).Within(1e-9));
        }
    }

    // ─────────────────────────────────────────────────────────────
    // AssertUniformSpacing
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class AssertUniformSpacingTests
    {
        private static SliceInfo S(string f, double p)
            => DicomLoadValidatorsTestHelpers.MakeSlice(f, p, DicomLoadValidatorsTestHelpers.SeriesUid1, DicomLoadValidatorsTestHelpers.AxialIop);

        [Test]
        public void UniformSpacing_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0), S("s2.dcm", 5.0), S("s3.dcm", 10.0), S("s4.dcm", 15.0),
            };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformSpacing(slices));
        }

        [Test]
        public void SingleSlice_DoesNotThrow()
        {
            var slices = new List<SliceInfo> { S("s1.dcm", 0.0) };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformSpacing(slices));
        }

        [Test]
        public void TwoSlices_DoesNotThrow()
        {
            var slices = new List<SliceInfo> { S("s1.dcm", 0.0), S("s2.dcm", 5.0) };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformSpacing(slices));
        }

        [Test]
        public void GapDeltaBelowTolerance_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.000), S("s2.dcm", 5.000), S("s3.dcm", 10.005),
            };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformSpacing(slices));
        }

        [Test]
        public void GapDeltaAboveTolerance_ThrowsInvalidOperationException()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0), S("s2.dcm", 5.0), S("s3.dcm", 10.5),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertUniformSpacing(slices));
            StringAssert.Contains("Non-uniform slice spacing", ex!.Message);
            StringAssert.Contains("5.0000", ex.Message);
        }

        [Test]
        public void MissingSlice_GapDoubled_ThrowsWithCorrectFiles()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0), S("s2.dcm", 5.0), S("s4.dcm", 15.0),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertUniformSpacing(slices));
            StringAssert.Contains("s2.dcm", ex!.Message);
            StringAssert.Contains("s4.dcm", ex.Message);
        }

        [Test]
        public void DuplicateSlice_ZeroGap_ThrowsInvalidOperationException()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0), S("s2.dcm", 5.0), S("s2b.dcm", 5.0), S("s3.dcm", 10.0),
            };
            Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertUniformSpacing(slices));
        }

        [Test]
        public void NegativeDirection_UniformSpacing_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 15.0), S("s2.dcm", 10.0), S("s3.dcm", 5.0), S("s4.dcm", 0.0),
            };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertUniformSpacing(slices));
        }

        [Test]
        public void ExceptionMessageContainsDeltaValue()
        {
            var slices = new List<SliceInfo>
            {
                S("s1.dcm", 0.0), S("s2.dcm", 5.0), S("s3.dcm", 15.0),
            };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertUniformSpacing(slices));
            StringAssert.Contains("5.0000", ex!.Message);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // AssertPatientPosition
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class AssertPatientPositionTests
    {
        private static SliceInfo S(string f, double p, string? patientPosition)
        {
            var s = DicomLoadValidatorsTestHelpers.MakeSlice(f, p, DicomLoadValidatorsTestHelpers.SeriesUid1, DicomLoadValidatorsTestHelpers.AxialIop);
            if (patientPosition != null)
                s.DicomFile.Dataset.AddOrUpdate(DicomTag.PatientPosition, patientPosition);
            return s;
        }

        [Test]
        public void AllHFS_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
        {
            S("s1.dcm", 0.0,  "HFS"),
            S("s2.dcm", 5.0,  "HFS"),
            S("s3.dcm", 10.0, "HFS"),
        };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertPatientPosition(slices));
        }

        [Test]
        public void AllFFS_DoesNotThrow()
        {
            var slices = new List<SliceInfo>
        {
            S("s1.dcm", 0.0,  "FFS"),
            S("s2.dcm", 5.0,  "FFS"),
            S("s3.dcm", 10.0, "FFS"),
        };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertPatientPosition(slices));
        }

        [Test]
        public void SingleSlice_HFS_DoesNotThrow()
        {
            var slices = new List<SliceInfo> { S("s1.dcm", 0.0, "HFS") };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertPatientPosition(slices));
        }

        [Test]
        public void SingleSlice_FFS_DoesNotThrow()
        {
            var slices = new List<SliceInfo> { S("s1.dcm", 0.0, "FFS") };
            Assert.DoesNotThrow(() => DicomLoadValidators.AssertPatientPosition(slices));
        }

        [Test]
        public void MixedHFS_and_FFS_ThrowsInvalidOperationException()
        {
            var slices = new List<SliceInfo>
        {
            S("s1.dcm", 0.0, "HFS"),
            S("s2.dcm", 5.0, "FFS"),
        };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertPatientPosition(slices));
            StringAssert.Contains("Multiple PatientPosition", ex!.Message);
            StringAssert.Contains("HFS", ex.Message);
            StringAssert.Contains("FFS", ex.Message);
        }

        [Test]
        [TestCase("HFP")]
        [TestCase("FFP")]
        [TestCase("HFDR")]
        [TestCase("UNKNOWN")]
        public void UnsupportedPosition_ThrowsInvalidOperationException(string position)
        {
            var slices = new List<SliceInfo>
        {
            S("s1.dcm", 0.0, position),
            S("s2.dcm", 5.0, position),
        };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertPatientPosition(slices));
            StringAssert.Contains("Unsupported PatientPosition", ex!.Message);
            StringAssert.Contains(position, ex.Message);
        }

        [Test]
        public void MissingPatientPositionTag_ThrowsInvalidOperationException()
        {
            var slices = new List<SliceInfo>
                {
                    S("s1.dcm", 0.0, null),
                    S("s2.dcm", 5.0, null),
                };
            var ex = Assert.Throws<InvalidOperationException>(() => DicomLoadValidators.AssertPatientPosition(slices));
            StringAssert.Contains("PatientPosition tag is missing", ex!.Message);
            StringAssert.Contains("s1.dcm", ex.Message);
            StringAssert.Contains("s2.dcm", ex.Message);
        }
    }
}