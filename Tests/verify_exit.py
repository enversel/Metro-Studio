"""Run the production ramp and side-link methods against small stand-ins.
Requires a .NET 8 SDK. No game references, deployment or save access.
"""
from pathlib import Path
import subprocess
import tempfile

repo = Path(__file__).resolve().parents[1]


def method(filename, signature):
    src = (repo / filename).read_text(encoding="utf-8")
    start = src.index("        private " + signature)
    return src[start:src.index("\n        }", start) + len("\n        }")]


# Keep stubs out of the SDK mod project's recursive *.cs compile items.
fixture = r"""
using System;
using System.Collections.Generic;
using MetroStudio.Core;

record struct Entity(int Index) { public static Entity Null => default; }
record struct PathNode(int Owner, int Index, float Curve = 0) {
    public int GetOwnerIndex() => Owner;
    public bool EqualsIgnoreCurvePos(PathNode p) => p.Owner == Owner && p.Index == Index;
}
record struct float2(float x, float y) {
    public float2(float v) : this(v, v) {}
    public static float2 operator +(float2 a, float2 b) => new(a.x+b.x, a.y+b.y);
}
struct CoursePos { public int m_ParentMesh; public float2 m_Elevation; }
record struct EdgeLane(float2 m_EdgeDelta);
record struct Lane(PathNode m_StartNode, PathNode m_MiddleNode, PathNode m_EndNode);
record struct SubLane(Entity m_SubLane);
enum PedestrianLaneFlags { SideConnection = 16 }
record struct PedestrianLane(PedestrianLaneFlags m_Flags);
class Fixture {
    Fixture EntityManager => this;
    Dictionary<(Entity, Type), object> data = new();
    void Set<T>(Entity e, T item) => data[(e, typeof(T))] = item;
    bool HasComponent<T>(Entity e) => data.ContainsKey((e, typeof(T)));
    T GetComponentData<T>(Entity e) => (T)data[(e, typeof(T))];
    bool HasBuffer<T>(Entity e) => HasComponent<T[]>(e);
    T[] GetBuffer<T>(Entity e, bool readOnly) => GetComponentData<T[]>(e);
    bool IsLiveLane(Entity e) => HasComponent<Lane>(e) && e != stale;
    Entity OwnerOf(Entity lane) => GetComponentData<Entity>(lane);
    Entity stale;
    static void Check(bool ok) { if (!ok) throw new Exception("exit surface mismatch"); }

    // Production methods inserted here.
    static void Main() {
        var exits = new ExitPlan();
        var a = exits.TryAdd(1566.396, 365.6432, 280.3051, 35, 10);
        var b = exits.TryAdd(1652.535, 281.2959, 285.2012, 120, 10, ExitAssetKind.Type2);
        Check(a.AssetKind == ExitAssetKind.Type1 && b.AssetKind == ExitAssetKind.Type2);
        Check(exits.UndoLast().AssetKind == ExitAssetKind.Type2);
        b = exits.TryAdd(1652.535, 281.2959, 285.2012, 120, 10, ExitAssetKind.Type2);
        var stock = exits.TryAdd(1672.535, 285.2959, 285.2012, 45, 10, ExitAssetKind.VanillaStairs);
        Check(stock.Number == 3 && stock.AssetKind == ExitAssetKind.VanillaStairs);
        Check(exits.Exits[0].AssetKind == ExitAssetKind.Type1);
        Check(exits.Exits[1].AssetKind == ExitAssetKind.Type2);
        Check(exits.UndoLast().AssetKind == ExitAssetKind.VanillaStairs);
        Check((int)ExitAssetKind.Type1 == 0 && (int)ExitAssetKind.Type2 == 1
            && (int)ExitAssetKind.VanillaStairs == 2);
        Check(b.Number == 2 && b.GroundY == 285.2012 && b.X == 1652.535
            && b.Z == 281.2959 && b.AngleDeg == 120);
        foreach (float dy in new[] { (float)(b.GroundY - a.GroundY), -5f, 0f }) {
            var mouth = new CoursePos { m_ParentMesh = -1, m_Elevation = new(0, 0.1f) };
            var bottom = new CoursePos { m_ParentMesh = 0, m_Elevation = new(-6.3f) };
            RebaseRamp(ref mouth, dy);
            RebaseRamp(ref bottom, dy);
            Check(mouth.m_Elevation == new float2(0, 0.1f));
            Check(bottom.m_Elevation == new float2(-6.3f + dy));
        }
        Check(SurfaceLinkPolicy.Fits(0, 0));
        Check(!SurfaceLinkPolicy.FitsCourse(0.1f, 0));
        Check(SurfaceLinkPolicy.FitsCourse(2f, 0.2f));
        Check(SurfaceLinkPolicy.FitsCourse(8f, 1.25f));
        Check(SurfaceLinkPolicy.FitsCourse(10f, -1.25f));
        Check(!SurfaceLinkPolicy.FitsCourse(10.01f, 0));
        Check(!SurfaceLinkPolicy.FitsCourse(2f, 0.71f));
        Check(!SurfaceLinkPolicy.FitsCourse(8f, 1.26f));
        Check(!SurfaceLinkPolicy.FitsCourse(float.NaN, 0));
        Check(SurfaceLinkPolicy.Fits(6, -1.25f));
        Check(!SurfaceLinkPolicy.Fits(6.1f, 0));
        Check(!SurfaceLinkPolicy.Fits(3, 4.8961f));
        Check(!SurfaceLinkPolicy.Fits(float.NaN, 0));
        Check(SurfaceLinkPolicy.SameRoadSide(3, 4));
        Check(SurfaceLinkPolicy.SameRoadSide(-3, -2.5f));
        Check(!SurfaceLinkPolicy.SameRoadSide(3, -4));
        Check(!SurfaceLinkPolicy.SameRoadSide(3, 1));
        Check(!SurfaceLinkPolicy.SameRoadSide(0, 4));
        new Fixture().TestLinks();
        Console.WriteLine("Free placement, ramp elevations and side-link fixtures passed.");
    }

    void TestLinks() {
        Entity ramp = new(1), edge = new(2), src = new(3), side = new(4), walk = new(5);
        Set(ramp, new[] { new SubLane(src) });
        Set(edge, new[] { new SubLane(side), new SubLane(walk) });
        Set(src, ramp); Set(side, edge); Set(walk, edge);
        Set(src, new PedestrianLane(0)); Set(walk, new PedestrianLane(0));
        Set(side, new PedestrianLane(PedestrianLaneFlags.SideConnection));
        PathNode mouth = new(1, 5), bottom = new(1, 6), mid = new(2, 7);
        Set(src, new Lane(bottom, default, mouth));
        Set(src, new EdgeLane(new(1, 0))); // reversed ramp lane
        Set(walk, new Lane(default, mid, default));
        Set(side, new Lane(mid with { Curve = 0.7f }, default, mouth));
        Check(FindSideLink(ramp, edge, true) == (src, side, walk));
        Check(FindSideLink(ramp, edge, false).Side == Entity.Null);
        Set(side, new Lane(mouth, default, mid));
        Check(FindSideLink(ramp, edge, true).Side == side);
        stale = walk;
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
        stale = default;
        Set(side, new Lane(mouth, default, new(2, 8)));
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
        Set(side, new Lane(new(9, 5), default, mid));
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
        Set(edge, new[] { new SubLane(walk) });
        Check(FindSideLink(ramp, edge, true).Side == Entity.Null);
    }
}
"""
methods = method("MetroStudioBuild.cs", "static void RebaseRamp(") + "\n" + method(
    "ExitSurfaceAudit.cs", "(Entity Ramp, Entity Side, Entity Walk) FindSideLink(")
with tempfile.TemporaryDirectory() as tmp:
    work = Path(tmp)
    (work / "Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>
<NuGetAudit>false</NuGetAudit><NoWarn>CS8981</NoWarn></PropertyGroup></Project>""")
    for src in (repo / "Core").glob("*.cs"):
        (work / src.name).write_bytes(src.read_bytes())
    (work / "Fixture.cs").write_text(fixture.replace("// Production methods inserted here.", methods))
    subprocess.run(["dotnet", "run", "--project", "Test.csproj"], cwd=work, check=True)
