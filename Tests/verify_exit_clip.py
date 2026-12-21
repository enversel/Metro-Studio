"""Run the actual polygon guard with just stand-in math types, not Game.dll."""
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as td:
    p = Path(td)
    (p / "Clip.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
                                   '<OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>'
                                   '<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>')
    (p / "ExitClipFootprint.cs").write_bytes((root / "ExitClipFootprint.cs").read_bytes())
    (p / "Program.cs").write_text(r"""
using System;
using MetroStudio;
using Unity.Mathematics;
namespace Unity.Mathematics {
    public record struct float3(float x, float y, float z) {
        public static float3 operator -(float3 a, float3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    public static class math {
        public static float lengthsq(float3 v)=>v.x*v.x+v.y*v.y+v.z*v.z;
        public static bool all(bool b)=>b;
        public static bool isfinite(float3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public static float abs(float v)=>Math.Abs(v);
    }
}
public static class Test {
    static void Need(bool value) { if(!value) throw new Exception("Footprint guard failed"); }
    public static void Main() {
        float3 a=new(-.7f,.05f,-1), b=new(.7f,.05f,-1), c=new(.7f,.05f,5), d=new(-.7f,.05f,5);
        Need(ExitClipFootprint.TryCopy(new[]{a,b,c,d,a},out var result) && result.Length==4 && result[0].y==0 && a.y!=0);
        Need(ExitClipFootprint.TryCopy(new[]{d,c,b,a},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,c,b,d},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,b,new float3(0,0,0),c,d},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,b,new float3(1.5f,0,5),d},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,b,new float3(.7f,0,8),d},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,b,new float3(.7f,1,5),d},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,b,new float3(float.NaN,0,5),d},out _));
        Need(!ExitClipFootprint.TryCopy(new[]{a,b,b,d},out _));
        float3 min2=new(-1.5f,-3.145f,-4.455f), max2=new(1.5f,3.305f,4.085f);
        float3 w=new(-1.35f,0,-2.5f), x=new(1.35f,0,-2.5f),
            y=new(1.35f,0,3.14f), z=new(-1.35f,0,3.14f);
        Need(ExitClipFootprint.TryCopyTypeTwo(new[]{w,x,y,z,w},min2,max2,out var typeTwo) && typeTwo.Length==4);
        Need(!ExitClipFootprint.TryCopy(new[]{w,x,y,z},out _));
        Need(!ExitClipFootprint.TryCopyTypeTwo(new[]{w,x,z,y},min2,max2,out _));
        Need(!ExitClipFootprint.TryCopyTypeTwo(new[]{w,x,new float3(1.6f,0,3.14f),z},min2,max2,out _));
        Console.WriteLine("Type1 and Type2: valid authored outlines and invalid/oversized cuts checked.");
    }
}
""")
    subprocess.run(["dotnet", "run", "--project", "Clip.csproj"], cwd=p, check=True)
