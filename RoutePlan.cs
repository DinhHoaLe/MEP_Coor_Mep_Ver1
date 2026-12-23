using System;

namespace MEP_Coor_Element_ver1
{
    // Distances in Revit internal units, measured along the original line and
    // the selected unit offset direction. Equal run and offset make 45-degree bends.
    internal sealed class RoutePlan
    {
        internal const double Mm = 1.0 / 304.8;
        internal const double Gap = 50 * Mm;
        internal const double Step = 100 * Mm;
        internal readonly double[] Cuts;
        internal readonly double Offset;
        internal readonly bool RightAngle;

        internal RoutePlan(double length, double start, double end, double farthest,
            double radius, double angleDegrees)
        {
            if (angleDegrees <= 0 || angleDegrees > 90)
                throw new InvalidOperationException("Góc co phải lớn hơn 0° và không quá 90°.");
            double required = farthest + radius + Gap;
            int steps = Math.Max(1, (int)Math.Ceiling(required / Step - 1e-9));
            if (steps > 15)
                throw new InvalidOperationException("Cần dịch quá 1500 mm để đủ khoảng hở theo hướng đã chọn.");
            Offset = steps * Step;
            RightAngle = angleDegrees >= 89.999999;
            double margin = radius + Gap + Mm;
            double left = start - margin, right = end + margin;
            double run = RightAngle ? 0 : Offset / Math.Tan(angleDegrees * Math.PI / 180.0);
            Cuts = RightAngle ? new[] { left, right } : new[] { left - run, left, right, right + run };
            if (Cuts[0] < Step || length - Cuts[Cuts.Length - 1] < Step || Offset < 2 * Mm || right - left < 2 * Mm)
                throw new InvalidOperationException("Không đủ chiều dài để bố trí các co theo góc đã chọn.");
        }
    }
}
