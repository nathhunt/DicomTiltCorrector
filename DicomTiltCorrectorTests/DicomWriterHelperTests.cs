using NUnit.Framework;
using itk.simple;
using System;
using FellowOakDicom;
using DicomTiltCorrector;

namespace DicomTiltCorrector.Tests
{
    // ─────────────────────────────────────────────────────────────
    // Shared helpers
    // ─────────────────────────────────────────────────────────────

    internal static class DicomWriterHelperTestHelpers
    {
        public static DicomSeriesLoader.SliceInfo MakeSlice(double z)
        {
            var ds = new DicomDataset();
            ds.AddOrUpdate(DicomTag.SOPClassUID, DicomUID.CTImageStorage);
            ds.AddOrUpdate(DicomTag.SOPInstanceUID, DicomUID.Generate());
            ds.AddOrUpdate(DicomTag.ImagePositionPatient, new double[] { 0, 0, z });

            var file = new DicomFile(ds);
            file.FileMetaInfo.TransferSyntax = DicomTransferSyntax.ExplicitVRLittleEndian;
            file.FileMetaInfo.MediaStorageSOPClassUID = DicomUID.CTImageStorage;
            file.FileMetaInfo.MediaStorageSOPInstanceUID = DicomUID.Generate();

            return new DicomSeriesLoader.SliceInfo
            {
                FilePath = "",
                DicomFile = file,
                SlicePosition = z,
                ImagePositionPatient = new double[] { 0, 0, z }
            };
        }
    }

    // ─────────────────────────────────────────────────────────────
    // FindNearestReferenceSlice
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class FindNearestReferenceSliceTests
    {
        private static DicomSeriesLoader.SliceInfo S(double z)
            => DicomWriterHelperTestHelpers.MakeSlice(z);

        [Test]
        public void FindNearest_ExactMatch_ReturnsThatSlice()
        {
            var slices = new[] { S(-10.0), S(0.0), S(10.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(0.0, slices);
            Assert.AreEqual(0.0, result.ImagePositionPatient[2], 1e-9);
        }

        [Test]
        public void FindNearest_TargetBetweenSlices_ReturnsCloser()
        {
            var slices = new[] { S(0.0), S(5.0), S(10.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(3.0, slices);
            Assert.AreEqual(5.0, result.ImagePositionPatient[2], 1e-9);
        }

        [Test]
        public void FindNearest_TargetBeforeFirstSlice_ReturnsFirstSlice()
        {
            var slices = new[] { S(10.0), S(20.0), S(30.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(-999.0, slices);
            Assert.AreEqual(10.0, result.ImagePositionPatient[2], 1e-9);
        }

        [Test]
        public void FindNearest_TargetAfterLastSlice_ReturnsLastSlice()
        {
            var slices = new[] { S(10.0), S(20.0), S(30.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(999.0, slices);
            Assert.AreEqual(30.0, result.ImagePositionPatient[2], 1e-9);
        }

        [Test]
        public void FindNearest_SingleSlice_ReturnsThatSlice()
        {
            var slices = new[] { S(42.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(0.0, slices);
            Assert.AreEqual(42.0, result.ImagePositionPatient[2], 1e-9);
        }

        [Test]
        public void FindNearest_NegativeZPositions_ReturnsClosest()
        {
            var slices = new[] { S(-50.0), S(-25.0), S(0.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(-30.0, slices);
            Assert.AreEqual(-25.0, result.ImagePositionPatient[2], 1e-9);
        }

        [Test]
        public void FindNearest_EquidistantTarget_ReturnsEitherAdjacentSlice()
        {
            var slices = new[] { S(0.0), S(10.0) };
            var result = DicomWriterHelpers.FindNearestReferenceSlice(5.0, slices);
            double z = result.ImagePositionPatient[2];
            Assert.That(z == 0.0 || z == 10.0,
                "Equidistant target must resolve to one of the two adjacent slices.");
        }

        [Test]
        public void FindNearest_LargeArray_ReturnsCorrectSlice()
        {
            var slices = new DicomSeriesLoader.SliceInfo[100];
            for (int i = 0; i < 100; i++)
                slices[i] = S(i * 1.0);

            var result = DicomWriterHelpers.FindNearestReferenceSlice(73.0, slices);
            Assert.AreEqual(73.0, result.ImagePositionPatient[2], 1e-9);
        }
    }

    // ─────────────────────────────────────────────────────────────
    // VerifyIdentityDirection
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class VerifyIdentityDirectionTests
    {
        [Test]
        public void VerifyIdentityDirection_IdentityMatrix_DoesNotThrow()
        {
            var dir = new VectorDouble(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });
            Assert.DoesNotThrow(() => DicomWriterHelpers.VerifyIdentityDirection(dir));
        }

        [Test]
        public void VerifyIdentityDirection_TiltedMatrix_DoesNotThrow()
        {
            double r = 5.0 * Math.PI / 180.0;
            double c = Math.Cos(r), s = Math.Sin(r);
            var dir = new VectorDouble(new double[] { c, 0, -s, 0, 1, 0, s, 0, c });
            Assert.DoesNotThrow(() => DicomWriterHelpers.VerifyIdentityDirection(dir));
        }

        [Test]
        public void VerifyIdentityDirection_NearIdentityWithinTolerance_DoesNotThrow()
        {
            var dir = new VectorDouble(new double[]
            {
                1+9e-6,  1e-6, -1e-6,
                  1e-6, 1-1e-6, 1e-6,
                 -1e-6,  1e-6, 1+1e-6
            });
            Assert.DoesNotThrow(() => DicomWriterHelpers.VerifyIdentityDirection(dir));
        }
    }

    // ─────────────────────────────────────────────────────────────
    // CopyPixelBuffer
    // ─────────────────────────────────────────────────────────────

    [TestFixture]
    public class CopyPixelBufferTests
    {
        [Test]
        public void CopyPixelBuffer_SignedInt16_RoundTrips()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkInt16);
            img.SetPixelAsInt16(new VectorUInt32(new uint[] { 0, 0 }), 1234);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: true);

            Assert.AreEqual(2, bytes.Length);
            Assert.AreEqual(1234, BitConverter.ToInt16(bytes, 0));
        }

        [Test]
        public void CopyPixelBuffer_UnsignedUInt16_RoundTrips()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkUInt16);
            img.SetPixelAsUInt16(new VectorUInt32(new uint[] { 0, 0 }), 60000);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: false);

            Assert.AreEqual(2, bytes.Length);
            Assert.AreEqual(60000, BitConverter.ToUInt16(bytes, 0));
        }

        [Test]
        public void CopyPixelBuffer_NegativeValue_PreservesSign()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkInt16);
            img.SetPixelAsInt16(new VectorUInt32(new uint[] { 0, 0 }), -1024);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: true);

            Assert.AreEqual(-1024, BitConverter.ToInt16(bytes, 0));
        }

        [Test]
        public void CopyPixelBuffer_ZeroValue_ReturnsTwoZeroBytes()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkInt16);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: true);

            Assert.AreEqual(0, bytes[0]);
            Assert.AreEqual(0, bytes[1]);
        }

        [Test]
        public void CopyPixelBuffer_TwoByTwoImage_ReturnsEightBytes()
        {
            using var img = new Image(2, 2, PixelIDValueEnum.sitkInt16);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 8, isSigned: true);

            Assert.AreEqual(8, bytes.Length);
        }

        [Test]
        public void CopyPixelBuffer_SignedMaxValue_RoundTrips()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkInt16);
            img.SetPixelAsInt16(new VectorUInt32(new uint[] { 0, 0 }), short.MaxValue);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: true);

            Assert.AreEqual(short.MaxValue, BitConverter.ToInt16(bytes, 0));
        }

        [Test]
        public void CopyPixelBuffer_SignedMinValue_RoundTrips()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkInt16);
            img.SetPixelAsInt16(new VectorUInt32(new uint[] { 0, 0 }), short.MinValue);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: true);

            Assert.AreEqual(short.MinValue, BitConverter.ToInt16(bytes, 0));
        }

        [Test]
        public void CopyPixelBuffer_UnsignedMaxValue_RoundTrips()
        {
            using var img = new Image(1, 1, PixelIDValueEnum.sitkUInt16);
            img.SetPixelAsUInt16(new VectorUInt32(new uint[] { 0, 0 }), ushort.MaxValue);

            byte[] bytes = DicomWriterHelpers.CopyPixelBuffer(img, byteCount: 2, isSigned: false);

            Assert.AreEqual(ushort.MaxValue, BitConverter.ToUInt16(bytes, 0));
        }
    }
}