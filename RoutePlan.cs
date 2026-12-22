using System;

namespace MEP_Coor_Element_ver1
{
    // Distances in Revit internal units, measured along the original line and
    // its downward normal. Equal run and normal offset give a 45 degree bend.
    internal sealed class RoutePlan
    {
        internal const double Mm = 1.0 / 304.8;
        internal const double Gap = 50 * Mm;
        internal const double Step = 100 * Mm;
        internal readonly double[] Cuts;
        internal readonly double Offset;

        internal RoutePlan(double length, double start, double end, double bottom,
            double radius, double horizontalFraction)
        {
            if (horizontalFraction <= 1e-6)
                throw new InvalidOperationException("Không thể hạ tuyến thẳng đứng.");

            // Convert the normal displacement to the elevation difference
            // between the two parallel lines at the same XY location.
            double required = (bottom + radius + Gap) / horizontalFraction;
            int steps = Math.Max(1, (int)Math.Ceiling(required / Step - 1e-9));
            if (steps > 15)
                throw new InvalidOperationException("Cần hạ quá 1500 mm để đủ khoảng hở.");
            Offset = steps * Step * horizontalFraction;
            double margin = radius + Gap + Mm;
            double left = start - margin, right = end + margin;
            Cuts = new[] { left - Offset, left, right, right + Offset };
            if (Cuts[0] < Step || length - Cuts[3] < Step || Offset < 2 * Mm)
                throw new InvalidOperationException("Không đủ chiều dài để bố trí 4 co 45°.");
        }
    }
}
