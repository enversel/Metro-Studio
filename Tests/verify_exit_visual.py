"""Run the production layouts for both entrance assets and both FBX Z conventions."""
from pathlib import Path
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as temp:
    p = Path(temp)
    (p / "Visual.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
        '<OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>'
        '<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>')
    for source in ("ExitVisualLayout.cs", "Core/PlatformPlan.cs", "Core/PlacementRotation.cs", "Core/Vec2.cs"):
        (p / Path(source).name).write_bytes((root / source).read_bytes())
    (p / "Program.cs").write_text(r"""
using System;
using MetroStudio;
using MetroStudio.Core;
using Unity.Mathematics;
namespace Unity.Mathematics {
    public readonly record struct float3(float x, float y, float z) {
        public static float3 operator +(float3 a,float3 b) => new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static float3 operator -(float3 a,float3 b) => new(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    public readonly record struct quaternion(float a) {
        public static quaternion RotateY(float rad)=>new(rad);
    }
    public static class math {
        public static bool all(bool b)=>b;
        public static bool isfinite(float3 v)=>float.IsFinite(v.x)&&float.IsFinite(v.y)&&float.IsFinite(v.z);
        public static float abs(float f)=>MathF.Abs(f);
        public static float radians(float f)=>f*MathF.PI/180;
        public static float3 rotate(quaternion q,float3 p)=>new(p.x*MathF.Cos(q.a)+p.z*MathF.Sin(q.a),
            p.y, -p.x*MathF.Sin(q.a)+p.z*MathF.Cos(q.a));
    }
}
static class Test {
    static void Require(bool ok) { if (!ok) throw new Exception("Type1 alignment mismatch"); }
    static bool Near(float a, float b)=>MathF.Abs(a-b)<0.0001f;
    static void Verify(float nearZ, float farZ) {
        Require(ExitVisualLayout.TryCreate(new(-1,-3.5f,MathF.Min(nearZ,farZ)),
            new(1,3.52f,MathF.Max(nearZ,farZ)),out var layout));
        Require(layout.Active && Near(layout.Length,8.7f) && Near(layout.Width,2f));
        var front=layout.TransformPoint(new(0,0,nearZ));
        var back=layout.TransformPoint(new(0,0,farZ));
        Require(Near(front.x,1.8f) && Near(front.z,0) && Near(back.x,-6.9f) && Near(back.z,0));
        Require(Near(layout.Centre.x,-2.55f));
        var lipLeft=layout.TransformPoint(new(1,0,nearZ));
        Require(Near(lipLeft.x,layout.Centre.x+layout.Length/2) && Near(MathF.Abs(lipLeft.z),layout.Width/2));
        foreach(var yaw in new[]{0f, 90f, 182.5f, 342.5f}) {
            var r=quaternion.RotateY(math.radians(yaw));
            var preview=math.rotate(r,layout.Centre);
            var f=math.rotate(r,front); var b=math.rotate(r,back);
            Require(Near((f.x+b.x)/2,preview.x)&&Near((f.z+b.z)/2,preview.z));
            Require(Near(math.rotate(r,layout.TransformPoint(new(0,0,nearZ))).x, f.x));
        }
    }
    static void VerifyTypeTwo(bool mouthAtMinZ) {
        float nearZ = mouthAtMinZ ? -4.455f : 4.455f;
        float farZ = mouthAtMinZ ? 4.085f : -4.085f;
        Require(ExitVisualLayout.TryCreateTypeTwo(new(-1.5f,0,MathF.Min(nearZ,farZ)),
            new(1.5f,3,MathF.Max(nearZ,farZ)), out var layout));
        Require(Near(layout.Length,8.54f) && Near(layout.Width,3f));
        var front=layout.TransformPoint(new(0,0,nearZ));
        var back=layout.TransformPoint(new(0,0,farZ));
        Require(Near(front.x,1.8f) && Near(back.x,-6.74f) && Near(front.z,0));
        foreach(var yaw in new[]{0f, 90f, 182.5f, 342.5f}) {
            var r=quaternion.RotateY(math.radians(yaw));
            var centre=math.rotate(r,layout.Centre);
            var f=math.rotate(r,front); var b=math.rotate(r,back);
            Require(Near((f.x+b.x)/2,centre.x)&&Near((f.z+b.z)/2,centre.z));
        }
    }
    static void Main() {
        VerifyTypeTwo(true); VerifyTypeTwo(false);
        Require(!ExitVisualLayout.TryCreateTypeTwo(new(-1,0,-4.455f), new(1,3,4.085f),out _));
        Require(!ExitVisualLayout.TryCreateTypeTwo(new(-1.5f,0,-4.27f), new(1.5f,3,4.27f),out _));
        Verify(-1.1f,7.6f); Verify(1.1f,-7.6f);
        Require(!ExitVisualLayout.TryCreate(new(-2,0,-1.1f), new(2,1,7.6f),out var bad) && !bad.Active);
        Require(!ExitVisualLayout.TryCreate(new(-1,0,-4.35f), new(1,1,4.35f),out _));
        Require(!ExitVisualLayout.TryCreate(new(-1,0,float.NaN), new(1,1,7.6f),out _));
        Require(PlacementRotation.CoarseStep == 45 && PlacementRotation.FineStep == 2.5);
        Require(PlatformPlan.Rotate(0, -1, PlacementRotation.CoarseStep) == 315);
        Require(PlatformPlan.Rotate(0, 1, PlacementRotation.CoarseStep) == 45);
        Require(PlacementRotation.FromScroll(0, 120) == 357.5);
        Require(PlacementRotation.FromScroll(0, -120) == 2.5);
        Require(PlacementRotation.FromScroll(0, 240) == 355);
        Require(PlacementRotation.FromScroll(0, -2) == 5);
        Require(PlacementRotation.FromScroll(358, -1) == 0.5);
        Require(PlacementRotation.FromScroll(20, 0) == 20);
        Console.WriteLine("Type1 and Type2: both FBX axes, model/preview centre and mouth validated.");
    }
}
""")
    subprocess.run(["dotnet", "run", "--project", "Visual.csproj"], cwd=p, check=True)
