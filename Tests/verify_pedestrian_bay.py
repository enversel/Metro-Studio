"""Check that the production paving layout never covers an exit's reserved bounds."""
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as work:
    work = Path(work)
    (work / "Bay.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
        '<OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>'
        '<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>')
    (work / "PedestrianBayPlan.cs").write_bytes((root / "Core/PedestrianBayPlan.cs").read_bytes())
    (work / "Program.cs").write_text(r"""
using System;
using MetroStudio.Core;
using Rect=MetroStudio.Core.PedestrianBayPlan.Rect;
static class Test {
    static void Need(bool ok) { if (!ok) throw new Exception("Paving covers reserved space or does not fit."); }
    static float Area(Rect r)=>(r.MaxX-r.MinX)*(r.MaxZ-r.MinZ);
    static bool Overlap(Rect a, Rect b)=>Math.Min(a.MaxX,b.MaxX)>Math.Max(a.MinX,b.MinX)
      && Math.Min(a.MaxZ,b.MaxZ)>Math.Max(a.MinZ,b.MinZ);
    static void Main() {
      var r=new Random(607);
      for(int i=0;i<3000;i++){
        float x=-8+(float)r.NextDouble()*2,z=-2+(float)r.NextDouble(),w=8+(float)r.NextDouble()*2,h=2+(float)r.NextDouble();
        var hole=new Rect(x,z,x+w,z+h);var strips=PedestrianBayPlan.Strips(hole);
        Need(strips.Length==4);float total=0;
        foreach(var strip in strips){Need(Area(strip)>0);Need(!Overlap(strip,hole));total+=Area(strip);}
        for(int j=0;j<strips.Length;j++)for(int k=j+1;k<strips.Length;k++)Need(!Overlap(strips[j],strips[k]));
        var g=PedestrianBayPlan.RimGap*2;var side=PedestrianBayPlan.SideWidth*2;var end=PedestrianBayPlan.EndWidth*2;
        Need(Math.Abs(total-((w+g+end)*(h+g+side)-(w+g)*(h+g)))<0.0001f);
      }
      Console.WriteLine("Pedestrian bay: 3000 non-overlapping four-strip layouts passed.");
    }
}
""")
    subprocess.run(["dotnet", "run", "--project", "Bay.csproj"], cwd=work, check=True)
