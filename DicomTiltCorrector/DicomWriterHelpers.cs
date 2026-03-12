using System;
using System.Runtime.InteropServices;
using itk.simple;

namespace DicomTiltCorrector
{
    public static class DicomWriterHelpers
    {
        public static byte[] CopyPixelBuffer(Image plane, int byteCount, bool isSigned)
        {
            IntPtr ptr = isSigned ? plane.GetBufferAsInt16() : plane.GetBufferAsUInt16();
            byte[] bytes = new byte[byteCount];
            Marshal.Copy(ptr, bytes, 0, byteCount);
            return bytes;
        }

        /// <summary>
        /// Find the reference slice whose <see cref="DicomSeriesLoader.SliceInfo.SlicePosition"/>
        /// is nearest to <paramref name="targetPosition"/>.
        ///
        /// IMPORTANT: do NOT compare against <c>ImagePositionPatient[2]</c> (raw LPS-Z).
        /// For a tilted series the slice stack advances along the tilt normal, not along
        /// the LPS-Z axis, so consecutive slices differ in both X and Z.  The only
        /// reliable scalar key is <c>SlicePosition</c> — the projection of the IPP onto
        /// the slice normal — which is what <see cref="DicomSeriesLoader"/> already
        /// computes and sorts by.
        ///
        /// The caller passes the output slice's LPS-Z as the target because, after
        /// tilt correction, the output volume is LPS-aligned and its Z axis IS the
        /// slice-stack axis, so output LPS-Z is a valid proxy for the original
        /// SlicePosition (both run along the same physical extent of the patient).
        /// </summary>
        public static DicomSeriesLoader.SliceInfo FindNearestReferenceSlice(
            double targetPosition,
            DicomSeriesLoader.SliceInfo[] referenceSlices)
        {
            DicomSeriesLoader.SliceInfo best = referenceSlices[0];
            double bestDist = double.MaxValue;

            foreach (var s in referenceSlices)
            {
                // Match on the tilt-normal projection, not on raw IPP Z.
                double dist = Math.Abs(s.SlicePosition - targetPosition);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = s;
                }
            }
            return best;
        }

        public static void VerifyIdentityDirection(VectorDouble dir)
        {
            bool ok = Math.Abs(dir[0] - 1) < 1e-5 && Math.Abs(dir[1]) < 1e-5 && Math.Abs(dir[2]) < 1e-5
                   && Math.Abs(dir[3]) < 1e-5 && Math.Abs(dir[4] - 1) < 1e-5 && Math.Abs(dir[5]) < 1e-5
                   && Math.Abs(dir[6]) < 1e-5 && Math.Abs(dir[7]) < 1e-5 && Math.Abs(dir[8] - 1) < 1e-5;

            if (!ok)
                Console.WriteLine($"[Writer] WARNING: resampled direction is NOT identity!");
        }
    }
}