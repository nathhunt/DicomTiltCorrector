using FellowOakDicom;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DicomTiltCorrector.Tests
{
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
}
