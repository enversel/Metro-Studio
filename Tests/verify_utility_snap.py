"""Exercise the complete manual snap system against a tiny ECS/raycast fake.
This does not build Game.dll or verify actual in-game utility flow.
"""
from pathlib import Path
import subprocess
import tempfile

repo = Path(__file__).resolve().parents[1]
fixture = r"""
global using System;
global using System.Collections.Generic;
global using Unity.Entities;
global using Game;
global using Game.Common;
global using Game.Prefabs;
global using Game.Tools;
global using Game.Net;
global using Game.Buildings;
global using Unity.Mathematics;
global using Unity.Collections;
namespace Unity.Collections { public enum Allocator { Temp } }
namespace Unity.Mathematics {
 public record struct float3(float x, float y, float z) {
  public static float3 operator -(float3 a, float3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z);
 }
}
namespace Unity.Entities {
 public record struct Entity(int Index) { public static Entity Null => default; }
 public class ComponentType {
  public static int ReadOnly<T>()=>0;
  public static int Exclude<T>()=>0;
 }
 public class EntityQuery:List<Entity>, IDisposable {
  public bool IsEmptyIgnoreFilter=>Count==0;
  public EntityQuery ToEntityArray(Allocator a)=>this;
  public void Dispose(){}
 }
 public class Manager {
  Dictionary<(Entity,Type), object> db=new();
  public void Add<T>(int id,T t)=>db[(new(id),typeof(T))]=t;
  public bool Exists(Entity e)=>e.Index>0;
  public void Remove<T>(int id)=>db.Remove((new(id),typeof(T)));
  public bool HasComponent<T>(Entity e)=>db.ContainsKey((e,typeof(T)));
  public bool HasBuffer<T>(Entity e)=>HasComponent<T[]>(e);
  public T GetComponentData<T>(Entity e)=>(T)db[(e,typeof(T))];
  public T[] GetBuffer<T>(Entity e,bool b)=>GetComponentData<T[]>(e);
 }
 public static class World {
  static Dictionary<Type,object> systems=new();
  public static T GetOrCreateSystemManaged<T>() where T:new(){
   if(!systems.ContainsKey(typeof(T)))systems[typeof(T)]=new T();return (T)systems[typeof(T)];
  }
 }
}
namespace Game {
 public class GameSystemBase {
  public Manager EntityManager=new();
  public EntityQuery cores=new();
  public EntityQuery GetEntityQuery(params int[] types)=>cores;
  protected virtual void OnCreate(){}
  protected virtual void OnUpdate(){}
  public void Start()=>OnCreate();
  public void Tick()=>OnUpdate();
 }
}
namespace Game.Buildings { public struct Building{} }
namespace Game.Common {
 public struct Deleted{} public struct Terrain{} public record struct Owner(Entity m_Owner);
 public enum TypeMask {Net=1}
 public struct RaycastHit { public Entity m_HitEntity; public float3 m_Position,m_HitPosition,m_HitDirection; public float m_NormalizedDistance; }
 public struct RaycastResult {public Entity m_Owner; public RaycastHit m_Hit;}
 public class RaycastSystem {public RaycastResult[] data=new RaycastResult[1]; public RaycastResult[] GetResult(object key)=>data;}
}
namespace Game.Net {
 [Flags] public enum GeometryFlags { None=0, Marker=1 }
 public record struct SubNet(Entity m_SubNet);
 public record struct Node(float3 m_Position);
 public struct ConnectedEdge{}
 public static class NetUtils {public static bool CanConnect(NetData a,NetData b)=>a.m_ConnectLayers==b.m_ConnectLayers;}
}
namespace Game.Prefabs {
 public struct RoadData{} public record struct PrefabRef(Entity m_Prefab); public record struct NetData(int m_ConnectLayers);
 public record struct Range(float max);
 public record struct PlaceableNetData(Entity m_UndergroundPrefab,Range m_ElevationRange);
 public struct PipelineData {}
 public record struct NetGeometryData(GeometryFlags m_Flags);
 public record struct WaterPipeConnectionData(int m_FreshCapacity,int m_SewageCapacity);
 public class ElectricityConnection {public enum Voltage {Low,High}}
 public record struct ElectricityConnectionData(int m_Capacity,ElectricityConnection.Voltage m_Voltage);
 public record NetPrefab(string name);
 public record BuildingPrefab(string name);
 public class PrefabSystem {
  public Dictionary<Entity,object> assets=new();
  public bool TryGetEntity(NetPrefab n,out Entity id){id=new(2);return true;}
  public bool TryGetPrefab<T>(Entity e,out T t){
   if(assets.TryGetValue(e,out var value) && value is T hit){t=hit;return true;}
   t=default;return false;
  }
 }
}
namespace Game.Input { public class InputManager {public static InputManager instance=new(); public bool controlOverWorld=true,hasInputFieldFocus;} }
namespace Game.Tools {
 public struct Temp{}
 public class ToolSystem {public object activeTool;}
 public enum Snap {ExistingGeometry=1}
 public class ToolRaycastSystem {public TypeMask typeMask=TypeMask.Net;public int netLayerMask=1;}
 public class ToolBaseSystem {public static Snap GetActualSnap(Snap s,Snap a,Snap b)=>s;}
 public class NetToolSystem {
  public enum Mode {Straight,Replace}
  public Mode actualMode;
  public NetPrefab prefab=new("asset");
  public float elevation=-10;
  public Snap selectedSnap=Snap.ExistingGeometry;
  public void GetAvailableSnapMask(out Snap a,out Snap b){a=b=0;}
 }
}
namespace MetroStudio {
 public struct MetroStationMember{}
 public class Mod {
  public static Mod log=new();
  public void Warn(string s)=>throw new Exception(s);
  public void Info(string s){}
 }
 class Test {
  static void Main(){
   var s=World.GetOrCreateSystemManaged<ManualUtilitySnapSystem>();s.Start();
   var m=s.EntityManager;var rays=World.GetOrCreateSystemManaged<RaycastSystem>();
   var net=new NetToolSystem();World.GetOrCreateSystemManaged<ToolSystem>().activeTool=net;
   var a=World.GetOrCreateSystemManaged<PrefabSystem>().assets;
   s.cores.Add(new(1));m.Add(1,new PrefabRef(new(3)));a[new(3)]=new BuildingPrefab("MetroStudio Independent Shaft Core");
   m.Add(1,new[]{new SubNet(new(4))});m.Add(4,new PrefabRef(new(5)));m.Add(4,new Owner(new(1)));
   m.Add(4,Array.Empty<ConnectedEdge>());m.Add(4,new Node(new(3,-8,0)));
   m.Add(2,new NetData(1));m.Add(5,new NetData(1));m.Add(2,new WaterPipeConnectionData(1,1));m.Add(5,new WaterPipeConnectionData(1,1));
   m.Add(2,new PipelineData());m.Add(2,new NetGeometryData(GeometryFlags.None));
   a[new(2)]=new NetPrefab("Combined Large Pipe");a[new(5)]=new NetPrefab("Small Combined Marker");m.Add(6,new Terrain());
   void Expect(bool yes,int id=6) {
    var original=new RaycastResult{m_Owner=new(id),m_Hit=new RaycastHit{m_HitEntity=new(id)}};
    rays.data[0]=original;s.Tick();
    if(rays.data[0].m_Owner.Index!=(yes?4:id))throw new Exception("unexpected hit");
    s.Restore();if(!rays.data[0].Equals(original))throw new Exception("leaked raycast override");
   }
   Expect(true);Expect(false,7);
   Game.Input.InputManager.instance.hasInputFieldFocus=true;Expect(false);Game.Input.InputManager.instance.hasInputFieldFocus=false;
   net.elevation=0;Expect(false);
   m.Add(2,new PlaceableNetData(new(10),new(-1)));
   a[new(10)]=new NetPrefab("Renamed Underground Variant");
   m.Add(10,new PipelineData());m.Add(10,new NetGeometryData(GeometryFlags.None));
   m.Add(10,new NetData(1));m.Add(10,new WaterPipeConnectionData(100,100));
   Expect(true);
   m.Add(10,new NetGeometryData(GeometryFlags.Marker));Expect(false);
   m.Remove<PlaceableNetData>(2);net.elevation=-10;
   World.GetOrCreateSystemManaged<ToolRaycastSystem>().netLayerMask=7;Expect(true);
   World.GetOrCreateSystemManaged<ToolRaycastSystem>().netLayerMask=1;
   m.Remove<ConnectedEdge[]>(4);Expect(true);m.Add(4,Array.Empty<ConnectedEdge>());
   net.actualMode=NetToolSystem.Mode.Replace;Expect(false);net.actualMode=NetToolSystem.Mode.Straight;
   net.selectedSnap=0;Expect(false);net.selectedSnap=Snap.ExistingGeometry;
   m.Add(4,new Node(new(3.01f,0,0)));Expect(false);m.Add(4,new Node(new(0,-13,0)));Expect(false);
   m.Add(4,new Node(new(0,0,0)));m.Add(4,new Owner(new(9)));Expect(false);m.Add(4,new Owner(new(1)));
   m.Add(2,new WaterPipeConnectionData(1,0));Expect(false);m.Add(2,new WaterPipeConnectionData(1,1));
   m.Add(4,new ConnectedEdge[1]);Expect(false);m.Add(4,Array.Empty<ConnectedEdge>());
   m.Add(5,new NetData(2));Expect(false);m.Add(5,new NetData(1));
   m.Remove<PipelineData>(2);
   a[new(2)]=new NetPrefab("Low-voltage Ground Cable");Expect(false);
   a[new(5)]=new NetPrefab("Low-voltage Marker");
   m.Add(2,new ElectricityConnectionData(1,ElectricityConnection.Voltage.High));m.Add(5,new ElectricityConnectionData(1,ElectricityConnection.Voltage.Low));Expect(false);
   m.Add(2,new ElectricityConnectionData(1,ElectricityConnection.Voltage.Low));Expect(true);
   m.Add(1,new[]{new SubNet(new(4)),new SubNet(new(8))});m.Add(8,new Node(new(1,0,0)));m.Add(8,new PrefabRef(new(5)));m.Add(8,Array.Empty<ConnectedEdge>());Expect(false);
   Console.WriteLine("Utility snap fake ECS: power/wet hits, rejection guards and restoration passed.");
  }
 }
}
"""
with tempfile.TemporaryDirectory() as tmp:
    work = Path(tmp)
    (work / "Test.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework>
<NuGetAudit>false</NuGetAudit></PropertyGroup></Project>""")
    name = "ManualUtilitySnapSystem.cs"
    (work / name).write_bytes((repo / name).read_bytes())
    (work / "Fixture.cs").write_text(fixture)
    subprocess.run(["dotnet", "run", "--project", "Test.csproj"], cwd=work, check=True)
