using System;
using System.Globalization;

namespace MEP_Coor_Element_ver1.UpDownTool
{
    // Pure geometry in Revit internal length units (feet); no document access.
    public static class OffsetGeometry
    {
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static string Mm(double value) => (value * 304.8).ToString("0.#", CultureInfo.CurrentCulture) + " mm";
        public static double[] Stations(double length, double first, double second, double signedOffset, double angle, double clearance, double tolerance)
        {
            if (!Finite(length) || !Finite(first) || !Finite(second) || !Finite(signedOffset) || !Finite(clearance) || !Finite(tolerance)
                || length <= 0 || clearance < 0 || tolerance <= 0)
                throw new InvalidOperationException("Geometry inputs must be finite, with positive length/tolerance and nonnegative clearance.");
            if (!Finite(angle) || angle <= 0 || angle > 90)
                throw new InvalidOperationException("Angle must be greater than 0 and up to 90 degrees.");
            double offset = Math.Abs(signedOffset);
            if (offset <= tolerance) throw new InvalidOperationException("Vertical change must exceed " + Mm(tolerance) + ".");
            double a = Math.Min(first, second), b = Math.Max(first, second);
            double run = angle == 90 ? 0 : offset / Math.Tan(angle * Math.PI / 180.0);
            double minimum = Math.Max(tolerance, clearance);
            double left = a-run, middle = b-a, right = length-b-run;
            double diagonal = Math.Sqrt(run*run + offset*offset);
            if (!Finite(run) || !Finite(diagonal) || left <= minimum || right <= minimum || middle <= minimum || diagonal <= minimum)
                throw new InvalidOperationException("Insufficient space. Transition run per side: " + Mm(run)
                    + ". Remaining start / middle / end: " + Mm(left) + " / " + Mm(middle) + " / " + Mm(right)
                    + ". Every planned segment must exceed " + Mm(minimum) + ". Reduce offset/clearance, increase angle or move pick points. Actual elbow fit is checked separately.");
            return new[] { 0.0, a-run, a, b, b+run, length };
        }
    }
}
