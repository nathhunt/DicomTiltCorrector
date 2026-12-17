// TargetChoice.cs - a patient position as offered in the "Resample into" choices: the code and
// what it means, e.g. "FFS · Feet first supine".

using System.Collections.Generic;
using System.Linq;
using DicomTiltCorrector.Core.Correction;

namespace DicomTiltCorrector.App
{
    public sealed class TargetChoice
    {
        public PatientOrientation Value { get; }
        public string Code { get { return Value.ToString(); } }
        public string Label { get; }

        TargetChoice(PatientOrientation value)
        {
            Value = value;
            Label = value + " · " + PatientOrientations.Describe(value);
        }

        static readonly Dictionary<PatientOrientation, TargetChoice> All =
            PatientOrientations.All.ToDictionary(p => p, p => new TargetChoice(p));

        public static TargetChoice Of(PatientOrientation p) { return All[p]; }

        /// <summary>The positions a series in <paramref name="source"/> may be resampled into: supine → HFS, FFS; prone → HFP, FFP.</summary>
        public static IReadOnlyList<TargetChoice> For(PatientOrientation source)
        {
            return PatientOrientations.AllowedTargets(source).Select(Of).ToList();
        }

        public override string ToString() { return Label; }
    }
}
