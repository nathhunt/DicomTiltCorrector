using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DicomTiltCorrector.Tests
{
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
