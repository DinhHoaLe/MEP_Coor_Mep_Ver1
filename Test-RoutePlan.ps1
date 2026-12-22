$ErrorActionPreference = 'Stop'
$source = Get-Content -Raw (Join-Path $PSScriptRoot 'RoutePlan.cs')
Add-Type -TypeDefinition ($source + @'
namespace MEP_Coor_Element_ver1 {
    public static class RouteChecks {
        const double mm = RoutePlan.Mm;
        public static void Run() {
            foreach (double fraction in new[] { 1.0, 0.9998, 0.8 }) {
                var plan = new RoutePlan(6000*mm, 2500*mm, 3500*mm, 80*mm, 50*mm, fraction);
                double expected = fraction == 0.8 ? 300 : 200;
                if (Math.Abs(plan.Offset / fraction / mm - expected) > 1e-6 ||
                    Math.Abs(plan.Cuts[1]-plan.Cuts[0]-plan.Offset) > 1e-9 ||
                    Math.Abs(plan.Cuts[3]-plan.Cuts[2]-plan.Offset) > 1e-9)
                    throw new Exception("Incorrect offset or ramp");
            }
            var limit = new RoutePlan(6000*mm,2500*mm,3500*mm,1400*mm,50*mm,1);
            if (Math.Abs(limit.Offset/mm-1500)>1e-6) throw new Exception("1500 mm boundary");
            Reject(1401,2500,1);
            Reject(100,150,1);
            Reject(100,2500,0);
        }
        static void Reject(double bottom,double start,double fraction) {
            try { new RoutePlan(6000*mm,start*mm,3500*mm,bottom*mm,50*mm,fraction); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Invalid route accepted");
        }
    }
}
'@)
[MEP_Coor_Element_ver1.RouteChecks]::Run()
Write-Output '7 route planning checks passed.'
