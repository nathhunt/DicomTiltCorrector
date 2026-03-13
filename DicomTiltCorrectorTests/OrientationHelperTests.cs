using NUnit.Framework;
using System;

namespace DicomTiltCorrector.Tests
{
    // ─────────────────────────────────────────────────────────────
    // ParseIOP
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class ParseIopTests
    {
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
    }

    // ─────────────────────────────────────────────────────────────
    // SliceNormal
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class SliceNormalTests
    {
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
    }

    // ─────────────────────────────────────────────────────────────
    // Dot
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class DotTests
    {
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
    }
}