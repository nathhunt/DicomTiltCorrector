using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DicomTiltCorrector.Tests
{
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
}
